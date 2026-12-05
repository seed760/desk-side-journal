using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class ZhihuKnowledgeCard
    {
        public string Title { get; set; }
        public string Text { get; set; }
        public string Author { get; set; }
        public string Url { get; set; }
        public string SourceLabel { get; set; }
    }

    internal sealed partial class ZhihuKnowledgeService
    {
        private static readonly Regex Original = new Regex(
            @"\Ahttps://(?:www\.zhihu\.com/question/[1-9][0-9]{0,23}/answer/|zhuanlan\.zhihu\.com/p/)[1-9][0-9]{0,23}\z");
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { MaxResponseContentBufferSize = 768 * 1024 };
        private readonly object gate = new object();
        private readonly string cachePath;
        private readonly Func<string, CancellationToken, Task<string>> get;
        private readonly Func<DateTime> utcNow;
        private readonly List<ZhihuKnowledgeCard> seeds = ZhihuKnowledgeSeeds.Create();
        private readonly List<string> seen = new List<string>();
        private readonly List<string> declined = new List<string>();
        private readonly List<KnowledgeEvent> recentEvents = new List<KnowledgeEvent>();
        private List<ZhihuKnowledgeCard> online = new List<ZhihuKnowledgeCard>();
        private bool loaded;
        private bool liveThisRun;
        private DateTime fetchedUtc;
        private DateTime retryUtc;
        private Task refresh = Task.FromResult(true);

        public ZhihuKnowledgeService(string dataDirectory) : this(dataDirectory, GetJsonAsync, () => DateTime.UtcNow) { }
        internal ZhihuKnowledgeService(string dataDirectory, ZhihuAccountService account)
            : this(dataDirectory, GetJsonAsync, () => DateTime.UtcNow, account) { }

        internal ZhihuKnowledgeService(string dataDirectory, Func<string, CancellationToken, Task<string>> get,
            Func<DateTime> utcNow, ZhihuAccountService account = null)
        {
            cachePath = Path.Combine(dataDirectory, "zhihu-knowledge.json");
            this.get = get;
            this.utcNow = utcNow;
            this.account = account;
        }

        public static bool IsOriginalUrl(string url)
        {
            return url != null && url.Length <= 160 && Original.IsMatch(url);
        }

        internal Task PendingRefresh { get { lock (gate) return refresh; } }
        internal string RefreshStatus { get; private set; }

        // Opening a card never waits for the network. A single refresh updates the following cards.
        public Task<ZhihuKnowledgeCard> NextAsync(CancellationToken token)
        { return ChooseAsync(false, true, token); }

        internal Task<ZhihuKnowledgeCard> PreviewAsync(CancellationToken token, bool manual = false)
        { return ChooseAsync(!manual, false, token); }

        private Task<ZhihuKnowledgeCard> ChooseAsync(bool automatic, bool markShown, CancellationToken token)
        {
            return Task.Run(() => {
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (!loaded) LoadCache();
                    DateTime now = utcNow();
                    var hot = HotCard(now, automatic);
                    BeginHotRefresh(now, token);
                    if (hot != null)
                    {
                        if (markShown) Shown(hot, true);
                        return hot;
                    }
                    if (refresh.IsCompleted && now >= retryUtc && now - fetchedUtc >= TimeSpan.FromHours(12))
                    {
                        retryUtc = now.AddMinutes(20);
                        RefreshStatus = "正在更新";
                        refresh = Task.Run(() => RefreshAsync(token));
                    }
                    // Reviewed copy wins when the same answer is also in today's feed.
                    var curated = new HashSet<string>(seeds.Select(card => card.Url), StringComparer.Ordinal);
                    var candidates = new List<ZhihuKnowledgeCard> { seeds[0] };
                    candidates.AddRange(online.Where(card => !curated.Contains(card.Url)));
                    candidates.AddRange(seeds.Skip(1));
                    ZhihuKnowledgeCard chosen = candidates.OrderBy(card => automatic ? declined.IndexOf(ZhihuOfficialClient.PostKey(card.Url)) : -1)
                        .ThenBy(card => SeenPosition(card.Url)).First();
                    bool fromFeed = !curated.Contains(chosen.Url);
                    if (markShown) Shown(chosen, true);
                    return new ZhihuKnowledgeCard {
                        Title = chosen.Title, Text = chosen.Text, Author = chosen.Author, Url = chosen.Url,
                        SourceLabel = fromFeed ? (liveThisRun ? "知乎日报 · 原文摘句" : "日报缓存 · 原文摘句") : "知乎 · 本地精选"
                    };
                }
            }, token);
        }

        internal void Shown(ZhihuKnowledgeCard card, bool manual = false)
        {
            lock (gate) {
                if (!loaded) LoadCache();
                RememberDisplay(card.Url);
                NoteEvent(manual, "已显示", null, card.Url);
            }
        }

        internal void Declined(ZhihuKnowledgeCard card)
        {
            lock (gate)
            {
                string key = ZhihuOfficialClient.PostKey(card.Url);
                declined.Remove(key); declined.Add(key);
                if (declined.Count > 12) declined.RemoveAt(0);
                NoteEvent(false, "略过", null, card.Url);
            }
        }

        internal void NoteEvent(bool manual, string outcome, string reason, string url = null)
        {
            lock (gate) {
                if (!loaded) LoadCache();
                var last = recentEvents.LastOrDefault();
                if (outcome == "等空位" && last != null && last.Manual == manual && last.Outcome == outcome &&
                    last.Reason == reason && last.Url == url) return;
                recentEvents.Add(new KnowledgeEvent { UtcTicks = utcNow().Ticks, Manual = manual,
                    Outcome = outcome, Reason = reason, Url = url });
                if (recentEvents.Count > 32) recentEvents.RemoveAt(0);
                SaveCache();
            }
        }

        private void RememberDisplay(string url)
        {
            string key = ZhihuOfficialClient.PostKey(url);
            declined.Remove(key);
            seen.RemoveAll(previous => ZhihuOfficialClient.PostKey(previous) == key);
            seen.Add(url);
            if (seen.Count > 40) seen.RemoveAt(0);
        }

        private int SeenPosition(string url)
        {
            string key = ZhihuOfficialClient.PostKey(url);
            return seen.FindIndex(previous => ZhihuOfficialClient.PostKey(previous) == key);
        }

        private async Task RefreshAsync(CancellationToken caller)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(caller))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                try
                {
                    const string root = "https://news-at.zhihu.com/api/4/news/";
                    var feed = new JavaScriptSerializer().Deserialize<Feed>(await get(root + "latest", timeout.Token).ConfigureAwait(false));
                    if (feed == null || feed.stories == null) throw new FormatException();
                    var featured = feed.top_stories ?? new List<Story>();
                    var ids = feed.stories.Concat(featured).Where(story => story != null && story.id > 0 && story.type == 0
                        && !String.IsNullOrWhiteSpace(story.title) && !story.title.StartsWith("瞎扯", StringComparison.Ordinal))
                        .Select(story => story.id).Distinct().Take(5);
                    var reads = ids.Select(id => ReadCardAsync(root, id, timeout.Token)).ToArray();
                    try { await Task.WhenAll(reads).ConfigureAwait(false); }
                    catch (HttpRequestException)
                    {
                        if (!reads.Any(read => read.Status == TaskStatus.RanToCompletion)) throw;
                    }
                    timeout.Token.ThrowIfCancellationRequested();
                    var cards = reads.Where(read => read.Status == TaskStatus.RanToCompletion).Select(read => read.Result)
                        .Where(card => card != null).GroupBy(card => card.Url).Select(group => group.First()).ToList();
                    lock (gate)
                    {
                        if (cards.Count == 0)
                        {
                            RefreshStatus = "日报暂时没有合适的摘句";
                            return;
                        }
                        online = cards;
                        fetchedUtc = utcNow();
                        liveThisRun = true;
                        RefreshStatus = "日报已更新";
                        SaveCache();
                    }
                }
                catch (OperationCanceledException)
                {
                    lock (gate)
                    {
                        if (caller.IsCancellationRequested) retryUtc = DateTime.MinValue;
                        RefreshStatus = caller.IsCancellationRequested ? "已取消" : "日报连接超时";
                    }
                }
                catch (Exception e)
                {
                    if (!(e is HttpRequestException || e is IOException || e is ArgumentException || e is InvalidOperationException || e is FormatException)) throw;
                    lock (gate) RefreshStatus = "暂时无法更新日报";
                }
            }
        }

        private async Task<ZhihuKnowledgeCard> ReadCardAsync(string root, long id, CancellationToken token)
        {
            try
            {
                var item = new JavaScriptSerializer().Deserialize<Story>(await get(root + id.ToString(System.Globalization.CultureInfo.InvariantCulture), token).ConfigureAwait(false));
                if (item == null || item.id != id || String.IsNullOrEmpty(item.body) || String.IsNullOrWhiteSpace(item.title)) return null;
                return ParseAnswer(item.title, item.body);
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private static async Task<string> GetJsonAsync(string url, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (HttpResponseMessage response = await Client.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        // Only parse the first answer's author, origin link and paragraphs as a unit.
        internal static ZhihuKnowledgeCard ParseAnswer(string title, string body)
        {
            const string startTag = "<div class=\"answer\">";
            int start = body.IndexOf(startTag, StringComparison.OrdinalIgnoreCase);
            if (start < 0) return null;
            start += startTag.Length;
            int end = body.IndexOf(startTag, start, StringComparison.OrdinalIgnoreCase);
            string section = body.Substring(start, (end < 0 ? body.Length : end) - start);
            const RegexOptions options = RegexOptions.Singleline | RegexOptions.IgnoreCase;
            Match answer = Regex.Match(section, @"^\s*<div\s+class=""meta"">(?<meta>.*?)</div>\s*<div\s+class=""content"">(?<content>.*?)</div>", options);
            if (!answer.Success) return null;
            string meta = answer.Groups["meta"].Value;
            Match anchor = Regex.Match(meta, @"<a\s+(?=[^>]*\bclass=""originUrl"")(?=[^>]*\bhref=""([^""]+)"")[^>]*>", options);
            string url = anchor.Groups[1].Value;
            if (!IsOriginalUrl(url)) return null;
            string author = Plain(Regex.Match(meta, @"<span\s+class=""author"">([^<]+)</span>", options).Groups[1].Value).TrimEnd('，', ',');
            title = Plain(title);
            if (author.Length == 0 || author.Length > 80 || title.Length == 0 || title.Length > 200) return null;
            foreach (Match paragraph in Regex.Matches(answer.Groups["content"].Value, @"<p\b[^>]*>(.*?)</p>", options))
            {
                string text = Plain(paragraph.Groups[1].Value);
                Match sentence = Regex.Match(text, @"^([^。！？!?]{14,58}。)");
                if (!sentence.Success) continue;
                string quote = sentence.Groups[1].Value;
                if (!Regex.IsMatch(quote, "由于|因为|通过|可以|通常|一般|称为|叫作|叫做|是指|来自|形成|含有|包括|取决于|主要|往往|能够|分为|大约是|约为")) continue;
                if (Regex.IsMatch(quote, @"^(?:[（(“「]|对于|那么|所以|因此|由此|另外|当然|然而|这种|这些|这个|它们|这就|也就是说)|https?://|关注|点赞|私信|下图|上图|如下|如上")) continue;
                return new ZhihuKnowledgeCard { Title = title, Text = "「" + quote + "」", Author = author, Url = url };
            }
            return null;
        }

        private static string Plain(string value)
        {
            return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(value, "<[^>]*>", "")), @"\s+", " ").Trim();
        }

        private void LoadCache()
        {
            loaded = true;
            RefreshStatus = "使用本地精选";
            try
            {
                var file = new FileInfo(cachePath);
                if (!file.Exists || file.Length > 128 * 1024) return;
                var state = new JavaScriptSerializer().Deserialize<Cache>(File.ReadAllText(cachePath, Encoding.UTF8));
                if (state == null) return;
                if (state.Seen != null) seen.AddRange(state.Seen.Where(ZhihuOfficialClient.IsPostUrl).Distinct().Take(40));
                if (state.Events != null) recentEvents.AddRange(state.Events.Where(e => e != null).Take(32));
                if (state.Cards == null) return;
                online = state.Cards.Where(card => card != null && IsOriginalUrl(card.Url) &&
                    !String.IsNullOrWhiteSpace(card.Text) && card.Text.Length <= 64 &&
                    !String.IsNullOrWhiteSpace(card.Title) && card.Title.Length <= 200 &&
                    !String.IsNullOrWhiteSpace(card.Author) && card.Author.Length <= 80)
                    .GroupBy(card => card.Url).Select(group => group.First()).Take(5).ToList();
                if (online.Count > 0 && state.UtcTicks > 0 && state.UtcTicks <= utcNow().Ticks)
                {
                    fetchedUtc = new DateTime(state.UtcTicks, DateTimeKind.Utc);
                    RefreshStatus = "已加载日报缓存";
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }

        private void SaveCache()
        {
            string temp = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var data = new Cache { UtcTicks = fetchedUtc.Ticks, Cards = online, Seen = seen, Events = recentEvents };
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(data), new UTF8Encoding(false));
                if (File.Exists(cachePath)) File.Replace(temp, cachePath, null);
                else File.Move(temp, cachePath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private sealed class Feed { public List<Story> stories { get; set; } public List<Story> top_stories { get; set; } }
        private sealed class Story { public long id { get; set; } public int type { get; set; } public string title { get; set; } public string body { get; set; } }
        private sealed class KnowledgeEvent {
            public long UtcTicks { get; set; }
            public bool Manual { get; set; }
            public string Outcome { get; set; }
            public string Reason { get; set; }
            public string Url { get; set; }
        }
        private sealed class Cache { public List<ZhihuKnowledgeCard> Cards { get; set; } public List<string> Seen { get; set; } public long UtcTicks { get; set; } public List<KnowledgeEvent> Events { get; set; } }
    }
}
