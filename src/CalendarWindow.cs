using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DeskTodo
{
    // Uses only the original WPF controls shipped with .NET 3.0. Calendar and
    // DatePicker are deliberately not used so Windows 7 RTM needs no new runtime.
    internal static class CalendarUi
    {
        internal static TextBlock Text(string value, double size)
        {
            return new TextBlock { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
        }
        internal static Button Button(string label, Action action)
        {
            var button = new Button
            {
                Content = label, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(2), MinHeight = 27,
                Background = new SolidColorBrush(Color.FromRgb(228, 239, 226)), Foreground = new SolidColorBrush(Color.FromRgb(35, 51, 46)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(202, 217, 202)), BorderThickness = new Thickness(1)
            };
            if (action != null) button.Click += delegate { action(); };
            return button;
        }
        internal static bool EditTitle(Window owner, string title, double textSize, Action<string> save)
        {
            // The owner may use a transparent picture background. Keep editor
            // text and its opaque backdrop paired, even after a palette change.
            var ink = owner.Foreground as SolidColorBrush;
            bool dark = ink != null && ink.Color.R * 3 + ink.Color.G * 6 + ink.Color.B > 1500;
            var dialog = new Window
            {
                Title = "编辑待办标题", Owner = owner, ShowInTaskbar = false,
                ShowActivated = owner.Opacity > 0, Opacity = owner.Opacity == 0 ? 0 : 1,
                FontFamily = owner.FontFamily, FontSize = Math.Max(12, Math.Min(20, textSize)),
                Background = new SolidColorBrush(dark ? Color.FromRgb(32, 37, 43) : Color.FromRgb(247, 250, 244)),
                Foreground = new SolidColorBrush(dark ? Color.FromRgb(241, 244, 248) : Color.FromRgb(35, 51, 46))
            };
            KeepInsideWorkArea(dialog, 430, 222);
            var root = new DockPanel { Margin = new Thickness(12) };
            var form = new StackPanel();
            form.Children.Add(Text("待办标题", 13));
            var input = new TextBox
            {
                Text = title, MaxLength = 120, Margin = new Thickness(0, 6, 0, 4), Padding = new Thickness(6),
                Foreground = dialog.Foreground, Background = dark ? Brushes.Black : Brushes.White
            };
            System.Windows.Automation.AutomationProperties.SetName(input, "待办标题");
            form.Children.Add(input);
            var errorText = Text("", 12);
            errorText.Foreground = dark ? Brushes.LightSalmon : Brushes.Firebrick;
            form.Children.Add(errorText);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
            var cancel = Button("取消", delegate { dialog.DialogResult = false; });
            cancel.IsCancel = true;
            var submit = Button("保存", null);
            submit.IsDefault = true;
            input.TabIndex = 0; cancel.TabIndex = 1; submit.TabIndex = 2;
            cancel.MinWidth = submit.MinWidth = 72;
            actions.Children.Add(cancel); actions.Children.Add(submit);
            DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
            root.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
            dialog.Content = root;
            Action validate = delegate
            {
                int count = Compat.TrimTitle(input.Text).Length;
                submit.IsEnabled = count > 0 && count <= input.MaxLength;
                errorText.Text = count == 0 ? "请输入待办标题。" : submit.IsEnabled ? "" : "未保存：标题不能超过 120 个字符。";
            };
            input.TextChanged += delegate { validate(); };
            validate();
            submit.Click += delegate
            {
                if (!submit.IsEnabled) return;
                try { save(Compat.TrimTitle(input.Text)); }
                catch (Exception error)
                {
                    errorText.Text = "未保存：" + error.Message;
                    input.Focus(); errorText.BringIntoView();
                    return;
                }
                dialog.DialogResult = true;
            };
            dialog.Loaded += delegate { if (dialog.ShowActivated) input.Focus(); input.SelectAll(); };
            return dialog.ShowDialog() == true;
        }

        internal static string Day(DateTime day) { return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        internal static string Scope(string scope) { return scope == "day" ? "日待办" : scope == "month" ? "月待办" : "年度待办"; }
        internal static DateTime MonthStep(DateTime date, int step)
        {
            try { return date.AddMonths(step); } catch (ArgumentOutOfRangeException) { return date; }
        }
        internal static FrameworkElement Month(DateTime selected, Action<DateTime> select, Func<DateTime, CalendarDayMark> mark, Action<DateTime> switchMonth = null)
        {
            var panel = new StackPanel();
            var heading = new DockPanel();
            var navigate = switchMonth ?? select;
            var previous = Button("‹ 上月", delegate { navigate(MonthStep(selected, -1)); }); DockPanel.SetDock(previous, Dock.Left); heading.Children.Add(previous);
            var next = Button("下月 ›", delegate { navigate(MonthStep(selected, 1)); }); DockPanel.SetDock(next, Dock.Right); heading.Children.Add(next);
            var caption = Text(selected.ToString("yyyy 年 M 月", CultureInfo.InvariantCulture), 15); caption.TextAlignment = TextAlignment.Center; caption.VerticalAlignment = VerticalAlignment.Center; heading.Children.Add(caption); panel.Children.Add(heading);
            var week = new UniformGrid { Columns = 7 };
            foreach (string day in new[] { "一", "二", "三", "四", "五", "六", "日" }) { var label = Text(day, 12); label.TextAlignment = TextAlignment.Center; week.Children.Add(label); }
            panel.Children.Add(week);
            var month = new DateTime(selected.Year, selected.Month, 1); int offset = ((int)month.DayOfWeek + 6) % 7;
            int weeks = mark == null ? 6 : (offset + DateTime.DaysInMonth(month.Year, month.Month) + 6) / 7;
            var grid = new UniformGrid { Columns = 7, Rows = weeks };
            for (int index = 0; index < weeks * 7; index++)
            {
                long ticks = month.Ticks + (long)(index - offset) * TimeSpan.TicksPerDay;
                if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) { grid.Children.Add(new TextBlock()); continue; }
                DateTime day = new DateTime(ticks); CalendarDayMark status = mark == null ? new CalendarDayMark() : mark(day);
                var button = Button("", delegate { select(day); }); button.Padding = new Thickness(1); button.Margin = new Thickness(1); button.FontSize = 12;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.VerticalContentAlignment = VerticalAlignment.Stretch;
                var cell = new Grid { MinHeight = 30, MinWidth = 26 };
                cell.Children.Add(new TextBlock { Text = day.Day.ToString(CultureInfo.InvariantCulture), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(1, 0, 0, 0) });
                cell.Children.Add(new TextBlock { Text = status.Symbol, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, FontSize = 12 });
                cell.Children.Add(new TextBlock { Text = status.Total + status.References > 0 ? (status.Total + status.References) + " 项" : "", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, FontSize = 11 });
                button.Content = cell; button.Tag = "date:" + Day(day);
                button.ToolTip = Day(day) + (mark == null ? "" : " · 日计划 · " + status.Description) + (status.Total > 0 ? " · 当日完成 " + status.Completed + "/" + status.Total : "")
                    + (status.References > 0 ? " · 提前办结 " + status.References + " 项（不重复计入当日完成）" : "");
                if (day.Month != month.Month) button.Opacity = 0.55;
                if (day.Date == selected.Date) { button.Background = new SolidColorBrush(Color.FromRgb(212, 231, 217)); button.Foreground = Brushes.Black; button.FontWeight = FontWeights.Bold; }
                if (day.Date == DateTime.Today) button.BorderBrush = Brushes.SeaGreen;
                System.Windows.Automation.AutomationProperties.SetName(button, Convert.ToString(button.ToolTip));
                grid.Children.Add(button);
            }
            panel.Children.Add(grid); return panel;
        }
        internal static Rect WorkArea(Window window)
        {
            Rect area = SystemParameters.WorkArea;
            // First placement follows the owner; subsequent placement follows
            // the actual HWND so dragging to another monitor remains possible.
            Window target = !window.IsLoaded && window.Owner != null ? window.Owner : window;
            if (target != null)
            {
                var source = PresentationSource.FromVisual(target);
                IntPtr handle = new WindowInteropHelper(target).Handle;
                if (handle != IntPtr.Zero && source != null && source.CompositionTarget != null)
                {
                    var work = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                    Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
                    area = CalendarGeometry.FromDevice(new Rect(work.Left, work.Top, work.Width, work.Height), fromDevice);
                }
            }
            return area;
        }
        internal static void Fit(Window window, double width, double height, bool center)
        {
            Rect area = WorkArea(window);
            if (Double.IsNaN(width) || Double.IsInfinity(width)) width = 520;
            if (Double.IsNaN(height) || Double.IsInfinity(height)) height = 640;
            double left = window.Left, top = window.Top;
            if (center || Double.IsNaN(left) || Double.IsNaN(top))
            {
                left = window.Owner == null ? area.Left + (area.Width - width) / 2 : window.Owner.Left + (window.Owner.ActualWidth - width) / 2;
                top = window.Owner == null ? area.Top + (area.Height - height) / 2 : window.Owner.Top + (window.Owner.ActualHeight - height) / 2;
                if (Double.IsNaN(left)) left = area.Left;
                if (Double.IsNaN(top)) top = area.Top;
            }
            Rect bounds = CalendarGeometry.Clamp(new Rect(left, top, Math.Max(1, width), Math.Max(1, height)), area);
            window.MinWidth = 0; window.MinHeight = 0;
            window.MaxWidth = Math.Max(1, area.Width - Math.Min(16, area.Width / 5));
            window.MaxHeight = Math.Max(1, area.Height - Math.Min(16, area.Height / 5));
            window.Width = bounds.Width; window.Height = bounds.Height;
            window.MinWidth = Math.Min(320, bounds.Width); window.MinHeight = Math.Min(360, bounds.Height);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = bounds.Left; window.Top = bounds.Top;
        }
        internal static void Fit(Window window, double width, double height) { Fit(window, width, height, false); }
        internal static void KeepInsideWorkArea(Window window, double width, double height)
        {
            bool adjusting = false, moving = false;
            HwndSource source = null;
            HwndSourceHook hook = null;
            Rect lastArea = WorkArea(window);
            Action clamp = delegate
            {
                if (adjusting || moving) return;
                adjusting = true;
                try { Fit(window, window.Width, window.Height); lastArea = WorkArea(window); } finally { adjusting = false; }
            };
            Fit(window, width, height);
            // Wait until a native drag ends before clamping: clamping every
            // intermediate WM_MOVE would trap the window on its original screen.
            window.SourceInitialized += delegate
            {
                source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                hook = delegate(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
                {
                    if (message == 0x0231) moving = true;
                    else if (message == 0x0232) { moving = false; clamp(); }
                    return IntPtr.Zero;
                };
                if (source != null) source.AddHook(hook);
                adjusting = true;
                try { Fit(window, window.Width, window.Height, true); } finally { adjusting = false; }
            };
            // Covers taskbar/work-area, resolution and monitor removal changes,
            // including the date-picker and history windows, without static events.
            var areaTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            areaTimer.Tick += delegate { if (WorkArea(window) != lastArea) clamp(); };
            window.Loaded += delegate { clamp(); areaTimer.Start(); };
            window.LocationChanged += delegate { if (window.IsLoaded) clamp(); };
            window.SizeChanged += delegate { if (window.IsLoaded) clamp(); };
            window.Closed += delegate
            {
                areaTimer.Stop();
                if (source != null && hook != null) try { source.RemoveHook(hook); } catch (ObjectDisposedException) { }
            };
        }
    }

    public sealed partial class CalendarWindow : Window
    {
        readonly TodoStore store;
        readonly Action changed;
        readonly DispatcherTimer dateTimer;
        readonly double textSize;
        readonly bool animate;
        DateTime selected = DateTime.Today, knownToday = DateTime.Today;
        int range, page, statusFilter;
        string group = "day";
        string draft = "";
        string highlightedId;
        TextBox titleBox;
        Grid layoutRoot;
        ScrollViewer surface;
        ScrollViewer taskViewport;
        bool updatingSurface;

        public CalendarWindow(TodoStore store, UserSettings settings, Action changed)
        {
            if (store == null) throw new ArgumentNullException("store");
            this.store = store; this.changed = changed;
            animate = settings == null || settings.AnimationsEnabled;
            textSize = settings == null ? 14 : Math.Max(11, Math.Min(18, settings.FontSize));
            Title = "日历 · 待办助手"; FontFamily = new FontFamily("Microsoft YaHei"); FontSize = textSize;
            Background = new SolidColorBrush(Color.FromRgb(247, 250, 244)); Foreground = new SolidColorBrush(Color.FromRgb(35, 51, 46));
            ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            CalendarUi.KeepInsideWorkArea(this, 520, 640);
            Build();
            dateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            dateTimer.Tick += delegate { if (knownToday != DateTime.Today) { knownToday = DateTime.Today; Build(true); } };
            Loaded += delegate { UpdateSurfaceSize(); dateTimer.Start(); };
            SizeChanged += delegate { UpdateSurfaceSize(); };
            Closed += delegate { dateTimer.Stop(); };
        }

        public void ShowFuture() { ChangeRange(1); }

        void Build() { Build(false); }
        void Build(bool preservePosition)
        {
            double outerOffset = preservePosition && surface != null ? surface.VerticalOffset : 0;
            double listOffset = preservePosition && taskViewport != null ? taskViewport.VerticalOffset : 0;
            int oldPage = page;
            if (titleBox != null) draft = titleBox.Text;
            titleBox = null;
            var root = new Grid { Margin = new Thickness(12, 8, 12, 8) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            DateTime today = DateTime.Today;
            var tasks = store.Tasks;
            var completions = store.CompletedHistory;
            var marks = CalendarView.MonthMarks(tasks, completions, selected, today);
            var month = CalendarUi.Month(selected, SelectDate, delegate(DateTime date) { return marks[date]; }, SwitchMonth);
            root.Children.Add(month);

            var controls = new StackPanel { Margin = new Thickness(0, 1, 0, 2) };
            var legend = new WrapPanel();
            foreach (string label in new[] { "日计划", "★ 全部完成", "◐ 部分完成", "○ 未完成", "↗ 提前办结" })
            {
                var key = CalendarUi.Text(label, 11); key.Foreground = CalendarMuted;
                key.Margin = new Thickness(1, 3, 8, 3); legend.Children.Add(key);
            }
            controls.Children.Add(legend);
            var filters = new WrapPanel();
            var ranges = new ComboBox { MinWidth = 108, Margin = new Thickness(2), VerticalContentAlignment = VerticalAlignment.Center };
            foreach (string label in new[] { "选中日期", "未来 7 天", "未来 30 天", "全部未来" }) ranges.Items.Add(label);
            System.Windows.Automation.AutomationProperties.SetName(ranges, "查看范围");
            ranges.SelectedIndex = range; ranges.SelectionChanged += delegate { if (ranges.SelectedIndex >= 0) ChangeRange(ranges.SelectedIndex); };
            ScrollInput.ProtectCombo(ranges); filters.Children.Add(ranges);
            var states = new ComboBox { MinWidth = 96, Margin = new Thickness(2), VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(states, "当前分组状态");
            string[] options = group != "day" ? new[] { "全部状态", "未完成", "已完成" }
                : range == 0 ? new[] { "全部状态", selected < today ? "当日未完" : "未完成", "当日完成", "提前办结" }
                : new[] { "全部状态", "未完成", "已提前完成" };
            foreach (string label in options) states.Items.Add(label);
            statusFilter = Math.Max(0, Math.Min(statusFilter, states.Items.Count - 1));
            states.SelectedIndex = statusFilter; states.SelectionChanged += delegate { if (states.SelectedIndex < 0) return; statusFilter = states.SelectedIndex; page = 0; highlightedId = null; RebuildSelection(); };
            ScrollInput.ProtectCombo(states); filters.Children.Add(states);
            filters.Children.Add(CalendarUi.Button("今天", delegate { SelectDate(DateTime.Today); }));
            if (group == "year")
            {
                filters.Children.Add(CalendarUi.Button("‹ 上年", delegate { SwitchMonth(CalendarUi.MonthStep(selected, -12)); }));
                filters.Children.Add(CalendarUi.Button("下年 ›", delegate { SwitchMonth(CalendarUi.MonthStep(selected, 12)); }));
            }
            controls.Children.Add(filters); Grid.SetRow(controls, 1); root.Children.Add(controls);

            IList<CalendarEntry> allRows = range == 0 ? BuildGroups(root, tasks, completions, today)
                : CalendarView.Future(tasks, completions, today, range == 1 ? 7 : range == 2 ? 30 : 0);
            var rows = allRows.Where(MatchesFilter).ToList();
            int total = rows.Count; page = Math.Min(page, Math.Max(0, (total - 1) / 30));
            var list = new StackPanel { Margin = new Thickness(6, 1, 5, 0) };
            if (range != 0)
                list.Children.Add(CalendarUi.Text("未完成 " + allRows.Count(e => !e.IsCompleted) + " · 已提前完成 " + allRows.Count(e => e.IsCompleted), 13));
            foreach (CalendarEntry entry in rows.Skip(page * 30).Take(30))
            {
                if (entry.Scope == "day") AddEntryRow(list, entry);
                else if (group == "day") AddCompletionLink(list, entry);
                else AddPeriodRow(list, entry, today);
            }
            if (total == 0) list.Children.Add(CalendarUi.Text(allRows.Count == 0 ? EmptyGroupLabel() : "没有符合筛选的待办", 13));
            var scroll = new ScrollViewer { Content = list, MinHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            taskViewport = scroll;
            ScrollInput.ChainAtEdge(scroll);
            Grid.SetRow(scroll, 3); root.Children.Add(scroll);

            var footer = new StackPanel();
            if (total > 30)
            {
                var pager = new WrapPanel(); var prev = CalendarUi.Button("上一页", delegate { ChangePage(-1); }); prev.IsEnabled = page > 0; pager.Children.Add(prev);
                pager.Children.Add(CalendarUi.Text((page + 1) + " / " + (((total - 1) / 30) + 1) + " 页", 12));
                var next = CalendarUi.Button("下一页", delegate { ChangePage(1); }); next.IsEnabled = (page + 1) * 30 < total; pager.Children.Add(next); footer.Children.Add(pager);
            }
            if (group == "day") AddDayInput(footer);
            Grid.SetRow(footer, 4); root.Children.Add(footer);
            layoutRoot = root;
            surface = new ScrollViewer { Content = root, Background = Background, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            surface.SizeChanged += delegate { UpdateSurfaceSize(); };
            Content = surface; UpdateSurfaceSize();
            if (preservePosition)
            {
                UpdateLayout(); taskViewport.ScrollToVerticalOffset(oldPage == page ? listOffset : 0);
                surface.ScrollToVerticalOffset(outerOffset); UpdateLayout();
            }
        }

        bool MatchesFilter(CalendarEntry entry)
        {
            if (statusFilter == 0) return true;
            if (range != 0 || group != "day") return statusFilter == 1 ? !entry.IsCompleted : entry.IsCompleted;
            if (entry.Scope != "day") return false;
            return statusFilter == 1 ? entry.CountsAsUnfinished : statusFilter == 2 ? entry.CountsAsCompleted : entry.Kind == CalendarEntryKind.CompletedEarlier;
        }
        void ChangeRange(int value)
        {
            int direction = value - range;
            group = "day"; range = value; page = 0; statusFilter = 0; highlightedId = null;
            if (range != 0) selected = DateTime.Today.AddDays(1);
            Build(); AnimateList(false, direction);
        }
        void ChangePage(int direction)
        {
            double offset = surface.VerticalOffset;
            page = Math.Max(0, page + direction); Build();
            surface.ScrollToVerticalOffset(offset); AnimateList(true, direction);
        }
        void AnimateList(bool vertical, int direction)
        {
            MotionPreferences.Play(taskViewport.Content as FrameworkElement, vertical, direction, animate && IsVisible && Opacity > 0);
        }
        void SelectDate(DateTime date) { NavigateDate(date, "day"); }
        void SwitchMonth(DateTime date) { NavigateDate(date, group); }
        void NavigateDate(DateTime date, string nextGroup)
        {
            int direction = date.Date.CompareTo(selected);
            group = nextGroup; selected = date.Date; range = 0; page = 0; statusFilter = 0; highlightedId = null;
            if (group == "day") Build(); else RebuildSelection();
            AnimateList(false, direction);
        }
        void UpdateSurfaceSize()
        {
            if (layoutRoot == null || surface == null || updatingSurface) return;
            updatingSurface = true;
            try
            {
                // Size the grid to the real client viewport. Only the task list
                // normally scrolls; compact windows get outer scrolling once the
                // measured toolbar/calendar/input plus a useful task area no
                // longer fit. Measuring the task list here would expand it to
                // all rows, so measure only the fixed-height children.
                double clientHeight = surface.ActualHeight > 0 ? surface.ActualHeight : Math.Max(1, Height - 40);
                double clientWidth = surface.ActualWidth > 0 ? surface.ActualWidth : Math.Max(1, Width - 16);
                double contentWidth = Math.Max(1, clientWidth - layoutRoot.Margin.Left - layoutRoot.Margin.Right);
                if (surface.ComputedVerticalScrollBarVisibility == Visibility.Visible) contentWidth = Math.Max(1, contentWidth - SystemParameters.VerticalScrollBarWidth);
                double minimum = 100;
                foreach (UIElement child in layoutRoot.Children)
                {
                    if (ReferenceEquals(child, taskViewport)) continue;
                    child.Measure(new Size(contentWidth, Double.PositiveInfinity));
                    minimum += child.DesiredSize.Height;
                }
                double available = Math.Max(1, clientHeight - layoutRoot.Margin.Top - layoutRoot.Margin.Bottom);
                double height = Math.Max(minimum, available);
                if (Double.IsNaN(layoutRoot.Height) || Math.Abs(layoutRoot.Height - height) > 0.1) layoutRoot.Height = height;
            }
            finally { updatingSurface = false; }
        }

        void AddEntryRow(Panel list, CalendarEntry entry)
        {
            var row = PeriodContainer(entry);
            var line = new DockPanel { Margin = new Thickness(1, 2, 0, 2) };
            bool editable = !entry.IsReference && entry.Task != null && !entry.IsDeleted;
            var more = EntryOptions(entry, editable);
            DockPanel.SetDock(more, Dock.Right); line.Children.Add(more);
            DateTime planned = entry.PlannedDay.Value;
            bool early = planned > DateTime.Today;
            bool past = range == 0 && selected < DateTime.Today;
            bool explicitAction = editable && !entry.IsCompleted && (early || past);
            if (entry.IsReference || explicitAction)
            {
                var jump = entry.IsReference
                    ? CalendarUi.Button("查看完成日", delegate { GoToCompletion(entry); })
                    : CalendarUi.Button(early ? "提前完成" : "现在完成", delegate { Execute(delegate { store.SetCompleted(entry.Id, true, DateTime.Now); }); });
                jump.FontSize = 12;
                DockPanel.SetDock(jump, Dock.Right); line.Children.Add(jump);
            }

            var title = CalendarUi.Text(entry.Title, textSize);
            if (entry.CountsAsCompleted) title.TextDecorations = TextDecorations.Strikethrough;
            if (editable && !explicitAction)
            {
                var check = new CheckBox
                {
                    Content = title, IsChecked = entry.IsCompleted, Foreground = Foreground,
                    VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    Tag = entry.IsCompleted ? "恢复未完成" : "完成"
                };
                System.Windows.Automation.AutomationProperties.SetName(check, check.Tag + " · " + entry.Title);
                check.Click += delegate
                {
                    if (!taskViewport.IsAncestorOf(check)) return;
                    bool done = check.IsChecked == true;
                    if (!Execute(delegate { store.SetCompleted(entry.Id, done, DateTime.Now); })) check.IsChecked = entry.IsCompleted;
                };
                line.Children.Add(check);
            }
            else { title.VerticalAlignment = VerticalAlignment.Center; line.Children.Add(title); }
            row.Children.Add(line);
            string status = "";
            if (entry.Kind == CalendarEntryKind.CompletedLater)
                status = "当日未完成 · " + CalendarUi.Day(entry.Completion.CompletedAt.Date) + " 已补办";
            else if (entry.Kind == CalendarEntryKind.CompletedEarlier)
                status = "已于 " + CalendarUi.Day(entry.Completion.CompletedAt.Date) + " 提前办结";
            else if (entry.CountsAsCompleted && entry.Completion != null)
            {
                DateTime actual = entry.Completion.CompletedAt.Date;
                if (planned != actual) status = (planned < actual ? "补办完成" : "提前完成") + " · 原计划 " + CalendarUi.Day(planned);
                row.ToolTip = "完成于 " + entry.Completion.CompletedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
            else if (planned < DateTime.Today)
                status = past ? "当日未完成" : "逾期 " + (DateTime.Today - planned).Days + " 天 · 原计划 " + CalendarUi.Day(planned);
            if (range != 0) status = "计划 " + CalendarUi.Day(planned) + (status.Length > 0 ? " · " + status : "");
            if (entry.IsDeleted) status += (status.Length > 0 ? " · " : "") + "已永久删除";
            if (status.Length > 0)
            {
                var context = CalendarUi.Text(status, 12);
                context.Foreground = CalendarMuted; context.Margin = new Thickness(1, 0, 0, 4); row.Children.Add(context);
            }
            row.Children.Add(new Border { Height = 1, Background = CalendarLine });
            list.Children.Add(row);
        }
        void AddTask()
        {
            if (group != "day" || titleBox == null || Compat.IsNullOrWhiteSpace(titleBox.Text)) { if (titleBox != null) titleBox.Focus(); return; }
            string title = titleBox.Text;
            if (Execute(delegate
            {
                highlightedId = store.Add("day", title, DateTime.Now, selected).Id;
                titleBox.Text = ""; draft = ""; range = 0; statusFilter = 0;
                var rows = DayRows(store.Tasks, store.CompletedHistory, DateTime.Today);
                page = Math.Max(0, rows.FindIndex(e => e.Id == highlightedId)) / 30;
            }, false))
            {
                UpdateLayout(); StackPanel row = FindPlanRow(highlightedId);
                if (row != null) { taskViewport.ScrollToVerticalOffset(row.TranslatePoint(new Point(), (UIElement)taskViewport.Content).Y); }
                titleBox.Focus(); UpdateLayout();
            }
        }
        bool Execute(Action action) { return Execute(action, true); }
        bool Execute(Action action, bool preservePosition)
        {
            try { action(); if (changed != null) changed(); Build(preservePosition); return true; }
            catch (Exception error) { MessageBox.Show(this, error.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        }
        void GoToCompletion(CalendarEntry entry)
        {
            int direction = entry.Completion.CompletedAt.Date.CompareTo(selected);
            group = "day"; selected = entry.Completion.CompletedAt.Date; range = 0; statusFilter = 0; highlightedId = entry.Id;
            var rows = DayRows(store.Tasks, store.CompletedHistory, DateTime.Today);
            page = Math.Max(0, rows.FindIndex(e => e.Key == entry.Key)) / 30;
            Build(); UpdateLayout();
            StackPanel row = FindPlanRow(entry.Id);
            if (row != null)
            {
                taskViewport.ScrollToVerticalOffset(row.TranslatePoint(new Point(), (UIElement)taskViewport.Content).Y);
                taskViewport.BringIntoView(); UpdateLayout();
            }
            AnimateList(false, direction);
        }
        void EditTitle(CalendarEntry entry)
        {
            bool saved = CalendarUi.EditTitle(this, entry.Task.Title, textSize, delegate(string title)
            {
                DateTime now = DateTime.Now;
                if (entry.Scope != "day" && !MayChangePeriod(entry, now))
                    throw new InvalidOperationException("周期已变化，请重新选择当前计划。");
                store.Rename(entry.Id, title, now);
            });
            if (saved) Execute(delegate { });
        }

        void Details(string id, string title)
        {
            var dialog = new Window { Title = "操作详情 · " + title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = FontFamily, FontSize = textSize, Background = Background, Foreground = Foreground };
            CalendarUi.KeepInsideWorkArea(dialog, 500, 560);
            var events = store.History.Where(e => e.Id == id).OrderByDescending(e => e.Sequence).ToList(); int detailPage = 0;
            Action render = null;
            render = delegate
            {
                var root = new DockPanel { Margin = new Thickness(12) }; var pager = new WrapPanel(); DockPanel.SetDock(pager, Dock.Bottom); root.Children.Add(pager);
                var prev = CalendarUi.Button("上一页", delegate { detailPage--; render(); }); prev.IsEnabled = detailPage > 0; pager.Children.Add(prev);
                pager.Children.Add(CalendarUi.Text((detailPage + 1) + " / " + Math.Max(1, (events.Count + 49) / 50) + " 页", 12));
                var next = CalendarUi.Button("下一页", delegate { detailPage++; render(); }); next.IsEnabled = (detailPage + 1) * 50 < events.Count; pager.Children.Add(next);
                var list = new StackPanel();
                foreach (TodoEvent e in events.Skip(detailPage * 50).Take(50))
                {
                    list.Children.Add(CalendarUi.Text(e.Action + " · " + e.Title, textSize));
                    string time = DateTimeOffset.Parse(e.Timestamp, CultureInfo.InvariantCulture).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
                    list.Children.Add(CalendarUi.Text(time + (e.ScheduledDate == null ? "" : "\n计划日期：" + e.ScheduledDate) + (e.Scope == "day" ? "" : "\n所属周期：" + e.Period), 12));
                    list.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
                }
                root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); dialog.Content = root;
            };
            render(); dialog.ShowDialog();
        }

        internal void RunSmokeTest(string imagePath)
        {
            Opacity = 0; // Also set by the caller before Show: geometry tests may clamp onto a real screen.
            CheckSharedTitleEditor(true);
            CheckSharedTitleEditor(false);
            DateTime today = DateTime.Today;
            var test = store.Add("day", "日历界面隔离验证", DateTime.Now, today.AddDays(1));
            Width = 360; Height = 560;
            ShowFuture(); UpdateLayout();
            ClickPlanAction(test.Id, "提前完成");
            if (!TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == test.Id), DateTime.Now)) throw new Exception("Calendar early completion did not update data.");
            if (FindPlanRow(test.Id) == null || RowHasAction(test.Id, "恢复未完成")) throw new Exception("Early reference incorrectly exposes completion editing.");
            ClickPlanAction(test.Id, "查看完成日");
            if (selected != today || range != 0 || !RowHasStrike(test.Id)) throw new Exception("Completion-day jump failed to show actual completed work.");
            ClickPlanAction(test.Id, "恢复未完成");
            if (TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == test.Id), DateTime.Now)) throw new Exception("Calendar undo did not update data.");
            ShowFuture(); UpdateLayout();
            store.Reschedule(test.Id, today.AddDays(8), DateTime.Now); Build(); UpdateLayout();
            if (FindPlanRow(test.Id) != null) throw new Exception("Rescheduled task remained in the 7-day list.");
            range = 2; Build(); UpdateLayout();
            if (FindPlanRow(test.Id) == null) throw new Exception("Rescheduled task missing from the 30-day list.");
            range = 3; selected = today.AddDays(8); Build(); UpdateLayout();
            if (FindPlanRow(test.Id) == null) throw new Exception("Task missing from all future tasks.");
            range = 0; selected = today.AddDays(8); Build(); UpdateLayout();
            if (FindPlanRow(test.Id) == null || titleBox.ActualWidth < 70) throw new Exception("Compact calendar plan/input layout failed.");
            foreach (double compactHeight in new[] { 400.0, 500.0 })
            {
                Height = compactHeight; UpdateLayout();
                if (surface.ScrollableHeight <= 0 || taskViewport.ActualHeight < 100) throw new Exception("Small-screen calendar did not retain a usable scrollable task area.");
                surface.ScrollToEnd(); UpdateLayout();
                Point inputEnd = titleBox.TranslatePoint(new Point(0, titleBox.ActualHeight), surface);
                if (inputEnd.Y > surface.ActualHeight + 2 || inputEnd.Y < 0) throw new Exception("Small-screen calendar input is unreachable.");
                surface.ScrollToTop();
            }
            var peer = store.Add("day", "日历状态标记验证", DateTime.Now, today.AddDays(8));
            store.SetCompleted(peer.Id, true, DateTime.Now); Build(); UpdateLayout();
            if (!DayTooltip(selected).Contains("当日未完成") || !DayTooltip(selected).Contains("提前办结 1")) throw new Exception("Early completion falsely completed its planned date.");
            statusFilter = 3; Build(); UpdateLayout();
            if (FindPlanRow(test.Id) != null || FindPlanRow(peer.Id) == null || !DayTooltip(selected).Contains("当日未完成")) throw new Exception("State filter changed the all-day completion marker.");
            statusFilter = 0;
            store.SetCompleted(test.Id, true, DateTime.Now); selected = today; Build(); UpdateLayout();
            if (!store.CompletedHistory.Any(e => e.Id == test.Id && e.CompletedAt.Date == today)) throw new Exception("Calendar completed history did not refresh.");
            range = 3; selected = today.AddDays(8); Build(); UpdateLayout();
            var dateButton = Descendants((DependencyObject)Content).OfType<Button>().First(b => Convert.ToString(b.Tag) == "date:" + CalendarUi.Day(today.AddDays(8)));
            dateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
            if (range != 0 || selected != today.AddDays(8) || !DayTooltip(selected).Contains("提前完成关联") || RowHasStrike(test.Id)) throw new Exception("Early plan-date references were counted as actual completions.");
            Width = 520; Height = 640; Build(); UpdateLayout();
            CheckDefaultViewport();
            CalendarUi.Fit(this, Width, Height); UpdateLayout();
            if (!CalendarUi.WorkArea(this).Contains(new Rect(Left, Top, Width, Height))) throw new Exception("Calendar title/window exceeded the screen work area.");
            var visual = (FrameworkElement)Content;
            int width = (int)Math.Ceiling(visual.ActualWidth), height = (int)Math.Ceiling(visual.ActualHeight);
            if (width < 250 || height < 300) throw new Exception("Calendar content did not render.");
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new System.IO.FileStream(imagePath, System.IO.FileMode.Create, System.IO.FileAccess.Write)) encoder.Save(stream);
            store.Delete(test.Id, DateTime.Now); store.Delete(peer.Id, DateTime.Now); Build();
            RunCalendarInteractionSmoke(imagePath);
            RunGroupSmoke(imagePath);
        }

        void CheckSharedTitleEditor(bool cancelEdit)
        {
            // Use an injected write failure to exercise retry without touching a
            // real log or using any keyboard/mouse input on the desktop.
            Exception failure = null;
            int attempts = 0;
            string saved = null;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                Window dialog = null;
                try
                {
                    dialog = OwnedWindows.Cast<Window>().Single(w => w.Title == "编辑待办标题");
                    dialog.UpdateLayout();
                    var controls = Descendants((DependencyObject)dialog.Content).ToList();
                    var input = controls.OfType<TextBox>().Single();
                    var cancel = controls.OfType<Button>().Single(b => b.IsCancel);
                    var submit = controls.OfType<Button>().Single(b => b.IsDefault);
                    if (dialog.Opacity != 0 || dialog.ShowActivated || input.Text != "原标题"
                        || !CalendarUi.WorkArea(dialog).Contains(new Rect(dialog.Left, dialog.Top, dialog.Width, dialog.Height)))
                        throw new Exception("The hidden title editor lost its title or work-area constraint.");
                    input.Text = " 　";
                    if (submit.IsEnabled || !controls.OfType<TextBlock>().Any(t => t.Text.Contains("请输入待办标题")))
                        throw new Exception("A blank title did not disable saving and show validation.");
                    input.Text = "  新标题  ";
                    if (!submit.IsEnabled) throw new Exception("The corrected title cannot be submitted.");
                    if (cancelEdit) cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else
                    {
                        submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (!dialog.IsVisible || !submit.IsEnabled || input.Text != "  新标题  " || attempts != 1
                            || !controls.OfType<TextBlock>().Any(t => t.Text.Contains("未保存：测试写入失败")))
                            throw new Exception("Failed writes must retain the draft and allow retry.");
                        submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    if (dialog.IsVisible) throw new Exception("Editor stayed open after saving or cancelling.");
                }
                catch (Exception error)
                {
                    failure = error;
                    if (dialog != null && dialog.IsVisible) dialog.DialogResult = false;
                }
            }), DispatcherPriority.ApplicationIdle);
            bool accepted = CalendarUi.EditTitle(this, "原标题", 20, delegate(string value)
            {
                if (++attempts == 1) throw new System.IO.IOException("测试写入失败");
                saved = value;
            });
            if (failure != null) throw new Exception("Shared title editor regression.", failure);
            if (cancelEdit ? (accepted || attempts != 0) : (!accepted || attempts != 2 || saved != "新标题"))
                throw new Exception("Unexpected save count or result in the shared title editor.");
        }

        void RunCalendarInteractionSmoke(string imagePath)
        {
            DateTime today = DateTime.Today, planned = today.AddDays(-2);
            var late = store.Add("day", "原计划事项 · 今日补办", DateTime.Now.AddDays(-2));
            SelectDate(planned); UpdateLayout();
            ClickPlanAction(late.Id, "现在完成");
            if (selected != planned || RowHasStrike(late.Id) || RowHasAction(late.Id, "恢复未完成") || RowHasAction(late.Id, "现在完成")
                || !Descendants(FindPlanRow(late.Id)).OfType<TextBlock>().Any(t => t.Text.Contains("当日未完成") && t.Text.Contains("已补办")))
                throw new Exception("Late completion rewrote the original day's status or left misleading actions.");
            if (DayTooltip(planned).Contains("当日全部完成")) throw new Exception("Late completion turned the original day into a star.");
            CaptureCalendar(imagePath + ".planned.png");
            ClickPlanAction(late.Id, "查看完成日");
            if (selected != today || !RowHasStrike(late.Id)) throw new Exception("Late completion is not crossed out on the actual day.");
            double linkedTop = FindPlanRow(late.Id).TranslatePoint(new Point(), taskViewport).Y;
            if (linkedTop < -1 || linkedTop >= taskViewport.ActualHeight || FindPlanRow(late.Id).Background == null) throw new Exception("Completion jump did not locate/highlight the linked task.");
            CaptureCalendar(imagePath + ".completed.png");
            ClickPlanAction(late.Id, "恢复未完成");
            SelectDate(planned); UpdateLayout();
            if (!RowHasAction(late.Id, "现在完成") || RowHasAction(late.Id, "查看完成日")) throw new Exception("Undo left a stale cross-day reference.");
            ClickPlanAction(late.Id, "现在完成"); store.Delete(late.Id, DateTime.Now); Build(); UpdateLayout();
            if (FindPlanRow(late.Id) == null || !RowHasAction(late.Id, "查看完成日") || RowHasAction(late.Id, "永久删除")) throw new Exception("Deleted late completion lost history or remained editable.");

            SelectDate(today.AddDays(-5)); ChangeRange(1);
            if (selected != today.AddDays(1)) throw new Exception("Future range retained a past add date.");
            titleBox.Text = "未来日期新增与编辑测试"; AddTask(); UpdateLayout();
            string added = highlightedId;
            if (TodoStore.ScheduledDay(store.Tasks.Single(t => t.Id == added)) != today.AddDays(1) || FindPlanRow(added) == null)
                throw new Exception("Adding from the future range created an invisible/current-day item.");
            Exception editFailure = null;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                Window dialog = null;
                try
                {
                    dialog = Application.Current.Windows.Cast<Window>().First(w => w.Title == "编辑待办标题");
                    var input = Descendants((DependencyObject)dialog.Content).OfType<TextBox>().Single();
                    var save = Descendants((DependencyObject)dialog.Content).OfType<Button>().Single(b => Convert.ToString(b.Content) == "保存");
                    input.Text = new string('x', 121); save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (!dialog.IsVisible || input.Text.Length != 121 || !Descendants((DependencyObject)dialog.Content).OfType<TextBlock>().Any(t => t.Text.StartsWith("未保存：")))
                        throw new Exception("Failed title save closed the editor or discarded input.");
                    input.Text = "未来标题已修正"; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception error) { editFailure = error; if (dialog != null && dialog.IsVisible) dialog.DialogResult = false; }
            }), DispatcherPriority.ApplicationIdle);
            ClickPlanAction(added, "编辑标题");
            if (editFailure != null) throw new Exception("Calendar title editing regression failed.", editFailure);
            if (store.Tasks.Single(t => t.Id == added).Title != "未来标题已修正" || !Descendants(FindPlanRow(added)).OfType<TextBlock>().Any(t => t.Text.Contains("未来标题已修正")))
                throw new Exception("Future task title could not be edited directly.");
            store.Delete(added, DateTime.Now);

            var fixture = new List<string>();
            for (int i = 0; i < 36; i++) fixture.Add(store.Add("day", "长列表 " + i.ToString("00"), DateTime.Now, today.AddDays(3)).Id);
            SelectDate(today.AddDays(3)); Height = 400; UpdateLayout();
            surface.ScrollToVerticalOffset(40); taskViewport.ScrollToVerticalOffset(120); UpdateLayout();
            double outerOffset = surface.VerticalOffset, innerOffset = taskViewport.VerticalOffset;
            ClickPlanAction(fixture[5], "提前完成");
            if (Math.Abs(surface.VerticalOffset - outerOffset) > 1 || Math.Abs(taskViewport.VerticalOffset - Math.Min(innerOffset, taskViewport.ScrollableHeight)) > 1)
                throw new Exception("Calendar action reset inner/outer scrolling position.");
            statusFilter = 2; Build(); UpdateLayout();
            titleBox.Text = "额外新增的可见任务"; AddTask(); UpdateLayout();
            string visibleAdd = highlightedId; fixture.Add(visibleAdd);
            if (statusFilter != 0 || page != 1 || FindPlanRow(visibleAdd) == null || FindPlanRow(visibleAdd).Background == null || titleBox.Text != "")
                throw new Exception("New task stayed hidden under a completed-only filter.");
            foreach (string id in fixture) store.Delete(id, DateTime.Now);
            Width = 520; Height = 640; SelectDate(today); UpdateLayout();
        }
        bool RowHasAction(string id, string label)
        {
            var row = FindPlanRow(id); return row != null && FindPlanAction(row, label) != null;
        }
        FrameworkElement FindPlanAction(StackPanel row, string label)
        {
            foreach (var element in Descendants(row))
            {
                var check = element as CheckBox;
                if (check != null && (string)check.Tag == label) return check;
                var button = element as Button;
                if (button == null) continue;
                if (button.Content as string == label) return button;
                if (button.ContextMenu == null) continue;
                var menuItem = button.ContextMenu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header as string == label);
                if (menuItem != null) return menuItem;
            }
            return null;
        }
        bool RowHasStrike(string id)
        {
            var row = FindPlanRow(id); return row != null && Descendants(row).OfType<TextBlock>().Any(t => t.TextDecorations != null && t.TextDecorations.Count > 0);
        }
        void CaptureCalendar(string path)
        {
            UpdateLayout(); var visual = (FrameworkElement)Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = System.IO.File.Create(path)) encoder.Save(stream);
        }

        void CheckDefaultViewport()
        {
            surface.ScrollToTop(); UpdateLayout();
            if (textSize > 14 && surface.ScrollableHeight > 1) { surface.ScrollToEnd(); UpdateLayout(); }
            Point inputEnd = titleBox.TranslatePoint(new Point(0, titleBox.ActualHeight), surface);
            if ((textSize <= 14 && surface.ScrollableHeight > 1) || taskViewport.ActualHeight < 100 || inputEnd.Y > surface.ActualHeight + 1 || inputEnd.Y < 0)
                throw new Exception("Default calendar layout clips input or unnecessarily scrolls: outer=" + surface.ScrollableHeight + ", tasks=" + taskViewport.ActualHeight + ", input=" + inputEnd.Y + ", viewport=" + surface.ActualHeight);
        }

        internal void RunLayoutSmokeTest(string imagePath)
        {
            Opacity = 0; Width = 520; Height = 640; Build(); UpdateLayout(); CheckDefaultViewport();
            var evidence = new List<string>();
            evidence.Add("520x640: outer scroll=" + surface.ScrollableHeight + ", task viewport=" + taskViewport.ActualHeight + ", input bottom=" + titleBox.TranslatePoint(new Point(0, titleBox.ActualHeight), surface).Y + ", client height=" + surface.ActualHeight);
            var visual = (FrameworkElement)Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new System.IO.FileStream(imagePath, System.IO.FileMode.Create, System.IO.FileAccess.Write)) encoder.Save(stream);
            foreach (double compactHeight in new[] { 400.0, 500.0 })
            {
                Height = compactHeight; UpdateLayout(); surface.ScrollToEnd(); UpdateLayout();
                Point inputEnd = titleBox.TranslatePoint(new Point(0, titleBox.ActualHeight), surface);
                if (surface.ScrollableHeight <= 0 || taskViewport.ActualHeight < 100 || inputEnd.Y > surface.ActualHeight + 1 || inputEnd.Y < 0)
                    throw new Exception("Compact calendar layout cannot reach the input at height " + compactHeight);
                evidence.Add("520x" + compactHeight + ": outer scroll=" + surface.ScrollableHeight + ", task viewport=" + taskViewport.ActualHeight + ", input bottom=" + inputEnd.Y + ", client height=" + surface.ActualHeight);
            }
            System.IO.File.WriteAllLines(imagePath + ".layout.txt", evidence.ToArray());
        }

        string DayTooltip(DateTime date)
        {
            return Convert.ToString(Descendants((DependencyObject)Content).OfType<Button>().First(b => Convert.ToString(b.Tag) == "date:" + CalendarUi.Day(date)).ToolTip);
        }

        StackPanel FindPlanRow(string id)
        {
            return Descendants((DependencyObject)Content).OfType<StackPanel>().FirstOrDefault(p => (p.Tag as string) == id);
        }
        void ClickPlanAction(string id, string label)
        {
            StackPanel row = FindPlanRow(id);
            if (row == null) throw new Exception("Calendar test row was not displayed.");
            FrameworkElement action = FindPlanAction(row, label);
            if (action == null || !action.IsEnabled) throw new Exception("Calendar action is missing: " + label);
            var check = action as CheckBox;
            if (check != null) check.IsChecked = check.IsChecked != true;
            action.RaiseEvent(new RoutedEventArgs(action is MenuItem ? MenuItem.ClickEvent : ButtonBase.ClickEvent)); UpdateLayout();
        }
        static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            yield return root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
    }

    public static class ScheduledDateDialog
    {
        public static DateTime? Pick(Window owner, DateTime initial)
        {
            DateTime selected = initial.Date; DateTime? result = null;
            var dialog = new Window { Title = "选择计划日期", Owner = owner, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = new FontFamily("Microsoft YaHei"), FontSize = 14, Background = new SolidColorBrush(Color.FromRgb(247, 250, 244)), Foreground = new SolidColorBrush(Color.FromRgb(35, 51, 46)) };
            CalendarUi.KeepInsideWorkArea(dialog, 390, 460);
            Action render = null;
            render = delegate
            {
                var root = new DockPanel { Margin = new Thickness(12) };
                var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
                var cancel = CalendarUi.Button("取消", delegate { dialog.DialogResult = false; }); cancel.IsCancel = true; actions.Children.Add(cancel);
                var save = CalendarUi.Button("使用 " + CalendarUi.Day(selected), delegate { result = selected; dialog.DialogResult = true; }); save.IsDefault = true; actions.Children.Add(save);
                var shortcuts = new WrapPanel(); DockPanel.SetDock(shortcuts, Dock.Top); root.Children.Add(shortcuts);
                shortcuts.Children.Add(CalendarUi.Button("今天", delegate { selected = DateTime.Today; render(); }));
                shortcuts.Children.Add(CalendarUi.Button("明天", delegate { selected = DateTime.Today.AddDays(1); render(); }));
                root.Children.Add(CalendarUi.Month(selected, delegate(DateTime day) { selected = day.Date; render(); }, null));
                root.MinHeight = 360;
                dialog.Content = new ScrollViewer { Content = root, Background = dialog.Background, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            };
            render(); dialog.ShowDialog(); return result;
        }
    }
}
