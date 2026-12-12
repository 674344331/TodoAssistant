using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace DeskTodo
{
    internal enum CalendarEntryKind { Pending, Completed, CompletedLater, CompletedEarlier }

    internal sealed class CalendarEntry
    {
        internal string Id, Scope, Period, Title;
        internal DateTime? PlannedDay;
        internal bool IsCompleted, IsDeleted;
        internal CalendarEntryKind Kind;
        internal TodoItem Task;
        internal CalendarCompletion Completion;
        internal string Key { get { return Id + "/" + Period; } }
        internal bool CountsAsCompleted { get { return Kind == CalendarEntryKind.Completed; } }
        internal bool CountsAsUnfinished { get { return Kind == CalendarEntryKind.Pending || Kind == CalendarEntryKind.CompletedLater; } }
        internal bool IsReference { get { return Kind == CalendarEntryKind.CompletedLater || Kind == CalendarEntryKind.CompletedEarlier; } }
    }

    internal sealed class CalendarDayMark
    {
        internal int Total, Completed, References;
        internal string Symbol { get { return Total == 0 ? (References > 0 ? "↗" : "") : Completed == Total ? "★" : Completed == 0 ? "○" : "◐"; } }
        internal string Description { get { return Total == 0 ? (References > 0 ? "仅有提前完成关联" : "无日计划") : Completed == Total ? "当日全部完成" : Completed == 0 ? "当日未完成" : "当日部分完成"; } }
        internal void Add(CalendarEntryKind kind)
        {
            if (kind == CalendarEntryKind.CompletedEarlier) { References++; return; }
            Total++;
            if (kind == CalendarEntryKind.Completed) Completed++;
        }
    }

    internal static class CalendarView
    {
        // A cell is a daily result. Recurring completions are available for
        // review on their actual date but belong to a separate progress count.
        internal static IDictionary<DateTime, CalendarDayMark> MonthMarks(IList<TodoItem> tasks,
            IList<CalendarCompletion> completions, DateTime selected, DateTime today)
        {
            var marks = new Dictionary<DateTime, CalendarDayMark>();
            DateTime month = new DateTime(selected.Year, selected.Month, 1);
            int offset = ((int)month.DayOfWeek + 6) % 7;
            for (int i = 0; i < 42; i++)
            {
                long ticks = month.Ticks + (i - offset) * TimeSpan.TicksPerDay;
                if (ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
                    marks.Add(new DateTime(ticks), new CalendarDayMark());
            }

            // Bucket each plan once instead of building and sorting 42 daily lists.
            var effective = EffectiveCompletions(completions.Where(c => c.Scope == "day"));
            today = today.Date;
            CalendarDayMark mark;
            foreach (TodoItem task in tasks)
            {
                if (task.Scope != "day" || effective.ContainsKey(task.Id + "/" + task.CreatedPeriod)) continue;
                DateTime planned = TodoStore.ScheduledDay(task);
                if (marks.TryGetValue(planned, out mark)) mark.Add(CalendarEntryKind.Pending);
                if (planned < today && !TodoStore.IsCompleted(task, today) && marks.TryGetValue(today, out mark))
                    mark.Add(CalendarEntryKind.Pending);
            }
            foreach (CalendarCompletion done in effective.Values)
            {
                DateTime actual = done.CompletedAt.Date, planned = PlannedDay(done).Value;
                if (marks.TryGetValue(actual, out mark)) mark.Add(CalendarEntryKind.Completed);
                if (planned != actual && marks.TryGetValue(planned, out mark)) mark.Add(KindOnPlannedDay(actual, planned));
            }
            return marks;
        }

        internal static IList<CalendarEntry> ForPeriod(string scope, DateTime selected, DateTime today,
            IList<TodoItem> tasks, IList<CalendarCompletion> completions, IList<TodoEvent> history)
        {
            if (scope != "month" && scope != "year") throw new ArgumentException("请选择月计划或年计划。", "scope");
            string period = TodoStore.Period(scope, selected);
            int relative = String.CompareOrdinal(period, TodoStore.Period(scope, today));
            var done = EffectiveCompletions(completions.Where(c => c.Scope == scope && c.Period == period));
            var rows = new List<CalendarEntry>();
            if (relative < 0)
            {
                var active = new HashSet<string>(tasks.Where(t => t.Scope == scope).Select(t => t.Id), StringComparer.Ordinal);
                foreach (var row in HistoricalPlans(scope, period, history))
                {
                    row.IsDeleted = !active.Contains(row.Id);
                    rows.Add(row);
                }
            }
            else
            {
                // Preserve manual ordering and ignore tasks created in a later
                // period after a clock rollback. Previewing writes no events.
                foreach (TodoItem task in tasks)
                {
                    if (task.Scope != scope || String.CompareOrdinal(task.CreatedPeriod, period) > 0) continue;
                    rows.Add(new CalendarEntry
                    {
                        Id = task.Id, Title = task.Title, Period = period, Scope = scope,
                        Task = relative == 0 ? task : null
                    });
                }
            }
            foreach (CalendarEntry row in rows)
            {
                CalendarCompletion completion;
                if (!done.TryGetValue(row.Key, out completion)) continue;
                row.Completion = completion; row.IsCompleted = true; row.Kind = CalendarEntryKind.Completed;
            }
            return rows;
        }

        // History is in commit order. Replay only the list operations through
        // the end of the selected period, not subsequent renames or deletions.
        // Completion and undo are already resolved per cycle by CompletedHistory.
        static IEnumerable<CalendarEntry> HistoricalPlans(string scope, string period, IList<TodoEvent> history)
        {
            var order = new LinkedList<CalendarEntry>();
            var byId = new Dictionary<string, LinkedListNode<CalendarEntry>>(StringComparer.Ordinal);
            foreach (TodoEvent e in history)
            {
                if (e.Scope != scope || String.CompareOrdinal(e.Period, period) > 0) continue;
                if (e.Action == "新建")
                {
                    byId.Add(e.Id, order.AddLast(new CalendarEntry { Id = e.Id, Scope = scope, Period = period, Title = e.Title }));
                    continue;
                }
                LinkedListNode<CalendarEntry> node, target;
                if (!byId.TryGetValue(e.Id, out node)) continue;
                if (e.Action == "修改") node.Value.Title = e.Title;
                else if (e.Action == "永久删除") { order.Remove(node); byId.Remove(e.Id); }
                else if (e.Action == "排序" && byId.TryGetValue(e.TargetId, out target))
                {
                    order.Remove(node);
                    if (e.After == true) order.AddAfter(target, node); else order.AddBefore(target, node);
                }
            }
            return order;
        }

        internal static IList<CalendarEntry> ForDate(IList<TodoItem> tasks, IList<CalendarCompletion> completed, DateTime date, DateTime today)
        {
            date = date.Date; today = today.Date;
            var rows = new Dictionary<string, CalendarEntry>(StringComparer.Ordinal);
            var effective = EffectiveCompletions(completed);
            var active = tasks.ToDictionary(t => t.Id, StringComparer.Ordinal);
            foreach (TodoItem task in tasks.Where(t => t.Scope == "day"))
            {
                DateTime planned = TodoStore.ScheduledDay(task);
                if (planned == date || (date == today && planned < today && !TodoStore.IsCompleted(task, today)))
                {
                    CalendarEntry row = FromTask(task, effective, today); rows[row.Key] = row;
                }
            }
            foreach (CalendarCompletion done in effective.Values)
            {
                DateTime? planned = PlannedDay(done);
                // A completion counts only on its actual date. The planned day
                // keeps a later/earlier reference, including after permanent
                // deletion removed the active task. Both dates use one cycle key.
                if (done.CompletedAt.Date != date && (!planned.HasValue || planned.Value != date)) continue;
                CalendarEntry row = FromCompletion(done, active, today);
                row.Kind = done.CompletedAt.Date == date ? CalendarEntryKind.Completed : KindOnPlannedDay(done.CompletedAt.Date, planned.Value);
                rows[row.Key] = row;
            }
            return rows.Values.OrderBy(e => e.CountsAsUnfinished ? 0 : e.CountsAsCompleted ? 1 : 2)
                .ThenBy(e => e.PlannedDay ?? date).ThenBy(e => e.Title, StringComparer.Ordinal).ToList();
        }

        internal static IList<CalendarEntry> Future(IList<TodoItem> tasks, IList<CalendarCompletion> completed, DateTime today, int days)
        {
            today = today.Date;
            var rows = new Dictionary<string, CalendarEntry>(StringComparer.Ordinal);
            var effective = EffectiveCompletions(completed);
            var active = tasks.ToDictionary(t => t.Id, StringComparer.Ordinal);
            Func<DateTime, bool> inRange = delegate(DateTime date) { return date > today && (days <= 0 || (date - today).Days <= days); };
            foreach (TodoItem task in tasks.Where(t => t.Scope == "day" && inRange(TodoStore.ScheduledDay(t))))
            {
                CalendarEntry row = FromTask(task, effective, today);
                if (row.Completion != null && row.Completion.IsDeleted) continue;
                rows[row.Key] = row;
            }
            foreach (CalendarCompletion done in effective.Values.Where(e => e.Scope == "day" && !e.IsDeleted && active.ContainsKey(e.Id) && inRange(PlannedDay(e).Value)))
            {
                CalendarEntry row = FromCompletion(done, active, today);
                row.Kind = KindOnPlannedDay(done.CompletedAt.Date, row.PlannedDay.Value); rows[row.Key] = row;
            }
            return rows.Values.OrderBy(e => e.PlannedDay.Value).ThenBy(e => e.Title, StringComparer.Ordinal).ToList();
        }

        static CalendarEntry FromTask(TodoItem task, IDictionary<string, CalendarCompletion> completed, DateTime today)
        {
            CalendarCompletion done;
            completed.TryGetValue(task.Id + "/" + task.CreatedPeriod, out done);
            DateTime planned = TodoStore.ScheduledDay(task);
            var row = new CalendarEntry
            {
                Id = task.Id, Scope = task.Scope, Period = task.CreatedPeriod, Title = task.Title,
                PlannedDay = planned, IsCompleted = TodoStore.IsCompleted(task, today),
                Task = task, Completion = done, Kind = CalendarEntryKind.Pending
            };
            if (done != null) row.Kind = KindOnPlannedDay(done.CompletedAt.Date, planned);
            return row;
        }

        static CalendarEntry FromCompletion(CalendarCompletion done, IDictionary<string, TodoItem> active, DateTime today)
        {
            TodoItem task; active.TryGetValue(done.Id, out task);
            if (done.IsDeleted) task = null;
            bool currentTitle = task != null && (done.Scope == "day" || done.Period == TodoStore.Period(done.Scope, today));
            return new CalendarEntry
            {
                Id = done.Id, Scope = done.Scope, Period = done.Period, Title = currentTitle ? task.Title : done.Title,
                PlannedDay = PlannedDay(done), IsCompleted = true, IsDeleted = done.IsDeleted,
                Task = task, Completion = done, Kind = CalendarEntryKind.Completed
            };
        }

        static DateTime? PlannedDay(CalendarCompletion done)
        {
            return done.Scope == "day" ? (DateTime?)DateTime.ParseExact(done.ScheduledDate ?? done.Period, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        static CalendarEntryKind KindOnPlannedDay(DateTime completed, DateTime planned)
        {
            return completed < planned ? CalendarEntryKind.CompletedEarlier : completed > planned ? CalendarEntryKind.CompletedLater : CalendarEntryKind.Completed;
        }

        static IDictionary<string, CalendarCompletion> EffectiveCompletions(IEnumerable<CalendarCompletion> completed)
        {
            // TodoStore supplies effective (undo-aware) history. This defensive
            // dedup also keeps repeated snapshots from counting one cycle twice.
            var result = new Dictionary<string, CalendarCompletion>(StringComparer.Ordinal);
            foreach (CalendarCompletion entry in completed)
            {
                string key = entry.Id + "/" + entry.Period; CalendarCompletion previous;
                if (!result.TryGetValue(key, out previous) || entry.Sequence > previous.Sequence) result[key] = entry;
            }
            return result;
        }

        internal static CalendarDayMark Mark(IEnumerable<CalendarEntry> unfilteredRows)
        {
            var mark = new CalendarDayMark();
            foreach (CalendarEntry row in unfilteredRows) if (row.Scope == "day") mark.Add(row.Kind);
            return mark;
        }
    }

    internal static class CalendarGeometry
    {
        internal static Rect FromDevice(Rect physicalWorkArea, Matrix fromDevice)
        {
            return new Rect(fromDevice.Transform(physicalWorkArea.TopLeft), fromDevice.Transform(physicalWorkArea.BottomRight));
        }
        internal static Rect Clamp(Rect requested, Rect workArea)
        {
            double margin = Math.Min(8, Math.Min(workArea.Width, workArea.Height) / 10);
            double maxWidth = Math.Max(1, workArea.Width - margin * 2), maxHeight = Math.Max(1, workArea.Height - margin * 2);
            double width = Math.Min(Math.Max(1, requested.Width), maxWidth), height = Math.Min(Math.Max(1, requested.Height), maxHeight);
            double left = Math.Max(workArea.Left + margin, Math.Min(requested.Left, workArea.Right - margin - width));
            double top = Math.Max(workArea.Top + margin, Math.Min(requested.Top, workArea.Bottom - margin - height));
            return new Rect(left, top, width, height);
        }
    }
}
