using System;
using System.IO;
using System.Linq;
using System.Text;

namespace DeskTodo
{
    internal static class SchedulingTests
    {
        internal static void Run(string root)
        {
            string directory = Path.Combine(root, "schedule-" + Guid.NewGuid().ToString("N"));
            DateTime today = new DateTime(2026, 12, 31, 16, 20, 0);
            string id, legacyId, monthId;
            using (var store = new TodoStore(directory))
            {
                var legacy = store.Add("day", "旧任务", today.AddDays(-1)); legacyId = legacy.Id;
                Check(TodoStore.ScheduledDay(legacy) == today.Date.AddDays(-1), "Legacy scheduled day fallback failed.");
                byte[] previousLog = File.ReadAllBytes(Path.Combine(Path.Combine(directory, "logs/day"), "2026-12-30.log"));
                var future = store.Add("day", "明年第一天", today, today.AddDays(1)); id = future.Id;
                Check(!TodoStore.IsVisible(future, "day", today), "Future task appeared today.");
                Check(TodoStore.IsVisible(future, "day", today.AddDays(1)), "Scheduled task was absent on its day.");
                Check(TodoStore.IsVisible(future, "day", today.AddDays(2)), "Unfinished task stopped carrying over.");
                Check(future.CreatedPeriod == "2026-12-31" && future.ScheduledDate == "2027-01-01", "Schedule replaced original log period.");
                Check(store.History.Last().Version == 2 && store.History.Last().Timestamp.StartsWith("2026-12-31"), "Scheduled event forged creation time or legacy format.");
                string[] backups = Directory.GetDirectories(Path.Combine(directory, "backups"), "before-scheduling-v2-*");
                Check(backups.Length == 1, "Expected one format-upgrade backup.");
                Check(File.ReadAllBytes(Path.Combine(Path.Combine(backups[0], "logs/day"), "2026-12-30.log")).SequenceEqual(previousLog), "Pre-upgrade backup changed legacy data.");
                Check(!File.Exists(Path.Combine(Path.Combine(backups[0], "logs/day"), "2026-12-31.log")), "Upgrade backup contains new-format event.");
                store.Reschedule(id, today.AddDays(3), today);
                Check(!TodoStore.IsVisible(store.Tasks.Single(t => t.Id == id), "day", today.AddDays(1)), "Reschedule left task on former day.");
                Check(Directory.GetDirectories(Path.Combine(directory, "backups"), "before-scheduling-v2-*").Length == 1, "Repeated upgrade backup.");
                store.SetCompleted(id, true, today); // Early completion belongs to actual day.
                Check(TodoStore.IsVisible(store.Tasks.Single(t => t.Id == id), "day", today), "Early work completed today was hidden from today's list.");
                Check(!TodoStore.IsVisible(store.Tasks.Single(t => t.Id == id), "day", today.AddDays(3)), "Early-completed task resurfaced on its planned day.");
                var done = store.CompletedHistory.Single();
                Check(done.CompletedAt.Date == today.Date && done.ScheduledDate == "2027-01-03", "Early completion used planned day for history.");
                Throws(delegate { store.Reschedule(id, today.AddDays(2), today); }, "Completed task was rescheduled.");
                store.SetCompleted(id, false, today.AddDays(1));
                Check(!TodoStore.IsVisible(store.Tasks.Single(t => t.Id == id), "day", today.AddDays(1)), "Undo exposed an unfinished future task before its planned day.");
                Check(store.CompletedHistory.Count == 0, "Undo completion remained in effective completion count.");
                store.SetCompleted(id, true, today.AddDays(2));
                Check(TodoStore.IsVisible(store.Tasks.Single(t => t.Id == id), "day", today.AddDays(2)), "Re-completed work disappeared on the actual completion day.");
                Check(store.CompletedHistory.Single().CompletedAt.Date == today.Date.AddDays(2), "Re-completion retained old completion day.");
                Check(!TodoStore.IsVisible(store.Tasks.Single(t => t.Id == id), "day", today.AddDays(4)), "Completed old task still carried over.");
                store.Delete(id, today.AddDays(2));
                Check(store.CompletedHistory.Single().IsDeleted, "Deleted completion vanished from calendar.");
                var month = store.Add("month", "每月总结", today); monthId = month.Id;
                store.SetCompleted(month.Id, true, today);
                store.SetCompleted(month.Id, true, today.AddMonths(1));
                Check(store.CompletedHistory.Count(e => e.Id == month.Id) == 2, "Recurring completions overwrote previous period.");
                store.SetCompleted(month.Id, false, today.AddMonths(1));
                Check(store.CompletedHistory.Count(e => e.Id == month.Id) == 1 && store.CompletedHistory.Single(e => e.Id == month.Id).Period == "2026-12", "Undo in new period modified past period.");
                Throws(delegate { store.Reschedule(month.Id, today, today); }, "Monthly task accepted a daily schedule.");
                store.Reschedule(legacyId, new DateTime(2028, 2, 29), today);
                var sameDay = store.Add("day", "当天完成保留删除线", today, today);
                store.SetCompleted(sameDay.Id, true, today);
                Check(TodoStore.IsVisible(store.Tasks.Single(t => t.Id == sameDay.Id), "day", today), "Same-day completion disappeared prematurely.");
                store.SetCompleted(sameDay.Id, false, today);
                Check(store.Tasks.Single(t => t.Id == sameDay.Id).CompletedOn == null, "Undo retained effective completion day.");
            }
            using (var store = new TodoStore(directory))
            {
                Check(TodoStore.ScheduledDay(store.Tasks.Single(t => t.Id == legacyId)) == new DateTime(2028, 2, 29), "Leap-day reschedule did not survive replay.");
                Check(store.CompletedHistory.Count == 2 && store.CompletedHistory.Any(e => e.Id == id && e.IsDeleted), "Completed calendar did not survive replay.");
                Check(store.CompletedHistory.Single(e => e.Id == monthId).Period == "2026-12", "Past recurrence history changed on load.");
            }
            string blocked = Path.Combine(root, "schedule-blocked-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(blocked); File.WriteAllText(Path.Combine(blocked, "backups"), "blocked", new UTF8Encoding(false));
            using (var store = new TodoStore(blocked))
            {
                Throws(delegate { store.Add("day", "不能丢失回退备份", today, today.AddDays(1)); }, "New-format write succeeded without required backup.");
                Check(store.History.Count == 0 && store.Tasks.Count == 0, "Failed migration changed in-memory state.");
            }
            // V1 must never silently accept scheduling fields: old readers would
            // ignore those fields and present tomorrow's task as today's task.
            string invalid = Path.Combine(root, "schedule-invalid-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(invalid, "logs/day"));
            string payload = "{\"Version\":1,\"Sequence\":1,\"Timestamp\":\"2026-12-31T10:00:00.0000000+08:00\",\"Action\":\"新建\",\"Id\":\"" + Guid.NewGuid().ToString("N") + "\",\"Scope\":\"day\",\"Period\":\"2026-12-31\",\"Title\":\"bad\",\"ScheduledDate\":\"2027-01-01\"}\n";
            File.WriteAllText(Path.Combine(invalid, "logs/day/2026-12-31.log"), payload, new UTF8Encoding(false));
            Throws(delegate { using (var ignored = new TodoStore(invalid)) { } }, "Legacy event accepted a scheduling extension.");
            Console.WriteLine("PASS scheduling: future/carryover, reschedule, leap day, early completion, undo, deleted/recurring history, legacy replay and required upgrade backup.");
        }

        static void Check(bool passed, string message) { if (!passed) throw new Exception(message); }
        static void Throws(Action action, string message)
        {
            bool threw = false; try { action(); } catch (Exception) { threw = true; }
            Check(threw, message);
        }
    }
}
