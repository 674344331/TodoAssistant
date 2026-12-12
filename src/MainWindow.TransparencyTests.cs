using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskTodo
{
    public sealed partial class MainWindow
    {
        // Use an independent hidden window and test log. The desktop, user's
        // wallpaper, existing task titles and system settings are never read.
        void RunTransparencySmokeTest(string imagePath)
        {
            if (!smoke || !isolated) throw new InvalidOperationException("Transparency checks require an isolated test run.");
            using (var data = new TodoStore(Path.Combine(store.DataDirectory, "layers-" + Guid.NewGuid().ToString("N").Substring(0, 8))))
            {
                DateTime now = DateTime.Now;
                var first = data.Add("day", "确认周末行程", now);
                data.Add("day", "备份相机里的照片", now);
                var done = data.Add("day", "归还图书", now);
                data.Add("day", "预约下周体检", now);
                data.Add("month", "核对月度账单", now);
                data.Add("year", "整理年度相册", now);
                var options = new UserSettings
                {
                    WindowWidth = 400, WindowHeight = 340, BackgroundOpacity = 0.1, Startup = false,
                    AutoRotate = false, AutoPage = false, AnimationsEnabled = false, ReminderEnabled = false
                };
                var demo = new MainWindow(data, options, true, true) { ShowActivated = false, Opacity = 0 };
                demo.Loaded += delegate { demo.Left = demo.Top = -10000; };
                try
                {
                    demo.Show(); demo.UpdateLayout();
                    demo.VerifyTransparentList(imagePath, first, done);
                }
                finally { demo.Cleanup(); demo.Close(); }
            }
        }

        void VerifyTransparentList(string imagePath, TodoItem first, TodoItem done)
        {
            CheckLayers(first, null, null);
            CheckListTransitions();
            CheckLayers(first, null, null);
            CheckBox complete = checks[done.Id];
            complete.IsChecked = true;
            complete.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            entry.Text = "尚未提交的草稿";
            SelectScope("month"); CheckLayers(null, null, null);
            SelectScope("year"); CheckLayers(null, null, null);
            SelectScope("day"); UpdateLayout();
            if (entry.Text != "尚未提交的草稿" || !TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == done.Id), DateTime.Now))
                throw new Exception("Switching transparent tabs lost the draft or the completed item.");
            CheckLayers(first, done, null);
            entry.Clear();
            settings.BackgroundOpacity = 0.30; ApplyAppearance();
            CheckLayers(first, done, imagePath + ".layered.png");
            // Reuse the semi-transparent test frame as a local PNG background.
            ImportBackground(imagePath + ".layered.png");
            CheckLayers(first, done, null);
            RemoveBackground();
            settings.BackgroundColor = "#19242F"; settings.FontColor = "#E8F5FC"; RebuildTheme();
            CheckLayers(first, done, imagePath + ".layered-dark.png");
            settings.BackgroundOpacity = 0.10; ApplyAppearance(); SetPinned(true);
            if (!pinned) throw new Exception("The transparent list did not enter pinned mode.");
            CheckLayers(first, done, null);
            settings.BackgroundOpacity = 0.30; RestoreDefaultColors();
            CheckLayers(first, done, imagePath + ".layered-pinned.png");
        }

        void CheckListTransitions()
        {
            double height = Height;
            Height = 220; UpdateLayout();
            var bar = FindVisual<ScrollBar>(taskScroll).Single(b => b.Orientation == Orientation.Vertical && b.IsVisible);
            if (bar.Opacity <= 0 || bar.Opacity >= 0.4 || !bar.IsHitTestVisible || taskScroll.ScrollableHeight <= 0)
                throw new Exception("A compact list lost scrolling or retained an opaque scrollbar.");
            Height = height; UpdateLayout();
            dropMarker = (Border)taskStack.Children[0];
            var row = dropMarker;
            dropMarker.BorderBrush = ink;
            ClearDropMarker();
            if (row.BorderBrush.Opacity > settings.BackgroundOpacity || surface.BorderBrush.Opacity > settings.BackgroundOpacity)
                throw new Exception("Restoring a drag marker left an opaque list separator or frame.");
            OpenSettings(); UpdateLayout();
            if (config.Background != green || config.Template != buttonTemplate || surface.BorderBrush != outline)
                throw new Exception("The list style leaked into settings.");
            BuildHistory(); UpdateLayout();
            if (config.Background != green || config.Template != buttonTemplate)
                throw new Exception("The list style leaked into history.");
            BuildTasks(); UpdateLayout();
        }

        void CheckLayers(TodoItem first, TodoItem done, string path)
        {
            UpdateLayout();
            var root = (FrameworkElement)Content;
            // Render the actual client tree on a transparent target. Rendering
            // the hidden test HWND itself would multiply by its test-only opacity.
            var frame = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            frame.Render(root);
            int expected = (int)Math.Round(settings.BackgroundOpacity * 255);
            Action<FrameworkElement, double, double, string> clear = delegate(FrameworkElement element, double x, double y, string name)
            {
                Point point = element.TranslatePoint(new Point(x, y), root);
                int alpha = LayerAlpha(frame, (int)point.X, (int)point.Y);
                if (Math.Abs(alpha - expected) > 4)
                    throw new Exception(name + " adds an unexpected fill at " + point + " (alpha " + alpha + ", expected " + expected + ").");
                if (!pinned)
                {
                    var hit = root.InputHitTest(point) as Visual;
                    if (hit == null || (hit != element && !element.IsAncestorOf(hit)))
                        throw new Exception(name + " lost its transparent pointer target at " + point + ".");
                }
            };
            foreach (var pair in tabs)
            {
                Button button = pair.Value;
                clear(button, 6, button.ActualHeight / 2, "Tab " + pair.Key);
                var line = button.Template.FindName("tabLine", button) as Border;
                int peak = line == null || !line.IsVisible || line.ActualHeight < 1 ? 0 :
                    LayerMaxAlpha(frame, line.TranslatePoint(new Point(), root), line.ActualWidth, line.ActualHeight);
                if (pair.Key == scope ? peak < 160 : peak > expected + 4)
                    throw new Exception("The tab underline does not follow " + scope + ".");
            }
            if (!pinned)
            {
                var calendar = FindButtons(titleBar).Single(b => Convert.ToString(b.Content) == "日历");
                clear(calendar, 4, calendar.ActualHeight / 2, "Calendar button");
                clear(config, 4, config.ActualHeight / 2, "Settings button");
                clear(normalPin, 3, 5, "Pin button");
                var add = FindButtons(content).Single(b => Convert.ToString(b.Content) == "添加");
                clear(add, 4, add.ActualHeight / 2, "Add button");
                if (scope == "day") clear(dateButton, 4, dateButton.ActualHeight / 2, "Date button");
                else
                {
                    var remove = FindButtons(taskStack).Single(b => Convert.ToString(b.Content) == "×");
                    clear(remove, 3, remove.ActualHeight / 2, "Permanent delete button");
                }
                clear(entry, entry.ActualWidth * 0.78, entry.ActualHeight / 2, "Idle input");
                if (entry.Text.Length != 0 && LayerMaxAlpha(frame, entry.TranslatePoint(new Point(), root), entry.ActualWidth, entry.ActualHeight - 2) < 160)
                    throw new Exception("The saved draft is no longer legible against the idle input.");
                if (entry.Foreground == null || ((SolidColorBrush)entry.Foreground).Color != ParseColor(settings.FontColor))
                    throw new Exception("The input lost the selected text color.");
            }
            if (first != null)
            {
                var check = checks[first.Id];
                if (pinned && check.Visibility != Visibility.Hidden) throw new Exception("Pinned mode left an empty checkbox visible.");
                if (!pinned)
                {
                    var box = (Border)check.Template.FindName("checkBorder", check);
                    clear(box, box.ActualWidth / 2, box.ActualHeight / 2, "Empty checkbox");
                }
                var title = FindVisual<TextBlock>(taskStack).Single(t => t.Text == first.Title);
                var bounds = title.TranslatePoint(new Point(), root);
                if (title.Opacity != 1 || ((SolidColorBrush)title.Foreground).Color != ParseColor(settings.FontColor)
                    || LayerMaxAlpha(frame, bounds, title.ActualWidth, title.ActualHeight) < 180)
                    throw new Exception("The background opacity faded the task foreground.");
            }
            if (done != null)
            {
                var check = checks[done.Id];
                var mark = check.Template.FindName("checkMark", check) as FrameworkElement;
                if (check.IsChecked != true || mark == null || !mark.IsVisible
                    || LayerMaxAlpha(frame, check.TranslatePoint(new Point(), root), check.ActualWidth, check.ActualHeight) < 180)
                    throw new Exception("The completed row lost its checkmark.");
                var border = (Border)check.Template.FindName("checkBorder", check);
                clear(border, 4, 4, "Checkmark background");
            }
            if (pinned)
            {
                if (surface.BorderBrush != Brushes.Transparent ||
                    taskStack.Children.OfType<Border>().Any(row => row.BorderBrush != Brushes.Transparent))
                    throw new Exception("Pinned mode retained decorative borders.");
                if (shell.IsHitTestVisible || !pinOverlay.IsOwnerClickThrough || !pinOverlay.IsWheelCaptureActive || entry != null)
                    throw new Exception("The pinned list lost click-through, pin scrolling or compact mode.");
                // The pin belongs to a second HWND. Draw that live WPF tree at
                // its anchor so the preview matches the two-window desktop.
                var overlay = OwnedWindows.Cast<Window>().Single(w => new WindowInteropHelper(w).Handle == pinOverlay.OverlayHandle);
                overlay.UpdateLayout();
                var pin = FindButtons((Visual)overlay.Content).Single();
                var hit = overlay.InputHitTest(new Point(3, 5)) as Visual;
                if (hit == null || (hit != pin && !pin.IsAncestorOf(hit))) throw new Exception("The restore pin lost its transparent pointer target.");
                var anchor = compactPin.TranslatePoint(new Point(), root);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                    context.DrawRectangle(new VisualBrush((Visual)overlay.Content), null, new Rect(anchor, compactPin.RenderSize));
                frame.Render(visual);
                clear(compactPin, 3, 5, "Independent restore pin");
                if (LayerMaxAlpha(frame, anchor, compactPin.ActualWidth, compactPin.ActualHeight) < 160)
                    throw new Exception("The independent restore pin disappeared.");
            }
            if (path == null) return;
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        static int LayerAlpha(BitmapSource bitmap, int x, int y)
        {
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return pixel[3];
        }

        static int LayerMaxAlpha(BitmapSource bitmap, Point origin, double width, double height)
        {
            var rect = new Int32Rect((int)origin.X, (int)origin.Y, (int)width, (int)height);
            var buffer = new byte[4 * rect.Width * rect.Height];
            bitmap.CopyPixels(rect, buffer, 4 * rect.Width, 0);
            int max = 0;
            for (int i = 3; i < buffer.Length; i += 4) max = Math.Max(max, buffer[i]);
            return max;
        }
    }
}
