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
    internal sealed class WebSearchHit
    {
        public string Title { get; set; }
        public string Url { get; set; }
        public string Snippet { get; set; }
        public string ImageUrl { get; set; }
        public string ImageCredit { get; set; }
    }

    internal sealed class WebSearchClient
    {
        private const int MaxBytes = 1024 * 1024;
        private static readonly HttpClient PublicClient = CreateClient();
        private readonly ZhihuAccountService account;
        private readonly HttpClient http;

        internal WebSearchClient(ZhihuAccountService account = null) : this(account, PublicClient) { }
        internal WebSearchClient(ZhihuAccountService account, HttpClient http)
        { this.account = account; this.http = http; }

        internal string ProviderName(bool images)
        { return images ? "Wikimedia Commons 图库" : account != null && account.IsConnected ? "知乎全网搜索" : "Wiby 网页搜索"; }

        internal async Task<List<WebSearchHit>> SearchOpenverseAsync(string query,CancellationToken token)
        {
            var endpoint = "https://api.openverse.org/v1/images/?page_size=6&mature=false&q=" + Uri.EscapeDataString(QueryText(query));
            var response = Decode<OpenverseResults>(await GetPublicJson(endpoint,token).ConfigureAwait(false));
            if (response.results==null) throw new InvalidDataException("Openverse 没有返回图片列表。");
            var found=new List<WebSearchHit>();
            foreach (var row in response.results.Where(r=>r!=null && !r.mature)) {
                Guid id;
                if (!Guid.TryParseExact(row.id,"D",out id) || !ChatSource.IsPublicWebUrl(row.foreign_landing_url) ||
                    String.IsNullOrWhiteSpace(row.license) || String.IsNullOrWhiteSpace(row.title)) continue;
                if (found.Any(h=>h.Url==row.foreign_landing_url)) continue;
                var title=Plain(row.title,160);
                string attribution=Plain(row.attribution,480);
                if (attribution.Length==0) attribution=Plain((row.creator??"")+" · "+row.license+" "+row.license_version,280);
                found.Add(new WebSearchHit{Title=title,Snippet=title,Url=row.foreign_landing_url,
                    ImageUrl="https://api.openverse.org/v1/images/"+id.ToString("D")+"/thumb/",ImageCredit=attribution});
                if (found.Count==3) break;
            }
            return found;
        }

        private sealed class OpenverseResults { public List<OpenverseImage> results {get;set;} }
        private sealed class OpenverseImage
        {
            public string id {get;set;} public string title {get;set;} public string foreign_landing_url {get;set;}
            public string creator {get;set;} public string license {get;set;} public string license_version {get;set;}
            public string attribution {get;set;} public bool mature {get;set;}
        }

        internal static string QueryText(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > 180 || text.Any(Char.IsControl))
                throw new ArgumentException("请给我一个不超过 180 字的搜索词。");
            return text;
        }

        internal async Task<List<WebSearchHit>> SearchAsync(string query, bool images, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            query = QueryText(query);
            if (!images && account != null && account.IsConnected)
                return await account.GlobalSearchAsync(query,token).ConfigureAwait(false);

            string term = Uri.EscapeDataString(query);
            string endpoint = images
                ? "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&" +
                  "gsrnamespace=6&gsrlimit=8&prop=imageinfo&iiprop=url%7Cmime%7Cextmetadata&iiurlwidth=420&" +
                  "iiextmetadatafilter=Artist%7CLicenseShortName&gsrsearch=" + term
                : "https://wiby.me/json/?q=" + term;
            string body = await GetPublicJson(endpoint,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return images ? ReadImages(body) : ReadPages(body);
        }

        private static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate });
        }

        private async Task<string> GetPublicJson(string endpoint, CancellationToken token)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Get,endpoint)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                request.Headers.UserAgent.ParseAdd("ZhihuDeskPet/1.0 (desktop search)");
                request.Headers.Accept.ParseAdd("application/json");
                try {
                    using (var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false)) {
                        if ((int)response.StatusCode == 429) throw new IOException("搜索服务限流了，稍后可以再试。");
                        if (!response.IsSuccessStatusCode) throw new IOException("搜索服务返回 HTTP " + (int)response.StatusCode + "。");
                        if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("搜索结果超过可读取的大小。");
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var stop = timeout.Token.Register(input.Dispose))
                        using (var result = new MemoryStream()) {
                            var buffer = new byte[8192];
                            int n;
                            while ((n = await input.ReadAsync(buffer,0,buffer.Length,timeout.Token).ConfigureAwait(false)) > 0) {
                                if (result.Length + n > MaxBytes) throw new InvalidDataException("搜索结果超过可读取的大小。");
                                result.Write(buffer,0,n);
                            }
                            timeout.Token.ThrowIfCancellationRequested();
                            return Encoding.UTF8.GetString(result.GetBuffer(),0,(int)result.Length).TrimStart('\uFEFF');
                        }
                    }
                } catch (Exception ex) {
                    token.ThrowIfCancellationRequested();
                    if (timeout.IsCancellationRequested || ex is OperationCanceledException)
                        throw new IOException("搜索连接超时了。",ex);
                    if (ex is HttpRequestException || ex is WebException)
                        throw new IOException("暂时连不上搜索服务。",ex);
                    throw;
                }
            }
        }

        private static T Decode<T>(string json) where T : class
        {
            try {
                var value = new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 32 }.Deserialize<T>(json);
                if (value != null) return value;
            } catch (Exception ex) {
                if (!(ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)) throw;
            }
            throw new InvalidDataException("搜索服务返回了无法识别的数据。");
        }

        private static string Plain(string text, int length)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            text = WebUtility.HtmlDecode(Regex.Replace(text,@"</?[a-zA-Z][^<>]*>", " "));
            text = Regex.Replace(text,@"[\s\p{Cc}]+"," ").Trim();
            return text.Length <= length ? text : text.Substring(0,length-1) + "…";
        }

        internal static void AddPage(List<WebSearchHit> results, string title, string url, string snippet)
        {
            title = Plain(title,160);
            if (title.Length == 0 || !ChatSource.IsPublicWebUrl(url) || results.Count >= 6 ||
                results.Any(hit => String.Equals(hit.Url,url,StringComparison.Ordinal))) return;
            results.Add(new WebSearchHit { Title=title,Url=url,Snippet=Plain(snippet,1000) });
        }

        private sealed class WibyHit
        {
            public string URL { get; set; }
            public string Title { get; set; }
            public string Snippet { get; set; }
            public string Description { get; set; }
        }

        private static List<WebSearchHit> ReadPages(string raw)
        {
            var results = new List<WebSearchHit>();
            foreach (var row in Decode<List<WibyHit>>(raw))
                if (row != null) AddPage(results,row.Title,row.URL,String.IsNullOrWhiteSpace(row.Snippet) ? row.Description : row.Snippet);
            return results;
        }

        private sealed class CommonsResponse
        {
            public bool? batchcomplete { get; set; }
            public CommonsQuery query { get; set; }
            public object error { get; set; }
        }
        private sealed class CommonsQuery { public List<CommonsPage> pages { get; set; } }
        private sealed class CommonsPage
        {
            public string title { get; set; }
            public int index { get; set; }
            public List<CommonsImage> imageinfo { get; set; }
        }
        private sealed class CommonsImage
        {
            public string thumburl { get; set; }
            public string descriptionurl { get; set; }
            public string mime { get; set; }
            public CommonsMetadata extmetadata { get; set; }
        }
        private sealed class CommonsMetadata { public Field Artist { get; set; } public Field LicenseShortName { get; set; } }
        private sealed class Field { public string value { get; set; } }

        private static List<WebSearchHit> ReadImages(string raw)
        {
            var results = new List<WebSearchHit>();
            var envelope = Decode<CommonsResponse>(raw);
            if (envelope.error != null) throw new IOException("Wikimedia Commons 暂时未能处理找图请求。");
            if (envelope.query == null && envelope.batchcomplete == true) return results;
            if (envelope.query == null || envelope.query.pages == null) throw new InvalidDataException("图库没有返回可识别的结果列表。");
            foreach (var page in envelope.query.pages.Where(p=>p!=null).OrderBy(p=>p.index)) {
                var info = page.imageinfo == null ? null : page.imageinfo.FirstOrDefault();
                if (info == null || (info.mime != "image/png" && info.mime != "image/jpeg") ||
                    !ChatSource.IsThumbnail(info.thumburl) || !ChatSource.IsPublicWebUrl(info.descriptionurl)) continue;
                var source = new Uri(info.descriptionurl);
                if (source.Host != "commons.wikimedia.org" || !source.AbsolutePath.StartsWith("/wiki/File:",StringComparison.Ordinal)) continue;
                var meta = info.extmetadata;
                string author = meta == null || meta.Artist == null ? "" : Plain(meta.Artist.value,180);
                string license = meta == null || meta.LicenseShortName == null ? "" : Plain(meta.LicenseShortName.value,80);
                if (license.Length == 0) continue;
                string title = Plain(Regex.Replace(page.title ?? "",@"^File:",""),160);
                if (title.Length == 0 || results.Any(r=>r.Url==info.descriptionurl)) continue;
                results.Add(new WebSearchHit {Title=title,Url=info.descriptionurl,Snippet=title,ImageUrl=info.thumburl,
                    ImageCredit=String.IsNullOrEmpty(author) ? license : author + " · " + license});
                if (results.Count == 3) break;
            }
            return results;
        }
    }
}
