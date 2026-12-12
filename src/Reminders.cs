using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskTodo
{
    internal sealed class ReminderOptions
    {
        public bool Enabled = true;
        public string Mode = "hourly", Times = "09:00,14:30,18:00", StartTime = "00:00", EndTime = "23:59", Channel = "smart";
        public int BubbleSeconds = 8;

        public bool Normalize()
        {
            bool changed = false; string normalized; int minute;
            if (Mode != "hourly" && Mode != "custom") { Mode = "hourly"; changed = true; }
            if (!TryNormalizeTimes(Times, out normalized)) { normalized = "09:00,14:30,18:00"; changed = true; }
            if (normalized != Times) { Times = normalized; changed = true; }
            if (!TryParseTime(StartTime, out minute)) { StartTime = "00:00"; changed = true; }
            else if (StartTime != FormatMinute(minute)) { StartTime = FormatMinute(minute); changed = true; }
            if (!TryParseTime(EndTime, out minute)) { EndTime = "23:59"; changed = true; }
            else if (EndTime != FormatMinute(minute)) { EndTime = FormatMinute(minute); changed = true; }
            if (Channel != "smart" && Channel != "system" && Channel != "edge" && Channel != "bubble") { Channel = "smart"; changed = true; }
            if (BubbleSeconds < 3 || BubbleSeconds > 30) { BubbleSeconds = 8; changed = true; }
            return changed;
        }

        public static bool TryParseTime(string value, out int minute)
        {
            minute = 0;
            if (value == null) return false;
            string[] pieces = value.Trim().Split(':'); int hour, part;
            if (pieces.Length != 2 || pieces[0].Length < 1 || pieces[0].Length > 2 || pieces[1].Length != 2
                || !Digits(pieces[0]) || !Digits(pieces[1])
                || !Int32.TryParse(pieces[0], NumberStyles.None, CultureInfo.InvariantCulture, out hour)
                || !Int32.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out part)
                || hour > 23 || part > 59) return false;
            minute = hour * 60 + part; return true;
        }
        static bool Digits(string text) { foreach (char c in text) if (c < '0' || c > '9') return false; return true; }
        public static string FormatMinute(int minute) { return (minute / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minute % 60).ToString("00", CultureInfo.InvariantCulture); }

        public static bool TryNormalizeTimes(string value, out string normalized)
        {
            normalized = null;
            if (Compat.IsNullOrWhiteSpace(value) || value.Length > 4096) return false;
            var minutes = new SortedDictionary<int, bool>();
            foreach (string text in value.Split(new[] { ',', ';', '\n', '\r', '，', '；' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int minute; if (!TryParseTime(text, out minute)) return false;
                minutes[minute] = true;
            }
            if (minutes.Count == 0 || minutes.Count > 96) return false;
            normalized = String.Join(",", minutes.Keys.Select(FormatMinute).ToArray()); return true;
        }
        internal string ScheduleKey { get { return Enabled + "/" + Mode + "/" + Times + "/" + StartTime + "/" + EndTime; } }
        internal bool IsScheduled(DateTime time)
        {
            if (!IsWithinWindow(time)) return false;
            int minute = time.Hour * 60 + time.Minute;
            if (Mode == "hourly") return time.Minute == 0;
            return Times.Split(',').Contains(FormatMinute(minute));
        }
        internal bool IsWithinWindow(DateTime time)
        {
            int start, end; TryParseTime(StartTime, out start); TryParseTime(EndTime, out end);
            int minute = time.Hour * 60 + time.Minute;
            return start <= end ? minute >= start && minute <= end : minute >= start || minute <= end;
        }
    }

    internal sealed class ReminderNotice
    {
        public DateTime When;
        public int TodayCount, OverdueCount;
        public bool IsTest;
        public int Total { get { return TodayCount + OverdueCount; } }
        public string Title { get { return (IsTest ? "待办助手 · 测试提醒 " : "待办助手 · ") + When.ToString("HH:mm", CultureInfo.InvariantCulture); } }
        public string Summary
        {
            get
            {
                if (Total == 0) return "今天的待办已全部处理。";
                return "尚有 " + Total + " 项待办\n今日计划 " + TodayCount + " 项，往期未完成 " + OverdueCount + " 项。";
            }
        }
        public string Text { get { return Summary + "\n点击查看今日待办。"; } }
    }

    // The persisted high-water mark is a local calendar minute, not UTC. It
    // also prevents a repeated notice after a clock rollback or DST repeat.
    // This is dispatch deduplication, not a claim that Windows displayed it.
    internal sealed class ReminderScheduler
    {
        [DataContract]
        sealed class State
        {
            [DataMember(Order = 1)] public int Version = 1;
            [DataMember(Order = 2)] public string HighestHandled;
        }
        readonly string statePath;
        DateTime lastPoll, highestHandled = DateTime.MinValue;
        DateTime? pending;
        string scheduleKey;
        public string Warning { get; private set; }

        public ReminderScheduler(string dataDirectory, DateTime now)
        {
            if (Compat.IsNullOrWhiteSpace(dataDirectory)) throw new ArgumentException("提醒状态目录不能为空。", "dataDirectory");
            statePath = Path.Combine(dataDirectory, "reminders-state.json"); lastPoll = now;
            Warning = "";
            if (!File.Exists(statePath)) return;
            try { highestHandled = ReadState(statePath); }
            catch (Exception error)
            {
                if (!Recoverable(error)) throw;
                highestHandled = Minute(now);
                try { if (File.Exists(statePath + ".bak")) highestHandled = Later(highestHandled, ReadState(statePath + ".bak")); }
                catch (Exception backupError) { if (!Recoverable(backupError)) throw; }
                Warning = "提醒去重记录无法读取，已从当前时刻重新计时；待办与历史不受影响。";
                try { File.Copy(statePath, statePath + ".corrupt-" + Guid.NewGuid().ToString("N"), false); }
                catch (Exception copyError) { if (!Recoverable(copyError)) throw; }
            }
        }

        public ReminderNotice Poll(DateTime now, ReminderOptions options, bool busy, IList<TodoItem> tasks)
        {
            if (tasks == null) throw new ArgumentNullException("tasks");
            return Poll(now, options, busy, delegate { return tasks; });
        }
        public ReminderNotice Poll(DateTime now, ReminderOptions options, bool busy, Func<IList<TodoItem>> taskProvider)
        {
            if (options == null) throw new ArgumentNullException("options");
            if (taskProvider == null) throw new ArgumentNullException("taskProvider");
            IList<TodoItem> snapshot = null;
            Func<IList<TodoItem>> tasks = delegate
            {
                if (snapshot == null) snapshot = taskProvider();
                if (snapshot == null) throw new InvalidOperationException("无法读取提醒清单。");
                return snapshot;
            };
            options.Normalize();
            DateTime previous = lastPoll; lastPoll = now;
            string nextKey = options.ScheduleKey;
            if (scheduleKey != null && scheduleKey != nextKey) { pending = null; scheduleKey = nextKey; return null; }
            scheduleKey = nextKey;
            if (!options.Enabled) { pending = null; return null; }
            // Do not replay missed hours after suspension, shutdown or a clock jump.
            if (now < previous || (now - previous).TotalSeconds > 90) { pending = null; return null; }
            if (pending.HasValue && (pending.Value.Date != now.Date || !options.IsWithinWindow(now))) pending = null;
            DateTime slot = Minute(previous);
            while (slot < Minute(now))
            {
                slot = slot.AddMinutes(1);
                // A short stall can span 23:59 and 00:00. Never use yesterday's
                // missed slot to send today's task summary, even overnight.
                if (slot.Date != now.Date || slot <= highestHandled || !options.IsScheduled(slot)) continue;
                highestHandled = slot;
                if (!SaveState()) { pending = null; continue; }
                // Consume even an empty slot. Adding a task later in the same
                // minute must not unexpectedly create another reminder.
                pending = BuildNotice(now, tasks(), false) == null ? (DateTime?)null : slot;
            }
            if (!options.IsWithinWindow(now)) pending = null;
            if (busy || !pending.HasValue) return null;
            pending = null;
            return BuildNotice(now, tasks(), false);
        }

        public static ReminderNotice BuildNotice(DateTime now, IList<TodoItem> tasks, bool allowEmpty)
        {
            if (tasks == null) throw new ArgumentNullException("tasks");
            var result = new ReminderNotice { When = now, IsTest = allowEmpty };
            foreach (TodoItem item in tasks)
            {
                if (item.Scope != "day" || TodoStore.IsCompleted(item, now)) continue;
                DateTime day = TodoStore.ScheduledDay(item);
                if (day.Date == now.Date) ++result.TodayCount;
                else if (day.Date < now.Date) ++result.OverdueCount;
            }
            return result.Total > 0 || allowEmpty ? result : null;
        }
        static DateTime Minute(DateTime value) { return new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0); }
        static DateTime Later(DateTime first, DateTime second) { return first > second ? first : second; }
        static bool Recoverable(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is SerializationException
                || error is System.Xml.XmlException || error is FormatException || error is ArgumentException;
        }
        static DateTime ReadState(string path)
        {
            if (new FileInfo(path).Length > 4096) throw new SerializationException("提醒记录过大。");
            State state;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                state = (State)new DataContractJsonSerializer(typeof(State)).ReadObject(stream);
            DateTime time;
            if (state == null || state.Version != 1 || !DateTime.TryParseExact(state.HighestHandled, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                throw new SerializationException("提醒记录无效。");
            return time;
        }
        bool SaveState()
        {
            string temporary = statePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(statePath));
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(State)).WriteObject(stream, new State { HighestHandled = highestHandled.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) });
                    Compat.FlushToDisk(stream);
                }
                if (File.Exists(statePath)) File.Replace(temporary, statePath, statePath + ".bak");
                else File.Move(temporary, statePath);
                return true;
            }
            catch (Exception error)
            {
                if (!Recoverable(error)) throw;
                Warning = "提醒状态未能保存，本次提醒已跳过：" + error.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (Exception error) { if (!Recoverable(error)) throw; }
            }
        }
    }

    // WinForms uses the existing tray icon on all supported Windows versions.
    // ShowBalloonTip returns void. A normal return is only a submission, so a
    // delayed/suppressed banner must never cause a second, speculative popup.
    internal static class ReminderDelivery
    {
        internal static ReminderBubble Show(ReminderNotice notice, string channel, int seconds,
            Forms.NotifyIcon tray, Window owner, Rect anchor, string edge, Action clicked)
        {
            if (notice == null) throw new ArgumentNullException("notice");
            ReminderBubble bubble = null;
            Dispatch(channel, HasAnchor(anchor, edge), delegate
            {
                if (tray == null || !tray.Visible || tray.Icon == null) return false;
                tray.ShowBalloonTip(Math.Max(3, Math.Min(30, seconds)) * 1000, notice.Title, notice.Text, Forms.ToolTipIcon.Info);
                return true;
            }, delegate { bubble = ReminderBubble.Create(notice, anchor, edge, seconds, clicked, owner); });
            return bubble;
        }

        internal static bool HasAnchor(Rect anchor, string edge)
        {
            return !anchor.IsEmpty && anchor.Width > 0 && anchor.Height > 0
                && (edge == "left" || edge == "right" || edge == "top");
        }

        internal static void Dispatch(string channel, bool hasAnchor, Func<bool> requestSystem, Action showBubble)
        {
            if (channel == "bubble") { showBubble(); return; }
            // Historical "edge" settings use the same policy as smart.
            if (channel != "system" && hasAnchor)
            {
                try { showBubble(); return; }
                catch (Exception error) { if (!DeliveryError(error)) throw; }
                if (!requestSystem()) throw new InvalidOperationException("无法显示提醒，请检查系统托盘。");
                return;
            }
            try { if (requestSystem()) return; }
            catch (Exception error) { if (!DeliveryError(error)) throw; }
            showBubble();
        }

        static bool DeliveryError(Exception error)
        {
            return error is ExternalException || error is InvalidOperationException
                || error is ArgumentException || error is System.Security.SecurityException;
        }
    }

    // A separate unowned no-activate window remains usable when the todo is
    // collapsed or click-through. It deliberately has a readable fixed palette.
    internal sealed class ReminderBubble : Window, IDisposable
    {
        readonly DispatcherTimer timer;
        HwndSource source;
        bool closed;
        const int ExStyle = -20, NoActivateStyle = 0x08000000, ToolWindowStyle = 0x80;
        const uint NoActivate = 0x10;

        ReminderBubble(ReminderNotice notice, int seconds, Action clicked)
        {
            Title = "待办助手提醒"; ShowInTaskbar = false; ShowActivated = false; Focusable = false;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
            Background = Brushes.Transparent; Width = 292; Height = 150; Topmost = true;
            FontFamily = new FontFamily("Microsoft YaHei"); FontSize = 13;
            var panel = new Grid(); panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); panel.RowDefinitions.Add(new RowDefinition()); panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = new DockPanel();
            var close = Button("×", delegate { Close(); }); close.Width = 30; close.ToolTip = "关闭提醒";
            System.Windows.Automation.AutomationProperties.SetName(close, "关闭提醒"); DockPanel.SetDock(close, Dock.Right); top.Children.Add(close);
            top.Children.Add(new TextBlock { Text = notice.Title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }); panel.Children.Add(top);
            Action open = delegate { if (closed) return; Close(); if (clicked != null) clicked(); };
            var text = new TextBlock { Text = notice.Summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 5), Cursor = System.Windows.Input.Cursors.Hand };
            text.MouseLeftButtonUp += delegate { open(); }; Grid.SetRow(text, 1); panel.Children.Add(text);
            var view = Button("查看今日待办", open); view.HorizontalAlignment = HorizontalAlignment.Left; Grid.SetRow(view, 2); panel.Children.Add(view);
            Content = new Border { Background = new SolidColorBrush(Color.FromRgb(247, 250, 244)), BorderBrush = new SolidColorBrush(Color.FromRgb(109, 137, 116)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8), Child = panel };
            Foreground = new SolidColorBrush(Color.FromRgb(35, 51, 46));
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(3, Math.Min(30, seconds))) };
            timer.Tick += delegate { Close(); };
            SourceInitialized += delegate
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | NoActivateStyle | ToolWindowStyle);
                source = HwndSource.FromHwnd(handle); if (source != null) source.AddHook(Hook);
            };
            Closed += delegate { closed = true; timer.Stop(); if (source != null) { source.RemoveHook(Hook); source = null; } };
        }
        static Button Button(string label, Action action)
        {
            var button = new Button { Content = label, Focusable = false, IsTabStop = false, Padding = new Thickness(8, 3, 8, 3), Background = new SolidColorBrush(Color.FromRgb(227, 238, 224)), Foreground = new SolidColorBrush(Color.FromRgb(35, 51, 46)), BorderThickness = new Thickness(0) };
            button.Click += delegate { action(); }; return button;
        }

        public static ReminderBubble Create(ReminderNotice notice, Rect physicalAnchor, string edge, int seconds, Action clicked, Window owner = null)
        {
            return CreateCore(notice, physicalAnchor, edge, seconds, clicked, owner, true);
        }

        static ReminderBubble CreateCore(ReminderNotice notice, Rect physicalAnchor, string edge, int seconds, Action clicked, Window owner, bool reveal)
        {
            if (notice == null) throw new ArgumentNullException("notice");
            var bubble = new ReminderBubble(notice, seconds, clicked);
            try
            {
                // WPF 3.0 has no EnsureHandle. Create a fully transparent,
                // non-activating HWND, then place it before revealing its content.
                bubble.Opacity = 0; bubble.Show();
                var helper = new WindowInteropHelper(bubble);
                var source = HwndSource.FromHwnd(helper.Handle);
                Matrix scale = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice : Matrix.Identity;
                // Only use the owner to select the monitor. The popup must not
                // inherit visibility or click-through from a hidden/pinned owner.
                IntPtr native = owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
                var screen = ReminderDelivery.HasAnchor(physicalAnchor, edge)
                    ? Forms.Screen.FromRectangle(new System.Drawing.Rectangle((int)Math.Floor(physicalAnchor.X), (int)Math.Floor(physicalAnchor.Y),
                        (int)Math.Ceiling(physicalAnchor.Width), (int)Math.Ceiling(physicalAnchor.Height)))
                    : native == IntPtr.Zero ? Forms.Screen.PrimaryScreen : Forms.Screen.FromHandle(native);
                var a = screen.WorkingArea;
                Rect bounds = BubbleBounds(physicalAnchor, edge, new Rect(a.Left, a.Top, a.Width, a.Height), bubble.Width * scale.M11, bubble.Height * scale.M22);
                Matrix from = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformFromDevice : Matrix.Identity;
                Point position = from.Transform(new Point(bounds.Left, bounds.Top));
                bubble.Left = position.X; bubble.Top = position.Y;
                bubble.Width = bounds.Width / scale.M11; bubble.Height = bounds.Height / scale.M22;
                if (!SetWindowPos(helper.Handle, new IntPtr(-1), (int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top), (int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), NoActivate))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                if (reveal) bubble.Opacity = 1;
                bubble.timer.Start(); return bubble;
            }
            catch { bubble.Dispose(); throw; }
        }
        internal static Rect BubbleBounds(Rect anchor, string edge, Rect area, double width, double height)
        {
            width = Math.Min(width, area.Width); height = Math.Min(height, area.Height);
            if (!ReminderDelivery.HasAnchor(anchor, edge))
            {
                return new Rect(Math.Max(area.Left, area.Right - width - 12), Math.Max(area.Top, area.Bottom - height - 12), width, height);
            }
            double left = edge == "left" ? anchor.Right + 8 : edge == "right" ? anchor.Left - width - 8 : anchor.Left + anchor.Width / 2 - width / 2;
            double top = edge == "top" ? anchor.Bottom + 8 : anchor.Top + anchor.Height / 2 - height / 2;
            return new Rect(Math.Max(area.Left, Math.Min(left, area.Right - width)), Math.Max(area.Top, Math.Min(top, area.Bottom - height)), width, height);
        }
        internal static void RunSmoke()
        {
            // Native style coverage without rendering a notification on the
            // user's monitor or changing their active application.
            var notice = new ReminderNotice { When = DateTime.Now, TodayCount = 2, OverdueCount = 1, IsTest = true };
            var work = Forms.Screen.PrimaryScreen.WorkingArea;
            int opened = 0;
            foreach (string side in new[] { "none", "left", "right", "top" })
            {
                var anchor = side == "none" ? Rect.Empty : side == "top" ? new Rect(work.Left + 30, work.Top, 64, 8)
                    : new Rect(side == "left" ? work.Left : work.Right - 8, work.Top + 30, 8, 64);
                var window = CreateCore(notice, anchor, side, 3, delegate { opened++; }, null, false);
                try
                {
                    window.UpdateLayout();
                    IntPtr handle = new WindowInteropHelper(window).Handle;
                    int style = GetWindowLong(handle, ExStyle);
                    if ((style & (NoActivateStyle | ToolWindowStyle)) != (NoActivateStyle | ToolWindowStyle)
                        || window.ShowActivated || window.ShowInTaskbar || window.Owner != null || GetForegroundWindow() == handle)
                        throw new Exception("Reminder bubble changed focus or native presentation policy.");
                    if (window.ActualWidth <= 0 || window.ActualHeight <= 0 || !window.timer.IsEnabled)
                        throw new Exception("Reminder bubble failed layout or timeout initialization.");
                    var panel = (Grid)((Border)window.Content).Child;
                    Button view = (Button)panel.Children[2], close = (Button)((DockPanel)panel.Children[0]).Children[0];
                    int before = opened;
                    (side == "top" ? close : view).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (opened != before + (side == "top" ? 0 : 1) || !window.closed || window.timer.IsEnabled)
                        throw new Exception("Reminder bubble did not open today's list or dismiss exactly once.");
                }
                finally { window.Dispose(); }
            }
        }
        IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x21) { handled = true; return new IntPtr(3); }
            return IntPtr.Zero;
        }
        public void Dispose() { if (!closed) Close(); }
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
