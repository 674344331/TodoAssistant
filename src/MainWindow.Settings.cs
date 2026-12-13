using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;

namespace DeskTodo
{
    public sealed partial class MainWindow
    {
        string settingsPage = "home";
        double settingsHomeOffset;
        Button cancelDockButton;
        static readonly string AppVersion = FormatAppVersion(typeof(MainWindow).Assembly.GetName().Version);
        static string FormatAppVersion(Version version)
        {
            int fields = version.Revision > 0 ? 4 : version.Build > 0 ? 3 : 2;
            return "v" + version.ToString(fields);
        }
        static readonly string[] SectionKeys = { "appearance", "window", "dock", "rotation", "reminders", "data", "about" };
        static readonly string[] SectionNames = { "外观与背景", "窗口", "边缘吸附", "轮播与动画", "定点提醒", "启动与数据", "关于" };
        // Small stroke icons also render on Windows 7 without an icon font.
        static readonly string[] SectionIcons = {
            "M 9,1 A 8,8 0 1 0 9,17 C 12,17 8,11 13,11 C 19,11 18,1 9,1 M 4,9 L 5,9 M 6,5 L 7,5 M 11,4 L 12,4 M 14,7 L 15,7",
            "M 1,2 L 17,2 17,16 1,16 Z M 1,6 L 17,6 M 4,4 L 5,4",
            "M 2,1 L 2,17 M 7,4 L 17,4 17,14 7,14 Z M 5,7 L 3,9 5,11",
            "M 2,7 C 4,0 13,0 16,6 L 16,2 M 16,6 L 12,6 M 16,11 C 14,18 5,18 2,12 L 2,16 M 2,12 L 6,12",
            "M 3,13 L 5,10 5,7 C 5,1 13,1 13,7 L 13,10 15,13 Z M 7,15 C 7,18 11,18 11,15 M 9,1 L 9,2",
            "M 1,5 L 1,15 17,15 17,5 9,5 7,2 1,2 Z M 1,8 L 17,8",
            "M 9,1 A 8,8 0 1 0 9,17 A 8,8 0 1 0 9,1 M 9,5 L 9,5.3 M 8,8 L 9,8 9,13 M 7.7,13 L 10.3,13"
        };

        void OpenSettings()
        {
            settingsPage = "home"; settingsHomeOffset = 0;
            RenderSettings(0);
        }

        void BackFromSettings()
        {
            if (settingsPage == "home") { BuildTasks(); return; }
            settingsPage = "home"; RenderSettings(settingsHomeOffset);
            PlayTransition(settingsScroll, false, -1);
        }

        void ShowSettingsPage(string page)
        {
            if (view == "settings" && settingsPage == "home" && settingsScroll != null)
                settingsHomeOffset = settingsScroll.VerticalOffset;
            settingsPage = page; RenderSettings(0);
            PlayTransition(settingsScroll, false, 1);
        }

        // Called when restoring from pin/history or rebuilding the palette, size
        // or display. A refresh should never push the user back to the menu.
        void BuildSettings()
        {
            RenderSettings(settingsScroll == null ? 0 : settingsScroll.VerticalOffset);
        }

        void RenderSettings(double offset)
        {
            if (noticeUntil > 0) Notify("");
            CaptureDraft(); view = "settings"; cancelDockButton = null;
            var outer = new DockPanel();
            var heading = new DockPanel { Margin = new Thickness(2, 0, 2, 7), MinHeight = 30 };
            int index = Array.IndexOf(SectionKeys, settingsPage);
            if (index >= 0)
            {
                var back = Btn("返回设置", BackFromSettings); back.Tag = "settings:back";
                DockPanel.SetDock(back, Dock.Right); heading.Children.Add(back);
            }
            var label = Text(index < 0 ? "设置" : SectionNames[index], 16, ink);
            label.FontWeight = FontWeights.SemiBold; heading.Children.Add(label);
            DockPanel.SetDock(heading, Dock.Top); outer.Children.Add(heading);
            var stack = new StackPanel { Margin = new Thickness(1, 0, 4, 4) };
            switch (settingsPage)
            {
                case "appearance": AppearanceSettings(stack); break;
                case "window": WindowSettings(stack); break;
                case "dock": DockSettings(stack); break;
                case "rotation": RotationSettings(stack); break;
                case "reminders":
                    var reminders = SettingsGroup(stack, null);
                    reminders.Children.Add(new ReminderTimeEditor(this, settings, QueueSave, CloseReminderBubble, TestReminder));
                    break;
                case "data": DataSettings(stack); break;
                case "about": AboutSettings(stack); break;
                default: SettingsHome(stack); break;
            }
            settingsScroll = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            outer.Children.Add(settingsScroll); content.Content = outer; UpdateTabs(); ResetRotation();
            if (offset > 0) { UpdateLayout(); settingsScroll.ScrollToVerticalOffset(offset); }
        }

        StackPanel SettingsGroup(StackPanel parent, string heading, bool menu = false)
        {
            var body = new StackPanel();
            var fill = new SolidColorBrush(((SolidColorBrush)inputBackground).Color) { Opacity = 0.89 };
            var border = new Border { Background = fill, BorderBrush = divider, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = menu ? new Thickness(3) : new Thickness(10, 8, 10, 10),
                Margin = new Thickness(0, 0, 0, 9), Child = body };
            parent.Children.Add(border);
            if (!String.IsNullOrEmpty(heading))
            {
                var text = Text(heading, 13, ink); text.FontWeight = FontWeights.SemiBold;
                text.Margin = new Thickness(0, 0, 0, 5); body.Children.Add(text);
            }
            return body;
        }

        void SettingsHome(StackPanel stack)
        {
            string dock = !settings.DockEnabled ? "关闭" : settings.DockSnapPercent + "%";
            string reminder = !settings.ReminderEnabled ? "关闭" : settings.ReminderMode == "hourly" ? "每整点" : "指定时刻";
            string[] status = { "字号 " + (int)settings.FontSize, (int)Width + " × " + (int)Height, dock,
                settings.AutoRotate ? settings.RotationSeconds + " 秒" : "手动切换", reminder, settings.Startup ? "开机启动" : "手动启动", AppVersion };
            StackPanel group = null;
            for (int i = 0; i < SectionKeys.Length; i++)
            {
                if (i % 3 == 0) group = SettingsGroup(stack, null, true);
                else group.Children.Add(new Border { Height = 1, Background = divider, Margin = new Thickness(42, 0, 8, 0) });
                group.Children.Add(SettingsLink(i, status[i]));
            }
            var shortcuts = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 1, 0, 1) };
            shortcuts.Children.Add(Btn("历史记录", delegate { historyPage = 0; BuildHistory(); }));
            shortcuts.Children.Add(Btn("收起到托盘", HideToTray)); stack.Children.Add(shortcuts);
            var quit = Btn("退出程序", ExitApp); quit.Foreground = danger; quit.Background = Brushes.Transparent;
            quit.HorizontalAlignment = HorizontalAlignment.Center; quit.Margin = new Thickness(2, 7, 2, 1); stack.Children.Add(quit);
        }

        Button SettingsLink(int index, string summary)
        {
            string key = SectionKeys[index], title = SectionNames[index];
            var button = new Button { Tag = "settings:" + key, Cursor = Cursors.Hand, MinHeight = 46, Foreground = ink };
            var template = new ControlTemplate(typeof(Button));
            var plate = new FrameworkElementFactory(typeof(Border), "plate");
            plate.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            plate.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            plate.SetValue(Border.PaddingProperty, new Thickness(7, 6, 7, 6));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            plate.AppendChild(presenter); template.VisualTree = plate;
            foreach (var property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty, Button.IsPressedProperty })
            {
                var highlight = new Trigger { Property = property, Value = true };
                highlight.Setters.Add(new Setter(Border.BackgroundProperty, property == Button.IsPressedProperty ? divider : green, "plate"));
                template.Triggers.Add(highlight);
            }
            button.Template = template;
            var row = new DockPanel();
            var icon = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Background = green,
                Margin = new Thickness(0, 0, 8, 0), Child = SettingsGlyph(SectionIcons[index], 16, 16, ink) };
            DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
            var name = Text(title, 13, ink); name.FontWeight = FontWeights.SemiBold; name.Margin = new Thickness(0, 0, 4, 0);
            DockPanel.SetDock(name, Dock.Left); row.Children.Add(name);
            var chevron = SettingsGlyph("M 1,1 L 6,6 1,11", 6, 10, muted);
            chevron.Margin = new Thickness(7, 0, 2, 0); DockPanel.SetDock(chevron, Dock.Right); row.Children.Add(chevron);
            var state = Text(summary, 11, muted); state.TextWrapping = TextWrapping.NoWrap; state.TextTrimming = TextTrimming.CharacterEllipsis;
            state.TextAlignment = TextAlignment.Right; row.Children.Add(state);
            button.Content = row; AutomationProperties.SetName(button, title + "，" + summary);
            button.Click += delegate { ShowSettingsPage(key); }; return button;
        }

        static FrameworkElement SettingsGlyph(string data, double width, double height, Brush stroke)
        {
            return new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Width = width, Height = height,
                Stroke = stroke, StrokeThickness = 1.35, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        }

        void AppearanceSettings(StackPanel root)
        {
            var colors = SettingsGroup(root, "配色");
            AddColorPicker(colors, "背景颜色", settings.BackgroundColor, delegate(string v) { settings.BackgroundColor = v; RebuildTheme(); });
            AddColorPicker(colors, "字体颜色", settings.FontColor, delegate(string v) { settings.FontColor = v; RebuildTheme(); });
            colors.Children.Add(Btn("恢复默认配色", RestoreDefaultColors));
            AddSlider(colors, "背景不透明度", settings.BackgroundOpacity * 100, 10, 100, delegate(double v) { settings.BackgroundOpacity = v / 100; ApplyAppearance(); QueueSave(); }, "%");
            AddSlider(colors, "字号", settings.FontSize, 10, 20, delegate(double v) { settings.FontSize = v; FontSize = v; QueueSave(); }, "");
            AddBackgroundSettings(SettingsGroup(root, null));
        }

        void WindowSettings(StackPanel root)
        {
            var stack = SettingsGroup(root, "位置");
            stack.Children.Add(Option("始终置顶", settings.AlwaysOnTop, delegate(bool b) { settings.AlwaysOnTop = b; Topmost = b; QueueSave(); }));
            stack.Children.Add(Option("锁定窗口位置", settings.LockPosition, delegate(bool b) { settings.LockPosition = b; QueueSave(); }));
            stack = SettingsGroup(root, "尺寸");
            Rect area = WorkingArea();
            AddSlider(stack, "宽度", Width, Math.Min(260, area.Width), Math.Min(900, area.Width), delegate(double v) { settings.WindowWidth = v; Width = v; ClampToScreen(); QueueSave(); }, "");
            AddSlider(stack, "高度", Height, Math.Min(220, area.Height), Math.Min(1000, area.Height), delegate(double v) { settings.WindowHeight = v; Height = v; ClampToScreen(); QueueSave(); }, "");
        }

        void DockSettings(StackPanel root)
        {
            var stack = SettingsGroup(root, null);
            stack.Children.Add(Option("启用边缘吸附", settings.DockEnabled, delegate(bool value)
            {
                settings.DockEnabled = value; ApplyDockPreferences();
            }));
            var sides = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            var left = Option("左侧", settings.DockLeft, delegate(bool b) { });
            var top = Option("上侧", settings.DockTop, delegate(bool b) { });
            var right = Option("右侧", settings.DockRight, delegate(bool b) { });
            foreach (CheckBox box in new[] { left, top, right })
            {
                var current = box;
                current.Click += delegate
                {
                    if (left.IsChecked != true && top.IsChecked != true && right.IsChecked != true)
                    { current.IsChecked = true; NotifyBriefly("请至少选择一侧。"); return; }
                    if (noticeUntil > 0) Notify("");
                    settings.DockLeft = left.IsChecked == true; settings.DockTop = top.IsChecked == true;
                    settings.DockRight = right.IsChecked == true; ApplyDockPreferences();
                };
                sides.Children.Add(current);
            }
            stack.Children.Add(sides);
            var hint = Text("", 11, muted);
            Action updateDistance = delegate
            {
                var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);
                var area = screen.WorkingArea;
                double fraction = settings.DockSnapPercent / 100.0;
                hint.Text = settings.DockSnapPercent == 0 ? "贴边或越界时吸附"
                    : "左右约 " + Math.Round(area.Width * fraction) + " 像素 · 顶部约 " + Math.Round(area.Height * fraction) + " 像素";
            };
            AddSlider(stack, "吸附距离", settings.DockSnapPercent, 0, 20, delegate(double v)
            {
                settings.DockSnapPercent = (int)v; ApplyDockPreferences(); updateDistance();
            }, "%");
            updateDistance(); stack.Children.Add(hint);
            EventHandler locationChanged = delegate { updateDistance(); };
            hint.Loaded += delegate { LocationChanged -= locationChanged; LocationChanged += locationChanged; updateDistance(); };
            hint.Unloaded += delegate { LocationChanged -= locationChanged; };
            var timing = SettingsGroup(root, "收起与展开");
            AddSlider(timing, "悬停展开延迟", settings.DockOpenDelay, 0, 2000, delegate(double v) { settings.DockOpenDelay = (int)v; ApplyDockPreferences(); }, " 毫秒");
            AddSlider(timing, "离开收起延迟", settings.DockCloseDelay, 200, 10000, delegate(double v) { settings.DockCloseDelay = (int)v; ApplyDockPreferences(); }, " 毫秒");
            AddSlider(timing, "边签厚度", settings.DockHandleSize, 4, 16, delegate(double v) { settings.DockHandleSize = (int)v; ApplyDockPreferences(); }, "");
            cancelDockButton = Btn("解除当前吸附", delegate { if (edgeDock != null) edgeDock.CancelDock(); Reveal(); });
            cancelDockButton.IsEnabled = edgeDock != null && edgeDock.IsDocked; root.Children.Add(cancelDockButton);
        }

        void RotationSettings(StackPanel root)
        {
            var stack = SettingsGroup(root, null);
            stack.Children.Add(Option("启用过渡动画", settings.AnimationsEnabled, delegate(bool b) { settings.AnimationsEnabled = b; ApplyDockPreferences(); }));
            var rotation = SettingsGroup(root, "清单轮播");
            rotation.Children.Add(Option("自动切换分类", settings.AutoRotate, delegate(bool b) { settings.AutoRotate = b; ResetRotation(); QueueSave(); }));
            rotation.Children.Add(Option("鼠标悬停时暂停", settings.PauseOnHover, delegate(bool b) { settings.PauseOnHover = b; QueueSave(); }));
            rotation.Children.Add(Text("切换间隔（3–3600 秒）", 12, muted));
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var interval = new TextBox { Text = settings.RotationSeconds.ToString(), Foreground = ink, Background = inputBackground,
                BorderBrush = outline, Padding = new Thickness(5), MaxLength = 4, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(interval, "切换间隔");
            Action apply = delegate
            {
                int seconds;
                if (!Int32.TryParse(interval.Text, out seconds) || seconds < 3 || seconds > 3600)
                { NotifyBriefly("请输入 3–3600 之间的整数秒数。"); interval.SelectAll(); interval.Focus(); return; }
                if (noticeUntil > 0) Notify("");
                if (settings.RotationSeconds == seconds) return;
                settings.RotationSeconds = seconds; ResetRotation(); QueueSave(); NotifyBriefly("切换间隔已设为 " + seconds + " 秒");
            };
            var button = Btn("应用", apply); DockPanel.SetDock(button, Dock.Right); row.Children.Add(button);
            row.Children.Add(interval); rotation.Children.Add(row);
            interval.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { apply(); e.Handled = true; } };
            var paging = SettingsGroup(root, "固定展示");
            paging.Children.Add(Option("长列表自动翻页", settings.AutoPage, delegate(bool b) { settings.AutoPage = b; QueueSave(); }));
            AddSlider(paging, "每页停留", settings.PageSeconds, 3, 60, delegate(double v) { settings.PageSeconds = (int)v; QueueSave(); }, " 秒");
        }

        void DataSettings(StackPanel root)
        {
            var startup = Option("开机自动启动", settings.Startup, delegate(bool b) { });
            startup.IsEnabled = !isolated;
            startup.Click += delegate
            {
                if (isolated) return;
                try { StartupManager.SetEnabled(startup.IsChecked == true); settings.Startup = startup.IsChecked == true; QueueSave(); }
                catch (Exception error) { startup.IsChecked = settings.Startup; Failure(error); }
            };
            SettingsGroup(root, null).Children.Add(startup);
            var data = SettingsGroup(root, "本地数据");
            data.Children.Add(Btn("打开数据目录", delegate { OpenPath(store.DataDirectory); }));
            data.Children.Add(Btn("立即备份", BackupNow));
            data.Children.Add(Btn("打开备份目录", delegate
            {
                string folder = Path.Combine(store.DataDirectory, "backups");
                if (Directory.Exists(folder)) OpenPath(folder);
                else NotifyBriefly("暂无备份，点“立即备份”创建。");
            }));
            data.Children.Add(Btn("查看当前周期日志", delegate
            {
                string path = Compat.Combine(store.DataDirectory, "logs", scope, TodoStore.Period(scope, DateTime.Now) + ".log");
                if (File.Exists(path)) OpenPath(path); else NotifyBriefly("暂无本期日志。");
            }));
        }

        void BackupNow()
        {
            try
            {
                // QueueSave is delayed. SaveSettings catches errors, so flush directly
                // here and never snapshot stale preferences after a failed write.
                SettingsStore.Save(store.DataDirectory, settings);
                saveTimer.Stop();
                store.CreateBackup();
                NotifyBriefly("备份完成，点“打开备份目录”查看。");
            }
            catch (Exception error)
            {
                Notify("备份失败，请检查空间和权限后重试。" + error.Message);
            }
        }

        void AboutSettings(StackPanel root)
        {
            var identity = SettingsGroup(root, null);
            var row = new DockPanel { Margin = new Thickness(2, 2, 2, 2) };
            var logo = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(11),
                Background = green, Margin = new Thickness(0, 0, 12, 0),
                Child = SettingsGlyph("M 4,9 L 8,13 16,4 M 15,10 L 15,14 Q 15,16 13,16 L 4,16 Q 2,16 2,14 L 2,4 Q 2,2 4,2 L 11,2", 21, 21, ink) };
            DockPanel.SetDock(logo, Dock.Left); row.Children.Add(logo);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Text(Title, 16, ink); name.FontWeight = FontWeights.SemiBold;
            var version = Text("当前版本  " + AppVersion, 12, muted);
            version.Margin = new Thickness(0, 3, 0, 0);
            AutomationProperties.SetName(version, "当前版本 " + AppVersion);
            names.Children.Add(name); names.Children.Add(version); row.Children.Add(names);
            identity.Children.Add(row);
        }

        void RunSettingsNavigationSmokeTest(string imagePath)
        {
            if (!smoke || !isolated) throw new InvalidOperationException("Settings checks require isolated data.");
            double oldWidth = Width, oldHeight = Height, oldFont = FontSize;
            bool oldAnimations = settings.AnimationsEnabled;
            string before = SettingsSnapshot(settings);
            string previousNotice = noticeLabel.Text;
            Action<string> click = delegate(string key)
            {
                Button button = FindButtons(content).Single(b => Convert.ToString(b.Tag) == "settings:" + key);
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); UpdateLayout();
            };
            try
            {
                settings.AnimationsEnabled = false;
                Notify(""); Width = 400; Height = 560;
                OpenSettings(); UpdateLayout();
                if (FindButtons(content).Count(b => Convert.ToString(b.Tag).StartsWith("settings:")) != SectionKeys.Length
                    || FindVisual<Slider>(content).Any() || FindVisual<ComboBox>(content).Any())
                    throw new Exception("Settings landing page is missing a group or contains nested editors.");
                CapturePreview(imagePath + ".settings.png");
                click("about");
                string version = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location).ProductVersion;
                if (settingsPage != "about" || !FindVisual<TextBlock>(content).Any(t => t.Text == Title)
                    || !FindVisual<TextBlock>(content).Any(t => t.Text == "当前版本  v" + version))
                    throw new Exception("About page must show the running application's name and version.");
                CapturePreview(imagePath + ".about.png");
                click("back");
                click("dock");
                if (!FindVisual<Slider>(content).Any(s => s.Maximum == 20 && s.Minimum == 0 && s.Value == settings.DockSnapPercent))
                    throw new Exception("Dock distance control is missing or invalid.");
                CapturePreview(imagePath + ".dock-settings.png");
                click("back"); click("reminders"); CapturePreview(imagePath + ".reminder-settings.png");
                click("back");
                Width = 260; Height = 220; FontSize = 20; UpdateLayout();
                settingsScroll.ScrollToBottom(); UpdateLayout();
                double homeOffset = settingsScroll.VerticalOffset;
                if (homeOffset <= 0) throw new Exception("Compact settings menu cannot scroll.");
                foreach (string key in SectionKeys)
                {
                    click(key);
                    if (settingsPage != key || settingsScroll.ActualHeight < 60 || settingsScroll.ExtentWidth > settingsScroll.ViewportWidth + 1)
                        throw new Exception("Unusable compact settings category: " + key);
                    if (key == "data" && FindVisual<CheckBox>(content).Any(c => c.IsEnabled))
                        throw new Exception("Startup control enabled in isolated settings.");
                    if (key == "about")
                    {
                        var displayVersion = FindVisual<TextBlock>(content).Single(t => t.Text.Contains("当前版本"));
                        if (displayVersion.ActualWidth < 100 || displayVersion.TranslatePoint(new Point(0, displayVersion.ActualHeight), settingsScroll).Y > settingsScroll.ActualHeight + 1)
                            throw new Exception("About page hides the version in a compact window.");
                        CapturePreview(imagePath + ".about-small.png");
                    }
                    if (key == "appearance")
                    {
                        var hex = FindVisual<TextBox>(content).Single(t => AutomationProperties.GetName(t) == "背景颜色色值");
                        if (hex.ActualWidth < 62) throw new Exception("Color value is clipped in a compact settings window.");
                    }
                    if (key == "reminders")
                    {
                        if (FindVisual<ReminderTimeEditor>(content).Count() != 1) throw new Exception("Reminder page did not load.");
                        CapturePreview(imagePath + ".settings-small.png");
                    }
                    settingsScroll.ScrollToBottom(); UpdateLayout();
                    double detailOffset = settingsScroll.VerticalOffset;
                    BuildSettings(); UpdateLayout();
                    if (Math.Abs(detailOffset - settingsScroll.VerticalOffset) > 1 || settingsPage != key)
                        throw new Exception("Rebuilding settings discarded the current category or position: " + key);
                    click("back");
                    if (settingsPage != "home" || Math.Abs(homeOffset - settingsScroll.VerticalOffset) > 1)
                        throw new Exception("Returning from a category lost the menu position.");
                }
                BackFromSettings();
                if (view != "tasks") throw new Exception("Settings back navigation did not reach the task list.");
            }
            finally
            {
                settings.AnimationsEnabled = oldAnimations; Width = oldWidth; Height = oldHeight; FontSize = oldFont;
                settingsPage = "home"; settingsHomeOffset = 0; BuildTasks(); Notify(previousNotice); UpdateLayout();
            }
            if (before != SettingsSnapshot(settings)) throw new Exception("Viewing settings changed saved preferences.");
            RunManualBackupSmokeTest(imagePath + ".settings.png");
        }

        void RunManualBackupSmokeTest(string sampleImage)
        {
            if (!smoke || !isolated) throw new InvalidOperationException("Backup checks require isolated data.");
            string root = Path.Combine(store.DataDirectory, "b-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string snapshots = Path.Combine(root, "backups");
            string restored = Path.Combine(root, "restore");
            using (var data = new TodoStore(root))
            {
                DateTime now = DateTime.Now;
                var first = data.Add("month", "核对账单", now);
                var second = data.Add("month", "整理照片", now);
                data.Move(second.Id, first.Id, false, now);
                data.SetCompleted(second.Id, true, now);
                string image = BackgroundImages.Import(root, sampleImage);
                var options = new UserSettings { Startup = false, AnimationsEnabled = false, AutoRotate = false,
                    ReminderEnabled = false, RotationSeconds = 29, BackgroundImage = image };
                SettingsStore.Save(root, options);
                var demo = new MainWindow(data, options, true, true) { ShowActivated = false, Opacity = 0 };
                try
                {
                    demo.Show(); demo.ShowSettingsPage("data"); demo.UpdateLayout();
                    var buttons = FindButtons(demo.content).ToList();
                    if (!buttons.Any(b => Convert.ToString(b.Content) == "打开备份目录"))
                        throw new Exception("The backup directory is not reachable from settings.");
                    var backup = buttons.Single(b => Convert.ToString(b.Content) == "立即备份");
                    var existing = Directory.GetDirectories(snapshots);
                    // Fail during the snapshot itself, after its staging folder exists.
                    string log = Directory.GetFiles(Path.Combine(root, "logs"), "*.log", SearchOption.AllDirectories).First();
                    using (File.Open(log, FileMode.Open, FileAccess.Read, FileShare.None))
                        backup.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    if (!demo.noticeLabel.Text.StartsWith("备份失败") || !existing.OrderBy(s => s).SequenceEqual(Directory.GetDirectories(snapshots).OrderBy(s => s)))
                        throw new Exception("A partial backup was published or left a staging directory.");
                    options.RotationSeconds = 37; demo.QueueSave();
                    // A blocked settings write must not create a snapshot of the old file.
                    using (File.Open(Path.Combine(root, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                        backup.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    if (!demo.noticeLabel.Text.StartsWith("备份失败") || Directory.GetDirectories(snapshots).Except(existing).Any())
                        throw new Exception("A failed settings flush was reported as a successful backup.");

                    if (!demo.saveTimer.IsEnabled) throw new Exception("Delayed save was lost after backup failed.");
                    backup.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    if (demo.saveTimer.IsEnabled || !demo.noticeLabel.Text.StartsWith("备份完成"))
                        throw new Exception("Retrying an immediate backup did not flush settings.");
                    string snapshot = Directory.GetDirectories(snapshots).Except(existing).Single();
                    data.Rename(first.Id, "备份后改名", now);
                    data.SetCompleted(second.Id, false, now);
                    options.RotationSeconds = 43; options.BackgroundImage = ""; SettingsStore.Save(root, options);
                    foreach (string file in Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories))
                    {
                        string target = Path.Combine(restored, file.Substring(snapshot.Length + 1));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(file, target);
                    }
                    var saved = SettingsStore.Load(restored);
                    if (saved.RotationSeconds != 37 || saved.BackgroundImage != image || BackgroundImages.Load(restored, image) == null)
                        throw new Exception("Restoring a manual backup lost the latest settings or image.");
                    using (var copy = new TodoStore(restored))
                    {
                        var items = copy.Tasks;
                        if (items.Count != 2 || items[0].Id != second.Id || !TodoStore.IsCompleted(items[0], now)
                            || items[1].Id != first.Id || items[1].Title != first.Title)
                            throw new Exception("Restored task order, titles or completion differ from the snapshot.");
                    }
                }
                finally { demo.Cleanup(); demo.Close(); }
            }
        }
    }
}
