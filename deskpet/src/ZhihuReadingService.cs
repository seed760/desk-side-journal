using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class ReadingEntry
    {
        public string Scope { get; set; }
        public string Title { get; set; }
        public string Author { get; set; }
        public string Summary { get; set; }
        public string Url { get; set; }
        public string Topic { get; set; }
        public string Reason { get; set; }
        public DateTime ReadUtc { get; set; }
        public bool Remembered { get; set; }
        public bool FactShown { get; set; }
        public bool LetterShown { get; set; }
        public bool ReadingMemoryPending { get; set; }
        public string LetterMemoryPending { get; set; }

        internal ZhihuPost Post()
        {
            return new ZhihuPost { Title = Title, Summary = Summary, Author = Author, Url = Url };
        }
    }

    internal sealed class ReadingVisit
    {
        internal ReadingSource Source;
        internal ReadingPersonaSnapshot Persona;
        internal int Generation;
        internal string Scope { get { return Source.Scope + "." + Persona.Persona.Id; } }
    }

    internal sealed class ReadingShare
    {
        internal ReadingVisit Visit;
        internal ReadingEntry Entry;
        internal bool IsLetter;
        internal string Text;
    }

    internal sealed class ReadingResult
    {
        internal ReadingVisit Visit;
        internal ReadingEntry Entry;
        internal string Message;
    }

    internal sealed class ZhihuReadingService : IDisposable
    {
        internal const int DailySearchLimit = 6;
        private const int HistoryPerScope = 48, MaxHistory = 192;
        private readonly object gate = new object();
        private readonly CompanionService companion;
        private readonly string file;
        private readonly Func<DateTime> clock;
        private readonly Dictionary<string, Batch> batches = new Dictionary<string, Batch>(StringComparer.Ordinal);
        private CancellationTokenSource session = new CancellationTokenSource();
        private bool enabled, busy, disposed;
        private int generation;

        private sealed class Batch
        {
            internal List<ZhihuPost> Posts;
            internal DateTime ExpiresUtc;
        }

        private sealed class Ledger
        {
            public string Day { get; set; }
            public int Searches { get; set; }
            public long RetryAfterTicks { get; set; }
            public List<ReadingEntry> Entries { get; set; }
        }

        internal ZhihuReadingService(CompanionService companion) : this(companion, () => DateTime.UtcNow) { }
        internal ZhihuReadingService(CompanionService companion, Func<DateTime> clock)
        {
            this.companion = companion;
            this.clock = clock;
            file = Path.Combine(companion.DataDirectory, "zhihu-reading.json");
        }

        internal void SetEnabled(bool value)
        {
            lock (gate)
            {
                if (disposed || enabled == value) return;
                enabled = value;
                ++generation;
                session.Cancel();
                session.Dispose();
                session = new CancellationTokenSource();
                batches.Clear();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                enabled = false;
                session.Cancel();
                session.Dispose();
                batches.Clear();
            }
        }

        internal int SearchesToday { get { lock (gate) return Load().Searches; } }

        internal List<ReadingEntry> Recent()
        {
            lock (gate)
            {
                var source = companion.Zhihu.ReadingScope;
                if (source == null) return new List<ReadingEntry>();
                string scope = source + "." + companion.ActivePersona.Id;
                var ledger = Load();
                if (enabled && ledger.Entries.Any(e => e.Scope == scope && (e.ReadingMemoryPending || e.LetterMemoryPending != null)))
                    FlushMemoryWrites(Capture(), ledger);
                return ledger.Entries.Where(x => x.Scope == scope).Reverse().ToList();
            }
        }

        private ReadingVisit Capture()
        {
            return new ReadingVisit { Source = companion.Zhihu.CaptureReadingSource(),
                Persona = companion.GetReadingPersona(), Generation = generation };
        }

        private bool Current(ReadingVisit visit)
        {
            return enabled && !disposed && visit != null && visit.Generation == generation &&
                visit.Source.Scope != null && visit.Source.Revision == companion.Zhihu.Revision &&
                visit.Source.Scope == companion.Zhihu.ReadingScope && companion.IsReadingPersonaCurrent(visit.Persona);
        }

        internal bool IsCurrent(ReadingShare share) { lock (gate) return share != null && Current(share.Visit); }
        internal bool IsCurrent(ReadingResult result) { lock (gate) return result != null && Current(result.Visit); }

        private ReadingResult Status(ReadingVisit visit, string text)
        {
            return new ReadingResult { Visit = visit, Message = text };
        }

        internal async Task<ReadingResult> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ReadingVisit visit;
            CancellationTokenSource request;
            lock (gate)
            {
                if (disposed || !enabled) return Status(null, "自主阅读已暂停。");
                visit = Capture();
                if (visit.Source.Scope == null) return Status(visit, "请先到「设置 → 知乎」连接有效账号。");
                if (busy) return Status(visit, "我正在翻这篇，等我一下。");
                request = CancellationTokenSource.CreateLinkedTokenSource(token, session.Token);
                busy = true;
            }
            try
            {
                using (request)
                {
                    var topics = ZhihuReadingTopics.Make(visit.Persona, visit.Source.Favorites);
                    ReadingTopic selected;
                    lock (gate)
                    {
                        if (!Current(visit)) throw new OperationCanceledException();
                        var ledger = Load();
                        FlushMemoryWrites(visit, ledger);
                        var recent = ledger.Entries.Where(e => e.Scope == visit.Scope).ToList();
                        // Start after the last successful topic so each source gets a turn.
                        int start = recent.Count == 0 ? 0 : 1 + topics.FindIndex(t => t.Query == recent.Last().Topic);
                        topics = topics.Skip(start).Concat(topics.Take(start)).ToList();
                        foreach (string key in batches.Where(x => x.Value.ExpiresUtc <= clock()).Select(x => x.Key).ToList())
                            batches.Remove(key);
                        selected = null;
                        foreach (var t in topics)
                        {
                            Batch batch;
                            if (!batches.TryGetValue(BatchKey(visit, t), out batch))
                            {
                                if (selected == null) selected = t;
                                // A fresh topic gets priority while the budget allows it.
                                if (ledger.Searches < DailySearchLimit && ledger.RetryAfterTicks <= clock().Ticks) break;
                                continue;
                            }
                            var cached = Choose(batch.Posts, visit, topics, recent);
                            if (cached != null)
                                return Record(visit, ledger, recent, t, topics, cached);
                        }
                        if (ledger.RetryAfterTicks > clock().Ticks)
                            return Status(visit, "知乎请求正在退避，稍后再翻。已读的帖子还在阅读记录里。");
                        if (ledger.Searches >= DailySearchLimit)
                            return Status(visit, "今天的 6 次知乎搜索已用完，明天再翻。");
                        if (selected == null)
                            return Status(visit, "这批结果里能读的新摘要已经读完了，等下次更新再来。");
                        // Charge the actual attempt before dispatch. Cancellation, errors,
                        // restart and switching characters cannot reset the daily budget.
                        request.Token.ThrowIfCancellationRequested();
                        ledger.Searches++;
                        Save(ledger);
                    }
                    List<ZhihuPost> posts;
                    try { posts = await companion.Zhihu.SearchForReading(visit.Source.Revision, selected.Query, request.Token).ConfigureAwait(false); }
                    catch (Exception ex)
                    {
                        if (!(ex is InvalidOperationException || ex is TimeoutException || ex is IOException ||
                              ex is System.Net.Http.HttpRequestException || ex is System.Net.WebException)) throw;
                        lock (gate)
                        {
                            if (!Current(visit)) throw new OperationCanceledException();
                            var failed = Load();
                            failed.RetryAfterTicks = clock().AddMinutes(ex is ZhihuQuotaException ? 60 : 12).Ticks;
                            Save(failed);
                            return Status(visit, ex is ZhihuQuotaException ? "知乎提示已触及额度，一小时后再试。" :
                                "这次没能从知乎读到内容，十二分钟后再试。");
                        }
                    }
                    lock (gate)
                    {
                        request.Token.ThrowIfCancellationRequested();
                        if (!Current(visit)) throw new OperationCanceledException();
                        var ledger = Load();
                        var recent = ledger.Entries.Where(e => e.Scope == visit.Scope).ToList();
                        if (batches.Count >= 24)
                            batches.Remove(batches.OrderBy(x => x.Value.ExpiresUtc).First().Key);
                        batches[BatchKey(visit, selected)] = new Batch { Posts = posts, ExpiresUtc = clock().AddHours(3) };
                        var post = Choose(posts, visit, topics, recent);
                        if (post == null) return Status(visit, "这次没有找到带新摘要的相关原帖。");
                        return Record(visit, ledger, recent, selected, topics, post);
                    }
                }
            }
            finally { lock (gate) busy = false; }
        }

        private static string BatchKey(ReadingVisit visit, ReadingTopic t)
        {
            return visit.Scope + "|" + visit.Persona.Revision.ToString(CultureInfo.InvariantCulture) + "|" + t.Query;
        }

        private static ZhihuPost Choose(List<ZhihuPost> posts, ReadingVisit visit, List<ReadingTopic> topics, List<ReadingEntry> recent)
        {
            var excluded = new HashSet<string>(recent.Select(e => ZhihuOfficialClient.PostKey(e.Url)), StringComparer.OrdinalIgnoreCase);
            excluded.UnionWith(visit.Source.Favorites.Select(p => ZhihuOfficialClient.PostKey(p.Url)));
            return posts.Where(p => !String.IsNullOrWhiteSpace(p.Summary) && !excluded.Contains(ZhihuOfficialClient.PostKey(p.Url)))
                .OrderByDescending(p => ZhihuReadingTopics.Affinity(p, topics)).FirstOrDefault();
        }

        private ReadingResult Record(ReadingVisit visit, Ledger ledger, List<ReadingEntry> recent, ReadingTopic topic,
            List<ReadingTopic> topics, ZhihuPost post)
        {
            bool favorite = ZhihuReadingTopics.Affinity(post, topics) >= 3 && !recent.AsEnumerable().Reverse().Take(2).Any(e => e.Remembered);
            var entry = new ReadingEntry { Scope = visit.Scope, Title = post.Title, Url = post.Url, Author = post.Author,
                Summary = Clip(post.Summary, 320), Topic = topic.Query, Reason = topic.Reason, ReadUtc = clock() };
            if (!Current(visit)) throw new OperationCanceledException();
            if (recent.Count >= HistoryPerScope) ledger.Entries.Remove(recent.First());
            entry.ReadingMemoryPending = favorite;
            ledger.Entries.Add(entry);
            if (ledger.Entries.Count > MaxHistory) ledger.Entries.RemoveAt(0);
            Save(ledger);
            FlushMemoryWrites(visit, ledger);
            return new ReadingResult { Visit = visit, Entry = entry, Message = "读完《" + post.Title + "》的摘要了。" };
        }

        internal ReadingShare PrepareShare(bool letter)
        {
            lock (gate)
            {
                if (!enabled || disposed) return null;
                var visit = Capture();
                if (!Current(visit)) return null;
                var ledger = Load();
                FlushMemoryWrites(visit, ledger);
                var recent = ledger.Entries.Where(e => e.Scope == visit.Scope).Reverse();
                var entry = letter ? recent.Where(e => !e.LetterShown).OrderByDescending(e => e.Remembered).FirstOrDefault() :
                    recent.FirstOrDefault(e => !e.FactShown && !e.LetterShown);
                if (entry == null) return null;
                string text = Clip(entry.Summary, letter ? 110 : 75);
                if (letter)
                {
                    string title = "《" + Clip(entry.Title, 48) + "》";
                    string opening = entry.Reason.StartsWith("主人的兴趣", StringComparison.Ordinal) ?
                        "你说过喜欢" + entry.Topic + "。我翻到" + title + "，想把这段摘要留给你。" :
                        entry.Reason.StartsWith("主人的收藏", StringComparison.Ordinal) ?
                        "我顺着你收藏的内容翻到了" + title + "。给你留一段它的摘要。" :
                        entry.Reason.StartsWith("我记过的帖子", StringComparison.Ordinal) ?
                        "以前记过一篇和" + entry.Topic + "有关的帖子，我顺着它找到了" + title + "。给你留一段摘要。" :
                        "我自己挑了" + title + "。读摘要时，我想把这段带给你。";
                    text = opening + "\n“" + text + "”";
                }
                return new ReadingShare { Visit = visit, Entry = entry, IsLetter = letter, Text = text };
            }
        }

        internal bool MarkShown(ReadingShare share)
        {
            lock (gate)
            {
                if (share == null || !Current(share.Visit)) return false;
                var ledger = Load();
                var entry = ledger.Entries.Find(e => e.Scope == share.Visit.Scope && e.Url == share.Entry.Url);
                if (entry == null || entry.LetterShown || (!share.IsLetter && entry.FactShown)) return false;
                if (share.IsLetter)
                {
                    entry.LetterShown = true;
                    entry.LetterMemoryPending = share.Text;
                }
                else entry.FactShown = true;
                Save(ledger);
                FlushMemoryWrites(share.Visit, ledger);
                return Current(share.Visit) && entry.LetterMemoryPending == null;
            }
        }

        // The journal and chat database are separate atomic files. Commit a pending
        // write in the journal first; on restart the same post key finishes it once.
        private void FlushMemoryWrites(ReadingVisit visit, Ledger ledger)
        {
            bool changed = false;
            foreach (var entry in ledger.Entries.Where(e => e.Scope == visit.Scope && (e.ReadingMemoryPending || e.LetterMemoryPending != null)))
            {
                if (!Current(visit)) break;
                if (entry.ReadingMemoryPending && StoreMemory(visit, entry, MemoryKind.Reading,
                    "读过《" + entry.Title + "》的摘要。摘录：" + Clip(entry.Summary, 85)))
                {
                    entry.Remembered = true;
                    entry.ReadingMemoryPending = false;
                    changed = true;
                }
                if (entry.LetterMemoryPending != null && StoreMemory(visit, entry, MemoryKind.Letter, entry.LetterMemoryPending))
                {
                    entry.LetterMemoryPending = null;
                    changed = true;
                }
            }
            if (changed) Save(ledger);
        }

        private bool StoreMemory(ReadingVisit visit, ReadingEntry entry, MemoryKind kind, string text)
        {
            if (companion.RecordPostMemory(visit.Persona, kind, entry.Post(), text, visit.Source.Scope)) return true;
            if (!Current(visit)) return false;
            return companion.GetMemoryNodes(visit.Persona.Persona.Id).Any(n => n.Kind == kind && n.Binding == visit.Source.Scope &&
                ZhihuOfficialClient.PostKey(n.Url) == ZhihuOfficialClient.PostKey(entry.Url));
        }

        private Ledger Load()
        {
            Ledger ledger;
            if (!File.Exists(file)) ledger = new Ledger { Entries = new List<ReadingEntry>() };
            else
            {
                if (new FileInfo(file).Length > 2 * 1024 * 1024) throw new InvalidDataException("阅读记录文件过大。");
                ledger = new JavaScriptSerializer().Deserialize<Ledger>(File.ReadAllText(file, Encoding.UTF8));
                if (ledger == null || ledger.Entries == null || ledger.Entries.Count > MaxHistory ||
                    ledger.Searches < 0 || ledger.Searches > DailySearchLimit ||
                    ledger.Entries.Any(e => e == null || !ZhihuOfficialClient.IsPostUrl(e.Url) || String.IsNullOrWhiteSpace(e.Summary) ||
                        String.IsNullOrWhiteSpace(e.Title) || String.IsNullOrWhiteSpace(e.Reason) || String.IsNullOrWhiteSpace(e.Topic) ||
                        String.IsNullOrWhiteSpace(e.Scope)))
                    throw new InvalidDataException("本地阅读记录格式异常。");
            }
            string today = clock().ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (String.CompareOrdinal(ledger.Day, today) < 0) { ledger.Day = today; ledger.Searches = 0; }
            return ledger;
        }

        private void Save(Ledger ledger)
        {
            CompanionService.Persist(file, Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(ledger)));
        }

        private static string Clip(string text, int limit)
        {
            return text.Length <= limit ? text : text.Substring(0, limit - 1) + "…";
        }
    }
}
