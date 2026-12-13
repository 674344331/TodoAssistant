using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskTodo
{
    public sealed partial class MainWindow : Window
    {
        readonly TodoStore store;
        readonly UserSettings settings;
        readonly bool isolated, smoke;
        readonly string[] scopes = { "day", "month", "year" };
        readonly Dictionary<string, string> drafts = new Dictionary<string, string>();
        readonly Dictionary<string, double> scrolls = new Dictionary<string, double>();
        readonly Dictionary<string, Button> tabs = new Dictionary<string, Button>();
        readonly Dictionary<string, CheckBox> checks = new Dictionary<string, CheckBox>();
        Brush ink, muted, green, danger, inputBackground, outline, divider;
        BitmapSource backgroundBitmap;
        string loadedBackgroundAsset, backgroundWarning;
        EdgeResizer edgeResizer;
        ScrollViewer settingsScroll;
        bool taskDragging;
        string dragCandidate;
        string dragPayload;
        Point dragStart;
        Border dropMarker;
        const string MoveFormat = "DeskTodo.TaskMove";
        ControlTemplate buttonTemplate, checkTemplate;
        Border surface;
        Grid shell;
        ContentControl content;
        TextBlock noticeLabel, countLabel;
        Button config;
        FrameworkElement titleBar, navigation, taskHeading;
        Button compactPin, normalPin;
        PinnedOverlay pinOverlay;
        bool pinned;
        List<double> pageOffsets = new List<double> { 0 };
        int pinnedPage, pinWheelRemainder;
        double nextPageAt, manualPagingUntil;
        TextBlock pageLabel;
        string viewBeforePin = "tasks", scopeBeforePin;
        TextBox entry;
        ScrollViewer taskScroll;
        StackPanel taskStack;
        Forms.NotifyIcon tray;
        System.Drawing.Icon trayIcon;
        DispatcherTimer ticker, saveTimer;
        readonly Stopwatch monotonic = Stopwatch.StartNew();
        double nextRotation, keyboardPauseUntil, pinInputBlockedUntil, noticeUntil;
        DateTime lastDate;
        string scope, view = "tasks";
        bool exiting, dialogOpen, contextMenuOpen, wasPaused, initialized, cleaned;
        int historyPage;
        string historyScope = "all";

        public MainWindow(TodoStore store, UserSettings settings, bool isolated, bool smoke)
        {
            this.store = store; this.settings = settings; this.isolated = isolated; this.smoke = smoke;
            LoadPalette();
            scope = scopes.Contains(settings.Scope) ? settings.Scope : "day";
            foreach (string s in scopes) { drafts[s] = ""; scrolls[s] = 0; }
            Title = "待办助手"; Width = settings.WindowWidth; Height = settings.WindowHeight; MinHeight = 220; MinWidth = 260;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = settings.AlwaysOnTop;
            FontFamily = new FontFamily("Microsoft YaHei"); FontSize = settings.FontSize; Foreground = ink;
            BuildShell();
            pinOverlay = new PinnedOverlay(this, delegate { ChangePinnedFromClick(false); });
            pinOverlay.Wheel += ScrollPinnedPage;
            BuildTasks();
            lastDate = DateTime.Today;
            ResetRotation();
            ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            ticker.Tick += delegate { Tick(); }; ticker.Start();
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveSettings(); };
            MouseLeave += delegate { ResetRotation(); };
            PreviewKeyDown += delegate { keyboardPauseUntil = monotonic.Elapsed.TotalMilliseconds + 30000; ResetRotation(); };
            PreviewMouseDown += delegate { keyboardPauseUntil = 0; };
            PreviewMouseLeftButtonUp += delegate { dragCandidate = null; };
            PreviewMouseMove += StartTaskDrag;
            LocationChanged += delegate { if (initialized && !smoke && (edgeDock == null || !edgeDock.IsUpdatingWindow)) { settings.Left = Left; settings.Top = Top; QueueSave(); } if (pinOverlay != null) pinOverlay.Sync(); };
            SizeChanged += delegate { if (taskHeading != null) taskHeading.Visibility = pinned || Height < 300 ? Visibility.Collapsed : Visibility.Visible; if (backgroundBitmap != null) ApplyAppearance(); if (pinOverlay != null) pinOverlay.Sync(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) { if (!exiting && !smoke) { e.Cancel = true; HideToTray(); } };
            Loaded += delegate
            {
                PositionWindow(); initialized = true;
                if (!smoke) CreateTray();
                InitializeFeatures();
                if (!isolated)
                {
                    try { StartupManager.SetEnabled(settings.Startup); }
                    catch (Exception e) { Notify("自启动设置失败：" + e.Message); }
                }
                if (!String.IsNullOrEmpty(store.Warning)) Notify(store.Warning);
                else if (!String.IsNullOrEmpty(SettingsStore.Warning)) Notify(SettingsStore.Warning);
                if (!String.IsNullOrEmpty(backgroundWarning)) Notify(backgroundWarning);
            };
            KeyDown += delegate(object sender, KeyEventArgs e) { if (!pinned && e.Key == Key.Escape && !dialogOpen && view != "tasks") { if (view == "settings") BackFromSettings(); else BuildSettings(); e.Handled = true; } };
        }

        TextBlock Text(string value, double size, Brush color)
        {
            return new TextBlock { Text = value, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        }
        Button Btn(string title, Action action)
        {
            var b = new Button { Content = title, FontSize = 12, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(2), BorderThickness = new Thickness(0), Background = green, Foreground = ink, Cursor = Cursors.Hand, MinHeight = 28 };
            b.Template = buttonTemplate;
            b.Click += delegate { action(); }; return b;
        }
        ControlTemplate CheckTemplate()
        {
            if (checkTemplate != null) return checkTemplate;
            checkTemplate = new ControlTemplate(typeof(CheckBox));
            var border = new FrameworkElementFactory(typeof(Border), "checkBorder");
            border.SetValue(FrameworkElement.WidthProperty, 16.0); border.SetValue(FrameworkElement.HeightProperty, 16.0);
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty)); border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(2)); border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var tick = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "checkMark");
            tick.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 2,7 L 5,10 L 11,3"));
            tick.SetValue(System.Windows.Shapes.Shape.StrokeProperty, ink); tick.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 2.0);
            tick.SetValue(UIElement.VisibilityProperty, Visibility.Hidden); border.AppendChild(tick); checkTemplate.VisualTree = border;
            var checkedState = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            checkedState.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "checkMark")); checkTemplate.Triggers.Add(checkedState);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "checkBorder")); checkTemplate.Triggers.Add(focus);
            return checkTemplate;
        }
        void AddRow(UIElement element, int row) { Grid.SetRow(element, row); shell.Children.Add(element); }
        void BuildShell()
        {
            surface = new Border { CornerRadius = new CornerRadius(10), BorderBrush = outline, BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7) };
            ApplyAppearance();
            if (edgeResizer != null) edgeResizer.Dispose();
            var root = new Grid(); root.Children.Add(surface); Content = root;
            edgeResizer = new EdgeResizer(this, WorkingArea, delegate { dragCandidate = null; ResetRotation(); }, FinishResize);
            root.Children.Add(edgeResizer.Layer); edgeResizer.Enabled = !pinned;
            shell = new Grid(); surface.Child = shell;
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) shell.RowDefinitions.Add(new RowDefinition { Height = h });
            var title = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) }; titleBar = title;
            normalPin = PinButton(); DockPanel.SetDock(normalPin, Dock.Right); title.Children.Add(normalPin);
            config = Btn("设置", delegate { CaptureDraft(); if (view != "tasks") BuildTasks(); else OpenSettings(); }); DockPanel.SetDock(config, Dock.Right); title.Children.Add(config);
            config.FontSize = 12;
            var calendar = Btn("日历", ShowCalendar); calendar.ToolTip = "查看计划和完成记录"; DockPanel.SetDock(calendar, Dock.Right); title.Children.Add(calendar);
            var titleText = Text("待办助手", 14, ink); titleText.TextWrapping = TextWrapping.NoWrap; titleText.TextTrimming = TextTrimming.CharacterEllipsis; titleText.Padding = new Thickness(0, 6, 0, 6); titleText.Cursor = Cursors.SizeAll; titleText.ToolTip = "拖动窗口";
            titleText.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (settings.LockPosition) return;
                if (edgeDock != null) edgeDock.OnDragStarted();
                windowDragging = true;
                try { DragMove(); }
                catch (InvalidOperationException) { }
                finally
                {
                    windowDragging = false;
                    if (edgeDock != null) edgeDock.OnDragCompleted();
                    if (edgeDock == null || !edgeDock.IsDocked) ClampToScreen();
                }
            };
            title.Children.Add(titleText); AddRow(title, 0);
            var navRow = new DockPanel(); navigation = navRow;
            compactPin = PinButton(); compactPin.Visibility = Visibility.Collapsed; DockPanel.SetDock(compactPin, Dock.Right); navRow.Children.Add(compactPin);
            var nav = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
            for (int i = 0; i < scopes.Length; i++) { string s = scopes[i]; var b = TaskButton(new[] { "今日", "本月", "年度" }[i], delegate { SelectScope(s); }, true); tabs[s] = b; nav.Children.Add(b); }
            navRow.Children.Add(nav); AddRow(navRow, 1);
            content = new ContentControl { ClipToBounds = true, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch }; AddRow(content, 2);
            noticeLabel = Text("", 10, muted); noticeLabel.MaxHeight = 14; noticeLabel.TextWrapping = TextWrapping.NoWrap; noticeLabel.Visibility = Visibility.Collapsed; noticeLabel.TextTrimming = TextTrimming.CharacterEllipsis; AddRow(noticeLabel, 3);
        }
        Button PinButton()
        {
            var button = Btn("", delegate { ChangePinnedFromClick(!pinned); }); button.Width = 30; button.Height = 30; button.Padding = new Thickness(6); button.VerticalAlignment = VerticalAlignment.Top;
            button.Content = PinnedOverlay.CreatePinGlyph(ink, false); button.ToolTip = "固定展示并开启鼠标穿透";
            System.Windows.Automation.AutomationProperties.SetName(button, "固定展示"); return button;
        }
        void UpdateShellVisibility()
        {
            UpdateTitleStyle();
            config.Content = view == "tasks" ? "设置" : "清单";
            titleBar.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;
            navigation.Visibility = view == "tasks" ? Visibility.Visible : Visibility.Collapsed;
            compactPin.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
            compactPin.Opacity = pinned ? 0 : 1;
            compactPin.Content = PinnedOverlay.CreatePinGlyph(ink, pinned);
            noticeLabel.Visibility = pinned || String.IsNullOrEmpty(noticeLabel.Text) ? Visibility.Collapsed : Visibility.Visible;
            shell.IsHitTestVisible = !pinned;
            if (edgeResizer != null) edgeResizer.Enabled = !pinned;
        }
        void ChangePinnedFromClick(bool value)
        {
            // The second click of a double-click may land on the restored window.
            if (monotonic.Elapsed.TotalMilliseconds < pinInputBlockedUntil) return;
            SetPinned(value);
        }
        void SetPinned(bool value)
        {
            if (value == pinned) return;
            CaptureDraft();
            if (value)
            {
                viewBeforePin = view; scopeBeforePin = scope; pinned = true; Keyboard.Focus(null); keyboardPauseUntil = 0; manualPagingUntil = 0; pinWheelRemainder = 0; wasPaused = false;
                try { BuildTasks(); UpdateLayout(); ConfigurePinnedPages(); pinOverlay.Enter(compactPin, ink, Brushes.Transparent); }
                catch (Exception e) { pinOverlay.Exit(); pinned = false; BuildTasks(); Notify("无法进入固定展示：" + e.Message); }
            }
            else
            {
                pinOverlay.Exit(); pinned = false; scope = scopeBeforePin;
                if (viewBeforePin == "settings") BuildSettings(); else if (viewBeforePin == "history") BuildHistory(); else BuildTasks();
                if (!smoke) Activate();
            }
            pinInputBlockedUntil = monotonic.Elapsed.TotalMilliseconds + Math.Max(600, Forms.SystemInformation.DoubleClickTime);
            ResetRotation();
        }
        void ApplyAppearance()
        {
            UpdateListOpacity();
            EnsureBackgroundImage();
            Color background = ParseColor(settings.BackgroundColor);
            if (surface != null && backgroundBitmap != null)
            {
                var rectangle = new RectangleGeometry(new Rect(0, 0, Math.Max(1, Width), Math.Max(1, Height)));
                var drawings = new DrawingGroup();
                drawings.Children.Add(new GeometryDrawing(new SolidColorBrush(background), null, rectangle));
                var picture = new ImageBrush(backgroundBitmap) { Stretch = settings.ImageLayout == "fit" ? Stretch.Uniform : settings.ImageLayout == "stretch" ? Stretch.Fill : Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center, Opacity = settings.ImageOpacity };
                drawings.Children.Add(new GeometryDrawing(picture, null, rectangle));
                surface.Background = new DrawingBrush(drawings) { Stretch = Stretch.Fill, Opacity = settings.BackgroundOpacity };
            }
            else if (surface != null)
            {
                background.A = (byte)(settings.BackgroundOpacity * 255); surface.Background = new SolidColorBrush(background);
            }
            Topmost = settings.AlwaysOnTop; FontSize = settings.FontSize; Foreground = ink;
            if (pinOverlay != null) pinOverlay.Sync();
        }
        void EnsureBackgroundImage()
        {
            if (loadedBackgroundAsset == settings.BackgroundImage) return;
            loadedBackgroundAsset = settings.BackgroundImage; backgroundBitmap = null; backgroundWarning = null;
            if (String.IsNullOrEmpty(settings.BackgroundImage)) return;
            try { backgroundBitmap = BackgroundImages.Load(store.DataDirectory, settings.BackgroundImage); }
            catch (Exception e) { backgroundWarning = "背景图读取失败，已改用纯色。" + e.Message; }
        }
        void ImportBackground(string path)
        {
            string name = BackgroundImages.Import(store.DataDirectory, path);
            BitmapSource bitmap = BackgroundImages.Load(store.DataDirectory, name);
            settings.BackgroundImage = name; loadedBackgroundAsset = name; backgroundBitmap = bitmap; backgroundWarning = null;
            RebuildTheme(); SaveSettings();
        }
        void RemoveBackground()
        {
            settings.BackgroundImage = ""; RebuildTheme(); SaveSettings();
        }
        static Color ParseColor(string value) { return (Color)ColorConverter.ConvertFromString(value); }
        static Color Blend(Color a, Color b, double amount)
        {
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * amount), (byte)Math.Round(a.G + (b.G - a.G) * amount), (byte)Math.Round(a.B + (b.B - a.B) * amount));
        }
        void LoadPalette()
        {
            Color bg = ParseColor(settings.BackgroundColor), fg = ParseColor(settings.FontColor);
            bool original = String.Equals(settings.BackgroundColor, UserSettings.DefaultBackgroundColor, StringComparison.OrdinalIgnoreCase) && String.Equals(settings.FontColor, UserSettings.DefaultFontColor, StringComparison.OrdinalIgnoreCase);
            ink = new SolidColorBrush(fg);
            muted = new SolidColorBrush(original ? Color.FromRgb(94, 111, 101) : Blend(fg, bg, 0.25));
            green = new SolidColorBrush(original ? Color.FromRgb(227, 238, 225) : Blend(bg, fg, 0.12));
            outline = new SolidColorBrush(original ? Color.FromRgb(198, 211, 198) : Blend(bg, fg, 0.3));
            divider = new SolidColorBrush(original ? Color.FromRgb(216, 225, 214) : Blend(bg, fg, 0.18));
            inputBackground = new SolidColorBrush(original ? Colors.White : Blend(bg, fg, 0.04));
            danger = new SolidColorBrush(bg.R + bg.G + bg.B < 360 ? Color.FromRgb(255, 140, 140) : Color.FromRgb(162, 49, 46));
            BuildListPalette();
        }
        void RebuildTheme()
        {
            CaptureDraft(); string previousView = view; string notice = noticeLabel.Text;
            double previousNoticeUntil = noticeUntil;
            double offset = settingsScroll != null ? settingsScroll.VerticalOffset : 0;
            bool wasPinned = pinned; int oldPage = pinnedPage;
            double oldPageTime = nextPageAt, oldRotationTime = nextRotation, oldManualTime = manualPagingUntil;
            if (wasPinned) pinOverlay.Exit();
            LoadPalette(); BuildShell();
            if (previousView == "settings") { BuildSettings(); UpdateLayout(); settingsScroll.ScrollToVerticalOffset(offset); }
            else if (previousView == "history") BuildHistory(); else BuildTasks();
            if (wasPinned)
            {
                UpdateLayout(); ConfigurePinnedPages(); ShowPinnedPage(oldPage);
                nextPageAt = oldPageTime; nextRotation = oldRotationTime; manualPagingUntil = oldManualTime;
                if (IsVisible) pinOverlay.Enter(compactPin, ink, Brushes.Transparent);
            }
            Notify(notice); noticeUntil = previousNoticeUntil; QueueSave();
        }
        void RestoreDefaultColors()
        {
            settings.BackgroundColor = UserSettings.DefaultBackgroundColor;
            settings.FontColor = UserSettings.DefaultFontColor;
            RebuildTheme(); SaveSettings();
        }
        void FinishResize()
        {
            if (edgeDock != null && edgeDock.IsDocked) edgeDock.DisplayChanged();
            settings.WindowWidth = Width; settings.WindowHeight = Height; settings.Left = Left; settings.Top = Top;
            QueueSave(); ResetRotation();
            if (view == "settings")
            {
                double offset = settingsScroll.VerticalOffset; BuildSettings(); UpdateLayout(); settingsScroll.ScrollToVerticalOffset(offset);
            }
        }
        void UpdateTabs()
        {
            foreach (var pair in tabs)
            {
                bool selected = pair.Key == scope;
                pair.Value.BorderBrush = selected ? ink : Brushes.Transparent;
                pair.Value.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
                pair.Value.ToolTip = TodoStore.Period(pair.Key, DateTime.Now);
            }
            UpdateShellVisibility();
        }
        void CaptureDraft()
        {
            if (view != "tasks" || pinned || entry == null || taskScroll == null) return;
            drafts[scope] = entry.Text;
            scrolls[scope] = taskScroll.VerticalOffset;
        }
        void SelectScope(string next)
        {
            int oldIndex = Array.IndexOf(scopes, scope);
            bool tasksVisible = view == "tasks";
            CaptureDraft(); scope = next;
            if (!pinned) { settings.Scope = next; QueueSave(); }
            BuildTasks(); ResetRotation();
            int direction = Array.IndexOf(scopes, next) - oldIndex;
            if (tasksVisible && direction != 0) PlayTransition(taskStack, false, direction == -2 ? 1 : direction);
        }
        void BuildTasks()
        {
            if (noticeUntil > 0) Notify("");
            view = "tasks"; entry = null; pageLabel = null; pageOffsets = new List<double> { 0 }; pinnedPage = 0; var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 4) }; taskHeading = heading;
            countLabel = Text("", 12, muted); DockPanel.SetDock(countLabel, Dock.Right); heading.Children.Add(countLabel);
            heading.Children.Add(Text(TodoStore.Period(scope, DateTime.Now), 12, muted)); heading.ToolTip = scope == "day" ? "今日及往期未完成任务" : "本期完成后保留，下期自动恢复未完成"; heading.Visibility = pinned || Height < 300 ? Visibility.Collapsed : Visibility.Visible; grid.Children.Add(heading);
            taskStack = new StackPanel(); taskScroll = new ScrollViewer { Content = taskStack, VerticalScrollBarVisibility = pinned ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; Grid.SetRow(taskScroll, 1); grid.Children.Add(taskScroll);
            if (!pinned) FadeListScrollBar();
            var thisScroll = taskScroll;
            taskScroll.ScrollChanged += delegate(object sender, ScrollChangedEventArgs e)
            {
                if (pinned && (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0))
                    Dispatcher.BeginInvoke(new Action(delegate { if (pinned && ReferenceEquals(taskScroll, thisScroll)) ConfigurePinnedPages(); }));
            };
            if (!pinned)
            {
                var add = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
                if (scope == "day")
                {
                    dateButton = TaskButton(PlannedDateLabel(), ChooseNewTaskDate);
                    dateButton.HorizontalAlignment = HorizontalAlignment.Left;
                    dateButton.Padding = new Thickness(6, 2, 6, 2);
                    dateButton.Margin = new Thickness(2, 0, 2, 0);
                    dateButton.MinHeight = 25;
                    dateButton.ToolTip = "选择计划日期";
                    add.Children.Add(dateButton);
                }
                var form = new DockPanel();
                var addBtn = TaskButton("添加", AddTask);
                DockPanel.SetDock(addBtn, Dock.Right); form.Children.Add(addBtn);
                entry = new TextBox { Text = drafts[scope], Template = entryTemplate, Foreground = ink,
                    Background = Brushes.Transparent, BorderBrush = entryLine, MaxLength = 120,
                    Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(0, 2, 4, 2),
                    VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "按 Enter 添加" };
                System.Windows.Automation.AutomationProperties.SetName(entry, "输入待办");
                KeyboardNavigation.SetTabIndex(entry, 0);
                KeyboardNavigation.SetTabIndex(addBtn, 1);
                var editor = new Grid();
                editor.Children.Add(entry);
                var hint = Text("输入待办", 12, muted);
                hint.Margin = new Thickness(8, 0, 0, 0);
                hint.IsHitTestVisible = false;
                hint.TextWrapping = TextWrapping.NoWrap;
                editor.Children.Add(hint);
                var input = entry;
                string category = scope;
                Action updateHint = delegate { hint.Visibility = input.Text.Length == 0 && !input.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Hidden; };
                input.IsKeyboardFocusWithinChanged += delegate { updateHint(); };
                input.TextChanged += delegate { updateHint(); if (input == entry) { drafts[category] = input.Text; ResetRotation(); } };
                input.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key != Key.Enter || input != entry) return;
                    e.Handled = true;
                    if (!e.IsRepeat) AddTask();
                };
                updateHint();
                form.Children.Add(editor); add.Children.Add(form); Grid.SetRow(add, 2); grid.Children.Add(add);
            }
            else
            {
                pageLabel = Text("", 10, muted); pageLabel.Margin = new Thickness(0, 3, 0, 0); pageLabel.HorizontalAlignment = HorizontalAlignment.Right; pageLabel.Visibility = Visibility.Collapsed;
                Grid.SetRow(pageLabel, 2); grid.Children.Add(pageLabel);
            }
            content.Content = grid;
            RefreshTasks(); taskScroll.ScrollToVerticalOffset(pinned ? 0 : scrolls[scope]); UpdateTabs(); ResetRotation();
            if (pinned) { UpdateLayout(); ConfigurePinnedPages(); }
        }
        void ConfigurePinnedPages()
        {
            if (!pinned || view != "tasks" || pageLabel == null) return;
            var tops = new List<double>(); var bottoms = new List<double>();
            foreach (FrameworkElement row in taskStack.Children)
            {
                double top = row.TranslatePoint(new Point(0, 0), taskStack).Y;
                tops.Add(top); bottoms.Add(top + row.ActualHeight);
            }
            pageOffsets = PinnedPaging.BuildOffsets(taskScroll.ViewportHeight, taskScroll.ExtentHeight, tops, bottoms, settings.FontSize * 1.5);
            pinnedPage = PinnedPaging.PageAtOffset(pageOffsets, taskScroll.VerticalOffset);
            nextPageAt = monotonic.Elapsed.TotalMilliseconds + settings.PageSeconds * 1000;
            UpdatePageLabel();
        }
        void UpdatePageLabel()
        {
            if (pageLabel == null) return;
            pageLabel.Visibility = pageOffsets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            pageLabel.Text = (pinnedPage + 1) + " / " + pageOffsets.Count + " 页" + (monotonic.Elapsed.TotalMilliseconds < manualPagingUntil ? " · 手动浏览" : "");
        }
        void ShowPinnedPage(int page)
        {
            int before = pinnedPage;
            pinnedPage = Math.Max(0, Math.Min(pageOffsets.Count - 1, page));
            taskScroll.ScrollToVerticalOffset(pageOffsets[pinnedPage]);
            if (before != pinnedPage) PlayTransition(taskStack, true, pinnedPage - before);
            nextPageAt = monotonic.Elapsed.TotalMilliseconds + settings.PageSeconds * 1000;
            UpdatePageLabel();
        }
        void ScrollPinnedPage(int delta)
        {
            if (!pinned || !IsVisible || view != "tasks" || delta == 0) return;
            // Each wheel notch moves a page; the last/first page does not wrap.
            pinWheelRemainder += delta;
            int steps = pinWheelRemainder / 120; pinWheelRemainder %= 120;
            if (steps != 0) ShowPinnedPage(pinnedPage - steps);
            manualPagingUntil = monotonic.Elapsed.TotalMilliseconds + 10000;
            nextPageAt = manualPagingUntil;
            nextRotation = Math.Max(nextRotation, manualPagingUntil);
            UpdatePageLabel();
        }
        void AdvancePinnedDisplay()
        {
            double now = monotonic.Elapsed.TotalMilliseconds;
            if (!IsVisible || dialogOpen || contextMenuOpen) { nextPageAt = now + settings.PageSeconds * 1000; ResetRotation(); return; }
            if (now < manualPagingUntil) return;
            UpdatePageLabel();
            if (settings.AutoPage && pageOffsets.Count > 1)
            {
                if (now < nextPageAt) return;
                if (pinnedPage < pageOffsets.Count - 1) ShowPinnedPage(pinnedPage + 1);
                else if (!settings.AutoRotate) ShowPinnedPage(0);
                else if (now >= nextRotation) SelectScope(scopes[(Array.IndexOf(scopes, scope) + 1) % scopes.Length]);
            }
            else if (settings.AutoRotate && now >= nextRotation) SelectScope(scopes[(Array.IndexOf(scopes, scope) + 1) % scopes.Length]);
        }
        void RefreshTasks() { RenderTasksAt(DateTime.Now); }
        void RenderTasksAt(DateTime now)
        {
            double offset = taskScroll.VerticalOffset; taskStack.Children.Clear(); checks.Clear();
            var list = store.Tasks.Where(t => TodoStore.IsVisible(t, scope, now)).ToList();
            int doneCount = list.Count(t => TodoStore.IsCompleted(t, now));
            countLabel.Text = doneCount + " / " + list.Count + " 已完成";
            for (int index = 0; index < list.Count; index++)
            {
                var task = list[index];
                bool done = TodoStore.IsCompleted(task, now);
                var row = new Grid { Margin = new Thickness(0, 4, 2, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pinned ? 0 : 18) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (!pinned)
                {
                    var handle = Text("≡", 15, muted); handle.Cursor = Cursors.SizeAll; handle.ToolTip = "拖动排序"; handle.VerticalAlignment = VerticalAlignment.Top; handle.Margin = new Thickness(0, 4, 0, 0);
                    handle.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { dragCandidate = task.Id; dragStart = e.GetPosition(this); e.Handled = true; };
                    row.Children.Add(handle);
                }
                var check = new CheckBox { IsChecked = done, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 7, 0, 0), ToolTip = "完成／恢复任务" };
                check.Template = CheckTemplate(); check.BorderBrush = pinned ? Brushes.Transparent : muted;
                if (pinned && check.IsChecked != true) check.Visibility = Visibility.Hidden;
                checks[task.Id] = check;
                Grid.SetColumn(check, 1); row.Children.Add(check);
                var textBox = new StackPanel { Margin = new Thickness(0, 4, 4, 4) }; var label = Text(task.Title, settings.FontSize, ink);
                label.ToolTip = "双击编辑，右键更多操作";
                label.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { if (e.ClickCount == 2) EditTask(task); };
                var menu = new ContextMenu { Background = inputBackground, Foreground = ink }; var edit = new MenuItem { Header = "编辑标题" }; edit.Click += delegate { EditTask(task); }; menu.Items.Add(edit);
                var up = new MenuItem { Header = "上移一项", IsEnabled = index > 0 }; up.Click += delegate { MoveTaskBy(task.Id, -1); }; menu.Items.Add(up);
                var down = new MenuItem { Header = "下移一项", IsEnabled = index < list.Count - 1 }; down.Click += delegate { MoveTaskBy(task.Id, 1); }; menu.Items.Add(down);
                MenuItem tomorrow = null, date = null;
                if (task.Scope == "day")
                {
                    tomorrow = new MenuItem { Header = "改到明天" }; tomorrow.Click += delegate { RescheduleTask(task, DateTime.Today.AddDays(1)); }; menu.Items.Add(tomorrow);
                    date = new MenuItem { Header = "修改计划日期…" }; date.Click += delegate { ChooseTaskDate(task); }; menu.Items.Add(date);
                }
                var remove = new MenuItem { Header = "永久删除", Foreground = danger }; remove.Click += delegate { DeleteTask(task); }; menu.Items.Add(remove); label.ContextMenu = menu;
                if (!pinned) { check.ContextMenu = menu; ((FrameworkElement)row.Children[0]).ContextMenu = menu; }
                menu.Opened += delegate { contextMenuOpen = true; }; menu.Closed += delegate { contextMenuOpen = false; ResetRotation(); };
                textBox.Children.Add(label);
                DateTime planned = task.Scope == "day" ? TodoStore.ScheduledDay(task) : now.Date;
                Action updateRow = delegate
                {
                    System.Windows.Automation.AutomationProperties.SetName(check, (done ? "恢复未完成：" : "完成：") + task.Title);
                    label.Foreground = done ? muted : ink;
                    label.TextDecorations = done ? TextDecorations.Strikethrough : null;
                    if (tomorrow == null) return;
                    tomorrow.IsEnabled = date.IsEnabled = !done;
                    if (textBox.Children.Count > 1) textBox.Children.RemoveAt(1);
                    if (done && planned != now.Date)
                        textBox.Children.Add(Text((planned > now.Date ? "今日提前完成 · 计划 " : "今日完成 · 原计划 ") + planned.ToString("yyyy-MM-dd"), 11, muted));
                    else if (!done && planned < now.Date)
                        textBox.Children.Add(Text("逾期 " + (now.Date - planned).Days + " 天 · " + planned.ToString("yyyy-MM-dd"), 11, muted));
                };
                updateRow();
                check.Click += delegate
                {
                    DateTime when = DateTime.Now;
                    CheckBox current;
                    if (pinned || view != "tasks" || task.Scope != scope || !checks.TryGetValue(task.Id, out current) || current != check)
                    { check.IsChecked = done; return; }
                    if (now.Date != when.Date)
                    {
                        lastDate = when.Date; CaptureDraft(); BuildTasks();
                        NotifyBriefly("日期已变化，请重新勾选"); return;
                    }
                    ResetRotation();
                    bool next = check.IsChecked == true;
                    if (next == done) return;
                    try { store.SetCompleted(task.Id, next, when); }
                    catch (Exception e) { check.IsChecked = done; Failure(e); return; }
                    done = next; Notify("");
                    // Undoing an early completion moves this task back to its future date.
                    if (!done && planned > when.Date) { RefreshTasks(); return; }
                    doneCount += done ? 1 : -1;
                    countLabel.Text = doneCount + " / " + list.Count + " 已完成";
                    updateRow();
                };
                Grid.SetColumn(textBox, 2); row.Children.Add(textBox);
                if (scope != "day" && !pinned) { var delete = TaskButton("×", delegate { DeleteTask(task); }); delete.ToolTip = "永久删除"; System.Windows.Automation.AutomationProperties.SetName(delete, "永久删除：" + task.Title); delete.Foreground = danger; delete.FontSize = 14; delete.Padding = new Thickness(6, 3, 6, 3); delete.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(delete, 3); row.Children.Add(delete); }
                var border = new Border { BorderBrush = pinned ? Brushes.Transparent : taskDivider, Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), Child = row, Tag = task.Id, AllowDrop = !pinned }; taskStack.Children.Add(border);
                border.DragOver += delegate(object sender, DragEventArgs e) { DragOverTask(border, task.Id, e); };
                border.DragLeave += delegate { ClearDropMarker(); };
                border.Drop += delegate(object sender, DragEventArgs e) { DropTask(border, task.Id, e); };
            }
            if (list.Count == 0) taskStack.Children.Add(Text("暂无待办", settings.FontSize, muted));
            taskScroll.ScrollToVerticalOffset(offset);
        }
        void AddTask()
        {
            if (pinned || view != "tasks" || entry == null) return;
            if (Compat.IsNullOrWhiteSpace(entry.Text))
            {
                if (entry.Text.Length > 0) { entry.SelectAll(); NotifyBriefly("请输入待办内容"); }
                entry.Focus(); return;
            }
            DateTime now = DateTime.Now;
            DateTime planned = newTaskDate ?? now.Date;
            if (scope == "day" && planned < now.Date && dateChosenOn < now.Date)
            {
                newTaskDate = null;
                dateButton.Content = PlannedDateLabel();
                NotifyBriefly("原日期已过，请确认日期后再添加");
                return;
            }
            try
            {
                if (scope == "day") store.Add(scope, entry.Text, now, planned);
                else store.Add(scope, entry.Text, now);
            }
            catch (Exception e) { Failure(e); return; }
            entry.Clear();
            if (scope == "day")
            {
                newTaskDate = null;
                dateButton.Content = PlannedDateLabel();
            }
            if (scope == "day" && planned > now.Date)
                NotifyBriefly("已安排到 " + planned.ToString("yyyy-MM-dd") + "，可在日历查看");
            else
            {
                Notify(""); RefreshTasks(); taskScroll.ScrollToEnd();
            }
            if (!smoke) entry.Focus();
        }
        void StartTaskDrag(object sender, MouseEventArgs e)
        {
            if (pinned || taskDragging || (edgeResizer != null && edgeResizer.IsResizing) || dragCandidate == null || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            string id = dragCandidate; dragCandidate = null; taskDragging = true;
            dragPayload = Guid.NewGuid().ToString("N") + ":" + id;
            try { DragDrop.DoDragDrop(this, new DataObject(MoveFormat, dragPayload), DragDropEffects.Move); }
            finally { taskDragging = false; dragPayload = null; ClearDropMarker(); ResetRotation(); }
        }
        string GetTaskDrag(DragEventArgs e)
        {
            if (pinned || !taskDragging || !e.Data.GetDataPresent(MoveFormat)) return null;
            string data = e.Data.GetData(MoveFormat) as string;
            return data != null && data == dragPayload ? data.Substring(33) : null;
        }
        void ClearDropMarker()
        {
            if (dropMarker != null) { dropMarker.BorderBrush = taskDivider; dropMarker.BorderThickness = new Thickness(0, 0, 0, 1); dropMarker = null; }
        }
        void DragOverTask(Border border, string target, DragEventArgs e)
        {
            var data = GetTaskDrag(e); e.Handled = true; e.Effects = DragDropEffects.None;
            if (data == null) { ClearDropMarker(); return; }
            double y = e.GetPosition(taskScroll).Y;
            if (y < 24) taskScroll.ScrollToVerticalOffset(taskScroll.VerticalOffset - 18);
            else if (y > taskScroll.ActualHeight - 24) taskScroll.ScrollToVerticalOffset(taskScroll.VerticalOffset + 18);
            if (data == target) { ClearDropMarker(); return; }
            e.Effects = DragDropEffects.Move; ClearDropMarker(); dropMarker = border; border.BorderBrush = ink;
            border.BorderThickness = e.GetPosition(border).Y > border.ActualHeight / 2 ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0);
        }
        void DropTask(Border border, string target, DragEventArgs e)
        {
            var data = GetTaskDrag(e); e.Handled = true; e.Effects = DragDropEffects.None;
            if (data == null) return;
            bool after = e.GetPosition(border).Y > border.ActualHeight / 2;
            ClearDropMarker(); MoveTask(data, target, after); e.Effects = DragDropEffects.Move;
        }
        void MoveTaskBy(string id, int direction)
        {
            var visible = store.Tasks.Where(t => TodoStore.IsVisible(t, scope, DateTime.Now)).ToList();
            int index = visible.FindIndex(t => t.Id == id), next = index + direction;
            if (index < 0 || next < 0 || next >= visible.Count) return;
            MoveTask(id, visible[next].Id, direction > 0);
        }
        void MoveTask(string id, string target, bool after)
        {
            if (pinned) return;
            try { store.Move(id, target, after, DateTime.Now); RefreshTasks(); Notify(""); }
            catch (Exception e) { Failure(e); }
        }
        void DeleteTask(TodoItem task)
        {
            dialogOpen = true;
            try
            {
                if (MessageBox.Show(this, "永久删除“" + task.Title + "”？\n\n无法撤销，历史记录保留。", "永久删除任务", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                { store.Delete(task.Id, DateTime.Now); RefreshTasks(); Notify(""); }
            }
            catch (Exception e) { Failure(e); }
            finally { dialogOpen = false; ResetRotation(); }
        }
        void EditTask(TodoItem task)
        {
            if (dialogOpen || pinned) return;
            dialogOpen = true;
            try
            {
                if (CalendarUi.EditTitle(this, task.Title, settings.FontSize, delegate(string title) { store.Rename(task.Id, title, DateTime.Now); }))
                { RefreshTasks(); Notify(""); }
            }
            finally { dialogOpen = false; ResetRotation(); }
        }
        void BuildHistory() { BuildHistory(0); }
        void BuildHistory(int pageDelta)
        {
            if (noticeUntil > 0) Notify("");
            historyPage = Math.Max(0, historyPage + pageDelta);
            view = "history"; var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = new DockPanel { Margin = new Thickness(0, 4, 0, 8) }; var back = Btn("返回设置", BuildSettings); DockPanel.SetDock(back, Dock.Right); top.Children.Add(back);
            var filter = new ComboBox { Foreground = Brushes.Black, Background = Brushes.White, MinWidth = 100, Margin = new Thickness(0, 2, 7, 2) }; string[] vals = { "all", "day", "month", "year" }; foreach (string label in new[] { "全部历史", "日待办", "月待办", "年度待办" }) filter.Items.Add(label); filter.SelectedIndex = Array.IndexOf(vals, historyScope);
            ScrollInput.ProtectCombo(filter);
            filter.SelectionChanged += delegate { historyScope = vals[filter.SelectedIndex]; historyPage = 0; BuildHistory(); }; top.Children.Add(filter); grid.Children.Add(top);
            var all = store.History.Where(e => historyScope == "all" || e.Scope == historyScope).OrderByDescending(e => e.Sequence).ToList(); int maxPage = Math.Max(0, (all.Count - 1) / 50); historyPage = Math.Min(historyPage, maxPage);
            var activeTasks = store.Tasks.ToDictionary(t => t.Id);
            var effective = new HashSet<long>(store.CompletedHistory.Select(e => e.Sequence));
            var stack = new StackPanel();
            foreach (var e in all.Skip(historyPage * 50).Take(50))
            {
                var row = new StackPanel { Margin = new Thickness(0, 7, 5, 7) }; row.Children.Add(Text(ActionName(e.Action) + " · " + e.Title, settings.FontSize, ink)); row.Children.Add(Text(CalendarUi.Scope(e.Scope) + " · " + DateTimeOffset.Parse(e.Timestamp, System.Globalization.CultureInfo.InvariantCulture).ToString("yyyy-MM-dd HH:mm"), 11, muted));
                TodoItem activeTask; activeTasks.TryGetValue(e.Id, out activeTask);
                if (e.Action == "完成" && effective.Contains(e.Sequence) && activeTask != null && TodoStore.IsCompleted(activeTask, DateTime.Now)
                    && (e.Scope == "day" || e.Period == TodoStore.Period(e.Scope, DateTime.Now)))
                {
                    var restore = Btn("恢复未完成", delegate { RestoreFromHistory(e, DateTime.Now); });
                    restore.FontSize = 11; restore.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(restore);
                }
                stack.Children.Add(new Border { BorderBrush = green, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
            }
            if (all.Count == 0) stack.Children.Add(Text("暂无历史记录。", 13, muted));
            var scroll = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; Grid.SetRow(scroll, 1); grid.Children.Add(scroll);
            var pager = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var next = Btn("下一页", delegate { BuildHistory(1); }); next.IsEnabled = historyPage < maxPage;
            DockPanel.SetDock(next, Dock.Right); pager.Children.Add(next);
            var prev = Btn("上一页", delegate { BuildHistory(-1); }); prev.IsEnabled = historyPage > 0;
            DockPanel.SetDock(prev, Dock.Left); pager.Children.Add(prev);
            pager.Children.Add(Text((historyPage + 1) + "/" + (maxPage + 1) + " 页 · " + all.Count + " 条", 11, muted));
            Grid.SetRow(pager, 2); grid.Children.Add(pager);
            content.Content = grid; UpdateTabs(); ResetRotation();
            if (pageDelta != 0) PlayTransition(stack, true, pageDelta);
        }
        void RestoreFromHistory(TodoEvent selected, DateTime now)
        {
            var active = store.Tasks.FirstOrDefault(t => t.Id == selected.Id);
            if (active == null) { BuildHistory(); Notify("任务已删除，无法恢复。"); return; }
            string expectedPeriod = active.Scope == "day" ? active.CreatedPeriod : TodoStore.Period(active.Scope, now);
            if (selected.Period != expectedPeriod)
            {
                BuildHistory(); Notify("周期已变化，历史已刷新。"); return;
            }
            if (!TodoStore.IsCompleted(active, now)) { BuildHistory(); Notify("任务已是未完成状态。"); return; }
            if (!store.CompletedHistory.Any(e => e.Sequence == selected.Sequence && e.Id == selected.Id))
            { BuildHistory(); Notify("这次完成已撤销。"); return; }
            try { store.SetCompleted(active.Id, false, now); BuildHistory(); NotifyBriefly("已恢复为未完成"); }
            catch (Exception error) { Failure(error); }
        }
        static string ActionName(string a)
        {
            switch (a.ToLowerInvariant()) { case "add": case "create": return "新建"; case "complete": return "完成"; case "reopen": case "restore": return "恢复未完成"; case "delete": return "永久删除"; case "rename": case "edit": return "修改标题"; default: return a; }
        }
        CheckBox Option(string title, bool value, Action<bool> change)
        {
            var c = new CheckBox { Content = Text(title, 12, ink), IsChecked = value, Margin = new Thickness(0, 7, 0, 7), VerticalContentAlignment = VerticalAlignment.Center }; c.Click += delegate { change(c.IsChecked == true); }; return c;
        }
        sealed class NativeDialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal NativeDialogOwner(Window window) { Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle; }
        }
        void AddBackgroundSettings(StackPanel stack)
        {
            var label = Text("背景图片", 12, muted); label.Margin = new Thickness(0, 12, 0, 4); stack.Children.Add(label);
            var row = new WrapPanel();
            row.Children.Add(Btn("选择图片…", delegate
            {
                dialogOpen = true;
                try
                {
                    using (var picker = new Forms.OpenFileDialog { Title = "选择背景图片", Filter = "图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp", CheckFileExists = true, Multiselect = false, RestoreDirectory = true })
                    {
                        if (picker.ShowDialog(new NativeDialogOwner(this)) == Forms.DialogResult.OK)
                        {
                            try { ImportBackground(picker.FileName); }
                            catch (Exception error) { MessageBox.Show(this, "图片未更换：" + error.Message, "背景图片", MessageBoxButton.OK, MessageBoxImage.Information); }
                        }
                    }
                }
                finally { dialogOpen = false; ResetRotation(); }
            }));
            var remove = Btn("移除图片", RemoveBackground); remove.IsEnabled = !String.IsNullOrEmpty(settings.BackgroundImage); row.Children.Add(remove); stack.Children.Add(row);
            if (String.IsNullOrEmpty(settings.BackgroundImage)) return;
            var layout = new ComboBox { FontSize = 12, Foreground = Brushes.Black, Background = Brushes.White, Margin = new Thickness(0, 6, 0, 4) };
            ScrollInput.ProtectCombo(layout);
            foreach (string title in new[] { "填满（等比裁剪）", "完整显示（等比）", "拉伸铺满" }) layout.Items.Add(title);
            string[] values = { "fill", "fit", "stretch" }; layout.SelectedIndex = Array.IndexOf(values, settings.ImageLayout);
            layout.SelectionChanged += delegate { if (layout.SelectedIndex < 0) return; settings.ImageLayout = values[layout.SelectedIndex]; ApplyAppearance(); QueueSave(); };
            stack.Children.Add(layout);
            AddSlider(stack, "图片不透明度", settings.ImageOpacity * 100, 0, 100, delegate(double value) { settings.ImageOpacity = value / 100; ApplyAppearance(); QueueSave(); }, "%");

        }
        void AddColorPicker(StackPanel stack, string title, string color, Action<string> apply)
        {
            stack.Children.Add(Text(title, 12, muted));
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
            var hex = new TextBox { FontSize = 12, Text = color, MaxLength = 7, Padding = new Thickness(4), VerticalContentAlignment = VerticalAlignment.Center, Foreground = ink, Background = inputBackground, BorderBrush = outline };
            Action commit = delegate
            {
                string value = hex.Text.Trim();
                if (!UserSettings.IsValidColor(value)) { NotifyBriefly("请输入颜色值，例如 #23332E"); hex.Focus(); hex.SelectAll(); return; }
                if (noticeUntil > 0) Notify("");
                apply(value.ToUpperInvariant());
            };
            var choose = Btn("选择", delegate
            {
                dialogOpen = true;
                try
                {
                    Color current = ParseColor(color);
                    using (var picker = new PersistentColorDialog { Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B), CustomColors = (int[])settings.CustomColors.Clone(), FullOpen = true, AnyColor = true })
                    {
                        var result = picker.ShowDialog(new NativeDialogOwner(this));
                        settings.CustomColors = picker.SavedCustomColors; SaveSettings();
                        if (result == Forms.DialogResult.OK) apply("#" + picker.Color.R.ToString("X2") + picker.Color.G.ToString("X2") + picker.Color.B.ToString("X2"));
                    }
                }
                finally { dialogOpen = false; ResetRotation(); }
            });
            DockPanel.SetDock(choose, Dock.Right); row.Children.Add(choose);
            var confirm = Btn("应用", commit); System.Windows.Automation.AutomationProperties.SetName(confirm, "应用" + title); System.Windows.Automation.AutomationProperties.SetName(hex, title + "色值"); DockPanel.SetDock(confirm, Dock.Right); row.Children.Add(confirm);
            var swatch = new Border { Width = 20, Margin = new Thickness(0, 2, 5, 2), Background = new SolidColorBrush(ParseColor(color)), BorderBrush = muted, BorderThickness = new Thickness(1) };
            DockPanel.SetDock(swatch, Dock.Left); row.Children.Add(swatch); row.Children.Add(hex); stack.Children.Add(row);
            hex.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { commit(); e.Handled = true; } };
        }
        void AddSlider(StackPanel stack, string label, double value, double min, double max, Action<double> change, string unit)
        {
            var text = Text(label + "：" + Math.Round(value) + unit, 12, muted); text.Margin = new Thickness(0, 12, 0, 4); stack.Children.Add(text);
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 3, 0, 6) }; slider.ValueChanged += delegate { text.Text = label + "：" + Math.Round(slider.Value) + unit; change(slider.Value); }; stack.Children.Add(slider);
        }
        void Tick()
        {
            TickFeatures();
            if (noticeUntil > 0 && monotonic.Elapsed.TotalMilliseconds >= noticeUntil) Notify("");
            if (edgeDock != null && edgeDock.IsCollapsed) return;
            if (windowDragging || taskDragging || (edgeResizer != null && edgeResizer.IsResizing)) return;
            if (pinned) pinOverlay.Sync();
            if (lastDate != DateTime.Today) { lastDate = DateTime.Today; CaptureDraft(); if (view == "tasks") BuildTasks(); else if (view == "history") BuildHistory(); else UpdateTabs(); }
            if (pinned) { AdvancePinnedDisplay(); return; }
            bool paused = RotationPaused();
            if (paused) { wasPaused = true; }
            else if (wasPaused) { wasPaused = false; ResetRotation(); }
            else if (settings.AutoRotate && monotonic.Elapsed.TotalMilliseconds >= nextRotation) { int index = Array.IndexOf(scopes, scope); SelectScope(scopes[(index + 1) % scopes.Length]); }
        }
        bool RotationPaused()
        {
            return !IsVisible || dialogOpen || contextMenuOpen || windowDragging || taskDragging || (edgeResizer != null && edgeResizer.IsResizing) || view != "tasks" || (!pinned && (monotonic.Elapsed.TotalMilliseconds < keyboardPauseUntil || (entry != null && (entry.IsKeyboardFocusWithin || !Compat.IsNullOrWhiteSpace(entry.Text))) || (settings.PauseOnHover && IsMouseOver)));
        }
        void ResetRotation() { nextRotation = monotonic.Elapsed.TotalMilliseconds + settings.RotationSeconds * 1000; }
        void QueueSave() { if (saveTimer == null) return; saveTimer.Stop(); saveTimer.Start(); }
        void SaveSettings() { try { SettingsStore.Save(store.DataDirectory, settings); } catch (Exception e) { Notify("设置未保存：" + e.Message); } }
        void Notify(string message)
        {
            noticeUntil = 0;
            if (noticeLabel == null) return;
            if (!String.IsNullOrEmpty(store.Warning) && !message.Contains(store.Warning))
                message = String.IsNullOrEmpty(message) ? store.Warning : message + "\n" + store.Warning;
            noticeLabel.Text = message; noticeLabel.ToolTip = message;
            noticeLabel.Visibility = pinned || String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }
        void NotifyBriefly(string message)
        {
            Notify(message);
            if (!String.IsNullOrEmpty(message)) noticeUntil = monotonic.Elapsed.TotalMilliseconds + 5000;
        }
        void Failure(Exception e)
        {
            Notify("操作未保存：" + e.Message);
            if (smoke) throw new InvalidOperationException("Operation failed during isolated UI test.", e);
            dialogOpen = true;
            try { MessageBox.Show(this, "操作未保存，请重试。\n\n" + e.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { dialogOpen = false; ResetRotation(); }
        }
        void OpenPath(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception e) { Notify("无法打开：" + e.Message); } }
        void PositionWindow()
        {
            Rect area = SystemParameters.WorkArea; Left = Double.IsNaN(settings.Left) ? area.Right - Width - 24 : settings.Left; Top = Double.IsNaN(settings.Top) ? area.Top + 40 : settings.Top; ClampToScreen();
        }
        void DisplayChanged(object sender, EventArgs e)
        {
            if (cleaned || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate { if (cleaned) return; if (edgeDock != null) edgeDock.DisplayChanged(); ClampToScreen(); if (pinOverlay != null) pinOverlay.Sync(); if (view == "settings") BuildSettings(); }));
        }
        Rect WorkingArea()
        {
            Rect bounds = SystemParameters.WorkArea;
            var source = PresentationSource.FromVisual(this);
            Matrix fromDevice = source != null ? source.CompositionTarget.TransformFromDevice : Matrix.Identity;
            // A seam coordinate may belong to both monitors. Prefer the saved
            // docking monitor, then the HWND's largest-overlap monitor.
            Forms.Screen target = edgeDock != null && edgeDock.IsDocked
                ? Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == edgeDock.Options.MonitorName) : null;
            IntPtr native = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (target == null && native != IntPtr.Zero) target = Forms.Screen.FromHandle(native);
            if (target != null)
            {
                var area = target.WorkingArea;
                return new Rect(fromDevice.Transform(new Point(area.Left, area.Top)), fromDevice.Transform(new Point(area.Right, area.Bottom)));
            }
            foreach (var screen in Forms.Screen.AllScreens)
            {
                var a = screen.WorkingArea;
                var rect = new Rect(fromDevice.Transform(new Point(a.Left, a.Top)), fromDevice.Transform(new Point(a.Right, a.Bottom)));
                if (rect.Contains(new Point(Left, Top))) { bounds = rect; break; }
            }
            return bounds;
        }
        void ClampToScreen()
        {
            Rect bounds = WorkingArea();
            // WPF sizes/positions are DIPs; Screen.WorkingArea uses physical pixels.
            MinWidth = Math.Min(260, bounds.Width); MinHeight = Math.Min(220, bounds.Height);
            Width = Math.Max(MinWidth, Math.Min(Width, bounds.Width));
            Height = Math.Max(MinHeight, Math.Min(Height, bounds.Height));
            Left = Math.Max(bounds.Left, Math.Min(Left, bounds.Right - Width));
            Top = Math.Max(bounds.Top, Math.Min(Top, bounds.Bottom - Height));
        }
        bool FocusOpenDialog()
        {
            if (!dialogOpen) return false;
            if (!smoke)
            {
                Window child = this;
                while (true)
                {
                    Window next = child.OwnedWindows.Cast<Window>().LastOrDefault(candidate => candidate.IsVisible && candidate.ShowActivated);
                    if (next == null) break;
                    child = next;
                }
                if (child != this) child.Activate();
            }
            return true;
        }
        void ShowListFromTray()
        {
            if (FocusOpenDialog()) return;
            Reveal();
            if (view != "tasks") BuildTasks();
        }
        void CreateTray()
        {
            trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetEntryAssembly().Location);
            tray = new Forms.NotifyIcon { Text = "待办助手", Icon = trayIcon ?? System.Drawing.SystemIcons.Application, Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示待办", null, delegate { Dispatcher.BeginInvoke(new Action(ShowListFromTray)); });
            menu.Items.Add("设置", null, delegate { Dispatcher.BeginInvoke(new Action(delegate { if (!FocusOpenDialog()) { Reveal(); OpenSettings(); } })); });
            menu.Items.Add("恢复默认配色", null, delegate { Dispatcher.BeginInvoke(new Action(RestoreDefaultColors)); });
            menu.Items.Add("日历", null, delegate { Dispatcher.BeginInvoke(new Action(delegate { if (!FocusOpenDialog()) { Reveal(); ShowCalendar(); } })); });
            menu.Items.Add("取消吸附／恢复窗口位置", null, delegate { Dispatcher.BeginInvoke(new Action(delegate { if (edgeDock != null) edgeDock.CancelDock(); Reveal(); })); });
            var removeImage = menu.Items.Add("移除背景图片", null, delegate { Dispatcher.BeginInvoke(new Action(RemoveBackground)); });
            menu.Opening += delegate { removeImage.Enabled = !String.IsNullOrEmpty(settings.BackgroundImage); };
            menu.Items.Add("数据目录", null, delegate { OpenPath(store.DataDirectory); }); menu.Items.Add(new Forms.ToolStripSeparator()); menu.Items.Add("退出", null, delegate { Dispatcher.BeginInvoke(new Action(ExitApp)); }); tray.BalloonTipClicked += delegate { Dispatcher.BeginInvoke(new Action(OpenReminderTasks)); }; tray.ContextMenuStrip = menu; tray.DoubleClick += delegate { Dispatcher.BeginInvoke(new Action(ShowListFromTray)); };
        }
        void HideToTray() { CaptureDraft(); CloseReminderBubble(); if (edgeDock != null) edgeDock.HideToTray(); else Hide(); ResetRotation(); }
        public void Reveal()
        {
            if (FocusOpenDialog()) return;
            if (edgeDock != null) edgeDock.Reveal();
            if (pinned) SetPinned(false);
            if (!IsVisible) Show();
            WindowState = WindowState.Normal;
            if (edgeDock == null || !edgeDock.IsDocked) ClampToScreen();
            if (!smoke) Activate();
            ResetRotation();
        }
        void ExitApp() { exiting = true; SaveSettings(); Cleanup(); Close(); Application.Current.Shutdown(); }
        public void Cleanup()
        {
            if (cleaned) return; cleaned = true; DisposeFeatures(); Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged; if (edgeResizer != null) edgeResizer.Dispose(); if (pinOverlay != null) pinOverlay.Dispose(); if (ticker != null) ticker.Stop(); if (saveTimer != null) saveTimer.Stop(); if (tray != null) { tray.Visible = false; tray.Dispose(); } if (trayIcon != null) trayIcon.Dispose(); SaveSettings();
        }
        public void RunSmokeTest(string imagePath)
        {
            settings.AutoRotate = false;
            scope = "month"; BuildTasks(); entry.Text = "整理每月资料"; AddTask();
            var task = store.Tasks.Last(); if (task.Title != "整理每月资料") throw new Exception("Add action failed");
            checks[task.Id].IsChecked = true; checks[task.Id].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == task.Id), DateTime.Now)) throw new Exception("Checkbox action failed");
            var previousCompletion = store.History.Last();
            var futureMonth = DateTime.Now.AddMonths(1);
            store.SetCompleted(task.Id, true, futureMonth);
            int historyCount = store.History.Count;
            RestoreFromHistory(previousCompletion, futureMonth);
            if (!TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == task.Id), futureMonth) || store.History.Count != historyCount) throw new Exception("Stale history button changed another period");
            BuildTasks();
            entry.Text = "读完一本书"; AddTask(); entry.Text = "备份重要照片"; AddTask(); entry.Text = "整理本月账单"; AddTask();
            double h = Height; BuildHistory(); if (Height != h) throw new Exception("History changed window height");
            var yesterday = store.Add("day", "往期误勾恢复测试", DateTime.Now.AddDays(-1));
            scope = "day"; BuildTasks(); checks[yesterday.Id].IsChecked = true; checks[yesterday.Id].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!checks.ContainsKey(yesterday.Id) || checks[yesterday.Id].IsChecked != true) throw new Exception("Work completed today must remain checked in today's list");
            UpdateLayout();
            var completedLabel = FindVisual<TextBlock>(taskStack).Single(t => t.Text == yesterday.Title);
            if (completedLabel.TextDecorations == null || completedLabel.TextDecorations.Count == 0) throw new Exception("Completed old daily task lost its strikethrough");
            BuildHistory(); UpdateLayout();
            var oldCompletion = store.History.Last();
            var restore = FindButtons(content).FirstOrDefault(b => Convert.ToString(b.Content) == "恢复未完成");
            if (restore == null) throw new Exception("Missing history restore action");
            restore.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == yesterday.Id), DateTime.Now)) throw new Exception("History undo failed");
            store.SetCompleted(yesterday.Id, true, DateTime.Now);
            RestoreFromHistory(oldCompletion, DateTime.Now); UpdateLayout();
            if (!TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == yesterday.Id), DateTime.Now))
                throw new Exception("An old history entry reversed a newer completion.");
            if (FindButtons(content).Count(b => Convert.ToString(b.Content) == "恢复未完成") != 2)
                throw new Exception("Only the effective completions of the daily and monthly tasks should be actionable.");
            store.SetCompleted(yesterday.Id, false, DateTime.Now);
            BuildTasks(); settings.PauseOnHover = false; settings.AutoRotate = true; Keyboard.Focus(null); keyboardPauseUntil = 0; wasPaused = false;
            nextRotation = monotonic.Elapsed.TotalMilliseconds - 1; Tick(); if (scope != "month") throw new Exception("Timed tab rotation failed");
            dialogOpen = true; contextMenuOpen = false;
            nextRotation = monotonic.Elapsed.TotalMilliseconds - 1; Tick(); if (scope != "month") throw new Exception("Rotation interrupted a modal edit");
            dialogOpen = false; wasPaused = false;
            settings.AutoRotate = false; settings.PauseOnHover = true;
            // Compact mode must keep drafts while permitting rotation over a noninteractive list.
            scope = "day"; BuildTasks(); entry.Text = "尚未提交的草稿";
            double previousWidth = Width, previousHeight = Height, previousOpacity = settings.BackgroundOpacity, previousFont = settings.FontSize;
            settings.WindowWidth = 260; settings.WindowHeight = 220; settings.FontSize = 10; settings.BackgroundOpacity = 0.1;
            Width = 260; Height = 220; ApplyAppearance(); BuildTasks(); UpdateLayout();
            CapturePreview(imagePath + ".small.png");
            if (taskScroll.ActualHeight < 20 || Width != 260 || Height != 220) throw new Exception("Compact laptop layout leaves no task viewport: " + taskScroll.ActualHeight);
            settings.FontSize = 20; ApplyAppearance(); BuildTasks(); UpdateLayout(); if (taskScroll.ActualHeight < 20) throw new Exception("Large text at minimum dimensions leaves no viewport");
            settings.FontSize = 10; ApplyAppearance(); BuildTasks();
            settings.AutoRotate = true; SetPinned(true); UpdateLayout();
            if (!pinned || !pinOverlay.IsActive || !pinOverlay.IsOwnerClickThrough || entry != null || titleBar.Visibility != Visibility.Collapsed || shell.IsHitTestVisible) throw new Exception("Pin mode did not become display-only/click-through");
            if (RotationPaused()) throw new Exception("Pin mode incorrectly paused for saved draft or hover");
            nextRotation = monotonic.Elapsed.TotalMilliseconds - 1; wasPaused = false; Tick(); if (scope != "month") throw new Exception("Pin mode rotation failed");
            CapturePreview(imagePath + ".pinned.png");
            var pinnedButtonPosition = compactPin.PointToScreen(new Point(0, 0));
            SetPinned(false); UpdateLayout(); if (pinOverlay.IsActive || pinOverlay.IsOwnerClickThrough) throw new Exception("Pin mode styles were not restored");
            if ((normalPin.PointToScreen(new Point(0, 0)) - pinnedButtonPosition).Length > 1) throw new Exception("Pin button moved when restoring editing");
            normalPin.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (pinned || !IsVisible) throw new Exception("Repeated unpin click changed mode or hid the window");
            SelectScope("day"); if (entry.Text != "尚未提交的草稿") throw new Exception("Pin mode lost an unsaved draft");
            entry.Clear(); BuildSettings(); SetPinned(true); SetPinned(false); if (view != "settings") throw new Exception("Pin restore lost settings view");
            pinInputBlockedUntil = 0; normalPin.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!pinned) throw new Exception("Pin button did not re-enable after debounce");
            SetPinned(false);
            settings.WindowWidth = previousWidth; settings.WindowHeight = previousHeight; Width = previousWidth; Height = previousHeight; settings.FontSize = previousFont; settings.BackgroundOpacity = previousOpacity; ApplyAppearance();
            settings.AutoRotate = false; scope = "month"; BuildTasks();
            RunPagingSmokeTest();
            RunAppearanceOrderSmokeTest(imagePath);
            CreateTray(); if (!tray.Visible) throw new Exception("Tray icon was not created");
            RunBackgroundPaletteSmokeTest(imagePath);
            RunFeatureSmokeTest(imagePath);
            RunTransparencySmokeTest(imagePath);
            RunWorkflowSmokeTest(imagePath);
            entry.Text = "托盘恢复前的草稿";
            OpenSettings(); NotifyBriefly("局部提示");
            HideToTray(); if (IsVisible) throw new Exception("Hide to tray failed");
            InvokeTrayForTest("显示待办");
            if (!IsVisible || view != "tasks" || entry.Text != "托盘恢复前的草稿" || noticeLabel.Text.Contains("局部提示"))
                throw new Exception("A08: tray did not return to the list and draft or left a stale settings hint.");
            dialogOpen = true;
            try
            {
                InvokeTrayForTest("设置");
                if (view != "tasks" || !FocusOpenDialog()) throw new Exception("An open dialog did not block tray navigation.");
            }
            finally { dialogOpen = false; }
            entry.Clear(); Left = -10000; Top = -10000;
            BuildSettings(); BuildTasks(); Notify(""); UpdateLayout();
            if (!Directory.GetFiles(Compat.Combine(store.DataDirectory, "logs"), "*.log", SearchOption.AllDirectories).Any()) throw new Exception("No log files");
            CapturePreview(imagePath);
            SettingsStore.Save(store.DataDirectory, settings);
            var loadedSettings = SettingsStore.Load(store.DataDirectory);
            if (loadedSettings.RotationSeconds != settings.RotationSeconds || loadedSettings.BackgroundOpacity != settings.BackgroundOpacity || !String.IsNullOrEmpty(SettingsStore.Warning)) throw new Exception("Settings roundtrip failed: " + SettingsStore.Warning);
        }
        void RunPagingSmokeTest()
        {
            double oldHeight = Height, oldWidth = Width; string oldScope = scope;
            bool oldRotate = settings.AutoRotate, oldPage = settings.AutoPage;
            settings.AutoRotate = true; settings.AutoPage = true;
            Width = 260; Height = 220; scope = "year"; BuildTasks();
            for (int i = 0; i < 12; i++) store.Add("year", "分页测试 " + i + "：在小窗口完整阅读任务内容", DateTime.Now);
            store.Add("year", new string('长', 120), DateTime.Now);
            BuildTasks(); SetPinned(true); UpdateLayout(); ConfigurePinnedPages();
            if (pageOffsets.Count < 3) throw new Exception("Long pinned list did not paginate");
            double position = -1;
            for (int page = 1; page < pageOffsets.Count; page++)
            {
                nextRotation = nextPageAt = -1; Tick(); UpdateLayout();
                if (scope != "year" || pinnedPage != page || taskScroll.VerticalOffset <= position) throw new Exception("Tab rotated before all pages were shown");
                position = taskScroll.VerticalOffset;
            }
            if (Math.Abs(taskScroll.VerticalOffset - taskScroll.ScrollableHeight) > 1) throw new Exception("Last page did not reveal end of list");
            nextRotation = nextPageAt = -1; Tick(); if (scope != "day") throw new Exception("Completed long list did not rotate to next tab");
            SelectScope("year"); UpdateLayout(); ConfigurePinnedPages();
            ScrollPinnedPage(-60); if (pinnedPage != 0) throw new Exception("High resolution wheel moved a whole page too soon");
            ScrollPinnedPage(-60); if (pinnedPage != 1) throw new Exception("Pin wheel did not move to next page");
            nextRotation = nextPageAt = -1; Tick(); if (scope != "year" || pinnedPage != 1) throw new Exception("Manual browsing did not pause rotation");
            ScrollPinnedPage(120); if (pinnedPage != 0) throw new Exception("Pin wheel did not move to previous page");
            ScrollPinnedPage(120); if (pinnedPage != 0) throw new Exception("Wheel wrapped before first page");
            manualPagingUntil = 0; settings.AutoRotate = false; ShowPinnedPage(pageOffsets.Count - 1); nextPageAt = -1; Tick();
            if (scope != "year" || pinnedPage != 0) throw new Exception("Page loop ignored disabled tab rotation");
            settings.AutoPage = false; nextPageAt = -1; Tick(); if (pinnedPage != 0) throw new Exception("Disabled automatic paging still advanced");
            SetPinned(false); Height = oldHeight; Width = oldWidth; scope = oldScope; settings.AutoRotate = oldRotate; settings.AutoPage = oldPage; BuildTasks();
        }
        void CapturePreview(string imagePath)
        {
            UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(this); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var stream = File.Create(imagePath)) encoder.Save(stream);
        }
        void RunAppearanceOrderSmokeTest(string imagePath)
        {
            string previousBackground = settings.BackgroundColor, previousText = settings.FontColor;
            double previousWidth = Width, previousHeight = Height;
            scope = "month"; BuildTasks(); entry.Text = "换色与排序时保留的草稿";
            var before = store.Tasks.Where(t => t.Scope == scope).ToList();
            var last = before.Last(); bool complete = TodoStore.IsCompleted(last, DateTime.Now);
            MoveTaskBy(last.Id, -1);
            if (store.Tasks.Where(t => t.Scope == scope).Select(t => t.Id).ElementAt(before.Count - 2) != last.Id || TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == last.Id), DateTime.Now) != complete || entry.Text != "换色与排序时保留的草稿") throw new Exception("Reorder UI lost state or did not move task");
            // Drive the actual context-menu command, not just the storage API.
            UpdateLayout();
            var taskLabel = FindVisual<TextBlock>(taskStack).First(t => t.Text == last.Title);
            var down = taskLabel.ContextMenu.Items.OfType<MenuItem>().Single(m => Convert.ToString(m.Header) == "下移一项");
            down.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if (store.Tasks.Where(t => t.Scope == scope).Last().Id != last.Id) throw new Exception("Context menu order action failed");
            settings.BackgroundColor = "#20252B"; settings.FontColor = "#F1F4F8"; RebuildTheme(); UpdateLayout();
            if (entry.Text != "换色与排序时保留的草稿" || ((SolidColorBrush)ink).Color != ParseColor("#F1F4F8") || ((SolidColorBrush)entry.Background).Color == Colors.White || ((SolidColorBrush)surface.Background).Color.A != (byte)(settings.BackgroundOpacity * 255)) throw new Exception("Custom palette lost draft/opacity or has unreadable input");
            CapturePreview(imagePath + ".dark.png");
            ShowSettingsPage("appearance"); UpdateLayout();
            var hex = FindVisual<TextBox>(content).Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == "背景颜色色值"); hex.Text = "#37474F";
            FindButtons(content).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "应用背景颜色").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (settings.BackgroundColor != "#37474F" || view != "settings") throw new Exception("Background hex UI did not apply");
            UpdateLayout(); hex = FindVisual<TextBox>(content).Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == "背景颜色色值"); hex.Text = "invalid";
            FindButtons(content).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "应用背景颜色").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (settings.BackgroundColor != "#37474F") throw new Exception("Invalid color was applied");
            Width = 340; Height = 300; FinishResize();
            if (settings.WindowWidth != 340 || settings.WindowHeight != 300 || !edgeResizer.Enabled) throw new Exception("Resize did not save dimensions");
            SettingsStore.Save(store.DataDirectory, settings);
            var saved = SettingsStore.Load(store.DataDirectory);
            if (saved.WindowWidth != 340 || saved.WindowHeight != 300 || saved.BackgroundColor != "#37474F" || saved.FontColor != "#F1F4F8") throw new Exception("Custom appearance did not survive reload");
            SetPinned(true); if (edgeResizer.Enabled || edgeResizer.Layer.IsHitTestVisible) throw new Exception("Fixed mode left resize borders active");
            SetPinned(false); if (!edgeResizer.Enabled) throw new Exception("Resize borders did not return after unpin");
            settings.BackgroundColor = previousBackground; settings.FontColor = previousText; Width = previousWidth; Height = previousHeight;
            settings.WindowWidth = previousWidth; settings.WindowHeight = previousHeight; RebuildTheme(); BuildTasks();
            if (entry.Text != "换色与排序时保留的草稿") throw new Exception("Theme/settings rebuild lost draft"); entry.Clear();
        }
        static IEnumerable<T> FindVisual<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i); var match = child as T;
                if (match != null) yield return match;
                foreach (var nested in FindVisual<T>(child)) yield return nested;
            }
        }
        static string SettingsSnapshot(UserSettings value)
        {
            using (var stream = new MemoryStream())
            {
                new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(UserSettings)).WriteObject(stream, value);
                return System.Text.Encoding.UTF8.GetString(stream.ToArray());
            }
        }
        void InvokeTrayForTest(string title)
        {
            tray.ContextMenuStrip.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.Text == title).PerformClick();
            var frame = new DispatcherFrame(); Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame);
        }
        void RunBackgroundPaletteSmokeTest(string imagePath)
        {
            string originalBg = settings.BackgroundColor, originalFg = settings.FontColor;
            string originalImage = settings.BackgroundImage, originalLayout = settings.ImageLayout;
            double originalImageOpacity = settings.ImageOpacity; int[] originalPalette = (int[])settings.CustomColors.Clone();
            byte[] pixels = new byte[120 * 80 * 4];
            for (int y = 0; y < 80; y++) for (int x = 0; x < 120; x++)
            {
                int i = (y * 120 + x) * 4; pixels[i] = (byte)(160 + x / 2); pixels[i + 1] = (byte)(160 + y); pixels[i + 2] = (byte)(240 - x); pixels[i + 3] = 255;
            }
            string source = Path.Combine(store.DataDirectory, "test-background.png");
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(120, 80, 96, 96, PixelFormats.Bgra32, null, pixels, 480)));
            using (var stream = File.Create(source)) encoder.Save(stream);
            BuildTasks(); entry.Text = "图片和配色重置时保留草稿"; ImportBackground(source); File.Delete(source);
            string imported = settings.BackgroundImage;
            if (backgroundBitmap == null || !(surface.Background is DrawingBrush) || entry.Text != "图片和配色重置时保留草稿") throw new Exception("Background import lost image/draft");
            Notify(""); CapturePreview(imagePath + ".image.png");
            foreach (string mode in new[] { "fill", "fit", "stretch" })
            {
                settings.ImageLayout = mode; ApplyAppearance();
                var drawings = ((DrawingBrush)surface.Background).Drawing as DrawingGroup;
                var brush = ((GeometryDrawing)drawings.Children[1]).Brush as ImageBrush;
                if (brush.Stretch != (mode == "fill" ? Stretch.UniformToFill : mode == "fit" ? Stretch.Uniform : Stretch.Fill)) throw new Exception("Wrong image stretch mode");
            }
            settings.CustomColors[0] = 0x563412; settings.ImageOpacity = 0.42;
            settings.BackgroundColor = "#FFFFFF"; settings.FontColor = "#FFFFFF"; RebuildTheme();
            SettingsStore.Save(store.DataDirectory, settings);
            var expected = SettingsStore.Load(store.DataDirectory); expected.BackgroundColor = UserSettings.DefaultBackgroundColor; expected.FontColor = UserSettings.DefaultFontColor;
            InvokeTrayForTest("恢复默认配色");
            if (SettingsSnapshot(settings) != SettingsSnapshot(expected) || entry.Text != "图片和配色重置时保留草稿") throw new Exception("Tray palette reset changed other settings or draft");
            SetPinned(true); settings.BackgroundColor = "#101010"; settings.FontColor = "#101010"; RebuildTheme();
            InvokeTrayForTest("恢复默认配色");
            if (!pinned || !pinOverlay.IsActive || !pinOverlay.IsOwnerClickThrough || edgeResizer.Enabled || settings.CustomColors[0] != 0x563412 || settings.BackgroundImage != imported) throw new Exception("Pinned tray reset damaged fixed mode/palette/image");
            InvokeTrayForTest("移除背景图片");
            if (!pinned || backgroundBitmap != null || settings.BackgroundImage != "" || !(surface.Background is SolidColorBrush)) throw new Exception("Tray image removal failed");
            SetPinned(false);
            settings.BackgroundImage = "bg-" + new string('f', 64) + ".png"; RebuildTheme();
            if (backgroundBitmap != null || String.IsNullOrEmpty(backgroundWarning) || !(surface.Background is SolidColorBrush)) throw new Exception("Missing image did not fall back to solid background");
            settings.BackgroundImage = imported; loadedBackgroundAsset = null; RebuildTheme();
            if (backgroundBitmap == null) throw new Exception("Saved image did not reload without original");
            SettingsStore.Save(store.DataDirectory, settings); store.CreateBackup();
            if (!Directory.GetFiles(Path.Combine(store.DataDirectory, "backups"), imported, SearchOption.AllDirectories).Any()) throw new Exception("Backup omitted background image");
            settings.BackgroundColor = originalBg; settings.FontColor = originalFg; settings.BackgroundImage = originalImage; settings.ImageLayout = originalLayout; settings.ImageOpacity = originalImageOpacity; settings.CustomColors = originalPalette;
            RebuildTheme(); if (entry.Text != "图片和配色重置时保留草稿") throw new Exception("Image edits lost draft"); entry.Clear();
        }
        static IEnumerable<Button> FindButtons(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i); var button = child as Button;
                if (button != null) yield return button;
                foreach (var nested in FindButtons(child)) yield return nested;
            }
        }
    }
}
