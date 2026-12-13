using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace DeskTodo
{
    public sealed class TodoItem
    {
        public string Id;
        public string Scope;
        public string Title;
        public string CreatedPeriod;
        // The original log period stays immutable; only the planned day changes.
        public string ScheduledDate;
        // Derived from the effective completion event, never from the clock at
        // replay time. Today's completed work remains visible regardless of
        // whether its planned day was yesterday, today or a future date.
        public string CompletedOn;
        public Dictionary<string, bool> Completion = new Dictionary<string, bool>(StringComparer.Ordinal);
    }

    [DataContract]
    public sealed class TodoEvent
    {
        [DataMember(Order = 0, IsRequired = true)] public int Version = 1;
        [DataMember(Order = 1, IsRequired = true)] public long Sequence;
        [DataMember(Order = 2, IsRequired = true)] public string Timestamp;
        [DataMember(Order = 3, IsRequired = true)] public string Action;
        [DataMember(Order = 4, IsRequired = true)] public string Id;
        [DataMember(Order = 5, IsRequired = true)] public string Scope;
        [DataMember(Order = 6, IsRequired = true)] public string Period;
        [DataMember(Order = 7, IsRequired = true)] public string Title;
        // Added for manual ordering. Missing fields in legacy events remain null.
        [DataMember(Order = 8, EmitDefaultValue = false)] public string TargetId;
        [DataMember(Order = 9, EmitDefaultValue = false)] public bool? After;
        [DataMember(Order = 10, EmitDefaultValue = false)] public string ScheduledDate;
    }

    public sealed class CalendarCompletion
    {
        public string Id, Scope, Period, Title, ScheduledDate;
        public DateTimeOffset CompletedAt;
        public long Sequence;
        public bool IsDeleted;
    }

    // LOG files are the source of truth. An operation becomes visible only after
    // its complete, newline-terminated JSON record has been flushed to disk.
    // There is deliberately no second mutable task database to get out of sync.
    public sealed class TodoStore : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly object gate = new object();
        private readonly List<TodoItem> tasks = new List<TodoItem>();
        private readonly Dictionary<string, TodoItem> byId = new Dictionary<string, TodoItem>(StringComparer.Ordinal);
        private readonly HashSet<string> knownIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<TodoEvent> history = new List<TodoEvent>();
        private FileStream directoryLock;
        private long lastSequence;
        private bool disposed;
        private bool writeFault;
        private string lastBackupCheck = String.Empty;
        private bool hasSchedulingRecords;

        public string DataDirectory { get; private set; }
        public string Warning { get; private set; }

        public IList<TodoItem> Tasks
        {
            get { lock (gate) { EnsureOpen(); return tasks.Select(Clone).ToList().AsReadOnly(); } }
        }

        public IList<TodoEvent> History
        {
            get { lock (gate) { EnsureOpen(); return history.Select(CloneEvent).ToList().AsReadOnly(); } }
        }

        // One effective completion per task/cycle. Deleted tasks retain their
        // history; undo removes that completion without erasing audit events.
        public IList<CalendarCompletion> CompletedHistory
        {
            get
            {
                lock (gate)
                {
                    EnsureOpen();
                    var completed = new Dictionary<string, CalendarCompletion>(StringComparer.Ordinal);
                    var planned = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (TodoEvent e in history)
                    {
                        if (e.Action == "新建") planned[e.Id] = e.Scope == "day" ? (e.ScheduledDate ?? e.Period) : null;
                        else if (e.Action == "改期") planned[e.Id] = e.ScheduledDate;
                        string key = e.Id + "/" + e.Period;
                        if (e.Action == "恢复") completed.Remove(key);
                        else if (e.Action == "完成") completed[key] = new CalendarCompletion
                        {
                            Id = e.Id, Scope = e.Scope, Period = e.Period, Title = e.Title,
                            ScheduledDate = planned[e.Id], Sequence = e.Sequence,
                            CompletedAt = DateTimeOffset.Parse(e.Timestamp, CultureInfo.InvariantCulture),
                            IsDeleted = !byId.ContainsKey(e.Id)
                        };
                    }
                    return completed.Values.OrderByDescending(e => e.Sequence).ToList().AsReadOnly();
                }
            }
        }

        public TodoStore(string dataDir)
        {
            if (Compat.IsNullOrWhiteSpace(dataDir)) throw new ArgumentException("数据目录不能为空。", "dataDir");
            DataDirectory = Path.GetFullPath(dataDir);
            Warning = String.Empty;
            Directory.CreateDirectory(DataDirectory);
            try
            {
                directoryLock = new FileStream(Path.Combine(DataDirectory, "store.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                Load();
                TryDailyBackup();
            }
            catch
            {
                if (directoryLock != null) directoryLock.Dispose();
                directoryLock = null;
                throw;
            }
        }

        public static string Period(string scope, DateTime now)
        {
            ValidateScope(scope);
            return now.ToString(scope == "day" ? "yyyy-MM-dd" : scope == "month" ? "yyyy-MM" : "yyyy", CultureInfo.InvariantCulture);
        }

        public static bool IsCompleted(TodoItem item, DateTime now)
        {
            if (item == null) throw new ArgumentNullException("item");
            bool complete;
            string key = item.Scope == "day" ? item.CreatedPeriod : Period(item.Scope, now);
            return item.Completion != null && item.Completion.TryGetValue(key, out complete) && complete;
        }

        public static bool IsVisible(TodoItem item, string scope, DateTime now)
        {
            if (item == null) throw new ArgumentNullException("item");
            ValidateScope(scope);
            if (item.Scope != scope) return false;
            string current = Period(scope, now);
            if (scope != "day") return String.CompareOrdinal(item.CreatedPeriod, current) <= 0;
            // Completion day and planned day serve different purposes. Test
            // completion first so early/late work done today keeps its checkbox
            // and strikethrough until the next day.
            if (IsCompleted(item, now)) return item.CompletedOn == current;
            return ScheduledDay(item) <= now.Date;
        }

        public static DateTime ScheduledDay(TodoItem item)
        {
            if (item == null) throw new ArgumentNullException("item");
            if (item.Scope != "day") throw new ArgumentException("只有日待办具有计划日期。", "item");
            return DateTime.ParseExact(item.ScheduledDate ?? item.CreatedPeriod, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public TodoItem Add(string scope, string title, DateTime now)
        {
            lock (gate)
            {
                EnsureWritable();
                ValidateScope(scope);
                title = ValidateTitle(title);
                TodoEvent entry = NewEvent("新建", Guid.NewGuid().ToString("N"), scope, Period(scope, now), title, now);
                Commit(entry);
                return Clone(byId[entry.Id]);
            }
        }

        public TodoItem Add(string scope, string title, DateTime now, DateTime scheduledDate)
        {
            if (scope != "day") throw new ArgumentException("只有日待办可以指定计划日期。", "scope");
            lock (gate)
            {
                EnsureWritable();
                title = ValidateTitle(title);
                TodoEvent entry = NewEvent("新建", Guid.NewGuid().ToString("N"), scope, Period(scope, now), title, now);
                entry.Version = 2; entry.ScheduledDate = Period("day", scheduledDate);
                Commit(entry);
                return Clone(byId[entry.Id]);
            }
        }

        public void Reschedule(string id, DateTime date, DateTime now)
        {
            lock (gate)
            {
                EnsureWritable();
                TodoItem item = Find(id);
                if (item.Scope != "day") throw new InvalidOperationException("只有日待办可以改期。");
                if (IsCompleted(item, now)) throw new InvalidOperationException("已完成任务请先恢复未完成，再修改计划日期。");
                string day = Period("day", date);
                if (day == Period("day", ScheduledDay(item))) return;
                TodoEvent entry = NewEvent("改期", item.Id, item.Scope, item.CreatedPeriod, item.Title, now);
                entry.Version = 2; entry.ScheduledDate = day;
                Commit(entry);
            }
        }

        public void SetCompleted(string id, bool completed, DateTime now)
        {
            lock (gate)
            {
                EnsureWritable();
                TodoItem item = Find(id);
                if (IsCompleted(item, now) == completed) return;
                Commit(NewEvent(completed ? "完成" : "恢复", item.Id, item.Scope, EventPeriod(item, now), item.Title, now));
            }
        }

        public void Rename(string id, string title, DateTime now)
        {
            lock (gate)
            {
                EnsureWritable();
                TodoItem item = Find(id);
                title = ValidateTitle(title);
                if (item.Title == title) return;
                Commit(NewEvent("修改", item.Id, item.Scope, EventPeriod(item, now), title, now));
            }
        }

        public void Delete(string id, DateTime now)
        {
            lock (gate)
            {
                EnsureWritable();
                TodoItem item = Find(id);
                Commit(NewEvent("永久删除", item.Id, item.Scope, EventPeriod(item, now), item.Title, now));
            }
        }

        public void Move(string id, string targetId, bool after, DateTime now)
        {
            lock (gate)
            {
                EnsureWritable();
                TodoItem item = Find(id), target = Find(targetId);
                if (item.Scope != target.Scope) throw new InvalidOperationException("只能调整同一分类内的待办顺序。");
                if (item == target) return;
                var scoped = tasks.Where(t => t.Scope == item.Scope).ToList();
                int oldIndex = scoped.IndexOf(item), targetIndex = scoped.IndexOf(target);
                if ((!after && oldIndex == targetIndex - 1) || (after && oldIndex == targetIndex + 1)) return;
                TodoEvent entry = NewEvent("排序", item.Id, item.Scope, EventPeriod(item, now), item.Title, now);
                entry.TargetId = target.Id; entry.After = after;
                Commit(entry);
            }
        }

        public void CreateBackup()
        {
            CreateBackup(String.Empty);
        }

        private void CreateBackup(string prefix)
        {
            lock (gate)
            {
                EnsureOpen();
                string root = Path.Combine(DataDirectory, "backups");
                Directory.CreateDirectory(root);
                string stamp = prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                // The final name contains a date and sometimes a migration prefix.
                // Do not extend it further for temporary copies on legacy Windows.
                string staging = Path.GetFullPath(Path.Combine(root, ".creating-" + Guid.NewGuid().ToString("N").Substring(0, 16)));
                string final = Path.Combine(root, stamp);
                if (Directory.Exists(staging)) throw new IOException("无法创建备份临时目录，请重试。");
                Directory.CreateDirectory(staging);
                try
                {
                    string logsRoot = Path.Combine(DataDirectory, "logs");
                    if (Directory.Exists(logsRoot)) CopyTree(logsRoot, Path.Combine(staging, "logs"));
                    string assets = Path.Combine(DataDirectory, "assets");
                    if (Directory.Exists(assets)) CopyTree(assets, Path.Combine(staging, "assets"));
                    string settings = Path.Combine(DataDirectory, "settings.json");
                    if (File.Exists(settings)) File.Copy(settings, Path.Combine(staging, "settings.json"));
                    string info = "待办助手数据备份\r\n时间：" + DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)
                        + "\r\n最后日志序号：" + lastSequence.ToString(CultureInfo.InvariantCulture)
                        + "\r\n恢复前请退出程序，保留原数据副本，再将本备份中的 logs 整个替换到数据目录。请勿合并不同备份的日志。\r\n恢复配色与背景图片时，同时恢复 settings.json 和 assets。\r\n";
                    WriteDurableFile(Path.Combine(staging, "backup-info.txt"), Utf8.GetBytes(info));
                    Directory.Move(staging, final);
                }
                catch
                {
                    // Only remove this call's unfinished copy. A cleanup failure must
                    // not replace the original write error or disturb old backups.
                    try
                    {
                        if (String.Equals(Path.GetDirectoryName(staging), Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)
                            && (File.GetAttributes(staging) & FileAttributes.ReparsePoint) == 0)
                            Directory.Delete(staging, true);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    throw;
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (directoryLock != null) directoryLock.Dispose();
                directoryLock = null;
            }
        }

        private static string EventPeriod(TodoItem item, DateTime now)
        {
            return item.Scope == "day" ? item.CreatedPeriod : Period(item.Scope, now);
        }

        private TodoEvent NewEvent(string action, string id, string scope, string period, string title, DateTime now)
        {
            return new TodoEvent
            {
                Sequence = checked(lastSequence + 1),
                Timestamp = new DateTimeOffset(now).ToString("o", CultureInfo.InvariantCulture),
                Action = action, Id = id, Scope = scope, Period = period, Title = title
            };
        }

        private void Commit(TodoEvent entry)
        {
            // Refuse the first new-format write if its rollback backup fails.
            // Ordinary daily backups are best-effort, but format upgrades are not.
            if (entry.Version == 2 && !hasSchedulingRecords)
            {
                CreateBackup("before-scheduling-v2-");
            }
            byte[] json = Serialize(entry);
            byte[] record = new byte[json.Length + 1];
            Buffer.BlockCopy(json, 0, record, 0, json.Length);
            record[record.Length - 1] = (byte)'\n';
            string directory = Compat.Combine(DataDirectory, "logs", entry.Scope);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, entry.Period + ".log");
            using (FileStream stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096, FileOptions.WriteThrough))
            {
                long originalLength = stream.Length;
                stream.Position = originalLength;
                try
                {
                    stream.Write(record, 0, record.Length);
                    Compat.FlushToDisk(stream);
                }
                catch (Exception writeError)
                {
                    try
                    {
                        stream.SetLength(originalLength);
                        Compat.FlushToDisk(stream);
                    }
                    catch
                    {
                        writeFault = true;
                        throw new IOException("日志写入失败，且无法确认回退结果。为保护数据，已停止后续写入；请退出并重新打开程序。", writeError);
                    }
                    throw new IOException("日志未能保存，操作未生效。请检查磁盘空间和数据目录权限后重试。", writeError);
                }
            }
            Apply(entry);
            history.Add(entry);
            lastSequence = entry.Sequence;
            if (entry.Version == 2) hasSchedulingRecords = true;
            TryDailyBackup();
        }

        private sealed class TailRepair
        {
            internal string Path;
            internal string RelativePath;
            internal byte[] Original;
            internal int GoodLength;
        }

        private void Load()
        {
            List<TodoEvent> all = new List<TodoEvent>();
            List<TailRepair> repairs = new List<TailRepair>();
            string logsRoot = Path.Combine(DataDirectory, "logs");
            foreach (string scope in new[] { "day", "month", "year" })
            {
                string scopeDirectory = Path.Combine(logsRoot, scope);
                if (!Directory.Exists(scopeDirectory)) continue;
                foreach (string path in Directory.GetFiles(scopeDirectory, "*.log").OrderBy(p => p, StringComparer.Ordinal))
                {
                    string filePeriod = Path.GetFileNameWithoutExtension(path);
                    if (!ValidPeriod(scope, filePeriod)) throw Corrupt(path, 0, "文件名不是有效的周期。", null);
                    byte[] bytes = File.ReadAllBytes(path);
                    int lineStart = 0, lineNumber = 0;
                    for (int i = 0; i < bytes.Length; ++i)
                    {
                        if (bytes[i] != (byte)'\n') continue;
                        ++lineNumber;
                        int length = i - lineStart;
                        if (length > 0 && bytes[i - 1] == (byte)'\r') --length;
                        if (length == 0) throw Corrupt(path, lineNumber, "日志中出现空记录。", null);
                        TodoEvent entry;
                        try
                        {
                            // Strict decoding detects invalid UTF-8 instead of replacing bytes.
                            string json = Utf8.GetString(bytes, lineStart, length);
                            EnsureSingleObject(json);
                            using (MemoryStream memory = new MemoryStream(Utf8.GetBytes(json)))
                                entry = (TodoEvent)new DataContractJsonSerializer(typeof(TodoEvent)).ReadObject(memory);
                            ValidateEvent(entry, scope, filePeriod);
                        }
                        catch (Exception error)
                        {
                            throw Corrupt(path, lineNumber, "记录无法解析或字段无效。", error);
                        }
                        all.Add(entry);
                        lineStart = i + 1;
                    }
                    if (lineStart < bytes.Length)
                    {
                        repairs.Add(new TailRepair { Path = path, RelativePath = Path.Combine(scope, Path.GetFileName(path)), Original = bytes, GoodLength = lineStart });
                    }
                }
            }
            all.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
            foreach (TodoEvent entry in all)
            {
                if (entry.Sequence != lastSequence + 1)
                    throw new InvalidDataException("日志序号不连续或重复（预期 " + (lastSequence + 1).ToString(CultureInfo.InvariantCulture)
                        + "，实际 " + entry.Sequence.ToString(CultureInfo.InvariantCulture) + "）。为保护历史，程序没有覆盖任何日志；请从完整备份恢复。");
                Apply(entry);
                history.Add(entry);
                lastSequence = entry.Sequence;
                if (entry.Version == 2) hasSchedulingRecords = true;
            }
            // Validate all complete records before touching any damaged tail.
            // Save every original file first, so an interruption during repair is recoverable.
            if (repairs.Count > 0)
            {
                string recovery = Compat.Combine(DataDirectory, "recovery", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                foreach (TailRepair repair in repairs)
                {
                    string copy = Path.Combine(recovery, repair.RelativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    WriteDurableFile(copy, repair.Original);
                }
                foreach (TailRepair repair in repairs)
                {
                    using (FileStream stream = new FileStream(repair.Path, FileMode.Open, FileAccess.Write, FileShare.Read))
                    {
                        stream.SetLength(repair.GoodLength);
                        Compat.FlushToDisk(stream);
                    }
                }
                Warning = "检测到 " + repairs.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个日志尾部未完整写入，已保留有效历史；不完整记录未应用。原文件副本保存在：" + recovery;
            }
        }

        private void Apply(TodoEvent entry)
        {
            if (entry.Action == "新建")
            {
                if (!knownIds.Add(entry.Id)) throw new InvalidDataException("日志中重复创建同一任务，或尝试恢复已永久删除的任务：" + entry.Id);
                TodoItem created = new TodoItem { Id = entry.Id, Scope = entry.Scope, Title = entry.Title, CreatedPeriod = entry.Period, ScheduledDate = entry.Scope == "day" ? (entry.ScheduledDate ?? entry.Period) : null };
                byId.Add(entry.Id, created);
                tasks.Add(created);
                return;
            }
            TodoItem item;
            if (!byId.TryGetValue(entry.Id, out item)) throw new InvalidDataException("日志引用了不存在或已删除的任务：" + entry.Id);
            if (item.Scope != entry.Scope || (item.Scope == "day" && item.CreatedPeriod != entry.Period))
                throw new InvalidDataException("日志的任务类型或原始日周期不一致：" + entry.Id);
            if (entry.Action != "修改" && item.Title != entry.Title)
                throw new InvalidDataException("日志中的任务标题与先前状态不一致：" + entry.Id);
            switch (entry.Action)
            {
                case "完成":
                    item.Completion[entry.Period] = true;
                    if (item.Scope == "day") item.CompletedOn = Period("day", DateTimeOffset.Parse(entry.Timestamp, CultureInfo.InvariantCulture).Date);
                    break;
                case "恢复":
                    item.Completion[entry.Period] = false;
                    if (item.Scope == "day") item.CompletedOn = null;
                    break;
                case "修改": item.Title = entry.Title; break;
                case "改期":
                    if (item.Scope != "day" || IsCompleted(item, DateTime.MinValue)) throw new InvalidDataException("只有未完成的日待办可以改期。");
                    item.ScheduledDate = entry.ScheduledDate; break;
                case "永久删除": tasks.Remove(item); byId.Remove(entry.Id); break;
                case "排序":
                    TodoItem target;
                    if (!entry.After.HasValue || entry.TargetId == entry.Id || entry.TargetId == null || !byId.TryGetValue(entry.TargetId, out target) || target.Scope != item.Scope)
                        throw new InvalidDataException("排序日志引用了无效、已删除或不同分类的目标任务。");
                    var scoped = tasks.Where(t => t.Scope == item.Scope).ToList();
                    scoped.Remove(item);
                    scoped.Insert(scoped.IndexOf(target) + (entry.After.Value ? 1 : 0), item);
                    int position = 0;
                    // Preserve other scopes' slots as well as their relative order.
                    for (int i = 0; i < tasks.Count; i++)
                        if (tasks[i].Scope == item.Scope) tasks[i] = scoped[position++];
                    break;
                default: throw new InvalidDataException("日志包含未知操作：" + entry.Action);
            }
        }

        private static void ValidateEvent(TodoEvent entry, string scope, string period)
        {
            if (entry == null || (entry.Version != 1 && entry.Version != 2) || entry.Sequence < 1 || !Compat.IsGuidN(entry.Id)
                || entry.Scope != scope || entry.Period != period || !Compat.IsRoundtripTimestamp(entry.Timestamp))
                throw new InvalidDataException("日志记录版本、编号、时间或归档周期无效。");
            if (entry.Action != "新建" && entry.Action != "完成" && entry.Action != "恢复" && entry.Action != "修改" && entry.Action != "永久删除" && entry.Action != "排序" && entry.Action != "改期")
                throw new InvalidDataException("未知的日志操作。");
            if (entry.Version == 2)
            {
                if (entry.Scope != "day" || (entry.Action != "新建" && entry.Action != "改期") || !ValidPeriod("day", entry.ScheduledDate))
                    throw new InvalidDataException("计划日期日志的类型、操作或日期无效。");
            }
            else if (entry.ScheduledDate != null || entry.Action == "改期")
                throw new InvalidDataException("计划日期必须使用新版日志格式。");
            if (entry.Action == "排序")
            {
                if (!Compat.IsGuidN(entry.TargetId) || entry.TargetId == entry.Id || !entry.After.HasValue)
                    throw new InvalidDataException("排序日志的目标或方向无效。");
            }
            else if (entry.TargetId != null || entry.After.HasValue)
                throw new InvalidDataException("非排序日志包含排序字段。");
            // Historical titles were accepted by the runtime/version that wrote
            // them. Keep their exact text; applying today's normalization during
            // replay would reject valid legacy records on another CLR.
            if (entry.Title == null || entry.Title.Length == 0 || entry.Title.Length > 120)
                throw new InvalidDataException("日志标题长度无效。");
        }

        private static bool ValidPeriod(string scope, string period)
        {
            DateTime date;
            string format = scope == "day" ? "yyyy-MM-dd" : scope == "month" ? "yyyy-MM" : "yyyy";
            return period != null && DateTime.TryParseExact(period, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                && date.ToString(format, CultureInfo.InvariantCulture) == period;
        }

        private static void ValidateScope(string scope)
        {
            if (scope != "day" && scope != "month" && scope != "year") throw new ArgumentException("任务周期必须是 day、month 或 year。", "scope");
        }

        private static string ValidateTitle(string title)
        {
            title = Compat.TrimTitle(title);
            if (title.Length == 0 || title.Length > 120) throw new ArgumentException("任务标题需为 1–120 个字符。", "title");
            return title;
        }

        private TodoItem Find(string id)
        {
            TodoItem item;
            if (id == null || !byId.TryGetValue(id, out item)) throw new InvalidOperationException("任务不存在或已被永久删除。");
            return item;
        }

        private void EnsureOpen()
        {
            if (disposed) throw new ObjectDisposedException("TodoStore");
        }

        private void EnsureWritable()
        {
            EnsureOpen();
            if (writeFault) throw new IOException("上一次日志保存失败且无法回退，已停止写入。请退出并重新打开程序。");
        }

        private static byte[] Serialize(TodoEvent entry)
        {
            using (MemoryStream memory = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(TodoEvent)).WriteObject(memory, entry);
                return memory.ToArray();
            }
        }

        private void TryDailyBackup()
        {
            if (history.Count == 0) return;
            string today = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            if (lastBackupCheck == today) return;
            lastBackupCheck = today;
            try
            {
                string backupRoot = Path.Combine(DataDirectory, "backups");
                if (Directory.Exists(backupRoot))
                {
                    foreach (string directory in Directory.GetDirectories(backupRoot, today + "-*"))
                        if (File.Exists(Path.Combine(directory, "backup-info.txt"))) return;
                }
                CreateBackup();
            }
            catch (Exception error)
            {
                // A committed task stays committed even when an optional backup fails.
                // Try again on the next process start/day or through explicit CreateBackup.
                string message = "每日自动备份未完成（原始日志不受影响）：" + error.Message;
                Warning = String.IsNullOrEmpty(Warning) ? message : Warning + Environment.NewLine + message;
            }
        }

        private static void EnsureSingleObject(string text)
        {
            // Framework's JSON reader can ignore a second root object or trailing
            // garbage. Find the end of the root explicitly, respecting escaped quotes.
            // The serializer still validates the complete syntax within this boundary.
            int start = 0;
            while (start < text.Length && IsJsonWhitespace(text[start])) ++start;
            if (start >= text.Length || text[start] != '{') throw new SerializationException("日志记录必须是一个 JSON 对象。");
            int depth = 0;
            bool quoted = false, escaped = false;
            for (int i = start; i < text.Length; ++i)
            {
                char ch = text[i];
                if (quoted)
                {
                    if (escaped) escaped = false;
                    else if (ch == '\\') escaped = true;
                    else if (ch == '"') quoted = false;
                    continue;
                }
                if (ch == '"') quoted = true;
                else if (ch == '{') ++depth;
                else if (ch == '}')
                {
                    --depth;
                    if (depth == 0)
                    {
                        for (int tail = i + 1; tail < text.Length; ++tail)
                            if (!IsJsonWhitespace(text[tail])) throw new SerializationException("日志记录包含多余内容。");
                        return;
                    }
                }
            }
            throw new SerializationException("日志记录不完整。");
        }

        private static bool IsJsonWhitespace(char ch)
        {
            return ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n';
        }

        private static TodoItem Clone(TodoItem item)
        {
            return new TodoItem { Id = item.Id, Scope = item.Scope, Title = item.Title, CreatedPeriod = item.CreatedPeriod, ScheduledDate = item.ScheduledDate, CompletedOn = item.CompletedOn, Completion = new Dictionary<string, bool>(item.Completion, StringComparer.Ordinal) };
        }

        private static TodoEvent CloneEvent(TodoEvent entry)
        {
            return new TodoEvent { Version = entry.Version, Sequence = entry.Sequence, Timestamp = entry.Timestamp, Action = entry.Action, Id = entry.Id, Scope = entry.Scope, Period = entry.Period, Title = entry.Title, TargetId = entry.TargetId, After = entry.After, ScheduledDate = entry.ScheduledDate };
        }

        private static InvalidDataException Corrupt(string path, int line, string message, Exception inner)
        {
            return new InvalidDataException("日志损坏：" + path + (line > 0 ? "，第 " + line.ToString(CultureInfo.InvariantCulture) + " 行" : String.Empty)
                + "。" + message + " 为保护数据，未覆盖历史。请从完整备份恢复。", inner);
        }

        private static void CopyTree(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            foreach (string directory in Directory.GetDirectories(source)) CopyTree(directory, Path.Combine(target, Path.GetFileName(directory)));
        }

        private static void WriteDurableFile(string path, byte[] contents)
        {
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(contents, 0, contents.Length);
                Compat.FlushToDisk(stream);
            }
        }
    }
}
