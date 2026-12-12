using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;

namespace DeskTodo
{
    internal static class ReminderTests
    {
        static readonly DateTime Start = new DateTime(2026, 12, 11, 9, 59, 59);
        internal static void Run(string root)
        {
            Options(); Counts(); HourlyAndRestart(root); CustomAndWindow(root);
            BusyAndEmpty(root); SuspensionAndClock(root); MidnightGap(root); DisabledAndReconfigured(root);
            DamagedStateAndWriteFailure(root); LazySnapshot(root); BubblePlacement(); DeliveryPolicy();
        }
        static void Check(bool value, string message) { if (!value) throw new Exception("Reminder: " + message); }
        static string DirectoryFor(string root) { string path = Path.Combine(root, "reminder-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }
        static List<TodoItem> Tasks()
        {
            return new List<TodoItem> { Item("today", "day", "2026-12-11"), Item("old", "day", "2026-12-10"), Item("future", "day", "2026-12-12"), Item("month", "month", "2026-12"), Item("year", "year", "2026") };
        }
        static TodoItem Item(string id, string scope, string period) { return new TodoItem { Id = id, Scope = scope, Title = id, CreatedPeriod = period, ScheduledDate = scope == "day" ? period : null }; }
        static void Options()
        {
            var options = new ReminderOptions(); Check(!options.Normalize() && options.Enabled && options.Mode == "hourly" && options.Channel == "smart", "defaults differ from approved behavior");
            string normalized; int minute;
            Check(ReminderOptions.TryNormalizeTimes("14:30，9:00;09:00\n18:15", out normalized) && normalized == "09:00,14:30,18:15", "custom times must normalize/deduplicate chronologically");
            foreach (string value in new[] { "", "24:00", "-1:00", "09:60", "9:1", "09:00x", "09:00:00", "noon" }) Check(!ReminderOptions.TryParseTime(value, out minute), "invalid time accepted: " + value);
            Check(!ReminderOptions.TryNormalizeTimes("09:00,invalid", out normalized), "partially invalid schedule accepted");
            foreach (string channel in new[] { "smart", "edge", "system", "bubble" })
            {
                options.Channel = channel;
                Check(!options.Normalize() && options.Channel == channel, "lost supported channel " + channel);
            }
            options.Mode = "bad"; options.Channel = "bad"; options.Times = "noon"; options.StartTime = "99:00"; options.EndTime = null; options.BubbleSeconds = -1;
            Check(options.Normalize() && options.Mode == "hourly" && options.Channel == "smart" && options.Times == "09:00,14:30,18:00" && options.StartTime == "00:00" && options.EndTime == "23:59" && options.BubbleSeconds == 8, "invalid settings not normalized");
        }
        static void Counts()
        {
            var tasks = Tasks(); var notice = ReminderScheduler.BuildNotice(Start, tasks, false);
            Check(notice.Total == 2 && notice.TodayCount == 1 && notice.OverdueCount == 1, "future or recurring tasks leaked into reminder");
            tasks[0].Completion[tasks[0].CreatedPeriod] = true;
            tasks[1].ScheduledDate = "2026-12-15";
            Check(ReminderScheduler.BuildNotice(Start, tasks, false) == null, "completed/rescheduled tasks still counted");
            tasks[2].ScheduledDate = "2026-12-10";
            notice = ReminderScheduler.BuildNotice(Start, tasks, false);
            Check(notice.Total == 1 && notice.OverdueCount == 1, "rescheduled past date not counted");
            var sample = ReminderScheduler.BuildNotice(Start, new List<TodoItem>(), true);
            Check(sample.Total == 0 && sample.IsTest && sample.Title.Contains("测试提醒"), "test reminder missing when queue is empty");
            Check(!notice.IsTest && !notice.Title.Contains("测试提醒") && ReminderScheduler.BuildNotice(Start, Tasks(), true).IsTest, "test messages are indistinguishable from scheduled reminders");
        }
        static void HourlyAndRestart(string root)
        {
            string dir = DirectoryFor(root); var tasks = Tasks(); var options = new ReminderOptions();
            var scheduler = new ReminderScheduler(dir, Start);
            DateTime due = Start.AddSeconds(3);
            Check(scheduler.Poll(due, options, false, tasks) != null, "hour boundary missed by delayed UI tick");
            Check(scheduler.Poll(due.AddSeconds(2), options, false, tasks) == null, "same minute repeated");
            Check(File.Exists(Path.Combine(dir, "reminders-state.json")), "dispatch state was not persisted");
            scheduler = new ReminderScheduler(dir, Start);
            Check(scheduler.Poll(due, options, false, tasks) == null, "restart/clock rollback repeated persisted slot");
            var restartedMidMinute = new ReminderScheduler(DirectoryFor(root), due);
            Check(restartedMidMinute.Poll(due.AddSeconds(10), options, false, tasks) == null, "startup replayed an already elapsed slot");
            DateTime next = new DateTime(2026, 12, 11, 11, 0, 0);
            var ready = new ReminderScheduler(dir, next.AddSeconds(-1));
            Check(ready.Poll(next, options, false, tasks) != null, "next hour did not dispatch after earlier high-water mark");
        }
        static void CustomAndWindow(string root)
        {
            var tasks = Tasks(); var options = new ReminderOptions { Mode = "custom", Times = "14:30,14:30,9:00", StartTime = "09:00", EndTime = "18:00" };
            DateTime time = new DateTime(2026, 12, 11, 14, 30, 0);
            var scheduler = new ReminderScheduler(DirectoryFor(root), time.AddSeconds(-1));
            Check(scheduler.Poll(time, options, false, tasks) != null && scheduler.Poll(time.AddSeconds(1), options, false, tasks) == null, "custom minute missed or duplicated");
            time = new DateTime(2026, 12, 11, 10, 0, 0); scheduler = new ReminderScheduler(DirectoryFor(root), time.AddSeconds(-1));
            Check(scheduler.Poll(time, options, false, tasks) == null, "custom mode accidentally dispatched every hour");
            options = new ReminderOptions { StartTime = "22:00", EndTime = "06:00" };
            foreach (int hour in new[] { 0, 6, 22, 23, 12 })
            {
                time = new DateTime(2026, 12, 11, hour, 0, 0); scheduler = new ReminderScheduler(DirectoryFor(root), time.AddSeconds(-1));
                Check((scheduler.Poll(time, options, false, tasks) != null) == (hour != 12), "overnight active window incorrect at " + hour);
            }
        }
        static void BusyAndEmpty(string root)
        {
            var options = new ReminderOptions { Mode = "custom", Times = "10:00,10:01" }; var tasks = Tasks();
            var scheduler = new ReminderScheduler(DirectoryFor(root), Start);
            Check(scheduler.Poll(Start.AddSeconds(1), options, true, tasks) == null, "editing was interrupted");
            Check(scheduler.Poll(Start.AddSeconds(61), options, true, tasks) == null, "second busy slot was not deferred");
            ReminderNotice notice = scheduler.Poll(Start.AddSeconds(62), options, false, tasks);
            Check(notice != null && notice.Total == 2 && notice.When.Minute == 1, "busy slots not merged to latest live summary");
            Check(scheduler.Poll(Start.AddSeconds(63), options, false, tasks) == null, "deferred summary repeated");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start);
            scheduler.Poll(Start.AddSeconds(1), options, true, tasks);
            Check(scheduler.Poll(Start.AddSeconds(2), options, false, new List<TodoItem>()) == null, "completed tasks still produced stale deferred message");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start);
            Check(scheduler.Poll(Start.AddSeconds(1), options, false, new List<TodoItem>()) == null, "empty schedule emitted a reminder");
            Check(scheduler.Poll(Start.AddSeconds(2), options, false, tasks) == null, "new task retriggered an empty slot");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start);
            options = new ReminderOptions { EndTime = "10:00" };
            scheduler.Poll(Start.AddSeconds(1), options, true, tasks);
            Check(scheduler.Poll(Start.AddSeconds(61), options, false, tasks) == null, "deferred notice escaped configured active window");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start);
            Check(scheduler.Poll(Start.AddSeconds(61), options, false, tasks) == null, "late tick delivered previous minute after active window ended");
        }
        static void SuspensionAndClock(string root)
        {
            var options = new ReminderOptions(); var tasks = Tasks(); string dir = DirectoryFor(root);
            var scheduler = new ReminderScheduler(dir, Start);
            Check(scheduler.Poll(Start.AddHours(3), options, false, tasks) == null, "waking replayed missed hours");
            Check(scheduler.Poll(Start.AddHours(3).AddSeconds(1), options, false, tasks) != null, "next actual boundary after waking was missed");
            Check(scheduler.Poll(Start, options, false, tasks) == null, "clock rollback emitted a reminder");
            Check(scheduler.Poll(Start.AddSeconds(1), options, false, tasks) == null, "rollback repeated consumed older time");
            DateTime midnight = new DateTime(2027, 1, 1, 0, 0, 0);
            scheduler = new ReminderScheduler(DirectoryFor(root), midnight.AddSeconds(-1));
            Check(scheduler.Poll(midnight, options, false, tasks) != null, "year rollover skipped midnight");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start);
            scheduler.Poll(Start.AddSeconds(1), options, true, tasks);
            Check(scheduler.Poll(Start.AddHours(2), options, false, tasks) == null, "suspension replayed stale busy notice");
        }
        static void MidnightGap(string root)
        {
            DateTime before = new DateTime(2026, 12, 11, 23, 58, 59), after = before.AddSeconds(66);
            foreach (bool overnight in new[] { false, true })
            {
                var options = new ReminderOptions { Mode = "custom", Times = "23:59,00:01",
                    StartTime = overnight ? "22:00" : "00:00", EndTime = overnight ? "06:00" : "23:59" };
                var scheduler = new ReminderScheduler(DirectoryFor(root), before);
                Check(scheduler.Poll(after, options, false, Tasks()) == null, "yesterday's skipped 23:59 slot sent a new-day notification");
                var next = scheduler.Poll(after.AddMinutes(1), options, false, Tasks());
                Check(next != null && next.TodayCount == 1 && next.OverdueCount == 2, "valid 00:01 slot lost or used the previous day's tasks");
                options.Times = "23:59,00:00";
                scheduler = new ReminderScheduler(DirectoryFor(root), before);
                Check(scheduler.Poll(after, options, false, Tasks()) != null && scheduler.Poll(after.AddSeconds(1), options, false, Tasks()) == null,
                    "true midnight slot was skipped or dispatched twice");
                options.Times = "23:59";
                scheduler = new ReminderScheduler(DirectoryFor(root), before);
                Check(scheduler.Poll(before.AddSeconds(1), options, true, Tasks()) == null && scheduler.Poll(after, options, false, Tasks()) == null,
                    "pending reminder from before midnight escaped into the next day");
            }
        }
        static void DisabledAndReconfigured(string root)
        {
            var options = new ReminderOptions { Enabled = false }; var scheduler = new ReminderScheduler(DirectoryFor(root), Start); var tasks = Tasks();
            Check(scheduler.Poll(Start.AddSeconds(1), options, false, tasks) == null, "disabled reminders dispatched");
            options.Enabled = true;
            Check(scheduler.Poll(Start.AddSeconds(2), options, false, tasks) == null, "enabling replayed current minute");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start); options = new ReminderOptions();
            scheduler.Poll(Start.AddSeconds(1), options, true, tasks); options.Enabled = false;
            Check(scheduler.Poll(Start.AddSeconds(2), options, false, tasks) == null, "turning off still emitted queued notice");
            scheduler = new ReminderScheduler(DirectoryFor(root), Start); options = new ReminderOptions();
            scheduler.Poll(Start.AddSeconds(1), options, true, tasks); options.Times = "11:30"; options.Mode = "custom";
            Check(scheduler.Poll(Start.AddSeconds(2), options, false, tasks) == null, "changed schedule retained stale busy notice");
        }
        static void DamagedStateAndWriteFailure(string root)
        {
            string dir = DirectoryFor(root), path = Path.Combine(dir, "reminders-state.json");
            File.WriteAllText(path, "broken");
            var scheduler = new ReminderScheduler(dir, Start); var options = new ReminderOptions();
            Check(!String.IsNullOrEmpty(scheduler.Warning) && Directory.GetFiles(dir, "*.corrupt-*").Length == 1, "corrupt reminder state not preserved/recovered");
            Check(scheduler.Poll(Start.AddSeconds(1), options, false, Tasks()) != null, "corrupt state permanently blocked future reminders");
            string occupied = Path.Combine(DirectoryFor(root), "not-a-directory"); File.WriteAllText(occupied, "keep");
            scheduler = new ReminderScheduler(occupied, Start);
            Check(scheduler.Poll(Start.AddSeconds(1), options, false, Tasks()) == null && !String.IsNullOrEmpty(scheduler.Warning), "state write failure emitted untracked notice");
            Check(File.ReadAllText(occupied) == "keep", "reminder failure modified existing file");
        }
        static void BubblePlacement()
        {
            var area = new Rect(-1920, -200, 1920, 1040);
            var desktop = ReminderBubble.BubbleBounds(Rect.Empty, "none", area, 292, 150);
            Check(area.Contains(desktop) && desktop.Right == area.Right - 12 && desktop.Bottom == area.Bottom - 12, "unanchored bubble was not inside the correct monitor");
            Check(ReminderBubble.BubbleBounds(Rect.Empty, "left", new Rect(-100, -75, 100, 75), 292, 150) == new Rect(-100, -75, 100, 75), "tiny work area did not clamp desktop bubble");
            foreach (string side in new[] { "left", "right", "top" })
            {
                Rect anchor = side == "left" ? new Rect(-1920, -200, 8, 64) : side == "right" ? new Rect(-8, 750, 8, 64) : new Rect(-1800, -200, 64, 8);
                Rect result = ReminderBubble.BubbleBounds(anchor, side, area, 292, 150);
                Check(area.Contains(result), "bubble escaped screen work area on " + side);
                Check(!result.IntersectsWith(anchor), "bubble covered its edge handle on " + side);
            }
            Check(ReminderBubble.BubbleBounds(new Rect(0, 0, 8, 50), "left", new Rect(0, 0, 200, 120), 292, 150) == new Rect(0, 0, 200, 120), "small work area was not clamped");
        }
        static void DeliveryPolicy()
        {
            Check(!ReminderDelivery.HasAnchor(Rect.Empty, "left") && !ReminderDelivery.HasAnchor(new Rect(1, 2, 0, 1), "top")
                && !ReminderDelivery.HasAnchor(new Rect(1, 2, 30, 10), "bottom"), "stale handle incorrectly selected edge delivery");
            foreach (bool docked in new[] { true, false })
            foreach (string channel in new[] { "smart", "edge", "system", "bubble" })
            {
                int sent = 0, opened = 0;
                ReminderDelivery.Dispatch(channel, docked, delegate { sent++; return true; }, delegate { opened++; });
                bool prefersPopup = channel == "bubble" || (channel != "system" && docked);
                Check(sent + opened == 1 && opened == (prefersPopup ? 1 : 0), "duplicate or incorrect delivery for " + channel);
            }
            int system = 0, fallback = 0;
            ReminderDelivery.Dispatch("smart", false, delegate { system++; return false; }, delegate { fallback++; });
            Check(system == 1 && fallback == 1, "unavailable tray lost the reminder");
            ReminderDelivery.Dispatch("system", true, delegate { system++; throw new System.ComponentModel.Win32Exception(5); }, delegate { fallback++; });
            Check(system == 2 && fallback == 2, "explicit tray failure did not fall back exactly once");
            ReminderDelivery.Dispatch("smart", true, delegate { system++; return true; }, delegate { throw new InvalidOperationException(); });
            Check(system == 3 && fallback == 2, "edge popup failure did not fall back to system");
            bool refused = false;
            try { ReminderDelivery.Dispatch("bubble", false, delegate { system++; return true; }, delegate { throw new InvalidOperationException(); }); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && system == 3, "explicit desktop-only setting unexpectedly sent a system banner");
        }
        static void LazySnapshot(string root)
        {
            int reads = 0;
            Func<IList<TodoItem>> provider = delegate { ++reads; return Tasks(); };
            var options = new ReminderOptions(); var scheduler = new ReminderScheduler(DirectoryFor(root), Start.AddSeconds(-20));
            scheduler.Poll(Start, options, false, provider);
            Check(reads == 0, "idle tick cloned the task database");
            Check(scheduler.Poll(Start.AddSeconds(1), options, false, provider) != null && reads == 1, "due slot did not share one fresh task snapshot");
            scheduler.Poll(Start.AddSeconds(2), options, false, provider);
            Check(reads == 1, "already consumed slot cloned tasks again");
        }
    }
}
