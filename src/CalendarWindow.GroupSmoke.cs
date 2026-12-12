using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DeskTodo
{
    public sealed partial class CalendarWindow
    {
        // The main smoke fixture deliberately contains future completion logs.
        // Use an independent store to check exact progress and rollover in the UI.
        void RunGroupSmoke(string imagePath)
        {
            if (Opacity != 0) throw new InvalidOperationException("Calendar smoke must run in a hidden test window.");
            using (var data = new TodoStore(Compat.Combine(store.DataDirectory, "groups-" + Guid.NewGuid().ToString("N").Substring(0, 8))))
            {
                int changes = 0;
                var settings = new UserSettings { FontSize = 14, AnimationsEnabled = false };
                var dialog = new CalendarWindow(data, settings, delegate { changes++; })
                    { Owner = this, Opacity = 0, ShowActivated = false };
                try
                {
                    dialog.Show(); dialog.UpdateLayout();
                    dialog.CheckGroupInteractions(imagePath);
                    if (changes != 5) throw new Exception("Each period checkbox change must refresh the main list exactly once.");
                }
                finally { dialog.Close(); }
                settings.FontSize = 18;
                var large = new CalendarWindow(data, settings, null) { Owner = this, Opacity = 0, ShowActivated = false };
                try
                {
                    large.Show(); large.UpdateLayout();
                    large.RunLayoutSmokeTest(imagePath + ".large.png");
                    large.Width = 320; large.Height = 400; large.UpdateLayout();
                    large.SelectDate(DateTime.Today.AddYears(-1)); large.UpdateLayout(); large.ExpandGroup("year");
                    large.surface.ScrollToEnd(); large.UpdateLayout();
                    if (large.taskViewport.ActualHeight < 100 || large.taskViewport.ScrollableWidth > 1)
                        throw new Exception("Compact calendar cannot display a read-only year.");
                    large.CaptureCalendar(imagePath + ".compact-year.png");
                }
                finally { large.Close(); }
            }
        }

        Button HeaderFor(string scope)
        {
            return Descendants((DependencyObject)Content).OfType<Button>().Single(b => (b.Tag as string) == "group:" + scope);
        }

        void CheckGroupProgress(string scope, int done, int total)
        {
            string name = AutomationProperties.GetName(HeaderFor(scope));
            if (!name.Contains("已完成 " + done + "/" + total))
                throw new Exception("Incorrect " + scope + " progress: " + name);
        }

        void ClickGroupControl(ButtonBase button)
        {
            if (!button.IsEnabled) throw new Exception("Expected an enabled calendar control.");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); UpdateLayout();
        }

        void ExpandGroup(string scope)
        {
            ClickGroupControl(HeaderFor(scope));
            if (group != scope || range != 0 || page != 0 || statusFilter != 0 || (titleBox != null) != (scope == "day"))
                throw new Exception("New calendar group inherited an unrelated filter, page or input.");
            if (taskViewport.ActualHeight < 100 || taskViewport.ScrollableWidth > 1)
                throw new Exception("Unusable task viewport in " + scope);
        }

        void ChooseCalendarFilter(string label, int index)
        {
            Descendants((DependencyObject)Content).OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == label).SelectedIndex = index;
            UpdateLayout();
        }

        CheckBox PeriodBox(string id, bool completed, bool editable)
        {
            StackPanel row = FindPlanRow(id);
            if (row == null) throw new Exception("Missing " + group + " item on " + CalendarUi.Day(selected));
            CheckBox box = Descendants(row).OfType<CheckBox>().Single();
            if (box.IsEnabled != editable || box.IsChecked != completed || RowHasStrike(id) != completed)
                throw new Exception("Wrong editability, checkbox or strikethrough in " + group + " on " + CalendarUi.Day(selected));
            return box;
        }

        void TogglePeriod(string id, bool value)
        {
            var box = PeriodBox(id, !value, true);
            box.IsChecked = value; ClickGroupControl(box);
            if (TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == id), DateTime.Today) != value)
                throw new Exception("Calendar checkbox failed to change the current period.");
        }

        void CheckGroupInteractions(string imagePath)
        {
            DateTime today = DateTime.Today, lastYear = today.AddYears(-1), lastMonth = today.AddMonths(-1);
            var month = store.Add("month", "核对月度账单", lastYear);
            var monthPeer = store.Add("month", "备份照片", lastYear);
            store.Add("month", "提交月报", lastYear);
            var year = store.Add("year", "年度体检", lastYear);
            var yearPeer = store.Add("year", "整理年度相册", lastYear);
            store.Add("year", "续订图书证", lastYear);
            store.SetCompleted(yearPeer.Id, true, lastYear);
            store.SetCompleted(monthPeer.Id, true, lastMonth);
            var library = store.Add("day", "归还图书", today.AddDays(-3));
            store.SetCompleted(library.Id, true, today.AddDays(-3));
            store.Add("day", "取快递", today);
            var trip = store.Add("day", "确认周末行程", today);
            store.SetCompleted(trip.Id, true, today);
            var future = store.Add("day", "预约保养", today, today.AddDays(2));
            store.Add("day", "交水电费", today, today.AddDays(6));

            SelectDate(today); UpdateLayout(); CheckDefaultViewport();
            CheckGroupProgress("day", 1, 2); CheckGroupProgress("month", 0, 3); CheckGroupProgress("year", 0, 3);
            string dayMark = DayTooltip(today);
            if (!dayMark.Contains("当日部分完成") || !dayMark.Contains("1/2")) throw new Exception("Missing partial daily marker.");
            titleBox.Text = "保留未提交的日计划";
            ExpandGroup("month"); TogglePeriod(month.Id, true);
            CheckGroupProgress("month", 1, 3); PeriodBox(month.Id, true, true);
            ChooseCalendarFilter("当前分组状态", 2);
            if (FindPlanRow(monthPeer.Id) != null || FindPlanRow(month.Id) == null) throw new Exception("Monthly completed filter failed.");
            CheckGroupProgress("month", 1, 3);
            ChooseCalendarFilter("当前分组状态", 1);
            if (FindPlanRow(month.Id) != null || FindPlanRow(monthPeer.Id) == null) throw new Exception("Monthly pending filter failed.");
            ExpandGroup("year"); TogglePeriod(year.Id, true);
            PeriodBox(year.Id, true, true); CheckGroupProgress("year", 1, 3);
            CheckGroupProgress("day", 1, 2); CheckGroupProgress("month", 1, 3);
            if (DayTooltip(today) != dayMark) throw new Exception("Period completions changed the daily marker.");
            CaptureCalendar(imagePath + ".year.png");
            ExpandGroup("month"); CaptureCalendar(imagePath + ".month.png");
            var stale = PeriodBox(month.Id, true, true);
            int events = store.History.Count;
            ClickGroupControl(Descendants((DependencyObject)Content).OfType<Button>().Single(b => (b.Content as string) == "‹ 上月"));
            if (group != "month" || selected != lastMonth) throw new Exception("Month navigation lost the expanded group.");
            PeriodBox(monthPeer.Id, true, false); PeriodBox(month.Id, false, false);
            stale.IsChecked = false; ClickGroupControl(stale);
            if (store.History.Count != events || !TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == month.Id), today))
                throw new Exception("A stale checkbox wrote to a different period.");
            SelectDate(today); UpdateLayout(); ExpandGroup("year");
            ClickGroupControl(Descendants((DependencyObject)Content).OfType<Button>().Single(b => (b.Content as string) == "‹ 上年"));
            if (group != "year" || selected != lastYear) throw new Exception("Year navigation lost the selected group.");
            PeriodBox(yearPeer.Id, true, false); PeriodBox(year.Id, false, false);
            ClickGroupControl(Descendants((DependencyObject)Content).OfType<Button>().Single(b => (b.Content as string) == "下年 ›"));
            if (group != "year" || selected.Year != today.Year) throw new Exception("Returning from a previous year failed.");
            PeriodBox(year.Id, true, true);
            SelectDate(today.AddMonths(1)); UpdateLayout(); ExpandGroup("month");
            CheckGroupProgress("month", 0, 3); PeriodBox(month.Id, false, false);
            SelectDate(today.AddYears(1)); UpdateLayout(); ExpandGroup("year");
            CheckGroupProgress("year", 0, 3); PeriodBox(year.Id, false, false);

            SelectDate(today); UpdateLayout();
            if (group != "day" || titleBox.Text != "保留未提交的日计划") throw new Exception("Missing day draft after browsing other groups.");
            titleBox.Clear();
            foreach (string id in new[] { month.Id, year.Id })
                if (!RowHasAction(id, "查看计划") || Descendants((DependencyObject)Content).OfType<StackPanel>().Count(p => (p.Tag as string) == id) != 1)
                    throw new Exception("Missing or duplicated period completion recap.");
            CaptureCalendar(imagePath + ".day.png");
            taskViewport.ScrollToEnd(); UpdateLayout();
            CaptureCalendar(imagePath + ".recap.png");
            ChooseCalendarFilter("当前分组状态", 2);
            if (FindPlanRow(trip.Id) == null || FindPlanRow(month.Id) != null || FindPlanRow(year.Id) != null)
                throw new Exception("The daily completion filter included a different scope.");
            ChooseCalendarFilter("当前分组状态", 0);
            ClickPlanAction(month.Id, "查看计划");
            if (group != "month" || FindPlanRow(month.Id).Background == null) throw new Exception("A recap failed to locate its period row.");
            ChooseCalendarFilter("查看范围", 1);
            if (group != "day" || range != 1 || FindPlanRow(future.Id) == null || FindPlanRow(month.Id) != null || titleBox == null)
                throw new Exception("Future daily plans did not replace the period view.");
            SelectDate(today.AddDays(today.Day == 1 ? 1 : -1)); UpdateLayout();
            if (FindPlanRow(month.Id) != null || FindPlanRow(year.Id) != null) throw new Exception("Recap repeated on a different day.");
            ExpandGroup("month"); TogglePeriod(month.Id, false); CheckGroupProgress("month", 0, 3);
            ExpandGroup("year"); TogglePeriod(year.Id, false); CheckGroupProgress("year", 0, 3);
            SelectDate(today); UpdateLayout();
            if (FindPlanRow(month.Id) != null || FindPlanRow(year.Id) != null || DayTooltip(today) != dayMark)
                throw new Exception("Undo left a stale link or changed daily progress.");

            Width = 320; Height = 400; UpdateLayout();
            surface.ScrollToEnd(); UpdateLayout();
            var end = HeaderFor("year").TranslatePoint(new Point(0, HeaderFor("year").ActualHeight), surface);
            if (end.Y < 0 || end.Y > surface.ActualHeight + 1 || titleBox.ActualWidth < 70)
                throw new Exception("Compact calendar hides the year header or clips the daily input.");
            ExpandGroup("year"); PeriodBox(year.Id, false, true);
            for (int i = 0; i < 28; i++) store.Add("month", "月末核查 " + i, today);
            var last = store.Tasks.Last(); Build(); UpdateLayout(); ExpandGroup("month");
            if (FindPlanRow(last.Id) != null) throw new Exception("More than 30 rows rendered on one page.");
            ClickGroupControl(Descendants((DependencyObject)Content).OfType<Button>().Single(b => (b.Content as string) == "下一页"));
            if (page != 1) throw new Exception("Period page navigation failed.");
            TogglePeriod(last.Id, true); CheckGroupProgress("month", 1, 31);
            ChooseCalendarFilter("当前分组状态", 2);
            if (page != 0 || FindPlanRow(last.Id) == null) throw new Exception("Page number hid a filtered result.");
            ExpandGroup("day"); ClickPlanAction(last.Id, "查看计划");
            if (page != 1 || group != "month" || FindPlanRow(last.Id).Background == null)
                throw new Exception("Completion link failed to open the page containing a late row.");
        }
    }
}
