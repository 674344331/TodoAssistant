using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskTodo
{
    // Closed selectors should not change saved values while the user scrolls a
    // settings page. Nested scrolling yields to an outer viewer only at an edge.
    internal static class ScrollInput
    {
        internal static void ProtectCombo(ComboBox combo)
        {
            combo.PreviewMouseWheel -= ComboWheel; combo.PreviewMouseWheel += ComboWheel;
        }
        internal static void ChainAtEdge(ScrollViewer viewer)
        {
            viewer.PreviewMouseWheel -= ViewerWheel; viewer.PreviewMouseWheel += ViewerWheel;
        }
        static void ComboWheel(object sender, MouseWheelEventArgs e)
        {
            var combo = (ComboBox)sender;
            if (!e.Handled && !combo.IsDropDownOpen && e.Delta != 0) Forward(combo, e);
        }
        static void ViewerWheel(object sender, MouseWheelEventArgs e)
        {
            var viewer = (ScrollViewer)sender;
            if (e.Handled || e.Delta == 0) return;
            // Preview tunnels from the outside in. Let a nested list or
            // selector decide first; otherwise an outer edge eats its wheel.
            for (DependencyObject child = e.OriginalSource as DependencyObject; child != null && child != viewer; child = Parent(child))
                if (child is ScrollViewer || child is ComboBox) return;
            if (!CanScroll(viewer, e.Delta)) Forward(viewer, e);
        }
        static bool CanScroll(ScrollViewer viewer, int delta)
        {
            return delta > 0 ? viewer.VerticalOffset > 0.1 : viewer.VerticalOffset < viewer.ScrollableHeight - 0.1;
        }
        static DependencyObject Parent(DependencyObject child)
        {
            return child is Visual || child is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);
        }
        static void Forward(DependencyObject origin, MouseWheelEventArgs e)
        {
            e.Handled = true;
            for (DependencyObject node = Parent(origin); node != null; node = Parent(node))
            {
                var viewer = node as ScrollViewer;
                if (viewer == null || !CanScroll(viewer, e.Delta)) continue;
                viewer.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = Mouse.MouseWheelEvent });
                return;
            }
        }
    }

    public sealed partial class MainWindow
    {
        // Keeps edits inside this panel: mode/enable changes never rebuild the
        // surrounding settings ScrollViewer or discard its scroll position.
        sealed class ReminderTimeEditor : StackPanel
        {
            readonly MainWindow owner;
            readonly UserSettings values;
            readonly Action changed, stopped, test;
            readonly List<string> times = new List<string>();
            readonly StackPanel selectedRows = new StackPanel();
            internal readonly CheckBox EnableBox;
            internal readonly StackPanel Details = new StackPanel(), CustomEditor = new StackPanel();
            internal readonly ComboBox ModeBox, NewHour, NewMinute, StartHour, StartMinute, EndHour, EndMinute, ChannelBox;
            internal readonly Button AddTime, TestButton;
            internal readonly ScrollViewer TimesScroll;
            internal readonly Slider Seconds;
            readonly TextBlock secondsLabel;
            internal readonly TextBlock ListStatus, EffectiveSummary, ChannelHint;
            internal readonly Dictionary<string, Button> RemoveButtons = new Dictionary<string, Button>();
            readonly Dictionary<string, TextBlock> timeLabels = new Dictionary<string, TextBlock>();
            internal string[] SelectedTimes { get { return times.ToArray(); } }
            internal int EffectiveCount { get; private set; }

            internal ReminderTimeEditor(MainWindow owner, UserSettings values, Action changed, Action stopped, Action test)
            {
                this.owner = owner; this.values = values; this.changed = changed; this.stopped = stopped; this.test = test;
                string normalized;
                if (!ReminderOptions.TryNormalizeTimes(values.ReminderTimes, out normalized)) normalized = "09:00,14:30,18:00";
                times.AddRange(normalized.Split(','));
                EnableBox = owner.Option("开启定点提醒", values.ReminderEnabled, delegate(bool enabled)
                {
                    values.ReminderEnabled = enabled; if (!enabled && stopped != null) stopped();
                    UpdateState(); Commit();
                });
                Children.Add(EnableBox);
                Children.Add(Details);

                Details.Children.Add(Label("提醒时间"));
                ModeBox = Select(new[] { "每整点", "每天指定时刻" }, values.ReminderMode == "custom" ? 1 : 0, "提醒时间模式");
                ModeBox.SelectionChanged += delegate
                {
                    if (!Details.IsEnabled || ModeBox.SelectedIndex < 0) return;
                    values.ReminderMode = ModeBox.SelectedIndex == 1 ? "custom" : "hourly";
                    UpdateState(); Commit();
                };
                Details.Children.Add(ModeBox);
                Details.Children.Add(CustomEditor);
                TimesScroll = new ScrollViewer { Content = selectedRows, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 5) };
                ScrollInput.ChainAtEdge(TimesScroll);
                CustomEditor.Children.Add(TimesScroll);
                ListStatus = owner.Text("", 11, owner.muted); CustomEditor.Children.Add(ListStatus);
                CustomEditor.Children.Add(Label("新时刻"));
                var addClock = Clock(9, 0, "新时刻", out NewHour, out NewMinute); CustomEditor.Children.Add(addClock);
                AddTime = owner.Btn("添加时刻", AddSelectedTime); AddTime.HorizontalAlignment = HorizontalAlignment.Left;
                CustomEditor.Children.Add(AddTime);
                Details.Children.Add(Label("开始时间"));
                int start; if (!ReminderOptions.TryParseTime(values.ReminderStart, out start)) start = 0;
                Details.Children.Add(Clock(start / 60, start % 60, "生效时段开始", out StartHour, out StartMinute));
                Details.Children.Add(Label("结束时间"));
                int end; if (!ReminderOptions.TryParseTime(values.ReminderEnd, out end)) end = 1439;
                Details.Children.Add(Clock(end / 60, end % 60, "生效时段结束", out EndHour, out EndMinute));
                StartHour.SelectionChanged += ChangeStart; StartMinute.SelectionChanged += ChangeStart;
                EndHour.SelectionChanged += ChangeEnd; EndMinute.SelectionChanged += ChangeEnd;
                EffectiveSummary = owner.Text("", 12, owner.ink); EffectiveSummary.Margin = new Thickness(0, 5, 0, 2); Details.Children.Add(EffectiveSummary);
                Details.Children.Add(Label("提醒方式"));
                // Legacy "edge" has the same behavior as smart. Opening the
                // page alone must not rewrite a user's existing preference.
                ChannelBox = Select(new[] { "智能选择", "系统通知", "桌面气泡" }, values.ReminderChannel == "system" ? 1 : values.ReminderChannel == "bubble" ? 2 : 0, "提醒方式");
                ChannelHint = owner.Text("", 11, owner.muted);
                ChannelBox.SelectionChanged += delegate
                {
                    if (!Details.IsEnabled || ChannelBox.SelectedIndex < 0) return;
                    values.ReminderChannel = new[] { "smart", "system", "bubble" }[ChannelBox.SelectedIndex]; UpdateChannel(); Commit();
                };
                Details.Children.Add(ChannelBox);
                Details.Children.Add(ChannelHint);
                secondsLabel = Label("气泡停留时间：" + values.ReminderBubbleSeconds + " 秒"); Details.Children.Add(secondsLabel);
                Seconds = new Slider { Minimum = 3, Maximum = 30, Value = values.ReminderBubbleSeconds, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 7) };
                System.Windows.Automation.AutomationProperties.SetName(Seconds, "气泡停留秒数");
                Seconds.ValueChanged += delegate
                {
                    if (!Details.IsEnabled) return;
                    values.ReminderBubbleSeconds = (int)Seconds.Value;
                    secondsLabel.Text = "气泡停留时间：" + values.ReminderBubbleSeconds + " 秒"; Commit();
                };
                Details.Children.Add(Seconds);
                TestButton = owner.Btn("测试提醒", delegate { if (Details.IsEnabled && test != null) test(); });
                TestButton.HorizontalAlignment = HorizontalAlignment.Left; Details.Children.Add(TestButton);
                RebuildTimes(); UpdateState(); UpdateChannel();
            }
            void UpdateChannel()
            {
                Seconds.Visibility = secondsLabel.Visibility = ChannelBox.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible;
                ChannelHint.Text = ChannelBox.SelectedIndex == 0 ? "贴边收起时用气泡，其余时间用系统通知。"
                    : ChannelBox.SelectedIndex == 1 ? "通知时长由 Windows 控制。" : "显示在桌面右下角或边签旁。";
            }
            TextBlock Label(string title)
            {
                var label = owner.Text(title, 12, owner.muted); label.Margin = new Thickness(0, 8, 0, 3); return label;
            }
            ComboBox Select(IEnumerable<string> labels, int selected, string name)
            {
                // Several desktop themes paint a light selection area even if
                // Background is dark. Use the OS text and background as a pair.
                var combo = new ComboBox { Foreground = SystemColors.WindowTextBrush, Background = SystemColors.WindowBrush, BorderBrush = owner.outline,
                    MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, IsEditable = false, MaxDropDownHeight = 200, Margin = new Thickness(0, 1, 0, 5) };
                foreach (string label in labels) combo.Items.Add(label);
                combo.SelectedIndex = selected;
                ScrollInput.ProtectCombo(combo);
                System.Windows.Automation.AutomationProperties.SetName(combo, name); return combo;
            }
            Grid Clock(int hour, int minute, string name, out ComboBox hours, out ComboBox minutes)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                hours = Select(Enumerable.Range(0, 24).Select(v => v.ToString("00")), hour, name + "小时");
                minutes = Select(Enumerable.Range(0, 60).Select(v => v.ToString("00")), minute, name + "分钟");
                var h = owner.Text("时", 12, owner.muted); h.Margin = new Thickness(4, 0, 8, 4);
                var m = owner.Text("分", 12, owner.muted); m.Margin = new Thickness(4, 0, 0, 4);
                row.Children.Add(hours); Grid.SetColumn(h, 1); row.Children.Add(h); Grid.SetColumn(minutes, 2); row.Children.Add(minutes); Grid.SetColumn(m, 3); row.Children.Add(m);
                return row;
            }
            bool CanEditTimes { get { return values.ReminderEnabled && values.ReminderMode == "custom"; } }
            void ChangeStart(object sender, SelectionChangedEventArgs e)
            {
                if (!Details.IsEnabled || StartHour.SelectedIndex < 0 || StartMinute.SelectedIndex < 0) return;
                values.ReminderStart = ReminderOptions.FormatMinute(StartHour.SelectedIndex * 60 + StartMinute.SelectedIndex); UpdateEffectiveSummary(); Commit();
            }
            void ChangeEnd(object sender, SelectionChangedEventArgs e)
            {
                if (!Details.IsEnabled || EndHour.SelectedIndex < 0 || EndMinute.SelectedIndex < 0) return;
                values.ReminderEnd = ReminderOptions.FormatMinute(EndHour.SelectedIndex * 60 + EndMinute.SelectedIndex); UpdateEffectiveSummary(); Commit();
            }
            void AddSelectedTime()
            {
                if (!CanEditTimes || NewHour.SelectedIndex < 0 || NewMinute.SelectedIndex < 0) return;
                string value = ReminderOptions.FormatMinute(NewHour.SelectedIndex * 60 + NewMinute.SelectedIndex);
                if (times.Contains(value)) { ListStatus.Text = value + " 已添加"; return; }
                if (times.Count >= 96) { ListStatus.Text = "最多选择 96 个时刻。"; return; }
                times.Add(value); times.Sort(StringComparer.Ordinal); PersistTimes();
            }
            void RemoveTime(string value)
            {
                if (!CanEditTimes || times.Count <= 1 || !times.Remove(value)) return;
                PersistTimes();
            }
            void PersistTimes() { values.ReminderTimes = String.Join(",", times.ToArray()); RebuildTimes(); Commit(); }
            void RebuildTimes()
            {
                double offset = TimesScroll.VerticalOffset;
                selectedRows.Children.Clear(); RemoveButtons.Clear(); timeLabels.Clear();
                foreach (string item in times)
                {
                    string value = item;
                    var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                    var remove = owner.Btn("删除", delegate { RemoveTime(value); }); remove.IsEnabled = times.Count > 1;
                    remove.ToolTip = times.Count == 1 ? "至少保留一个指定时刻" : "删除 " + value;
                    System.Windows.Automation.AutomationProperties.SetName(remove, "删除提醒时刻 " + value);
                    DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove); RemoveButtons[value] = remove;
                    var label = owner.Text(value, 13, owner.ink); timeLabels[value] = label;
                    row.Children.Add(label); selectedRows.Children.Add(row);
                }
                ListStatus.Text = "已选 " + times.Count + " / 96";
                AddTime.IsEnabled = times.Count < 96;
                TimesScroll.ScrollToVerticalOffset(offset);
                UpdateEffectiveSummary();
            }
            void UpdateState()
            {
                Details.IsEnabled = values.ReminderEnabled;
                Details.Visibility = values.ReminderEnabled ? Visibility.Visible : Visibility.Collapsed;
                bool custom = values.ReminderMode == "custom";
                CustomEditor.IsEnabled = custom;
                CustomEditor.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                UpdateEffectiveSummary();
            }
            void UpdateEffectiveSummary()
            {
                var options = new ReminderOptions { Mode = values.ReminderMode, Times = String.Join(",", times.ToArray()), StartTime = values.ReminderStart, EndTime = values.ReminderEnd };
                options.Normalize();
                var day = new DateTime(2000, 1, 1);
                var candidates = values.ReminderMode == "hourly" ? Enumerable.Range(0, 24).Select(hour => hour * 60)
                    : times.Select(value => { int minute; ReminderOptions.TryParseTime(value, out minute); return minute; });
                EffectiveCount = candidates.Count(minute => options.IsWithinWindow(day.AddMinutes(minute)));
                foreach (var pair in timeLabels)
                {
                    int minute; ReminderOptions.TryParseTime(pair.Key, out minute);
                    bool active = options.IsWithinWindow(day.AddMinutes(minute));
                    pair.Value.Text = pair.Key + (active ? "" : " · 时段外");
                    pair.Value.Foreground = active ? owner.ink : owner.danger;
                    pair.Value.ToolTip = active ? "在生效时段内" : "已保留此时刻，但当前生效时段内不会触发";
                }
                bool filtered = EffectiveCount < (values.ReminderMode == "hourly" ? 24 : times.Count);
                bool overnight = String.CompareOrdinal(values.ReminderStart, values.ReminderEnd) > 0;
                EffectiveSummary.Visibility = filtered || overnight || values.ReminderStart == values.ReminderEnd
                    ? Visibility.Visible : Visibility.Collapsed;
                EffectiveSummary.Text = EffectiveCount == 0
                    ? "时段内没有有效时刻，不会提醒。"
                    : "每天最多提醒 " + EffectiveCount + " 次";
                if (values.ReminderStart == values.ReminderEnd) EffectiveSummary.Text += " · 仅 " + values.ReminderStart + " 这一分钟有效";
                else if (overnight) EffectiveSummary.Text += " · 跨午夜";
                EffectiveSummary.Foreground = EffectiveCount == 0 ? owner.danger : owner.ink;
                EffectiveSummary.FontWeight = EffectiveCount == 0 ? FontWeights.SemiBold : FontWeights.Normal;
            }
            void Commit() { if (changed != null) changed(); }
        }

        void RunReminderSettingsSmokeTest(string imagePath)
        {
            string root = Path.Combine(Path.GetDirectoryName(imagePath), "reminder-settings-" + Guid.NewGuid().ToString("N"));
            var fixture = new UserSettings { ReminderTimes = "09:00,14:30" };
            int writes = 0;
            var editor = new ReminderTimeEditor(this, fixture, delegate { SettingsStore.Save(root, fixture); writes++; }, delegate { }, delegate { });
            // The effective content width is ~209 DIP, slightly narrower than
            // the real 260-DIP settings pane including its border and scrollbar.
            var scrolling = new ScrollViewer { Content = editor, Background = new SolidColorBrush(ParseColor(settings.BackgroundColor)),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(17, 10, 17, 10) };
            ScrollInput.ChainAtEdge(scrolling);
            var window = new Window { Width = 260, Height = 520, Left = -10000, Top = -10000, Opacity = 0, ShowActivated = false, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, Content = scrolling, FontFamily = FontFamily, FontSize = 12, Background = surface.Background };
            Action<Button> click = delegate(Button button) { button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
            Action<bool> enable = delegate(bool value) { editor.EnableBox.IsChecked = value; editor.EnableBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); };
            Action<int, int, int, int> timeWindow = delegate(int sh, int sm, int eh, int em)
            {
                editor.StartHour.SelectedIndex = sh; editor.StartMinute.SelectedIndex = sm;
                editor.EndHour.SelectedIndex = eh; editor.EndMinute.SelectedIndex = em;
            };
            Action<UIElement, int> wheel = delegate(UIElement source, int delta)
            {
                var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
                source.RaiseEvent(preview);
                if (!preview.Handled) source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = Mouse.MouseWheelEvent });
                window.UpdateLayout();
            };
            Action<string> capture = delegate(string suffix)
            {
                window.UpdateLayout();
                var snapshot = new RenderTargetBitmap(260, 520, 96, 96, PixelFormats.Pbgra32);
                snapshot.Render(scrolling); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(snapshot));
                using (var file = File.Create(imagePath + suffix)) encoder.Save(file);
            };
            try
            {
                window.Show(); window.UpdateLayout();
                if (editor.CustomEditor.IsEnabled || editor.CustomEditor.IsVisible || !editor.StartHour.IsEnabled || !editor.EndMinute.IsEnabled || writes != 0)
                    throw new Exception("Hourly reminder controls are not gated correctly or wrote settings on construction.");
                if (editor.EffectiveCount != 24 || editor.EffectiveSummary.IsVisible) throw new Exception("Default hourly effective-time feedback is incorrect.");
                capture(".reminders-hourly.png");
                editor.StartHour.SelectedIndex = 0; editor.StartMinute.SelectedIndex = 1;
                editor.EndHour.SelectedIndex = 23; editor.EndMinute.SelectedIndex = 59;
                if (fixture.ReminderStart != "00:01" || fixture.ReminderEnd != "23:59") throw new Exception("Hourly mode blocked active-window selectors.");
                if (editor.EffectiveCount != 23) throw new Exception("Hourly window failed to exclude its out-of-range hour.");
                string savedTimes = fixture.ReminderTimes;
                editor.ModeBox.SelectedIndex = 1;
                if (!editor.CustomEditor.IsEnabled || !editor.CustomEditor.IsVisible || fixture.ReminderTimes != savedTimes) throw new Exception("Mode switch lost custom times.");
                editor.NewHour.SelectedIndex = 23; editor.NewMinute.SelectedIndex = 59; click(editor.AddTime);
                if (fixture.ReminderTimes != "09:00,14:30,23:59") throw new Exception("Arbitrary minute picker did not save ordered time.");
                capture(".reminders.png");
                timeWindow(9, 0, 14, 30);
                if (editor.EffectiveCount != 2) throw new Exception("Reminder window did not include both boundary minutes.");
                timeWindow(22, 0, 9, 0);
                if (editor.EffectiveCount != 2 || !editor.EffectiveSummary.Text.Contains("跨午夜")) throw new Exception("Cross-midnight effective count is incorrect.");
                timeWindow(9, 0, 9, 0);
                if (editor.EffectiveCount != 1 || !editor.EffectiveSummary.Text.Contains("这一分钟")) throw new Exception("Same-minute window feedback is ambiguous.");
                timeWindow(10, 0, 18, 0);
                if (editor.EffectiveCount != 1 || FindVisual<TextBlock>(editor.TimesScroll).Count(t => t.Text.Contains("时段外")) != 2)
                    throw new Exception("Out-of-window custom times were not marked individually.");
                timeWindow(10, 0, 11, 0);
                if (editor.EffectiveCount != 0 || !editor.EffectiveSummary.IsVisible || !editor.EffectiveSummary.Text.Contains("不会提醒") || fixture.ReminderTimes != "09:00,14:30,23:59")
                    throw new Exception("Empty effective schedule was hidden or changed saved times.");
                enable(false); enable(true);
                if (editor.EffectiveCount != 0 || fixture.ReminderTimes != "09:00,14:30,23:59") throw new Exception("Master switch discarded an inactive schedule.");
                editor.ModeBox.SelectedIndex = 0; timeWindow(9, 5, 9, 55);
                if (editor.EffectiveCount != 0 || !editor.EffectiveSummary.Text.Contains("不会提醒")) throw new Exception("Hourly window with no full hour was not flagged.");
                timeWindow(9, 0, 9, 0);
                if (editor.EffectiveCount != 1) throw new Exception("Single-minute hourly window excluded its full hour.");
                editor.ModeBox.SelectedIndex = 1; timeWindow(0, 1, 23, 59);
                if (editor.EffectiveCount != 3 || FindVisual<TextBlock>(editor.TimesScroll).Any(t => t.Text.Contains("时段外")))
                    throw new Exception("Restored active window left stale warnings.");
                int beforeDuplicate = writes; click(editor.AddTime);
                if (writes != beforeDuplicate || editor.SelectedTimes.Length != 3) throw new Exception("Duplicate custom time was committed.");
                editor.NewHour.SelectedIndex = 0; editor.NewMinute.SelectedIndex = 1; click(editor.AddTime);
                if (fixture.ReminderTimes != "00:01,09:00,14:30,23:59") throw new Exception("Custom times are not sorted.");
                click(editor.RemoveButtons["09:00"]); click(editor.RemoveButtons["14:30"]); click(editor.RemoveButtons["23:59"]);
                Button finalRemove = editor.RemoveButtons["00:01"]; click(finalRemove);
                if (finalRemove.IsEnabled || fixture.ReminderTimes != "00:01") throw new Exception("UI allowed an empty custom schedule.");
                editor.StartHour.SelectedIndex = 22; editor.StartMinute.SelectedIndex = 37;
                editor.EndHour.SelectedIndex = 6; editor.EndMinute.SelectedIndex = 3;
                if (fixture.ReminderStart != "22:37" || fixture.ReminderEnd != "06:03") throw new Exception("Custom-mode active-window minute selection failed.");
                editor.ModeBox.SelectedIndex = 0;
                if (editor.CustomEditor.IsEnabled || fixture.ReminderTimes != "00:01" || !editor.StartMinute.IsEnabled) throw new Exception("Hourly switch discarded custom times or disabled active window.");
                enable(false);
                if (editor.ModeBox.IsEnabled || editor.StartHour.IsEnabled || editor.EndMinute.IsEnabled || editor.ChannelBox.IsEnabled || editor.Seconds.IsEnabled || editor.TestButton.IsEnabled)
                    throw new Exception("Reminder master switch left subordinate controls active.");
                var loaded = SettingsStore.Load(root);
                if (loaded.ReminderEnabled || loaded.ReminderMode != "hourly" || loaded.ReminderTimes != "00:01" || loaded.ReminderStart != "22:37" || loaded.ReminderEnd != "06:03")
                    throw new Exception("Disabled reminder preferences did not survive save/reload.");
                enable(true); editor.ModeBox.SelectedIndex = 1;
                if (!editor.CustomEditor.IsEnabled || fixture.ReminderTimes != "00:01" || editor.EffectiveCount != 1) throw new Exception("Re-enabling changed retained times.");
                editor.ChannelBox.SelectedIndex = 2;
                if (fixture.ReminderChannel != "bubble" || SettingsStore.Load(root).ReminderChannel != "bubble")
                    throw new Exception("Desktop bubble option did not survive reload.");
                editor.ChannelBox.SelectedIndex = 1;
                if (fixture.ReminderChannel != "system" || editor.Seconds.Visibility != Visibility.Collapsed)
                    throw new Exception("System channel must not offer a bubble-only duration.");
                editor.ChannelBox.SelectedIndex = 0;
                if (fixture.ReminderChannel != "smart" || editor.Seconds.Visibility != Visibility.Visible)
                    throw new Exception("Smart channel lost its bubble duration.");
                // Populate by real add-button actions; long lists stay bounded.
                for (int i = 2; i <= 96; i++) { editor.NewHour.SelectedIndex = i / 60; editor.NewMinute.SelectedIndex = i % 60; click(editor.AddTime); }
                window.UpdateLayout();
                if (editor.SelectedTimes.Length != 96 || editor.AddTime.IsEnabled || editor.TimesScroll.ActualHeight > 110.1 || editor.TimesScroll.ScrollableHeight <= 0)
                    throw new Exception("Custom-time limit or internal scrolling failed.");
                editor.NewHour.SelectedIndex = 2; editor.NewMinute.SelectedIndex = 17; click(editor.AddTime);
                if (editor.SelectedTimes.Length != 96) throw new Exception("Custom schedule exceeded 96 times.");
                int beforeWheel = writes;
                foreach (ComboBox combo in new[] { editor.ModeBox, editor.NewHour, editor.NewMinute, editor.StartHour, editor.StartMinute, editor.EndHour, editor.EndMinute, editor.ChannelBox })
                {
                    scrolling.ScrollToVerticalOffset(scrolling.ScrollableHeight / 2); window.UpdateLayout();
                    int selected = combo.SelectedIndex; double outerOffset = scrolling.VerticalOffset;
                    wheel(combo, -120);
                    if (combo.SelectedIndex != selected || writes != beforeWheel || scrolling.VerticalOffset <= outerOffset)
                        throw new Exception("Wheel over a closed selector changed its value or failed to scroll its page.");
                }
                scrolling.ScrollToVerticalOffset(scrolling.ScrollableHeight / 2); editor.TimesScroll.ScrollToBottom(); window.UpdateLayout();
                double offsetBefore = scrolling.VerticalOffset; wheel(editor.TimesScroll, -120);
                if (scrolling.VerticalOffset <= offsetBefore) throw new Exception("Custom-time list did not yield downward wheel at its bottom edge.");
                scrolling.ScrollToVerticalOffset(scrolling.ScrollableHeight / 2); editor.TimesScroll.ScrollToTop(); window.UpdateLayout();
                offsetBefore = scrolling.VerticalOffset; wheel(editor.TimesScroll, 120);
                if (scrolling.VerticalOffset >= offsetBefore) throw new Exception("Custom-time list did not yield upward wheel at its top edge.");
                scrolling.ScrollToBottom(); editor.TimesScroll.ScrollToTop(); window.UpdateLayout();
                offsetBefore = scrolling.VerticalOffset; wheel(editor.TimesScroll, -120);
                if (editor.TimesScroll.VerticalOffset <= 0 || Math.Abs(scrolling.VerticalOffset - offsetBefore) > 0.1)
                    throw new Exception("Outer scrolling at its edge stole the inner list's wheel.");
                if (scrolling.ExtentWidth > scrolling.ViewportWidth + 1) throw new Exception("Reminder controls overflow 260-pixel window.");
                window.FontSize = 20; window.UpdateLayout();
                foreach (ComboBox combo in new[] { editor.ModeBox, editor.NewHour, editor.NewMinute, editor.StartHour, editor.StartMinute, editor.EndHour, editor.EndMinute, editor.ChannelBox })
                {
                    Point position = combo.TranslatePoint(new Point(0, 0), editor);
                    var formatted = new FormattedText(Convert.ToString(combo.SelectedItem), System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(combo.FontFamily, combo.FontStyle, combo.FontWeight, combo.FontStretch), combo.FontSize, ink);
                    if (position.X < -0.5 || position.X + combo.ActualWidth > editor.ActualWidth + 0.5 || combo.ActualWidth < formatted.Width + 28)
                        throw new Exception("Reminder selector clips at 260-DIP width and font size 20.");
                }
                if (scrolling.ExtentWidth > scrolling.ViewportWidth + 1) throw new Exception("Large-font reminder settings overflow horizontally.");
                loaded = SettingsStore.Load(root);
                if (loaded.ReminderTimes != fixture.ReminderTimes || !loaded.ReminderEnabled || loaded.ReminderMode != "custom") throw new Exception("Selected times did not round-trip.");
            }
            finally { window.Close(); }
        }
    }
}
