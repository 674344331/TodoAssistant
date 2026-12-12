using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeskTodo
{
    internal static class CoreTests
    {
        private static int passed;
        private static string runRoot;
        private static readonly DateTime Nov = new DateTime(2026, 11, 27, 9, 30, 0, DateTimeKind.Local);
        private static readonly DateTime Dec = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Local);
        private static readonly DateTime NextYear = new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Local);

        public static int Main(string[] args)
        {
            Console.WriteLine("Runtime: " + Environment.Version);
            Console.WriteLine("mscorlib: " + typeof(object).Assembly.GetName().Version);
            Console.WriteLine("ImageRuntimeVersion: " + typeof(CoreTests).Assembly.ImageRuntimeVersion);
            runRoot = Path.Combine(args.Length == 0 ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-data") : args[0], "core-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(runRoot);
            try
            {
                Run("new, edit, Unicode escaping and reload", AddEditReload);
                Run("legacy Unicode titles reload across CLR whitespace rules", LegacyUnicodeTitles);
                Run("daily carryover and completion", DailyCarryover);
                Run("monthly period isolation, rollback and skipped months", MonthlyPeriods);
                Run("annual period isolation", AnnualPeriods);
                Run("idempotent commands and detached snapshots", IdempotencyAndSnapshots);
                Run("permanent deletion and immutable history", PermanentDelete);
                Run("manual ordering persists without changing task state", Ordering);
                Run("invalid and failed ordering cannot commit", OrderingFailures);
                Run("corrupt ordering references block unsafe replay", OrderingCorruption);
                Run("single writer lock and release", WriterLock);
                Run("invalid operations leave data unchanged", Validation);
                Run("write failure is not committed", FailedWrite);
                Run("backup creation", Backup);
                Run("truncated final log is recovered with warning", DamagedTail);
                Run("corrupt complete record blocks unsafe recovery", DamagedCompleteRecord);
                Run("trailing garbage after complete JSON is rejected", TrailingGarbage);
                Run("settings migration and compact limits", delegate { SettingsTests.Run(runRoot); });
                Run("pinned long-list page coverage", PinnedPagingTests.Run);
                Run("window edge resize geometry", EdgeResizerTests.Run);
                Run("managed background images", delegate { BackgroundImagesTests.Run(runRoot); });
                Run("scheduled tasks and calendar history", delegate { SchedulingTests.Run(runRoot); });
                Run("three-edge docking", EdgeDockTests.Run);
                Run("reminder schedule and persistent deduplication", delegate { ReminderTests.Run(runRoot); });
                Run("calendar docking reminder settings", delegate { FeatureSettingsTests.Run(runRoot); });
                Run("unified calendar and bounded window geometry", CalendarViewTests.Run);
                Run("calendar monthly and annual period snapshots", delegate { CalendarViewTests.Periods(runRoot); });
                Run("today completed rows survive reload, sort and undo", delegate { TodayCompletionTests.Run(runRoot); });
                Console.WriteLine("PASS: " + passed + " independent core scenarios. Data: " + runRoot);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAIL: " + ex);
                Console.Error.WriteLine("Preserved evidence: " + runRoot);
                return 1;
            }
        }

        private static void Run(string name, Action test)
        {
            test();
            passed++;
            Console.WriteLine("PASS " + name);
        }

        private static string NewDirectory()
        {
            string path = Path.Combine(runRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Throws(Action operation, string message)
        {
            try { operation(); }
            catch { return; }
            throw new Exception(message);
        }

        private static TodoItem Find(TodoStore store, string id)
        {
            return store.Tasks.Single(t => t.Id == id);
        }

        private static string OnlyLog(string dir)
        {
            return Directory.GetFiles(Path.Combine(dir, "logs"), "*.log", SearchOption.AllDirectories).Single();
        }

        private static void AddEditReload()
        {
            string dir = NewDirectory(), first, second;
            const string title = "中文引号\"和反斜线\\以及\n换行";
            using (TodoStore store = new TodoStore(dir))
            {
                first = store.Add("month", title, Nov).Id;
                second = store.Add("month", title, Nov).Id;
                Check(first != second, "Same-title tasks must have distinct IDs.");
                store.Rename(first, "修改后的中文标题", Nov.AddMinutes(1));
                store.SetCompleted(second, true, Nov.AddMinutes(2));
                Check(store.Tasks.Count == 2 && store.History.Count == 4, "Creation, rename and completion history missing.");
                Check(store.History[0].Title == title, "Historical title was mutated by rename.");
            }
            string log = OnlyLog(dir);
            Check(File.ReadAllLines(log, Encoding.UTF8).Length == 4, "Newline in title must not split JSONL records.");
            using (TodoStore store = new TodoStore(dir))
            {
                Check(Find(store, first).Title == "修改后的中文标题", "Renamed title not persisted.");
                Check(Find(store, second).Title == title, "Unicode/escaping roundtrip failed.");
                Check(TodoStore.IsCompleted(Find(store, second), Nov), "Completion not reloaded.");
                Check(store.History.Count == 4, "Replay duplicated or lost history.");
            }
        }

        private static void LegacyUnicodeTitles()
        {
            string dir = NewDirectory();
            string logs = Compat.Combine(dir, "logs", "month");
            Directory.CreateDirectory(logs);
            const string first = "11111111111111111111111111111111";
            const string second = "22222222222222222222222222222222";
            const string zeroWidth = "\u200bOld task\ufeff";
            const string olderWhitespace = "\u202fOld task\u205f";
            // These are frozen legacy records, not generated by current title
            // normalization. Each title was valid on one of the previous CLRs.
            string fixture =
                "{\"Version\":1,\"Sequence\":1,\"Timestamp\":\"2026-11-27T09:30:00.0000000+08:00\",\"Action\":\"新建\",\"Id\":\"" + first + "\",\"Scope\":\"month\",\"Period\":\"2026-11\",\"Title\":\"\\u200bOld task\\ufeff\"}\n" +
                "{\"Version\":1,\"Sequence\":2,\"Timestamp\":\"2026-11-27T09:31:00.0000000+08:00\",\"Action\":\"新建\",\"Id\":\"" + second + "\",\"Scope\":\"month\",\"Period\":\"2026-11\",\"Title\":\"\\u202fOld task\\u205f\"}\n";
            string log = Path.Combine(logs, "2026-11.log");
            File.WriteAllText(log, fixture, new UTF8Encoding(false));
            string created;
            using (TodoStore store = new TodoStore(dir))
            {
                Check(Find(store, first).Title == zeroWidth, "Legacy zero-width characters were changed or rejected.");
                Check(Find(store, second).Title == olderWhitespace, "Legacy whitespace must be preserved exactly.");
                Check(File.ReadAllText(log, Encoding.UTF8) == fixture, "Loading rewrote legacy history.");
                store.SetCompleted(second, true, Nov);
                store.Rename(second, "\u202fNew task\u205f", Nov);
                Check(Find(store, second).Title == "New task", "New edits did not use deterministic whitespace rules.");
                Check(store.History[2].Title == olderWhitespace, "A status update changed the legacy title.");
                created = store.Add("month", " \u202f\u200bNew\ufeff\u205f ", Nov).Id;
                Check(Find(store, created).Title == "\u200bNew\ufeff", "New title trimming differs across runtimes.");
                Throws(delegate { store.Add("month", "\u202f\u205f", Nov); }, "Whitespace-only title was accepted.");
            }
            using (TodoStore store = new TodoStore(dir))
            {
                Check(Find(store, first).Title == zeroWidth && Find(store, created).Title == "\u200bNew\ufeff", "Unicode titles failed to reload.");
                Check(Find(store, second).Title == "New task" && TodoStore.IsCompleted(Find(store, second), Nov), "Legacy record updates failed to replay.");
            }
        }

        private static void DailyCarryover()
        {
            string dir = NewDirectory();
            using (TodoStore store = new TodoStore(dir))
            {
                TodoItem t = store.Add("day", "往期日任务", Nov);
                Check(TodoStore.IsVisible(t, "day", Dec), "Overdue daily task disappeared.");
                Check(!TodoStore.IsVisible(t, "month", Nov), "Day task leaked into month tab.");
                store.SetCompleted(t.Id, true, Dec);
                t = Find(store, t.Id);
                Check(TodoStore.IsCompleted(t, Dec), "Late completion uses the wrong daily period.");
                Check(TodoStore.IsVisible(t, "day", Dec), "Old task completed today disappeared from today's list.");
                Check(!TodoStore.IsVisible(t, "day", Dec.AddDays(1)), "Yesterday's completed task must move to calendar/history.");
                Check(!TodoStore.IsVisible(t, "day", Nov), "A later actual completion must not appear as an original-day completion.");
                Check(store.History.Last().Period == "2026-11-27", "Late daily completion log must retain original task period.");
                store.SetCompleted(t.Id, false, Dec);
                Check(TodoStore.IsVisible(Find(store,t.Id), "day", Dec), "Undo did not restore overdue task.");
            }
        }

        private static void MonthlyPeriods()
        {
            string dir = NewDirectory(), id;
            using (TodoStore store = new TodoStore(dir))
            {
                id = store.Add("month", "每月备份", Nov).Id;
                store.SetCompleted(id, true, Nov);
                TodoItem t = Find(store, id);
                Check(TodoStore.IsCompleted(t, Nov), "Current month did not complete.");
                Check(TodoStore.IsVisible(t, "month", Nov), "Completed monthly task must remain visible.");
                Check(!TodoStore.IsCompleted(t, Dec), "Next month must be incomplete.");
                Check(TodoStore.IsVisible(t, "month", Dec), "Recurring task disappeared next month.");
                int eventsBefore = store.History.Count;
                Check(!TodoStore.IsCompleted(t, Nov.AddYears(5)), "A distant period reused completion state.");
                Check(store.Tasks.Count == 1 && store.History.Count == eventsBefore, "Skipped months must not generate synthetic tasks/events.");
                store.SetCompleted(id, true, Dec);
                store.SetCompleted(id, false, Dec);
                Check(TodoStore.IsCompleted(Find(store, id), Nov), "December undo overwrote November completion.");
                Check(!TodoStore.IsCompleted(Find(store, id), Dec), "December undo failed.");
            }
            using (TodoStore store = new TodoStore(dir))
            {
                Check(TodoStore.IsCompleted(Find(store, id), Nov), "Old cycle completion was lost on reload/time rollback.");
                Check(!TodoStore.IsCompleted(Find(store, id), Dec), "Current cycle state was not retained.");
                Check(store.History.Count == 4, "Period lookup should not mutate history.");
            }
        }

        private static void AnnualPeriods()
        {
            using (TodoStore store = new TodoStore(NewDirectory()))
            {
                string id = store.Add("year", "年度体检", Nov).Id;
                store.SetCompleted(id, true, Nov);
                TodoItem t = Find(store,id);
                Check(TodoStore.IsCompleted(t, Dec), "Month boundary must not reset an annual task.");
                Check(!TodoStore.IsCompleted(t, NextYear), "Year boundary did not reset annual completion.");
                Check(TodoStore.IsVisible(t, "year", NextYear), "Annual recurring task disappeared.");
                store.SetCompleted(id, true, NextYear);
                store.SetCompleted(id, false, NextYear);
                Check(TodoStore.IsCompleted(Find(store,id), Nov), "Annual undo corrupted prior year.");
            }
        }

        private static void PermanentDelete()
        {
            string dir = NewDirectory(), id;
            using (TodoStore store = new TodoStore(dir))
            {
                id = store.Add("year", "不再需要的年度任务", Nov).Id;
                store.SetCompleted(id, true, Nov);
                store.Delete(id, NextYear);
                Check(store.Tasks.Count == 0, "Deleted recurring task remains in list.");
                Check(store.History.Count == 3, "Deletion erased history or failed to append event.");
            }
            using (TodoStore store = new TodoStore(dir))
            {
                Check(store.Tasks.Count == 0, "Deleted task resurrected on replay.");
                Check(store.History.Count == 3 && store.History.All(e => e.Id == id), "Original history missing after deletion.");
                string replacement = store.Add("year", "不再需要的年度任务", NextYear.AddYears(1)).Id;
                Check(replacement != id, "New same-title task reused deleted identity.");
                Check(!TodoStore.IsCompleted(Find(store,replacement), NextYear.AddYears(1)), "Replacement inherited deleted completion.");
            }
        }

        private static void IdempotencyAndSnapshots()
        {
            using (TodoStore store = new TodoStore(NewDirectory()))
            {
                TodoItem added = store.Add("month", "幂等测试", Nov);
                added.Title = "未通过存储直接修改";
                added.Completion["2026-11"] = true;
                Check(Find(store,added.Id).Title == "幂等测试" && !TodoStore.IsCompleted(Find(store,added.Id),Nov), "Add returned a live mutable task.");
                TodoItem snapshot = store.Tasks[0];
                snapshot.Title = "快照修改";
                snapshot.Completion["2026-11"] = true;
                store.History[0].Title = "日志快照修改";
                Check(Find(store,added.Id).Title == "幂等测试" && store.History[0].Title == "幂等测试", "Snapshots exposed internal mutable objects.");
                store.Rename(added.Id,"幂等测试",Nov);
                store.SetCompleted(added.Id,false,Nov);
                Check(store.History.Count == 1, "No-op rename/completion added duplicate events.");
                store.SetCompleted(added.Id,true,Nov);
                store.SetCompleted(added.Id,true,Nov);
                Check(store.History.Count == 2, "Repeated completion duplicated history.");
            }
        }

        private static string ScopeOrder(TodoStore store, string scope)
        {
            return String.Join(",", store.Tasks.Where(t => t.Scope == scope).Select(t => t.Id).ToArray());
        }

        private static void Ordering()
        {
            string dir = NewDirectory(), a, b, c, d, day1, day2, year1, year2;
            using (TodoStore store = new TodoStore(dir))
            {
                a = store.Add("month", "A", Nov).Id;
                day1 = store.Add("day", "昨日待办", Nov).Id;
                b = store.Add("month", "B", Nov).Id;
                year1 = store.Add("year", "年度一", Nov).Id;
                c = store.Add("month", "C", Nov).Id;
                day2 = store.Add("day", "今日待办", Dec).Id;
                year2 = store.Add("year", "年度二", Nov).Id;
                store.SetCompleted(a, true, Nov);
                store.SetCompleted(year1, true, Nov);
                var before = store.Tasks.ToList(); int history = store.History.Count;
                store.Move(c, a, false, Dec);
                Check(ScopeOrder(store, "month") == c + "," + a + "," + b, "Move before target failed.");
                Check(store.History.Count == history + 1 && store.History.Last().Action == "排序" && store.History.Last().TargetId == a && store.History.Last().After == false && store.History.Last().Period == "2026-12", "Sort event fields/archive period were not persisted.");
                for (int i = 0; i < before.Count; i++)
                    if (before[i].Scope != "month") Check(store.Tasks[i].Id == before[i].Id, "Moving one scope changed another scope's slots.");
                Check(TodoStore.IsCompleted(Find(store, a), Nov) && !TodoStore.IsCompleted(Find(store, a), Dec) && Find(store, a).CreatedPeriod == "2026-11", "Ordering changed completion or original period.");
                store.Move(c, b, true, Dec);
                Check(ScopeOrder(store, "month") == a + "," + b + "," + c, "Downward move after target failed.");
                store.Move(a, c, true, Dec);
                Check(ScopeOrder(store, "month") == b + "," + c + "," + a, "Moving first item after final item failed.");
                store.Move(a, b, false, Dec);
                Check(ScopeOrder(store, "month") == a + "," + b + "," + c, "Moving final item before first item failed.");
                store.Move(c, a, false, Dec);
                d = store.Add("month", "追加的待办", Dec).Id;
                Check(ScopeOrder(store, "month") == c + "," + a + "," + b + "," + d, "A new item disturbed manually ordered tasks.");
                store.Delete(b, Dec);
                history = store.History.Count;
                store.Move(c, c, false, Dec); store.Move(c, a, false, Dec); store.Move(a, c, true, Dec);
                Check(store.History.Count == history, "No-op moves appended sort events.");
                TodoEvent detached = store.History.Last(e => e.Action == "排序");
                detached.TargetId = "not-an-id"; detached.After = !detached.After.Value;
                Check(store.History.Last(e => e.Action == "排序").TargetId == a && store.History.Last(e => e.Action == "排序").After == false, "History snapshot exposed live ordering fields.");
                store.Move(day2, day1, false, Dec);
                store.Move(year2, year1, false, NextYear);
                Check(ScopeOrder(store, "day") == day2 + "," + day1 && ScopeOrder(store, "year") == year2 + "," + year1, "Daily/annual task moves failed.");
                Check(TodoStore.IsCompleted(Find(store, year1), Nov) && !TodoStore.IsCompleted(Find(store, year1), NextYear), "Annual move changed cycle state.");
            }
            using (TodoStore store = new TodoStore(dir))
            {
                Check(ScopeOrder(store, "month") == c + "," + a + "," + d, "Manual month ordering did not survive reload/deletion.");
                Check(ScopeOrder(store, "day") == day2 + "," + day1 && ScopeOrder(store, "year") == year2 + "," + year1, "Daily/annual order did not survive reload.");
                Check(TodoStore.IsCompleted(Find(store, a), Nov) && !TodoStore.IsCompleted(Find(store, a), Dec), "Reloaded ordering changed cycle completion.");
                Check(store.Tasks.Where(t => TodoStore.IsVisible(t, "month", NextYear)).Select(t => t.Id).SequenceEqual(new[] { c, a, d }), "Future month did not preserve manual order.");
                Check(Find(store, day1).CreatedPeriod == "2026-11-27" && Find(store, day2).CreatedPeriod == "2026-12-01", "Daily ordering changed original periods.");
            }
            string firstRecord = File.ReadAllLines(Compat.Combine(dir, "logs", "month", "2026-11.log"), Encoding.UTF8)[0];
            Check(!firstRecord.Contains("TargetId") && !firstRecord.Contains("After"), "Non-order events unexpectedly require new fields.");
        }

        private static void OrderingFailures()
        {
            string dir = NewDirectory();
            using (TodoStore store = new TodoStore(dir))
            {
                string a = store.Add("month", "A", Nov).Id, b = store.Add("month", "B", Nov).Id;
                string y = store.Add("year", "其他分类", Nov).Id;
                string deleted = store.Add("month", "已删除", Nov).Id; store.Delete(deleted, Nov);
                int count = store.History.Count;
                Throws(delegate { store.Move(a, y, true, Nov); }, "Cross-scope ordering accepted.");
                Throws(delegate { store.Move("missing", b, true, Nov); }, "Missing source accepted.");
                Throws(delegate { store.Move(a, "missing", false, Nov); }, "Missing target accepted.");
                Throws(delegate { store.Move(deleted, a, false, Nov); }, "Deleted source accepted.");
                Throws(delegate { store.Move(a, deleted, true, Nov); }, "Deleted target accepted.");
                Throws(delegate { store.Move(a, null, true, Nov); }, "Null target accepted.");
                Check(store.History.Count == count && ScopeOrder(store, "month") == a + "," + b, "Invalid ordering mutated state.");
                string log = Compat.Combine(dir, "logs", "month", "2026-11.log");
                long length = new FileInfo(log).Length;
                using (FileStream held = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Throws(delegate { store.Move(b, a, false, Nov); }, "Locked log allowed an ordering write.");
                    Check(store.History.Count == count && ScopeOrder(store, "month") == a + "," + b, "Failed sort write changed memory/history.");
                }
                Check(new FileInfo(log).Length == length, "Failed sort write changed existing log bytes.");
                store.Move(b, a, false, Nov);
                Check(store.History.Count == count + 1 && ScopeOrder(store, "month") == b + "," + a, "Sort retry after failure did not commit.");
            }
            using (TodoStore store = new TodoStore(dir))
                Check(store.Tasks.Where(t => t.Scope == "month").Select(t => t.Title).SequenceEqual(new[] { "B", "A" }), "Failed sort/retry did not replay correctly.");
        }

        private static void OrderingCorruption()
        {
            foreach (string mutation in new[] { "missing", "deleted", "scope", "direction", "self", "non-sort" })
            {
                string dir = NewDirectory(), a, b, invalid;
                using (TodoStore store = new TodoStore(dir))
                {
                    a = store.Add("month", "A", Nov).Id; b = store.Add("month", "B", Nov).Id;
                    invalid = store.Add(mutation == "scope" ? "year" : "month", "无效目标", Nov).Id;
                    if (mutation == "deleted") store.Delete(invalid, Nov);
                    store.Move(b, a, false, Nov);
                }
                string log = Compat.Combine(dir, "logs", "month", "2026-11.log");
                string[] lines = File.ReadAllLines(log, Encoding.UTF8); int last = lines.Length - 1;
                if (mutation == "direction") lines[last] = lines[last].Replace(",\"After\":false", "");
                else if (mutation == "non-sort") lines[last] = lines[last].Replace("\"Action\":\"排序\"", "\"Action\":\"修改\"");
                else
                {
                    string target = mutation == "self" ? b : mutation == "missing" ? "ffffffffffffffffffffffffffffffff" : invalid;
                    lines[last] = lines[last].Replace("\"TargetId\":\"" + a + "\"", "\"TargetId\":\"" + target + "\"");
                }
                string broken = String.Join("\n", lines) + "\n";
                File.WriteAllText(log, broken, new UTF8Encoding(false));
                Throws(delegate { using (TodoStore store = new TodoStore(dir)) { } }, "Corrupt sort was accepted: " + mutation);
                Check(File.ReadAllText(log, Encoding.UTF8) == broken, "Corrupt sorting log was rewritten: " + mutation);
            }
        }

        private static void WriterLock()
        {
            string dir = NewDirectory();
            using (TodoStore first = new TodoStore(dir))
            {
                Throws(delegate { using (TodoStore second = new TodoStore(dir)) { } }, "Second writer must be rejected.");
                first.Add("day", "锁未被失败的第二实例破坏", Nov);
            }
            using (TodoStore third = new TodoStore(dir))
            {
                Check(third.Tasks.Count == 1, "Lock was not released or data was lost.");
            }
        }

        private static void Validation()
        {
            using (TodoStore store = new TodoStore(NewDirectory()))
            {
                Throws(delegate { store.Add("week", "不支持的周期", Nov); }, "Invalid scope accepted.");
                Throws(delegate { store.Add("day", "   ", Nov); }, "Blank title accepted.");
                Throws(delegate { store.Add("day", new string('字',121), Nov); }, "Overlong title accepted.");
                Throws(delegate { store.SetCompleted("missing", true, Nov); }, "Unknown completion accepted.");
                Throws(delegate { store.Rename("missing", "新标题", Nov); }, "Unknown rename accepted.");
                Throws(delegate { store.Delete("missing", Nov); }, "Unknown deletion accepted.");
                Check(store.Tasks.Count == 0 && store.History.Count == 0, "Invalid operation mutated state.");
            }
        }

        private static void FailedWrite()
        {
            string dir = NewDirectory();
            using (TodoStore store = new TodoStore(dir))
            {
                string id = store.Add("month", "写失败保持原状态", Nov).Id;
                string log = OnlyLog(dir);
                long before = new FileInfo(log).Length;
                using (FileStream held = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Throws(delegate { store.SetCompleted(id, true, Nov); }, "Completion must fail when its log cannot be written.");
                    Check(!TodoStore.IsCompleted(Find(store,id),Nov), "Failed completion changed in-memory state.");
                    Check(store.History.Count == 1, "Failed write added history.");
                    Throws(delegate { store.Delete(id, Nov); }, "Deletion must fail when its log cannot be written.");
                    Check(store.Tasks.Count == 1, "Failed deletion removed task.");
                }
                Check(new FileInfo(log).Length == before, "Failed write corrupted existing log.");
                store.SetCompleted(id, true, Nov);
                Check(TodoStore.IsCompleted(Find(store,id),Nov), "Retry after released lock failed.");
            }
            using (TodoStore store = new TodoStore(dir))
                Check(store.Tasks.Count == 1 && store.History.Count == 2, "Failed writes were replayed as committed operations.");
        }

        private static void Backup()
        {
            string dir = NewDirectory();
            using (TodoStore store = new TodoStore(dir))
            {
                store.Add("month", "备份测试", Nov);
                string backupRoot = Path.Combine(dir, "backups");
                int existingFiles = Directory.Exists(backupRoot) ? Directory.GetFiles(backupRoot,"*",SearchOption.AllDirectories).Length : 0;
                string newestId = store.Add("month", "自动备份后添加的任务", Nov.AddMinutes(1)).Id;
                store.CreateBackup();
                Check(Directory.Exists(backupRoot) && Directory.GetFiles(backupRoot,"*",SearchOption.AllDirectories).Length > existingFiles, "Manual backup produced no new files.");
                Check(Directory.GetFiles(backupRoot,"*.log",SearchOption.AllDirectories).Any(p => File.ReadAllText(p).Contains(newestId)), "Manual backup omitted the newest committed event.");
            }
        }

        private static void DamagedTail()
        {
            string dir = NewDirectory(), id;
            using (TodoStore store = new TodoStore(dir)) { id = store.Add("month", "完整记录保留", Nov).Id; }
            string log = OnlyLog(dir);
            File.AppendAllText(log, "{\"Sequence\":", new UTF8Encoding(false));
            using (TodoStore store = new TodoStore(dir))
            {
                Check(store.Tasks.Count == 1 && Find(store,id).Title == "完整记录保留", "Truncated tail lost a complete task.");
                Check(!Compat.IsNullOrWhiteSpace(store.Warning), "Tail repair must visibly report recovery.");
                store.SetCompleted(id,true,Nov);
            }
            using (TodoStore store = new TodoStore(dir))
            {
                Check(TodoStore.IsCompleted(Find(store,id),Nov), "Recovered log could not accept/replay a new commit.");
                Check(store.History.Count == 2, "Damaged suffix became an event or complete records were lost.");
            }
            Check(Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Any(p => p != log && File.ReadAllText(p).Contains("{\"Sequence\":")), "Corrupt tail evidence was not preserved.");
        }

        private static void DamagedCompleteRecord()
        {
            string dir = NewDirectory();
            using (TodoStore store = new TodoStore(dir)) { store.Add("day", "第一条", Nov); store.Add("day", "第二条", Nov); }
            string log = OnlyLog(dir);
            string[] lines = File.ReadAllLines(log,Encoding.UTF8);
            lines[0] = "{invalid json}";
            string broken = String.Join(Environment.NewLine,lines) + Environment.NewLine;
            File.WriteAllText(log,broken,new UTF8Encoding(false));
            Throws(delegate { using (TodoStore store = new TodoStore(dir)) { store.Add("day", "不应允许悄悄重建空清单", Nov); } }, "Complete corrupt record must block unsafe writes.");
            Check(File.ReadAllText(log,Encoding.UTF8) == broken, "Corrupt complete log was silently rewritten.");
        }

        private static void TrailingGarbage()
        {
            string dir = NewDirectory();
            using (TodoStore store = new TodoStore(dir)) { store.Add("month", "有效JSON后的垃圾不能被忽略", Nov); }
            string log = OnlyLog(dir);
            string valid = File.ReadAllText(log,Encoding.UTF8).TrimEnd('\r','\n');
            string broken = valid + " unexpected-tail\n";
            File.WriteAllText(log,broken,new UTF8Encoding(false));
            Throws(delegate { using (TodoStore store = new TodoStore(dir)) { store.Add("month", "不应写入", Nov); } }, "JSON parser silently ignored trailing garbage.");
            Check(File.ReadAllText(log,Encoding.UTF8) == broken, "Trailing garbage file was silently rewritten.");
            string twoRoots = valid + " " + valid + "\n";
            File.WriteAllText(log,twoRoots,new UTF8Encoding(false));
            Throws(delegate { using (TodoStore store = new TodoStore(dir)) { store.Add("month", "不应写入", Nov); } }, "Two JSON roots in one record were silently accepted.");
            Check(File.ReadAllText(log,Encoding.UTF8) == twoRoots, "Two-root file was silently rewritten.");
        }
    }
}
