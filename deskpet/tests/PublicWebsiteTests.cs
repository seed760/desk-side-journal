using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal static class PublicWebsiteTests
    {
        private const string Start = "https://reader.example.org/start";
        private const string Next = "https://reader.example.org/second";
        private const string Image = "https://pictures.example.net/art.svg";
        private const string PrivateHost = "https://private.example.org/book";
        private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }

        private static async Task Rejected(Func<Task> read, string message)
        {
            try { await read(); } catch (InvalidOperationException) { return; }
            throw new Exception(message);
        }

        private static async Task Exercise(string root)
        {
            int confirmations = 0;
            var range = IPAddress.Parse("198.18.1.95");
            var router = new PublicWebsiteResolver(host => {
                if (host == "split.example.org") return Task.FromResult(new[] { range, IPAddress.Parse("93.184.215.14") });
                if (host == "private.example.org") return Task.FromResult(new[] { IPAddress.Parse("192.168.1.10") });
                if (host == "missing.example.org") return Task.FromResult(new IPAddress[0]);
                return Task.FromResult(new[] { range });
            }, uri => uri.AbsolutePath == "/proxy", host => {
                confirmations++;
                return Task.FromResult(host == "reader.example.org");
            });
            Check(await router.Allows("https://reader.example.org/proxy") && confirmations == 0,
                "DNS mapping for a named website follows its configured Windows proxy, without an external query");
            Check(!await router.Allows("http://198.18.1.95/proxy") && !await router.Allows("https://private.example.org/proxy") &&
                !await router.Allows("https://split.example.org/proxy") && !await router.Allows("https://missing.example.org/proxy") &&
                confirmations == 0, "Literals, mixed, missing and private answers cannot use the proxy exception");
            Check(await router.Allows("https://reader.example.org/direct") && await router.Allows("https://reader.example.org/again") &&
                !await router.Allows("https://unconfirmed.example.org/direct") && confirmations == 2,
                "A direct route with synthetic DNS needs independent public proof, shared once per hostname");
            foreach (string invalid in new[] { "file:///C:/Windows/", "http://localhost/", "http://service.lan/",
                "http://2130706433/", "http://[::ffff:127.0.0.1]/", "http://[fd00::42]/", "http://100.64.0.1/",
                "https://no:credentials@reader.example.org/", "https://[2001:db8::1]/" })
                Check(!PublicWebsiteSession.AllowedAddress(invalid), "Unsafe address " + invalid);
            Check(PublicWebsiteSession.AllowedAddress("http://xn--fsqu00a.com/") && PublicWebsiteSession.AllowedAddress("https://reader.example.org/"),
                "Public HTTP, HTTPS and internationalized domains are accepted");
            var documents = new List<string>();
            var dns = new HashSet<string>();
            CoreWebView2 live = null;
            Action<CoreWebView2> respond = core => {
                live = core;
                Check(core.Profile.IsInPrivateModeEnabled && core.Profile.ProfileName == "DeskpetGuest", "Browser is using the isolated private guest");
                core.WebResourceRequested += (s,e) => {
                    string url = e.Request.Uri, html, mime = "text/html; charset=utf-8";
                    int status = 200;
                    if (e.ResourceContext == CoreWebView2WebResourceContext.Document) documents.Add(url);
                    if (url == Start) html = "<html><title>索引</title><body><article>第一页</article><article>第二项也可读</article><nav>" +
                        String.Join("", Enumerable.Range(1,26).Select(i => "<a href='/item"+i+"'>项目"+i+"</a>")) +
                        "</nav><footer><a href='/second'>下一页</a></footer>" +
                        "<a hidden href='https://other.example.org/hidden'>不可见</a><a href='file:///C:/secret'>本机文件</a></body></html>";
                    else if (url == Next) html = "<html><title>详情</title><body><main><p>第二页的准确答案是栀子花。</p>" +
                        "<p hidden>不应显示的夹具</p><img alt='花签的实图' width='80' height='48' src='" + Image + "'>" +
                        new string('甲', 3200) + "<p>末段确实存在</p></main></body></html>";
                    else if (url == PrivateHost) html = "内网机密";
                    else if (url == Image) {
                        html = "<svg xmlns='http://www.w3.org/2000/svg' width='80' height='48'><rect width='80' height='48' fill='#00dd00'/></svg>";
                        mime = "image/svg+xml";
                    } else if (url.EndsWith("redirect")) {
                        e.Response = core.Environment.CreateWebResourceResponse(null, 302, "Found", "Location: " + PrivateHost);
                        return;
                    } else { status = 404; html = "404 body must not be an observation"; }
                    e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                        status, status == 200 ? "OK" : "Not Found", "Content-Type: " + mime);
                };
            };
            using (var tab = new PublicWebsiteSession(root, host => {
                dns.Add(host);
                return Task.FromResult(host == "reader.example.org" || host == "pictures.example.net");
            }, respond)) {
                var token = CancellationToken.None;
                var intro = await tab.ReadAsync(Start, 1, token);
                Check(intro.Url == Start && intro.Title == "索引" && intro.Text.Contains("第二项也可读") && intro.Links.Count == 20 &&
                    intro.Links[0].Url == Next && intro.More, "Pagination remains visible before 26 navigation links even outside main");
                var rest = await tab.ReadAsync(Start, 2, token);
                Check(rest.Links.Count == 7 && !rest.More && rest.Links.All(l => l.Url.StartsWith("https://reader.example.org/item")),
                    "Long link lists retain all normal links and skip hidden/local links");
                var detail = await tab.ReadAsync(intro.Links[0].Url, 1, token);
                Check(detail.Text.Contains("栀子花") && !detail.Text.Contains("不应显示") && detail.More && detail.Images.Count == 1 &&
                    detail.Images[0].Url == Next && detail.Images[0].ThumbnailUrl == Image, "Only second page has the answer and source image");
                var tail = await tab.ReadAsync(detail.Url, 2, token);
                Check(tail.Text.Contains("末段确实存在") && !tail.More && documents.Count(u => u == Next) == 1,
                    "Long document continuation uses the same loaded tab");
                var attachment = await tab.FetchImageAsync(detail.Images[0], token);
                using (var stream = new MemoryStream(attachment.Bytes)) {
                    var pixels = new FormatConvertedBitmap(BitmapFrame.Create(stream), PixelFormats.Bgra32, null, 0);
                    var center = new byte[4];
                    pixels.CopyPixels(new Int32Rect(pixels.PixelWidth / 2, pixels.PixelHeight / 2, 1, 1), center, 4, 0);
                    Check(pixels.PixelWidth == 80 && pixels.PixelHeight == 48 && center[1] > 180 && center[2] < 25,
                        "Actual cross-origin SVG rendering produced the green attachment");
                }
                await Rejected(() => tab.FetchImageAsync(new ChatSource { Url=Next, ThumbnailUrl=Image+"/guessed" }, token), "Accepted a guessed image");
                await Rejected(() => tab.ReadAsync(PrivateHost, 1, token), "Accepted a private DNS answer");
                await Rejected(() => tab.ReadAsync("https://reader.example.org/redirect", 1, token), "Redirect reached a non-public resource");
                await Rejected(() => tab.ReadAsync("https://reader.example.org/missing", 1, token), "HTTP 404 returned success");
                Check(dns.Contains("private.example.org") && documents.Contains(Start) && documents.Contains(Next), "The guest followed hyperlinks and checked destinations");
                Check(live != null && !Directory.Exists(Path.Combine(root, "zhihu-web")), "Public navigation did not create a signed-in Zhihu profile");
            }
        }

        [STAThread]
        internal static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string root = Path.Combine(Path.GetTempPath(), "PublicWebsiteTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                var task = app.Dispatcher.InvokeAsync(() => Exercise(root)).Task.Unwrap();
                var wait = Stopwatch.StartNew();
                while (!task.IsCompleted && wait.Elapsed < TimeSpan.FromSeconds(65)) {
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {})); Thread.Sleep(10);
                }
                Check(task.IsCompleted, "Public WebView2 test timed out");
                task.GetAwaiter().GetResult();
                Console.WriteLine("Public browser passed: guest session, link navigation, continued article, rendered cross-origin attachment and read failures.");
                return 0;
            } catch (Exception e) {
                for (; e != null; e = e.InnerException) Console.Error.WriteLine(e.GetType().Name + " " + e.Message + Environment.NewLine + e.StackTrace);
                return 1;
            }
            finally {
                app.Shutdown();
                for (int i=0; i<8; i++) {
                    try { Directory.Delete(root, true); break; }
                    catch (IOException) { Thread.Sleep(150); } catch (UnauthorizedAccessException) { Thread.Sleep(150); }
                }
            }
        }
    }
}
