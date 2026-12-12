using System;
using System.IO;
using System.Linq;

namespace DeskTodo
{
    internal static class TodayCompletionTests
    {
        internal static void Run(string root)
        {
            string dir = Path.Combine(root, "today-done-" + Guid.NewGuid().ToString("N"));
            DateTime today = new DateTime(2026, 12, 11, 23, 59, 0);
            string late, early, same, tomorrow;
            using (var store = new TodoStore(dir))
            {
                late = store.Add("day", "昨天安排今天完成", today.AddDays(-1)).Id;
                early = store.Add("day", "明天安排今天提前完成", today, today.AddDays(1)).Id;
                same = store.Add("day", "今天安排今天完成", today).Id;
                tomorrow = store.Add("day", "明天未完成", today, today.AddDays(1)).Id;
                foreach (string id in new[] { late, early, same }) store.SetCompleted(id, true, today);
                var visible = store.Tasks.Where(t => TodoStore.IsVisible(t, "day", today)).ToList();
                Check(visible.Count == 3 && visible.All(t => TodoStore.IsCompleted(t, today)), "Today's early, on-time and late completions must all stay visible.");
                Check(!visible.Any(t => t.Id == tomorrow), "An unfinished future plan leaked into today's list.");
                store.Move(late, same, true, today);
                Check(store.Tasks.Where(t => TodoStore.IsVisible(t, "day", today)).Select(t => t.Id).SequenceEqual(new[] { early, same, late }), "Retaining completed work changed manual ordering.");
                Check(ReminderScheduler.BuildNotice(today, store.Tasks, false) == null, "Today's completed rows incorrectly increased pending reminders.");
            }
            using (var store = new TodoStore(dir))
            {
                foreach (string id in new[] { late, early, same })
                {
                    TodoItem item = store.Tasks.Single(t => t.Id == id);
                    Check(TodoStore.IsVisible(item, "day", today), "Reload hid a task completed today.");
                    Check(!TodoStore.IsVisible(item, "day", today.AddMinutes(2)), "Yesterday's completed row remained after midnight.");
                }
                Check(store.CompletedHistory.Count == 3, "Moving completed work out of today's list erased its history.");
                Check(TodoStore.IsVisible(store.Tasks.Single(t => t.Id == tomorrow), "day", today.AddMinutes(2)), "New day did not reveal its unfinished plan.");
                store.SetCompleted(late, false, today);
                Check(TodoStore.IsVisible(store.Tasks.Single(t => t.Id == late), "day", today) && !TodoStore.IsCompleted(store.Tasks.Single(t => t.Id == late), today), "Inline undo must restore the overdue row.");
                store.SetCompleted(early, false, today);
                Check(!TodoStore.IsVisible(store.Tasks.Single(t => t.Id == early), "day", today), "Undo of early completion should return the task to future plans.");
                Check(ReminderScheduler.BuildNotice(today, store.Tasks, false).Total == 1, "Only the reopened overdue task should be counted as pending.");
                store.Delete(same, today);
                Check(!store.Tasks.Any(t => t.Id == same) && store.CompletedHistory.Any(e => e.Id == same && e.IsDeleted), "Permanent deletion must remove the row but retain completed history.");
            }
        }
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    }
}
