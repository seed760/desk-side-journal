using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class AgendaDraft
    {
        // Parser-only evidence for one occurrence of a shared action. Never written to the store.
        internal string ScheduleTime;
        public string Title { get; set; }
        public string Category { get; set; }
        public string Project { get; set; }
        public string People { get; set; }
        public string Location { get; set; }
        public string Notes { get; set; }
        public DateTimeOffset? Due { get; set; }
    }

    internal sealed class AgendaItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string Project { get; set; }
        public string People { get; set; }
        public string Location { get; set; }
        public string Notes { get; set; }
        public string CreatedUtc { get; set; }
        public string DueUtc { get; set; }
        public bool Done { get; set; }
        public bool Reminded { get; set; }  // Due-time receipt used by older releases.
        public string ScheduleStartedUtc { get; set; }
        public bool AutoClosed { get; set; }
        public string CompletedUtc { get; set; }
        public int? LastNoticeHours { get; set; }
        public int? NoticeHours { get; set; }
        public string NoticeUtc { get; set; }
        public bool NoticeViewed { get; set; }
        public long? NoticeDisplayTicksLeft { get; set; }
        public int? ManualOrder { get; set; }
    }

    internal sealed class AgendaStore
    {
        internal const int DefaultRetentionHours = 24;
        internal const long NoticeDisplayTicks = 2 * TimeSpan.TicksPerMinute;
        private static readonly int[] Stages = { 0, 1, 12, 24, 72 };
        private readonly string directory, path, settingsPath;
        private int? retentionHours;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        internal AgendaStore(string dataDirectory)
        {
            directory = string.IsNullOrWhiteSpace(dataDirectory)
                ? ProjectStorage.PrepareDefault()
                : Path.GetFullPath(dataDirectory);
            path = Path.Combine(directory, "agenda.json");
            settingsPath = Path.Combine(directory, "agenda-settings.json");
        }

        internal static string Stamp(DateTimeOffset time)
        {
            return time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
        }

        internal static DateTimeOffset Parse(string stamp)
        {
            return DateTimeOffset.ParseExact(stamp, "o", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        }

        internal int RetentionHours
        {
            get { if (!retentionHours.HasValue) Read(); return retentionHours.Value; }
        }

        internal List<AgendaItem> SetRetentionHours(int hours)
        {
            if (hours < 1 || hours > 8760) throw new ArgumentOutOfRangeException("hours", "请选择 1 至 8760 小时。");
            return Change(items => {
                if (hours != retentionHours)
                {
                    Save(settingsPath, hours);
                    retentionHours = hours;
                }
                return false;
            });
        }

        internal List<AgendaItem> Read() { return Change(null); }

        internal List<AgendaItem> Add(string title, DateTimeOffset? due, DateTimeOffset now)
        {
            return AddRange(new[] { new AgendaDraft { Title = title, Due = due } }, now);
        }

        internal List<AgendaItem> AddRange(IEnumerable<AgendaDraft> drafts, DateTimeOffset now)
        {
            if (drafts == null) throw new ArgumentNullException("drafts");
            var additions = new List<AgendaItem>();
            foreach (var draft in drafts)
            {
                var item = new AgendaItem { Id = Guid.NewGuid().ToString("N"), CreatedUtc = Stamp(now) };
                ApplyDraft(item, draft, now);
                additions.Add(item);
            }
            return Change(items => { items.AddRange(additions); return additions.Count > 0; });
        }

        internal List<AgendaItem> Edit(string id, AgendaDraft draft, DateTimeOffset now)
        {
            return Change(items => {
                var item = items.FirstOrDefault(i => i.Id == id);
                if (item == null) throw new InvalidOperationException("这项待办已移除。");
                string oldFolder = FolderKey(item);
                ApplyDraft(item, draft, now);
                if (oldFolder != FolderKey(item)) item.ManualOrder = null;
                return true;
            });
        }

        private static void ApplyDraft(AgendaItem item, AgendaDraft draft, DateTimeOffset now)
        {
            if (draft == null || string.IsNullOrWhiteSpace(draft.Title))
                throw new ArgumentException("请输入待办名称。");
            item.Title = Field(draft.Title, 120, "名称");
            item.Category = Field(draft.Category, 40, "分类");
            item.Project = Field(draft.Project, 80, "项目");
            item.People = Field(draft.People, 240, "人物");
            item.Location = Field(draft.Location, 240, "地点");
            item.Notes = Field(draft.Notes, 2000, "说明");
            ApplyDeadline(item, draft.Due, now);
        }

        internal List<AgendaItem> Reschedule(string id, DateTimeOffset? due, DateTimeOffset now)
        {
            return Change(items => {
                var item = items.FirstOrDefault(i => i.Id == id);
                if (item == null) throw new InvalidOperationException("这项待办已移除。");
                ApplyDeadline(item, due, now);
                return true;
            });
        }

        private static void ApplyDeadline(AgendaItem item, DateTimeOffset? deadline, DateTimeOffset now)
        {
            string due = deadline.HasValue ? Stamp(deadline.Value) : null;
            if (item.DueUtc == due) return;
            item.DueUtc = due;
            item.ScheduleStartedUtc = due == null ? null : Stamp(now);
            ClearNotice(item);
            item.Reminded = false;
            // Thresholds that passed before creation/rescheduling never produce surprise notifications.
            item.LastNoticeHours = null;
            if (item.AutoClosed) { item.Done = false; item.AutoClosed = false; item.CompletedUtc = null; }
        }

        private static string Field(string value, int length, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();
            if (value.Length > length) throw new ArgumentException("待办" + name + "最多 " + length + " 个字符。");
            return value;
        }

        internal List<AgendaItem> SetDone(string id, bool done)
        { return SetDone(new[] { id }, done); }

        internal List<AgendaItem> SetDone(IEnumerable<string> ids, bool done)
        {
            var selected = new HashSet<string>(ids, StringComparer.Ordinal);
            return Change(items => {
                var changed = items.Where(i => selected.Contains(i.Id) && i.Done != done).ToList();
                string completed = done ? Stamp(DateTimeOffset.UtcNow) : null;
                foreach (var item in changed)
                {
                    if (!done && item.AutoClosed)
                    {
                        item.DueUtc = null; item.ScheduleStartedUtc = null; item.LastNoticeHours = null; item.Reminded = false;
                    }
                    item.Done = done;
                    item.AutoClosed = false;
                    item.CompletedUtc = completed;
                    ClearNotice(item);
                }
                return changed.Count != 0;
            });
        }

        internal List<AgendaItem> Delete(string id)
        { return Delete(new[] { id }); }

        internal List<AgendaItem> Delete(IEnumerable<string> ids)
        {
            var selected = new HashSet<string>(ids, StringComparer.Ordinal);
            return Change(items => items.RemoveAll(i => selected.Contains(i.Id)) != 0);
        }

        internal static string CategoryOf(AgendaItem item)
        { return String.IsNullOrWhiteSpace(item.Category) ? "未分类" : item.Category; }

        private static string FolderKey(AgendaItem item)
        { return CategoryOf(item) + "\0" + item.Project; }

        internal static IEnumerable<AgendaItem> InDisplayOrder(IEnumerable<AgendaItem> source)
        {
            // Keep globally urgent tasks early in the pocket list. A drag changes only the slots of its folder.
            var byTime = source.OrderBy(i => i.Done).ThenBy(i => i.DueUtc == null)
                .ThenBy(i => i.DueUtc, StringComparer.Ordinal)
                .ThenByDescending(i => i.CreatedUtc, StringComparer.Ordinal).ToList();
            var folders = byTime.GroupBy(FolderKey).Where(g => g.Any(i => i.ManualOrder.HasValue))
                .ToDictionary(g => g.Key, g => new Queue<AgendaItem>(g.OrderBy(i => i.ManualOrder ?? Int32.MaxValue)));
            foreach (var item in byTime)
            {
                Queue<AgendaItem> arranged;
                yield return folders.TryGetValue(FolderKey(item), out arranged) ? arranged.Dequeue() : item;
            }
        }

        internal List<AgendaItem> Move(string id, string category, string project, string anchorId, bool after)
        {
            return Change(items => {
                var item = items.FirstOrDefault(i => i.Id == id);
                if (item == null || id == anchorId) return false;
                string folder = String.IsNullOrWhiteSpace(category) ? "未分类" : Field(category, 40, "分类");
                string section = Field(project, 80, "项目");
                var siblings = InDisplayOrder(items.Where(i => i.Id != id && CategoryOf(i) == folder &&
                    String.Equals(i.Project ?? "", section ?? "", StringComparison.Ordinal))).ToList();
                int index = anchorId == null ? siblings.Count : siblings.FindIndex(i => i.Id == anchorId);
                if (index < 0) return false; // The target may have moved while another window was active.
                if (anchorId != null && after) index++;
                item.Category = folder; item.Project = section;
                siblings.Insert(index, item);
                for (int n = 0; n < siblings.Count; n++) siblings[n].ManualOrder = n;
                return true;
            });
        }

        private static void ClearNotice(AgendaItem item)
        { item.NoticeHours = null; item.NoticeUtc = null; item.NoticeViewed = false; item.NoticeDisplayTicksLeft = null; }

        internal static bool PendingDisplay(AgendaItem item)
        {
            return item.NoticeHours.HasValue && !item.NoticeViewed &&
                item.NoticeDisplayTicksLeft.GetValueOrDefault(NoticeDisplayTicks) > 0;
        }

        internal static bool SameNotice(AgendaItem a, AgendaItem b)
        {
            return a != null && b != null && a.Id == b.Id && a.NoticeHours == b.NoticeHours && a.NoticeUtc == b.NoticeUtc;
        }

        internal List<AgendaItem> RecordDisplay(AgendaItem shown, long ticksLeft, bool read)
        {
            return Change(items => {
                var item = items.FirstOrDefault(i => SameNotice(i, shown));
                if (item == null || !PendingDisplay(item)) return false;
                long previous = item.NoticeDisplayTicksLeft.GetValueOrDefault(NoticeDisplayTicks);
                long remaining = Math.Max(0L, Math.Min(previous, ticksLeft));
                if (!read && remaining == previous) return false;
                item.NoticeDisplayTicksLeft = read ? 0 : remaining;
                item.NoticeViewed = read;
                return true;
            });
        }

        internal List<AgendaItem> MarkNoticesViewed(IEnumerable<AgendaItem> displayed)
        {
            var visible = displayed.Where(i => i.NoticeHours.HasValue && !i.NoticeViewed)
                .ToDictionary(i => i.Id, i => i.NoticeUtc);
            return Change(items => {
                bool changed = false;
                foreach (var item in items)
                {
                    string stamp;
                    if (!item.NoticeHours.HasValue || item.NoticeViewed || !visible.TryGetValue(item.Id, out stamp) ||
                        stamp != item.NoticeUtc) continue;
                    item.NoticeViewed = true;
                    changed = true;
                }
                return changed;
            });
        }

        internal List<AgendaItem> DismissNotice(string id, int hours, string noticeUtc = null)
        {
            return Change(items => {
                var item = items.FirstOrDefault(i => i.Id == id);
                if (item == null || item.NoticeHours != hours || (noticeUtc != null && item.NoticeUtc != noticeUtc)) return false;
                ClearNotice(item);
                return true;
            });
        }

        private static int? StageBefore(DateTimeOffset due, DateTimeOffset now)
        {
            TimeSpan left = due - now;
            foreach (var hours in Stages)
                if (hours != 0 && left < TimeSpan.FromHours(hours)) return hours;
            return null;
        }

        private static int? NextStage(AgendaItem item, DateTimeOffset due, DateTimeOffset now)
        {
            // Legacy rows only knew about the due-time alert. Establish the initial cursor from their creation time.
            int? last = item.Reminded ? 0 : item.LastNoticeHours ?? StageBefore(due, Parse(item.ScheduleStartedUtc ?? item.CreatedUtc));
            TimeSpan left = due - now;
            foreach (var hours in Stages)
                if (left <= TimeSpan.FromHours(hours))
                    return !last.HasValue || hours < last.Value ? (int?)hours : null;
            return null;
        }

        internal static bool NeedsAdvance(AgendaItem item, DateTimeOffset now, int retentionHours)
        {
            if (item.DueUtc == null) return false;
            var due = Parse(item.DueUtc);
            if (item.Done) return now - due >= TimeSpan.FromHours(retentionHours) && !PendingDisplay(item);
            return now >= due || NextStage(item, due, now).HasValue;
        }

        internal List<AgendaItem> Advance(DateTimeOffset now, List<AgendaItem> notifications)
        {
            var fresh = new List<AgendaItem>();
            var result = Change(items => {
                bool changed = false;
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    var item = items[i];
                    if (!NeedsAdvance(item, now, retentionHours.Value)) continue;
                    var due = Parse(item.DueUtc);
                    changed = true;
                    // A deadline that passed offline must get its on-screen turn even if retention
                    // elapsed overnight. Once shown or read the next sweep can remove it.
                    if (now - due >= TimeSpan.FromHours(retentionHours.Value) && (item.Done || item.Reminded))
                    { items.RemoveAt(i); continue; }
                    var stage = NextStage(item, due, now);
                    if (now >= due)
                    {
                        item.Done = true; item.AutoClosed = true; item.CompletedUtc = item.DueUtc;
                        item.Reminded = true;
                    }
                    if (!stage.HasValue) continue;
                    item.LastNoticeHours = stage;
                    item.NoticeHours = stage;
                    item.NoticeViewed = false;
                    item.NoticeDisplayTicksLeft = NoticeDisplayTicks;
                    item.NoticeUtc = Stamp(now);
                    fresh.Add(item);
                }
                return changed;
            });
            notifications.AddRange(fresh);
            return result;
        }

        // Keep the task file an array so older versions can still read names, deadlines and completion.
        private List<AgendaItem> Change(Func<List<AgendaItem>, bool> update)
        {
            Directory.CreateDirectory(directory);
            using (OpenAgendaLock())
            {
                var items = File.Exists(path)
                    ? json.Deserialize<List<AgendaItem>>(File.ReadAllText(path, Encoding.UTF8))
                    : new List<AgendaItem>();
                if (items == null || items.Any(i => i == null || string.IsNullOrEmpty(i.Id) || string.IsNullOrEmpty(i.Title)))
                    throw new InvalidDataException("待办文件格式有误。");
                foreach (var item in items)
                {
                    Parse(item.CreatedUtc);
                    if (item.DueUtc != null) Parse(item.DueUtc);
                    if (item.ScheduleStartedUtc != null) Parse(item.ScheduleStartedUtc);
                    if (item.NoticeUtc != null) Parse(item.NoticeUtc);
                }
                retentionHours = ReadRetentionHours();
                if (update != null && update(items)) Save(path, items);
                return items;
            }
        }

        private FileStream OpenAgendaLock()
        {
            // A model context read can overlap the due-time check or a user's edit.
            // Wait only for a short sharing conflict, before the transaction has started.
            for (int attempt = 0; ; attempt++)
            {
                try { return File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    if (attempt >= 12 || (code != 32 && code != 33)) throw;
                    Thread.Sleep(15);
                }
            }
        }

        private int ReadRetentionHours()
        {
            if (!File.Exists(settingsPath)) return DefaultRetentionHours;
            int hours = json.Deserialize<int>(File.ReadAllText(settingsPath, Encoding.UTF8));
            if (hours < 1 || hours > 8760) throw new InvalidDataException("待办保留时间无效。");
            return hours;
        }

        private void Save(string destination, object value)
        {
            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] data = new UTF8Encoding(false).GetBytes(json.Serialize(value));
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }
                AtomicFile.Publish(temp, destination, (source, target) => File.Replace(source, target, null));
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
