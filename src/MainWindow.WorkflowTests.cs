using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DeskTodo
{
    public sealed partial class MainWindow
    {
        // Drive actual controls on an invisible, independently seeded window.
        // No real input, system notification, startup change or desktop capture.
        void RunWorkflowSmokeTest(string imagePath)
        {
            if (!isolated || !smoke) throw new InvalidOperationException("Workflow tests need isolated data.");
            string path = Path.Combine(store.DataDirectory, "flow-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            using (var data = new TodoStore(path))
            {
                var options = new UserSettings { Startup = false, ReminderEnabled = false, AutoPage = false,
                    AutoRotate = false, AnimationsEnabled = false, WindowWidth = 400, WindowHeight = 340, FontSize = 14 };
                var test = new MainWindow(data, options, true, true) { Opacity = 0, ShowActivated = false };
                test.Loaded += delegate { test.Left = test.Top = -10000; };
                try
                {
                    test.Show(); test.ticker.Stop();
                    test.WorkflowPreview(imagePath + ".empty.png");
                    test.CheckDailyWorkflow(imagePath);
                    test.CheckWorkflowBoundaries();
                }
                finally { test.Cleanup(); test.Close(); }
            }
        }

        void WorkflowLayout()
        {
            // A ScrollViewer can enqueue offsets until after its first arrange.
            UpdateLayout();
            var frame = new DispatcherFrame();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            UpdateLayout();
        }

        void WorkflowPreview(string path)
        {
            WorkflowLayout();
            var root = (FrameworkElement)Content;
            var frame = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            frame.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        static void WorkflowClick(CheckBox box, bool value)
        {
            box.IsChecked = value;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        void CheckDailyWorkflow(string imagePath)
        {
            DateTime now = DateTime.Now;
            if (String.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(entry)))
                throw new Exception("A05: the title input has no accessible name.");
            // A stale date from a sleeping laptop must not silently backdate a new task.
            dateChosenOn = now.Date.AddDays(-2); newTaskDate = now.Date.AddDays(-1);
            BuildTasks(); entry.Text = "未提交的草稿"; AddTask();
            if (store.History.Count != 0 || entry.Text != "未提交的草稿" || newTaskDate.HasValue
                || noticeLabel.Visibility != Visibility.Visible)
                throw new Exception("B04: a stale date created an overdue task or lost the draft.");
            entry.Clear();
            for (int i = 0; i < 60; i++)
            {
                var task = store.Add("day", "整理会议记录 " + (i + 1), now);
                if (i < 12) store.SetCompleted(task.Id, true, now);
            }
            var firstOpen = store.Tasks[12];
            var month = store.Add("month", "核对本月账单", now);
            store.Add("year", "整理年度档案", now);

            // B04/H01. A future task changes neither today's rows nor the reading position.
            dateChosenOn = now.Date; newTaskDate = now.Date.AddDays(1); BuildTasks(); WorkflowLayout();
            taskScroll.ScrollToVerticalOffset(112); WorkflowLayout();
            double before = taskScroll.VerticalOffset;
            entry.Text = "明天取件"; AddTask(); WorkflowLayout();
            var future = store.Tasks.Last();
            if (before < 1 || Math.Abs(before - taskScroll.VerticalOffset) > 1 || checks.ContainsKey(future.Id)
                || TodoStore.ScheduledDay(future) != now.Date.AddDays(1) || !Convert.ToString(dateButton.Content).Contains("今天"))
                throw new Exception("B04: scheduling changed the reading position, target date or next date.");
            entry.Text = "今天打电话"; AddTask(); WorkflowLayout();
            var today = store.Tasks.Last();
            if (TodoStore.ScheduledDay(today) != now.Date || !checks.ContainsKey(today.Id))
                throw new Exception("H01: the next task silently inherited the future date.");

            // B07. Click from a removed row on the same page, and while a different page is open.
            SelectScope("month"); WorkflowLayout();
            int count = store.History.Count;
            // Simulate a clock rollback across the year boundary between render and click.
            RenderTasksAt(now.AddYears(1));
            WorkflowClick(checks[month.Id], true);
            if (store.History.Count != count || checks[month.Id].IsChecked == true)
                throw new Exception("B07: a stale period wrote a completion.");
            var stale = checks[month.Id]; RefreshTasks(); WorkflowLayout();
            WorkflowClick(stale, true);
            if (store.History.Count != count || checks[month.Id].IsChecked == true)
                throw new Exception("B07: old checkbox wrote after the row was replaced.");
            stale = checks[month.Id]; OpenSettings(); WorkflowLayout(); WorkflowClick(stale, true);
            if (store.History.Count != count || view != "settings")
                throw new Exception("B07: old checkbox wrote from another page.");
            SelectScope("day"); WorkflowLayout();

            // H07/B05. Updating the count, checkmark and commands should not replace unrelated rows.
            var untouched = checks[firstOpen.Id];
            var previousCount = countLabel.Text;
            WorkflowClick(checks[today.Id], true); WorkflowLayout();
            if (checks[firstOpen.Id] != untouched || countLabel.Text == previousCount)
                throw new Exception("H07: checking a task rebuilt the list or left the count stale.");
            CheckWorkflowRow(today, true);
            WorkflowClick(checks[today.Id], false); WorkflowLayout();
            if (checks[firstOpen.Id] != untouched || countLabel.Text != previousCount)
                throw new Exception("H07: undo rebuilt the list or failed to restore the count.");
            CheckWorkflowRow(today, false);
            store.SetCompleted(future.Id, true, DateTime.Now); RefreshTasks(); WorkflowLayout();
            WorkflowClick(checks[future.Id], false); WorkflowLayout();
            if (checks.ContainsKey(future.Id) || TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == future.Id), DateTime.Now))
                throw new Exception("B06: undoing early completion did not return the task to the future.");

            // D01/B03. A display-only page or category cannot overwrite the editor's state.
            entry.Text = "午后回电"; taskScroll.ScrollToVerticalOffset(112); WorkflowLayout();
            before = taskScroll.VerticalOffset;
            SetPinned(true); WorkflowLayout();
            if (!pinned || pageOffsets.Count < 2) throw new Exception("D01: missing multi-page pinned fixture.");
            ShowPinnedPage(1); WorkflowLayout(); SelectScope("month"); WorkflowLayout();
            SetPinned(false); WorkflowLayout();
            if (scope != "day" || settings.Scope != "day" || entry.Text != "午后回电" || Math.Abs(taskScroll.VerticalOffset - before) > 1)
                throw new Exception("D01: leaving pinned mode lost the draft, editing tab or scroll offset.");

            // E06. Neither the top nor the saved bottom of this list contains the first open task.
            taskScroll.ScrollToEnd(); WorkflowLayout(); SelectScope("month"); entry.Text = "月末草稿";
            OpenReminderTasks(); WorkflowLayout();
            if (scope != "day" || entry.Text != "午后回电" || drafts["month"] != "月末草稿")
                throw new Exception("E06: reminder navigation lost the editing context.");
            var target = checks[firstOpen.Id];
            double top = target.TranslatePoint(new Point(), taskScroll).Y;
            if (top < -1 || top + target.ActualHeight > taskScroll.ActualHeight + 1)
                throw new Exception("E06: first outstanding task is outside the reminder viewport.");

            CheckSettingFeedback();
            // A03. Check real pointer hits in the smallest layout at maximum font size.
            Width = 260; Height = 220; settings.FontSize = 20; ApplyAppearance();
            foreach (string key in scopes)
            {
                SelectScope(key); WorkflowLayout();
                if (taskScroll.ViewportHeight < 20) throw new Exception("A03: no room for the task list.");
                CheckWorkflowHit(entry); CheckWorkflowHit(config); CheckWorkflowHit(normalPin);
                CheckWorkflowHit(FindButtons(content).Single(b => Convert.ToString(b.Content) == "添加"));
                if (key == "day")
                {
                    CheckWorkflowHit(dateButton);
                    WorkflowPreview(imagePath + ".workflow-small.png");
                }
            }
        }

        void CheckWorkflowBoundaries()
        {
            DateTime now = DateTime.Now;
            var items = new[] { 0, 1, 7, 8, 30, 31 }.Select(days =>
                store.Add("day", "边界 " + days, now, now.Date.AddDays(days))).ToList();
            var history = new CalendarCompletion[0];
            if (CalendarView.Future(items, history, now, 7).Count != 2 ||
                CalendarView.Future(items, history, now, 30).Count != 4 ||
                CalendarView.Future(items, history, now, 0).Count != 5)
                throw new Exception("C05: future ranges must exclude today and include the last day.");

            var window = new ReminderOptions { StartTime = "22:00", EndTime = "07:00" };
            for (int minute = 0; minute < 1440; minute++)
            {
                bool expected = minute >= 22 * 60 || minute <= 7 * 60;
                if (window.IsWithinWindow(now.Date.AddMinutes(minute)) != expected)
                    throw new Exception("E03: overnight reminder boundary mismatch.");
            }

            var item = store.Add("month", "历史分页验证", now);
            store.SetCompleted(item.Id, true, now);
            store.Delete(item.Id, now);
            for (int number = store.History.Count; number < 101; number++)
                store.Rename(items[0].Id, "历史 " + number, now);
            if (store.History.Count != 101) throw new Exception("B10: invalid page fixture.");
            BuildHistory();
            foreach (int pageIndex in new[] { 0, 1, 2, 1 })
            {
                if (pageIndex != historyPage)
                    FindButtons(content).Single(b => Convert.ToString(b.Content) == (pageIndex > historyPage ? "下一页" : "上一页"))
                        .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WorkflowLayout();
                var scroll = FindVisual<ScrollViewer>(content).Single(s => s.Content is StackPanel);
                if (historyPage != pageIndex || ((StackPanel)scroll.Content).Children.Count != (pageIndex == 2 ? 1 : 50)
                    || (pageIndex != 2 && scroll.ScrollableHeight <= 0))
                    throw new Exception("B10: history pagination or scrolling failed.");
                if (pageIndex == 0 && FindButtons(content).Any(b => Convert.ToString(b.Content) == "恢复未完成"))
                    throw new Exception("B10: deleted or undone entries cannot be restored.");
            }
            FindVisual<ComboBox>(content).Single().SelectedIndex = 2; WorkflowLayout();
            if (historyPage != 0 || historyScope != "month") throw new Exception("B10: scope did not reset the page.");
        }

        void CheckSettingFeedback()
        {
            ShowSettingsPage("rotation"); WorkflowLayout();
            var field = FindVisual<TextBox>(content).Single();
            var apply = FindButtons(content).Single(b => Convert.ToString(b.Content) == "应用");
            foreach (string value in new[] { "2", "3", "3600", "3601", "" })
            {
                int old = settings.RotationSeconds;
                field.Text = value;
                apply.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                bool valid = value == "3" || value == "3600";
                if (settings.RotationSeconds != (valid ? Int32.Parse(value) : old)
                    || noticeLabel.Text.Contains("请输入") == valid)
                    throw new Exception("F02: interval validation or feedback incorrect.");
            }
            BackFromSettings(); BackFromSettings(); WorkflowLayout();
            if (noticeLabel.Text.Contains("请输入") || entry.Text != "午后回电")
                throw new Exception("F07: an old validation message or lost draft after returning from settings.");
        }

        void CheckWorkflowRow(TodoItem task, bool done)
        {
            var label = FindVisual<TextBlock>(taskStack).Single(t => t.Text == task.Title);
            bool struck = label.TextDecorations != null && label.TextDecorations.Count > 0;
            var commands = label.ContextMenu.Items.OfType<MenuItem>().Where(m =>
                Convert.ToString(m.Header) == "改到明天" || Convert.ToString(m.Header).StartsWith("修改计划日期")).ToList();
            if (struck != done || checks[task.Id].IsChecked != done || commands.Count != 2 || commands.Any(m => m.IsEnabled == done)
                || TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == task.Id), DateTime.Now) != done)
                throw new Exception("B05: title, completion or rescheduling commands are inconsistent.");
        }

        void CheckWorkflowHit(FrameworkElement control)
        {
            var root = (FrameworkElement)Content;
            var center = control.TranslatePoint(new Point(control.ActualWidth / 2, control.ActualHeight / 2), root);
            var hit = root.InputHitTest(center) as Visual;
            if (hit == null || (hit != control && !control.IsAncestorOf(hit)))
                throw new Exception("A03: compact control cannot be clicked: " + control.GetType().Name + " at " + center);
        }
    }
}
