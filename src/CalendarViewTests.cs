using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace DeskTodo
{
    internal static class CalendarViewTests
    {
        static readonly DateTime First = new DateTime(2026, 12, 11);

        internal static void Run()
        {
            OnTimeAndPending(); LateCompletion(); EarlyCompletionAndMixedMarks();
            UndoAndRecomplete(); DeletedHistory(); RecurringPeriodsAndTitles();
            CompletionSnapshotsAndDeduplication(); MonthGrid(); Geometry();
            Console.WriteLine("PASS calendar date attribution: actual completion counted once, late/early references, undo, deleted history, recurring cycles, rename consistency, legacy dates, future ranges and work-area geometry.");
        }

        static void OnTimeAndPending()
        {
            var pending = Task("pending", First);
            var done = Task("done", First);
            var overdue = Task("overdue", First.AddDays(-2));
            var tasks = new List<TodoItem> { pending, done, overdue };
            var history = new List<CalendarCompletion> { Complete(done, First) };
            var rows = CalendarView.ForDate(tasks, history, First, First);
            Check(rows.Count == 3 && rows.Count(e => e.Id == done.Id) == 1, "On-time plan and actual completion were not deduplicated.");
            Check(rows.Single(e => e.Id == overdue.Id).Kind == CalendarEntryKind.Pending && rows.Single(e => e.Id == overdue.Id).PlannedDay == First.AddDays(-2), "Today's overdue carryover lost its state or original date.");
            AssertMark(rows, "◐", 3, 1, 0);
            AssertMark(CalendarView.ForDate(tasks, history, First.AddDays(-2), First), "○", 1, 0, 0);
            AssertMark(CalendarView.ForDate(tasks, history, First.AddDays(1), First), "", 0, 0, 0);
            Check(rows.Single(e => e.Id == done.Id).IsCompleted && !rows.Single(e => e.Id == done.Id).IsReference, "On-time completion became a reference.");
        }

        static void LateCompletion()
        {
            var task = Task("late", First);
            var tasks = new List<TodoItem> { task };
            var history = new List<CalendarCompletion> { Complete(task, First.AddDays(1)) };
            var planned = CalendarView.ForDate(tasks, history, First, First.AddDays(2));
            var actual = CalendarView.ForDate(tasks, history, First.AddDays(1), First.AddDays(2));
            Check(planned.Single().Kind == CalendarEntryKind.CompletedLater && planned.Single().IsCompleted && planned.Single().IsReference, "Planned day did not retain an already-handled late-completion reference.");
            Check(planned.Single().CountsAsUnfinished && !planned.Single().CountsAsCompleted, "Late completion retroactively counted on its planned day.");
            Check(actual.Single().Kind == CalendarEntryKind.Completed && actual.Single().CountsAsCompleted && !actual.Single().CountsAsUnfinished, "Actual completion date did not count the completion.");
            AssertMark(planned, "○", 1, 0, 0); AssertMark(actual, "★", 1, 1, 0);
            Check(CountCompletions(tasks, history, First.AddDays(-1), 5, First.AddDays(2)) == 1, "One late completion counted more than once across dates.");
            task.Title = "已更正的晚办标题";
            Check(CalendarView.ForDate(tasks, history, First, First.AddDays(2)).Single().Title == task.Title
                && CalendarView.ForDate(tasks, history, First.AddDays(1), First.AddDays(2)).Single().Title == task.Title, "Active renamed daily task has different titles across linked days.");
        }

        static void EarlyCompletionAndMixedMarks()
        {
            DateTime plannedDay = First.AddDays(8);
            var early = Task("early", plannedDay);
            var tasks = new List<TodoItem> { early };
            var history = new List<CalendarCompletion> { Complete(early, First) };
            var planned = CalendarView.ForDate(tasks, history, plannedDay, First);
            Check(planned.Single().Kind == CalendarEntryKind.CompletedEarlier && planned.Single().IsCompleted && planned.Single().IsReference, "Future plan did not show an early-completion reference.");
            Check(!planned.Single().CountsAsCompleted && !planned.Single().CountsAsUnfinished, "Early reference affected daily completion or unfinished totals.");
            AssertMark(planned, "↗", 0, 0, 1);
            AssertMark(CalendarView.ForDate(tasks, history, First, First), "★", 1, 1, 0);
            Check(CalendarView.Future(tasks, history, First, 7).Count == 0, "8-day task leaked into 7-day range.");
            Check(CalendarView.Future(tasks, history, First, 30).Single().Kind == CalendarEntryKind.CompletedEarlier
                && CalendarView.Future(tasks, history, First, 0).Single().IsCompleted, "Future ranges lost early-completion state.");
            var pending = Task("mixed-pending", plannedDay); tasks.Add(pending);
            AssertMark(CalendarView.ForDate(tasks, history, plannedDay, First), "○", 1, 0, 1);
            var onTime = Task("mixed-ontime", plannedDay); tasks.Add(onTime); history.Add(Complete(onTime, plannedDay));
            AssertMark(CalendarView.ForDate(tasks, history, plannedDay, First), "◐", 2, 1, 1);
            history.Add(Complete(pending, plannedDay));
            AssertMark(CalendarView.ForDate(tasks, history, plannedDay, First), "★", 2, 2, 1);
            early.Title = "已更正的提前完成标题";
            Check(CalendarView.ForDate(tasks, history, plannedDay, First).Single(e => e.Id == early.Id).Title == early.Title
                && CalendarView.ForDate(tasks, history, First, First).Single(e => e.Id == early.Id).Title == early.Title
                && CalendarView.Future(tasks, history, First, 30).Single(e => e.Id == early.Id).Title == early.Title, "Early completion rename differs between planned, actual and future views.");
            Check(CountCompletions(tasks, history, First, 10, First) == 3, "Neutral early reference was counted as another completion.");
        }

        static void UndoAndRecomplete()
        {
            var late = Task("undo-late", First);
            var tasks = new List<TodoItem> { late };
            var history = new List<CalendarCompletion> { Complete(late, First.AddDays(1)) };
            Undo(late); history.Clear(); // TodoStore.CompletedHistory removes undone completions.
            AssertMark(CalendarView.ForDate(tasks, history, First, First.AddDays(2)), "○", 1, 0, 0);
            AssertMark(CalendarView.ForDate(tasks, history, First.AddDays(1), First.AddDays(2)), "", 0, 0, 0);
            Check(CalendarView.ForDate(tasks, history, First.AddDays(2), First.AddDays(2)).Single().Kind == CalendarEntryKind.Pending, "Undo did not restore today's overdue task.");
            history.Add(Complete(late, First.AddDays(3)));
            Check(CalendarView.ForDate(tasks, history, First, First.AddDays(3)).Single().Completion.CompletedAt.Date == First.AddDays(3), "Re-completion retained the old linked completion date.");
            Check(CountCompletions(tasks, history, First, 5, First.AddDays(3)) == 1, "Re-completion counted an undone completion.");
            var early = Task("undo-early", First.AddDays(4)); tasks.Add(early); history.Add(Complete(early, First));
            Undo(early); history.RemoveAll(e => e.Id == early.Id);
            var future = CalendarView.Future(tasks, history, First, 7).Single();
            Check(future.Id == early.Id && future.Kind == CalendarEntryKind.Pending && !future.IsCompleted, "Undo early completion did not restore future pending task.");
            AssertMark(CalendarView.ForDate(tasks, history, First.AddDays(4), First), "○", 1, 0, 0);
        }

        static void DeletedHistory()
        {
            var late = Task("deleted-late", First);
            var lateDone = Complete(late, First.AddDays(1)); lateDone.IsDeleted = true;
            var early = Task("deleted-early", First.AddDays(3));
            var earlyDone = Complete(early, First); earlyDone.IsDeleted = true;
            var tasks = new List<TodoItem>(); var history = new List<CalendarCompletion> { lateDone, earlyDone };
            var plannedLate = CalendarView.ForDate(tasks, history, First, First.AddDays(1)).Single(e => e.Id == late.Id);
            Check(plannedLate.Kind == CalendarEntryKind.CompletedLater && plannedLate.IsDeleted && plannedLate.Task == null, "Deleting a completed task removed its planned-day reference.");
            var actualLate = CalendarView.ForDate(tasks, history, First.AddDays(1), First.AddDays(1)).Single();
            Check(actualLate.IsDeleted && actualLate.Kind == CalendarEntryKind.Completed, "Deleting a completed task removed its actual completion.");
            var plannedEarly = CalendarView.ForDate(tasks, history, First.AddDays(3), First.AddDays(1));
            AssertMark(plannedEarly, "↗", 0, 0, 1);
            Check(plannedEarly.Single().IsDeleted && CalendarView.Future(tasks, history, First.AddDays(1), 7).Count == 0
                && CalendarView.Future(tasks, history, First.AddDays(1), 30).Count == 0 && CalendarView.Future(tasks, history, First.AddDays(1), 0).Count == 0,
                "Deleted history vanished from its date or a permanently deleted task resurfaced in a future task list.");
            Check(CountCompletions(tasks, history, First, 5, First.AddDays(1)) == 2, "Deleted history counted a reference as another completion.");
            AssertMark(CalendarView.ForDate(tasks, history, First.AddDays(2), First.AddDays(1)), "", 0, 0, 0);
            // A removed unfinished task has no completion to rebuild, so it must
            // neither leave a pending row nor prevent another task's star marker.
            var remaining = Task("remaining", First.AddDays(2)); tasks.Add(remaining); history.Add(Complete(remaining, First.AddDays(2)));
            AssertMark(CalendarView.ForDate(tasks, history, First.AddDays(2), First.AddDays(2)), "★", 1, 1, 0);
            late.Title = "删除后外部快照变更";
            Check(CalendarView.ForDate(tasks, history, First, First).Single(e => e.Id == late.Id).Title == lateDone.Title, "Deleted completion lost its historical title snapshot.");
        }

        static void RecurringPeriodsAndTitles()
        {
            var month = new TodoItem { Id = "monthly", Scope = "month", Title = "当前月名称", CreatedPeriod = "2026-11" };
            var year = new TodoItem { Id = "yearly", Scope = "year", Title = "当前年名称", CreatedPeriod = "2025" };
            var tasks = new List<TodoItem> { month, year };
            var history = new List<CalendarCompletion>
            {
                Cycle("monthly", "month", "2026-11", new DateTime(2026, 11, 30), "旧月名称"),
                Cycle("monthly", "month", "2026-12", First, "本月完成时名称"),
                Cycle("yearly", "year", "2025", new DateTime(2025, 12, 31), "旧年名称"),
                Cycle("yearly", "year", "2026", First, "本年完成时名称")
            };
            var current = CalendarView.ForDate(tasks, history, First, First);
            Check(current.Count == 2 && current.All(e => e.Kind == CalendarEntryKind.Completed && !e.PlannedDay.HasValue && !e.IsReference), "Recurring completions invented a daily planned reference.");
            Check(current.Single(e => e.Id == month.Id).Title == month.Title && current.Single(e => e.Id == year.Id).Title == year.Title, "Current recurring-cycle rename did not update display.");
            Check(CalendarView.ForDate(tasks, history, new DateTime(2026, 11, 30), First).Single().Title == "旧月名称", "Current name rewrote an old monthly cycle.");
            Check(CalendarView.ForDate(tasks, history, new DateTime(2025, 12, 31), First).Single().Title == "旧年名称", "Current name rewrote an old annual cycle.");
            AssertMark(current, "", 0, 0, 0);
            tasks.Add(Task("open-day", First));
            AssertMark(CalendarView.ForDate(tasks, history, First, First), "○", 1, 0, 0);
            history.RemoveAll(e => e.Id == month.Id && e.Period == "2026-12");
            Check(CalendarView.ForDate(tasks, history, new DateTime(2026, 11, 30), First).Single().Kind == CalendarEntryKind.Completed, "Undo in one cycle erased another cycle.");
        }

        static void CompletionSnapshotsAndDeduplication()
        {
            var task = Task("rescheduled", First); task.CreatedPeriod = "2026-12-01";
            task.Completion.Clear(); task.Completion[task.CreatedPeriod] = false;
            task.ScheduledDate = TodoStore.Period("day", First.AddDays(2));
            var newer = Complete(task, First.AddDays(3)); newer.Sequence = 20;
            var older = new CalendarCompletion { Id = task.Id, Scope = "day", Period = task.CreatedPeriod, Title = task.Title, ScheduledDate = newer.ScheduledDate, CompletedAt = new DateTimeOffset(First.AddDays(2), TimeSpan.FromHours(8)), Sequence = 10 };
            var tasks = new List<TodoItem> { task }; var history = new List<CalendarCompletion> { newer, older, newer };
            Check(CalendarView.ForDate(tasks, history, First, First.AddDays(3)).Count == 0, "Original planned day survived a genuine reschedule.");
            Check(CalendarView.ForDate(tasks, history, First.AddDays(2), First.AddDays(3)).Single().Kind == CalendarEntryKind.CompletedLater, "Completion's planned-date snapshot was not used.");
            Check(CountCompletions(tasks, history, First, 5, First.AddDays(3)) == 1, "Repeated or older completion snapshots counted twice.");
            newer.IsDeleted = true; tasks.Clear();
            Check(CalendarView.ForDate(tasks, history, new DateTime(2026, 12, 1), First).Count == 0, "Created log period was mistaken for the scheduled date.");
            var legacy = Cycle("legacy", "day", "2026-12-11", First.AddDays(1), "旧日志"); legacy.ScheduledDate = null;
            history = new List<CalendarCompletion> { legacy };
            Check(CalendarView.ForDate(tasks, history, First, First.AddDays(1)).Single().Kind == CalendarEntryKind.CompletedLater, "Legacy completion missing a schedule did not fall back to its original period.");
            var leap = Cycle("leap", "day", "2028-02-29", new DateTime(2028, 3, 1), "闰日补办"); leap.ScheduledDate = "2028-02-29";
            history = new List<CalendarCompletion> { leap };
            Check(CalendarView.ForDate(tasks, history, new DateTime(2028, 2, 29), new DateTime(2028, 3, 1)).Single().Kind == CalendarEntryKind.CompletedLater, "Leap/month boundary misclassified a late completion.");
            var offset = Cycle("offset", "day", "2026-12-11", First, "本地日期");
            offset.CompletedAt = new DateTimeOffset(2026, 12, 11, 23, 45, 0, TimeSpan.FromHours(-3));
            history = new List<CalendarCompletion> { offset };
            Check(CalendarView.ForDate(tasks, history, First, First.AddDays(1)).Single().CountsAsCompleted && CalendarView.ForDate(tasks, history, First.AddDays(1), First.AddDays(1)).Count == 0, "Stored local completion date was shifted by timezone conversion.");
        }

        static void MonthGrid()
        {
            var late = Task("late", First.AddDays(-11));
            var early = Task("early", First.AddDays(4));
            var normal = Task("normal", First);
            var removed = Complete(Task("deleted", First.AddDays(5)), First.AddDays(6));
            removed.IsDeleted = true;
            var tasks = new List<TodoItem> { late, early, normal, Task("overdue", First.AddMonths(-2)), Task("pending", First.AddDays(1)) };
            var completions = new List<CalendarCompletion>
            {
                Complete(late, First), Complete(early, First.AddDays(-1)), Complete(normal, First), removed, removed,
                Cycle("month", "month", "2026-12", First, "月计划"), Cycle("year", "year", "2026", First.AddDays(2), "年计划")
            };
            var marks = CalendarView.MonthMarks(tasks, completions, First.AddHours(6), First.AddHours(15));
            Check(marks.Count == 42 && marks.Keys.Min() == new DateTime(2026, 11, 30)
                && marks.Keys.Max() == new DateTime(2027, 1, 10), "Calendar grid must include the two partial weeks.");
            foreach (var cell in marks)
            {
                var expected = CalendarView.Mark(CalendarView.ForDate(tasks, completions, cell.Key, First));
                Check(cell.Value.Total == expected.Total && cell.Value.Completed == expected.Completed && cell.Value.References == expected.References
                    && cell.Value.Symbol == expected.Symbol, "Month grid disagrees with selected day at " + cell.Key);
            }
            Check(marks[First].Total == 3 && marks[First].Completed == 2 && marks[First.AddDays(2)].Symbol == "",
                "A recurring completion affected the daily star.");
            Check(CalendarView.MonthMarks(tasks, completions, DateTime.MinValue, First).ContainsKey(DateTime.MinValue)
                && CalendarView.MonthMarks(tasks, completions, DateTime.MaxValue, First).ContainsKey(DateTime.MaxValue.Date),
                "Calendar mark collection overflowed the supported date range.");
        }

        internal static void Periods(string runRoot)
        {
            string path = Path.Combine(runRoot, "calendar-periods");
            DateTime nov = First.AddMonths(-1), jan = First.AddMonths(1), previousYear = First.AddYears(-1);
            string bill, backup, removed, annual;
            using (var store = new TodoStore(path))
            {
                annual = store.Add("year", "旧年度计划", previousYear).Id;
                store.SetCompleted(annual, true, previousYear);
                bill = store.Add("month", "收集发票", nov).Id;
                backup = store.Add("month", "月度备份", nov).Id;
                removed = store.Add("month", "即将停用", nov).Id;
                store.Move(backup, bill, false, nov);
                store.SetCompleted(bill, true, nov);
                store.Rename(bill, "核对发票", nov.AddDays(1));
                store.Rename(annual, "年度体检", First);
                store.Rename(bill, "开票清单", First);
                store.Move(bill, backup, false, First);
                store.Delete(removed, First);
                store.SetCompleted(annual, true, First);
                store.SetCompleted(bill, true, First);
                store.SetCompleted(bill, false, First);
                store.Add("month", "十二月起新增", First);
                store.Add("day", "不属于月年周期", First);
            }
            using (var store = new TodoStore(path))
            {
                Func<string, DateTime, IList<CalendarEntry>> list = (scope, date) =>
                    CalendarView.ForPeriod(scope, date, First, store.Tasks, store.CompletedHistory, store.History);
                int count = store.History.Count;
                var past = list("month", nov);
                Check(past.Count == 3 && past[0].Id == backup && past[1].Id == bill && past[2].Id == removed,
                    "A later list change altered the older period's order or membership.");
                Check(past.All(e => e.Task == null && e.Period == "2026-11") && past[1].IsCompleted && past[1].Title == "核对发票"
                    && past[1].Completion.CompletedAt.Date == nov && past[2].IsDeleted && past[2].CountsAsUnfinished,
                    "Historical titles, completion, read-only or later deletion state is wrong.");
                Check(list("month", nov.AddMonths(-1)).Count == 0, "A recurring plan appeared before its creation period.");
                var current = list("month", First.AddDays(-10));
                Check(current.Count == 3 && current[0].Id == bill && current[1].Id == backup && current[0].Title == "开票清单"
                    && current.All(e => e.Task != null && e.Period == "2026-12" && !e.IsCompleted && e.Completion == null),
                    "Current month ignored undo, exclusions or the current checklist order.");
                var lastAnnual = list("year", previousYear).Single();
                var currentAnnual = list("year", nov).Single();
                Check(lastAnnual.Task == null && lastAnnual.IsCompleted && lastAnnual.Title == "旧年度计划"
                    && currentAnnual.Task != null && currentAnnual.Title == "年度体检" && currentAnnual.CountsAsCompleted,
                    "A month boundary changed the active year, or the annual history leaked into it.");
                Check(list("month", jan).All(e => e.Task == null && e.Period == "2027-01" && !e.IsCompleted && e.Id != removed)
                    && list("month", jan).Count == 3 && list("year", jan).Single().CountsAsUnfinished,
                    "Next cycle inherited active completion state or a permanently removed task.");
                Check(store.History.Count == count, "Reading a period generated synthetic events.");
                store.SetCompleted(bill, true, First.AddDays(1));
                Check(list("month", First).Single(e => e.Id == bill).Completion.CompletedAt.Date == First.AddDays(1)
                    && !list("month", jan).Single(e => e.Id == bill).IsCompleted, "Re-completion leaked into another period.");
                store.Delete(bill, First.AddDays(1));
                Check(!list("month", First).Any(e => e.Id == bill) && !list("month", jan).Any(e => e.Id == bill)
                    && list("month", nov).Single(e => e.Id == bill).IsCompleted, "Deletion rewrote a previous cycle or left a live row.");
                var day = CalendarView.ForDate(store.Tasks, store.CompletedHistory, First.AddDays(1), First);
                Check(day.Single(e => e.Id == bill).IsDeleted, "Deletion erased the completion-day review.");
                AssertMark(day, "", 0, 0, 0);
                store.SetCompleted(annual, false, First);
                Check(!list("year", First).Single().IsCompleted && list("year", previousYear).Single().IsCompleted,
                    "Undo affected the previous annual cycle.");
                store.SetCompleted(backup, true, jan);
                Check(!list("month", First).Single(e => e.Id == backup).IsCompleted && list("month", jan).Single(e => e.Id == backup).IsCompleted,
                    "A clock rollback assigned a recorded completion to the wrong cycle.");
            }
        }

        static void Geometry()
        {
            foreach (Rect work in new[] { new Rect(0, 0, 800, 560), new Rect(-1280, 40, 1280, 680), new Rect(-640, -360, 640, 360), new Rect(0, 0, 240, 180) })
            {
                Rect fitted = CalendarGeometry.Clamp(new Rect(work.Right - 3, work.Bottom - 2, 900, 900), work);
                Check(work.Contains(fitted) && fitted.Width > 0 && fitted.Height > 0, "Window escaped a small/negative-coordinate working area.");
                fitted = CalendarGeometry.Clamp(new Rect(-10000, -10000, 520, 640), work);
                Check(work.Contains(fitted), "Off-screen window position was not clamped.");
            }
            foreach (double dpi in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                Rect area = CalendarGeometry.FromDevice(new Rect(-1920, 60, 1920, 1020), new Matrix(1 / dpi, 0, 0, 1 / dpi, 0, 0));
                Check(Math.Abs(area.Left + 1920 / dpi) < 0.001 && Math.Abs(area.Height - 1020 / dpi) < 0.001, "Working area did not convert from device pixels to DIP.");
                Check(area.Contains(CalendarGeometry.Clamp(new Rect(-5, -5, 520, 640), area)), "DPI-scaled window escaped its working area.");
            }
        }

        static TodoItem Task(string id, DateTime day)
        {
            string period = TodoStore.Period("day", day);
            var item = new TodoItem { Id = id, Scope = "day", Title = id, CreatedPeriod = period, ScheduledDate = period };
            item.Completion[period] = false; return item;
        }
        static CalendarCompletion Complete(TodoItem task, DateTime actual)
        {
            task.Completion[task.CreatedPeriod] = true; task.CompletedOn = TodoStore.Period("day", actual);
            return new CalendarCompletion { Id = task.Id, Scope = task.Scope, Title = task.Title, Period = task.CreatedPeriod, ScheduledDate = task.ScheduledDate, CompletedAt = new DateTimeOffset(actual, TimeSpan.FromHours(8)), Sequence = 1 };
        }
        static CalendarCompletion Cycle(string id, string scope, string period, DateTime actual, string title)
        {
            return new CalendarCompletion { Id = id, Scope = scope, Title = title, Period = period, CompletedAt = new DateTimeOffset(actual, TimeSpan.FromHours(8)), Sequence = 1 };
        }
        static void Undo(TodoItem task) { task.Completion[task.CreatedPeriod] = false; task.CompletedOn = null; }
        static int CountCompletions(IList<TodoItem> tasks, IList<CalendarCompletion> history, DateTime first, int days, DateTime today)
        {
            int count = 0;
            for (int offset = 0; offset < days; offset++) count += CalendarView.Mark(CalendarView.ForDate(tasks, history, first.AddDays(offset), today)).Completed;
            return count;
        }
        static void AssertMark(IEnumerable<CalendarEntry> rows, string symbol, int total, int completed, int references)
        {
            CalendarDayMark mark = CalendarView.Mark(rows);
            Check(mark.Symbol == symbol && mark.Total == total && mark.Completed == completed && mark.References == references,
                "Unexpected day mark: " + mark.Symbol + " total=" + mark.Total + " completed=" + mark.Completed + " references=" + mark.References);
        }
        static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    }
}
