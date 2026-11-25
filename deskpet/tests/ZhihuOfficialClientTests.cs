using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal static class ZhihuOfficialClientTests
    {
        private const string Secret = "fixture-zhihu-secret";
        private const string Answer = "https://www.zhihu.com/question/12/answer/34?utm_source=test";
        private const string AnswerRow = "{\"Url\":\"" + Answer + "\",\"Title\":\"原题\",\"Summary\":\"内容 &amp; 摘要\",\"Author\":{\"Name\":\"作者\"}}";

        private static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception(reason);
        }

        private static string Page(string items, string paging)
        {
            return "{\"Code\":0,\"Data\":{\"Items\":[" + items + "]" + paging + "}}";
        }

        private static async Task Error(Func<Task> action, string message)
        {
            try { await action(); }
            catch (InvalidOperationException e)
            {
                Check(e.Message.Contains(message) && !e.Message.Contains(Secret), "Redacted, useful error for " + message);
                return;
            }
            throw new Exception("Expected failure for " + message);
        }

        private static async Task Run()
        {
            var requests = new List<Uri>();
            string response = null;
            var client = new ZhihuOfficialClient((uri, secret, ct) => {
                Check(uri.Scheme == "https" && uri.Host == "developer.zhihu.com" && secret == Secret &&
                    !uri.AbsoluteUri.Contains(secret), "secret used only for authorized host");
                requests.Add(uri);
                return Task.FromResult(response);
            });
            var token = CancellationToken.None;
            response = Page("{\"UrlToken\":9007199254740993,\"IsPublic\":true,\"Title\":\"数学\"}," +
                            "{\"UrlToken\":7,\"IsPublic\":false,\"Title\":\"私密\"}," +
                            "{\"UrlToken\":9007199254740993,\"IsPublic\":true,\"Title\":\"重复\"}", "");
            var folders = await client.ListFoldersAsync(Secret, token);
            Check(folders.Count == 1 && folders[0].Id == "9007199254740993" && folders[0].Title == "数学" &&
                requests.Last().PathAndQuery == "/api/v1/user/favlists?Limit=50", "public folders and Int64 identifiers");

            response = Page(AnswerRow + ",{\"Url\":\"https://www.zhihu.com/answer/34\",\"Title\":\"duplicate\"}," +
                "{\"Url\":\"https://www.zhihu.com/pin/55\",\"Summary\":\"想法正文\"}," +
                "{\"Url\":\"https://www.zhihu.com.evil.test/answer/3\",\"Title\":\"invalid\"}",
                ",\"Paging\":{\"IsEnd\":false,\"NextOffset\":\"00040\"}");
            var page = await client.GetFolderPageAsync(Secret, folders[0].Id, null, token);
            Check(page.Items.Count == 2 && page.Items[0].Url == Answer && page.Items[0].Author == "作者" &&
                page.Items[0].Summary == "内容 & 摘要" && page.Items[1].Title == "想法正文" && page.NextOffset == "00040" &&
                !page.IsEnd && requests.Last().PathAndQuery.Contains("FavlistUrlToken=9007199254740993&Offset=0&Limit=50"),
                "valid source, attribution, pin fallback, canonical dedup, next offset");
            response = Page("", ",\"Paging\":{\"IsEnd\":true}");
            var end = await client.GetFolderPageAsync(Secret, folders[0].Id, page.NextOffset, token);
            Check(end.IsEnd && end.Items.Count == 0 && end.NextOffset == null && requests.Last().Query.Contains("Offset=00040"),
                "cursor exact and end honored");
            foreach (string paging in new [] { "", ",\"Paging\":{\"IsEnd\":false,\"NextOffset\":0}",
                ",\"Paging\":{\"IsEnd\":false}", ",\"Paging\":{\"IsEnd\":false,\"NextOffset\":\"not-a-number\"}" })
            {
                response = Page(AnswerRow, paging);
                var clipped = await client.GetFolderPageAsync(Secret, folders[0].Id, "0", token);
                Check(clipped.Items.Count == 1 && !clipped.IsEnd && clipped.NextOffset == null, "incomplete paging preserves known rows");
            }
            response = Page(AnswerRow, "");
            Check((await client.RecentAsync(Secret, token)).Single().Url == Answer &&
                requests.Last().PathAndQuery == "/api/v1/user/collections?Limit=20", "recent snapshot");
            response = Page("{\"Url\":\"https://zhuanlan.zhihu.com/p/512?utm_medium=abc\",\"Title\":\"<em>考研</em>\"," +
                "\"ContentText\":\"开放平台摘要\",\"AuthorName\":\"作者乙\"}", "");
            var result = (await client.SearchAsync(Secret, "考研 & AB", token)).Single();
            Check(result.Title == "考研" && result.Summary == "开放平台摘要" && result.Author == "作者乙" &&
                requests.Last().AbsolutePath == "/api/v1/content/zhihu_search" &&
                requests.Last().AbsoluteUri.Contains(Uri.EscapeDataString("考研 & AB")), "site search and query encoding");

            const string questionUrl = "https://www.zhihu.com/question/12?utm_source=official";
            const string questionRow = "{\"Title\":\"真实问题\",\"Url\":\"" + questionUrl + "\"}";
            response = Page(questionRow + "," + AnswerRow, "");
            var recommended = (await client.RecommendedQuestionsAsync(Secret, token)).Single();
            Check(recommended.Url == questionUrl && recommended.Summary == "" &&
                requests.Last().PathAndQuery == "/api/v1/user/question_recommendations?Count=8", "Profile discovery sends no keyword");
            var answers = await client.AnswersForQuestionAsync(Secret, recommended, token);
            Check(answers.Single().Title == recommended.Title && answers[0].Summary == "内容 & 摘要" && answers[0].Url == Answer &&
                requests.Last().AbsolutePath == "/api/v1/content/question_answers" &&
                requests.Last().Query == "?QuestionUrl=" + Uri.EscapeDataString(questionUrl) + "&Offset=0&Limit=8",
                "Recommended question resolved to a real answer summary with its own original link");
            var hot = await client.HotListAsync(Secret, token);
            Check(hot.Count == 2 && hot[0].Url == questionUrl && hot[1].Summary == "内容 & 摘要" &&
                requests.Last().PathAndQuery == "/api/v1/content/hot_list?Limit=20", "Read official hot list and preserve provided summary");

            Check(ZhihuOfficialClient.PostKey("https://zhihu.com/answer/34/") == ZhihuOfficialClient.PostKey(Answer) &&
                  ZhihuOfficialClient.PostKey("https://www.zhihu.com/pin/34") != ZhihuOfficialClient.PostKey(Answer),
                  "content type and id define identity");
            foreach (string valid in new[]{ Answer, "https://www.zhihu.com/question/34", "https://www.zhihu.com/zvideo/84",
                    "https://www.zhihu.com/pin/12", "https://zhuanlan.zhihu.com/p/12?utm_source=test" })
                Check(ZhihuOfficialClient.IsPostUrl(valid), "valid post URL: " + valid);
            foreach (string invalid in new[]{ Answer + "\n", Answer + "\0", "file:///C:/a", "http://www.zhihu.com/answer/3",
                "https://link.zhihu.com/?target=x", "https://www.zhihu.com@bad.test/answer/3", "https://www.zhihu.com:2222/pin/4",
                "https://www.zhihu.com/redirect?to=x", "https://www.zhihu.com.evil/answer/3" })
                Check(!ZhihuOfficialClient.IsPostUrl(invalid), "invalid URL rejected");

            response = "{\"Code\":20001,\"Message\":\"" + Secret + "\"}";
            await Error(() => client.SearchAsync(Secret, "test", token), "认证");
            response = "{\"Code\":30002}";
            await Error(() => client.RecentAsync(Secret, token), "额度");
            response = "{\"Code\":30001}";
            await Error(() => client.RecentAsync(Secret, token), "频繁");
            foreach (string bad in new[] { "malformed", "{\"Code\":0}", "{\"Code\":0,\"Data\":{}}", "{\"Data\":{\"Items\":[]}}" })
            {
                response = bad;
                await Error(() => client.ListFoldersAsync(Secret, token), "数据格式");
            }
            int calls = requests.Count;
            await Error(() => client.ListFoldersAsync("", token), "连接 Access Secret");
            await Error(() => client.ListFoldersAsync("ab\r\nc", token), "格式");
            Check(calls == requests.Count, "missing or malformed credential sends no requests");
            var expired = new ZhihuOfficialClient((uri, secret, ct) => { throw new TaskCanceledException(); });
            try { await expired.RecentAsync(Secret, token); throw new Exception("Expected a timeout"); }
            catch (TimeoutException) { }
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                try { await client.ListFoldersAsync(Secret, cancelled.Token); throw new Exception("Expected caller cancellation"); }
                catch (OperationCanceledException) { }
                Check(calls == requests.Count, "cancelled request never sent");
            }
            await WireTest();
        }

        private static async Task WireTest()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var address = new Uri("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/wire");
                var wire = Task.Run(async delegate {
                    using (var peer = await listener.AcceptTcpClientAsync())
                    using (var stream = peer.GetStream())
                    using (var reader = new StreamReader(stream, Encoding.ASCII, false, 2048, true))
                    {
                        string first = await reader.ReadLineAsync();
                        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        string line;
                        while (!String.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                        {
                            int colon = line.IndexOf(':');
                            if (colon > 0) headers.Add(line.Substring(0, colon), line.Substring(colon + 1).Trim());
                        }
                        string response = Page("", "");
                        byte[] payload = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + response.Length +
                            "\r\nConnection: close\r\n\r\n" + response);
                        await stream.WriteAsync(payload, 0, payload.Length);
                        Check(first == "GET /wire HTTP/1.1" && headers["Authorization"] == "Bearer " + Secret &&
                            headers["Content-Type"] == "application/json" && !headers.ContainsKey("Cookie") &&
                            !headers.ContainsKey("X-OAuth-Token"), "official GET wire headers");
                        long stamp = Int64.Parse(headers["X-Request-Timestamp"], CultureInfo.InvariantCulture);
                        Check(Math.Abs(stamp - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < 30, "Unix seconds sent");
                    }
                });
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                    Check(await ZhihuOfficialClient.DownloadAsync(address, Secret, timeout.Token) == Page("", ""), "real wire body");
                await wire;
            }
            finally { listener.Stop(); }
        }

        public static void Main()
        {
            Run().GetAwaiter().GetResult();
            Console.WriteLine("Zhihu official API tests passed: wire headers, four read routes, pagination, attribution, safe links, timeout and errors.");
        }
    }
}
