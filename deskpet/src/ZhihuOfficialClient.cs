using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class ZhihuAuthorizationException : InvalidOperationException
    {
        internal ZhihuAuthorizationException() : base("知乎认证失败，请检查 Access Secret 和账号的开放平台权限。") { }
    }

    internal sealed class ZhihuQuotaException : InvalidOperationException
    {
        internal ZhihuQuotaException(string message) : base(message) { }
    }

    internal sealed class ZhihuSourceUnavailableException : InvalidOperationException
    {
        internal ZhihuSourceUnavailableException(string message) : base(message) { }
    }

    internal sealed class ZhihuFolder
    {
        public string Id { get; set; }
        public string Title { get; set; }
    }

    internal sealed class ZhihuPost
    {
        public string ParentQuestion { get; set; }
        public string ActivitySource { get; set; }
        public string Title { get; set; }
        public string Summary { get; set; }
        public string Author { get; set; }
        public string Url { get; set; }
    }

    internal sealed class ZhihuPostPage
    {
        public List<ZhihuPost> Items { get; set; }
        public bool IsEnd { get; set; }
        public string NextOffset { get; set; }
    }

    internal sealed class ZhihuOfficialClient
    {
        internal const string CredentialsPage = "https://developer.zhihu.com/profile";
        private const string Root = "https://developer.zhihu.com/api/v1/";
        private const int MaximumBytes = 2 * 1024 * 1024;
        private static readonly Regex PostLink = new Regex(
            @"\Ahttps://(?:(?:www\.)?zhihu\.com/(?:question/[1-9][0-9]{0,23}(?:/answer/[1-9][0-9]{0,23})?|(?:answer|pin|zvideo)/[1-9][0-9]{0,23})|zhuanlan\.zhihu\.com/p/[1-9][0-9]{0,23})/?(?:\?[^#\s\\<>""']*)?(?:#[^\s\\<>""']*)?\z",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private readonly Func<Uri, string, CancellationToken, Task<string>> get;

        internal ZhihuOfficialClient() : this(DownloadAsync) { }
        internal ZhihuOfficialClient(Func<Uri, string, CancellationToken, Task<string>> get) { this.get = get; }

        public async Task<List<ZhihuFolder>> ListFoldersAsync(string secret, CancellationToken token)
        {
            var data = await ReadAsync("user/favlists?Limit=50", secret, token).ConfigureAwait(false);
            var result = new List<ZhihuFolder>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in data.Items)
            {
                long id;
                if (row == null || row.IsPublic != true || !ReadNumber(row.UrlToken, out id) || id == 0) continue;
                string normalizedId = id.ToString(CultureInfo.InvariantCulture);
                if (seen.Add(normalizedId))
                {
                    string title = Plain(row.Title, 200);
                    result.Add(new ZhihuFolder { Id = normalizedId, Title = title.Length == 0 ? "未命名收藏夹" : title });
                }
            }
            return result;
        }

        public async Task<ZhihuPostPage> GetFolderPageAsync(string secret, string folderId, string offset, CancellationToken token)
        {
            long id, current;
            if (!ReadNumber(folderId, out id) || id == 0) throw new ArgumentException("请选择有效的知乎收藏夹。");
            offset = offset ?? "0";
            if (!ReadNumber(offset, out current)) throw new ArgumentException("收藏分页位置有误，请重新打开这个收藏夹。");
            string path = "user/favlist_contents?FavlistUrlToken=" + folderId + "&Offset=" + offset + "&Limit=50";
            var data = await ReadAsync(path, secret, token).ConfigureAwait(false);
            var page = new ZhihuPostPage { Items = Posts(data, false), IsEnd = data.Paging != null && data.Paging.IsEnd == true };
            long next;
            if (data.Paging != null && data.Paging.IsEnd == false && ReadNumber(data.Paging.NextOffset, out next) && next > current)
                page.NextOffset = data.Paging.NextOffset;
            return page;
        }

        public async Task<List<ZhihuPost>> RecentAsync(string secret, CancellationToken token)
        {
            return Posts(await ReadAsync("user/collections?Limit=20", secret, token).ConfigureAwait(false), false);
        }

        internal async Task<ZhihuPostPage> ProfilePageAsync(string secret, string kind, string offset, CancellationToken token)
        {
            long cursor;
            if (!ReadNumber(offset ?? "0", out cursor)) throw new ArgumentException("主页分页位置无效。");
            bool following = kind == "followees";
            if (!following && !Regex.IsMatch(kind, @"\A(?:answer|article|zvideo|pin|question)\z"))
                throw new ArgumentException("未知的主页栏目。");
            string path = following ? "user/followees?" : "user/contents?ContentType=" + kind + "&SortField=ts&SortOrder=desc&";
            var data = await ReadAsync(path + "Offset=" + (offset ?? "0") + "&Limit=20", secret, token).ConfigureAwait(false);
            var items = new List<ZhihuPost>();
            foreach (var row in data.Items)
            {
                if (row == null) continue;
                if (following)
                {
                    if (!ZhihuProfileWeb.IsPerson(row.Url)) continue;
                    string name = Plain(row.Fullname, 100);
                    if (name.Length > 0) items.Add(new ZhihuPost { Title = name, Author = name, Summary = Plain(row.Headline, 240), Url = row.Url });
                }
                else if (row.ContentType == kind)
                    items.AddRange(Posts(new Data { Items = new List<Row> { row } }, false));
            }
            long next;
            return new ZhihuPostPage { Items = items, IsEnd = data.Paging == null || data.Paging.IsEnd != false,
                NextOffset = data.Paging != null && data.Paging.IsEnd == false && ReadNumber(data.Paging.NextOffset, out next) &&
                    next != cursor ? data.Paging.NextOffset : null };
        }

        internal async Task<List<WebSearchHit>> GlobalSearchAsync(string secret, string query, CancellationToken token)
        {
            query = WebSearchClient.QueryText(query);
            var data = await ReadAsync("content/global_search?Query=" + Uri.EscapeDataString(query) + "&Count=6",
                secret, token).ConfigureAwait(false);
            var hits = new List<WebSearchHit>();
            foreach (var row in data.Items) {
                if (row != null) WebSearchClient.AddPage(hits,row.Title,row.Url,row.ContentText);
            }
            return hits;
        }

        public async Task<List<ZhihuPost>> SearchAsync(string secret, string query, CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(query)) throw new ArgumentException("请输入想在知乎上查找的关键词。");
            query = query.Trim();
            if (query.Length > 500) throw new ArgumentException("关键词太长了，试试用一句话搜索。");
            return Posts(await ReadAsync("content/zhihu_search?Query=" + Uri.EscapeDataString(query) + "&Count=10",
                secret, token).ConfigureAwait(false), true);
        }

        internal async Task<List<ZhihuPost>> HotListAsync(string secret, CancellationToken token)
        {
            return Posts(await ReadAsync("content/hot_list?Limit=20", secret, token).ConfigureAwait(false), false);
        }

        internal async Task<List<ZhihuPost>> RecommendedQuestionsAsync(string secret, CancellationToken token)
        {
            var questions = Posts(await ReadAsync("user/question_recommendations?Count=8", secret, token).ConfigureAwait(false), false);
            return questions.FindAll(post => IsQuestionUrl(post.Url));
        }

        private static bool IsQuestionUrl(string url)
        {
            return IsPostUrl(url) && Regex.IsMatch(PostKey(url), @"\Aquestion/[0-9]+\z");
        }

        internal async Task<List<ZhihuPost>> AnswersForQuestionAsync(string secret, ZhihuPost question, CancellationToken token)
        {
            if (question == null || !IsQuestionUrl(question.Url)) throw new ArgumentException("请选择知乎问题。");
            string path = "content/question_answers?QuestionUrl=" + Uri.EscapeDataString(question.Url) + "&Offset=0&Limit=8";
            var answers = Posts(await ReadAsync(path, secret, token).ConfigureAwait(false), false);
            answers.RemoveAll(answer => !PostKey(answer.Url).StartsWith("answer/", StringComparison.Ordinal) ||
                String.IsNullOrWhiteSpace(answer.Summary));
            foreach (var answer in answers) { answer.Title=question.Title; answer.ParentQuestion=PostKey(question.Url); }
            return answers;
        }

        internal static bool IsPostUrl(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length > 2048) return false;
            foreach (char c in value) if (Char.IsControl(c)) return false;
            return PostLink.IsMatch(value);
        }

        internal static bool IsChatSourceUrl(string value)
        {
            if (IsPostUrl(value)) return true;
            if (String.IsNullOrEmpty(value) || value.Length > 2048 || !ZhihuBrowserWindow.Allowed(value)) return false;
            return ZhihuProfileWeb.IsPerson(value) ||
                Regex.IsMatch(value, @"\Ahttps://www\.zhihu\.com/(?:(?:collection|favlist|topic)/[0-9]+|column/[A-Za-z0-9_-]+)/?\z") ||
                Regex.IsMatch(value, @"\Ahttps://zhuanlan\.zhihu\.com/[A-Za-z0-9_-]+/?\z");
        }

        internal static string PostKey(string url)
        {
            if (!IsPostUrl(url)) return null;
            var uri = new Uri(url);
            string path = uri.AbsolutePath.Trim('/').ToLowerInvariant();
            int answer = path.IndexOf("/answer/", StringComparison.Ordinal);
            return answer < 0 ? path : path.Substring(answer + 1);
        }

        private static bool ReadNumber(string value, out long number)
        {
            return Int64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
                number >= 0 && value.IndexOf('\0') < 0;
        }

        private static List<ZhihuPost> Posts(Data data, bool search)
        {
            var results = new List<ZhihuPost>();
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in data.Items)
            {
                if (row == null) continue;
                string key = PostKey(row.Url);
                if (key == null) continue;
                string title = Plain(row.Title, 200);
                string summary = Plain(search ? row.ContentText : row.Summary, 1200);
                // Some pins have no title. Keep their source link and first line of real content.
                if (title.Length == 0) title = summary.Length <= 48 ? summary : summary.Substring(0, 48) + "…";
                if (title.Length == 0 || !unique.Add(key)) continue;
                string author = search ? row.AuthorName : row.Author == null ? null : row.Author.Name;
                results.Add(new ZhihuPost { Url = row.Url, Title = title, Summary = summary, Author = Plain(author, 80) });
            }
            return results;
        }

        private static string Plain(string value, int max)
        {
            if (String.IsNullOrEmpty(value)) return "";
            string text = WebUtility.HtmlDecode(Regex.Replace(value, @"</?[A-Za-z][^<>]*>", " "));
            text = Regex.Replace(text, @"[\s\p{Cc}]+", " ").Trim();
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        private async Task<Data> ReadAsync(string relative, string secret, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (String.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("请先在知乎设置里连接 Access Secret。");
            secret = secret.Trim();
            if (secret.Length > 4096 || !Regex.IsMatch(secret, @"\A[!-~]+\z"))
                throw new InvalidOperationException("Access Secret 格式不正确，请从知乎开放平台重新复制。");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                string raw;
                try
                {
                    raw = await get(new Uri(Root + relative), secret, timeout.Token).ConfigureAwait(false);
                    timeout.Token.ThrowIfCancellationRequested();
                }
                catch (OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("知乎连接超时，请稍后再试。");
                }
                Envelope envelope;
                try { envelope = new JavaScriptSerializer { MaxJsonLength = MaximumBytes }.Deserialize<Envelope>(raw); }
                catch (ArgumentException) { throw InvalidResponse(); }
                catch (InvalidOperationException) { throw InvalidResponse(); }
                catch (FormatException) { throw InvalidResponse(); }
                catch (OverflowException) { throw InvalidResponse(); }
                if (envelope == null || !envelope.Code.HasValue) throw InvalidResponse();
                if (envelope.Code != 0) throw ApiFailure(envelope.Code.Value);
                if (envelope.Data == null || envelope.Data.Items == null) throw InvalidResponse();
                return envelope.Data;
            }
        }

        internal static async Task<string> DownloadAsync(Uri uri, string secret, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = "GET";
            request.ContentType = "application/json";
            request.Accept = "application/json";
            request.AllowAutoRedirect = false;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + secret;
            request.Headers["X-Request-Timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            using (token.Register(request.Abort))
            {
                try
                {
                    using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                    {
                        int status = (int)response.StatusCode;
                        if (status < 200 || status >= 300) throw ApiFailure(status);
                        if (response.ContentLength > MaximumBytes) throw InvalidResponse();
                        using (var input = response.GetResponseStream())
                        using (var output = new MemoryStream())
                        {
                            var buffer = new byte[8192];
                            int count;
                            while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                            {
                                if (output.Length + count > MaximumBytes) throw InvalidResponse();
                                output.Write(buffer, 0, count);
                            }
                            return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).TrimStart('\uFEFF');
                        }
                    }
                }
                catch (WebException error)
                {
                    using (var response = error.Response as HttpWebResponse)
                    {
                        token.ThrowIfCancellationRequested();
                        if (response != null) throw ApiFailure((int)response.StatusCode);
                        if (error.Status == WebExceptionStatus.Timeout) throw new TimeoutException("知乎连接超时，请稍后再试。");
                        throw new InvalidOperationException("暂时连不上知乎开放平台，请检查网络后再试。");
                    }
                }
                catch (IOException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("读取知乎回复时连接中断，请重试。");
                }
            }
        }

        private static InvalidOperationException InvalidResponse()
        {
            return new InvalidOperationException("知乎返回的数据格式异常，请稍后重试。");
        }

        private static InvalidOperationException ApiFailure(int code)
        {
            switch (code)
            {
                case 401: case 403: case 20001: return new ZhihuAuthorizationException();
                case 429: case 30001: return new ZhihuQuotaException("知乎请求过于频繁或今日额度已用完，请稍后再试。");
                case 30002: return new ZhihuQuotaException("知乎接口额度已用完，请到开放平台查看用量。");
                case 10001: case 400: return new ZhihuSourceUnavailableException("知乎暂时无法处理这次查询，请检查关键词或收藏夹后再试。");
                case 404: case 410: return new ZhihuSourceUnavailableException("知乎未找到这一项，请刷新列表并检查所选收藏夹。");
                default: return new InvalidOperationException("知乎开放平台暂时无法提供结果（" + code.ToString(CultureInfo.InvariantCulture) + "）。");
            }
        }

        private sealed class Envelope { public int? Code { get; set; } public Data Data { get; set; } }
        private sealed class Data { public List<Row> Items { get; set; } public Paging Paging { get; set; } }
        private sealed class Paging { public bool? IsEnd { get; set; } public string NextOffset { get; set; } }
        private sealed class NameRecord { public string Name { get; set; } }
        private sealed class Row
        {
            public string ContentType { get; set; }
            public string Fullname { get; set; }
            public string Headline { get; set; }
            public string UrlToken { get; set; }
            public bool? IsPublic { get; set; }
            public string Title { get; set; }
            public string Url { get; set; }
            public string Summary { get; set; }
            public NameRecord Author { get; set; }
            public string ContentText { get; set; }
            public string AuthorName { get; set; }
        }
    }
}
