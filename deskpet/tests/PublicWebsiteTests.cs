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
        private const string Gallery = "https://reader.example.org/gallery";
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
            bool searched = false;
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
                    else if (url == Gallery) html = @"<html><title>画册</title><body>
                        <label for='q'>找插画</label><input id='q' type='search'>
                        <input type='password' aria-label='私密密码'>
                        <button id='choice' role='tab'>手绘</button><div id='out'></div>
                        <script>
                        const field = document.getElementById('q'), out = document.getElementById('out');
                        document.getElementById('choice').onclick = () => {out.textContent='手绘已选';};
                        field.oninput = e => { if(e.isTrusted) out.textContent='正在筛选 '+field.value; };
                        field.onkeydown = async e => {
                            if (e.key !== 'Enter') return;
                            const result = await fetch('/gallery/search',{method:'POST',body:field.value});
                            if (!result.ok) return;
                            const caption = await result.text();
                            setTimeout(() => {
                                history.pushState({},'', '/gallery/results');
                                out.replaceChildren(); const img = new Image(80,48); img.alt=caption;
                                img.src='" + Image + @"'; out.append(img);
                            },180);
                        };
                        </script></body></html>";
                    else if (url == Gallery+"/search" && e.Request.Method == "POST") {
                        using (var body = new StreamReader(e.Request.Content, Encoding.UTF8))
                            searched = body.ReadToEnd() == "Claude娘";
                        html = searched ? "图库里的手绘图" : "错误关键词"; mime = "text/plain; charset=utf-8";
                    }
                    else if (url == Gallery+"/long") html = @"<!doctype html><title>长画卷</title>
                        <div style='height:800px'><button>顶部按钮</button></div>
                        <section style='height:900px'><button>下方按钮</button><aside></aside></section>
                        <script>onscroll=()=>{ if(scrollY>300 && !document.images.length) {
                            const img = new Image(80,48); img.alt='滚动后加载'; img.src='" + Image + @"';
                            document.querySelector('aside').append(img); } };</script>";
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
                var gallery = await tab.ReadAsync(Gallery, 1, token);
                var category = gallery.Controls.Single(c => c.Role == "tab" && c.Name == "手绘");
                Check(gallery.Controls.All(c => c.Name != "私密密码"), "A password field was presented as a search input");
                var chosen = await tab.InteractAsync("click", category.Id, null, token);
                Check(chosen.Text.Contains("手绘已选"), "A model-chosen category activated on the real page");
                await Rejected(() => tab.InteractAsync("click",category.Id,null,token), "Reused an obsolete handle");
                var filled = await tab.InteractAsync("fill", chosen.Controls.Single(c=>c.Role=="searchbox").Id, "Claude娘", token);
                Check(filled.Text.Contains("正在筛选 Claude娘"), "The actual site received a trusted text input event");
                var result = await tab.InteractAsync("submit",filled.Controls.Single(c=>c.Role=="searchbox").Id,null,token);
                Check(searched && result.Url == Gallery+"/results" && result.Images.Single().Title == "图库里的手绘图",
                    "A submitted site search used its native POST and exposed the asynchronous SPA results");
                var current = await tab.InteractAsync("observe",null,null,token);
                var picture = await tab.FetchImageAsync(current.Images.Single(),token);
                Check(picture.Bytes.Length > 0 && !documents.Contains(Gallery+"/results"),
                    "The selected image is fetched from the live SPA without reloading it");
                var back = await tab.InteractAsync("back",null,null,token);
                Check(back.Url == Gallery, "Model can return to the preceding page");
                var longGallery = await tab.ReadAsync(Gallery+"/long",1,token);
                Check(longGallery.Images.Count == 0, "Lazy picture starts unloaded");
                var below = await tab.InteractAsync("scroll","down",null,token);
                Check(below.Controls.Any(c=>c.Name=="下方按钮") && below.Controls.All(c=>c.Name!="顶部按钮") &&
                    below.Images.Single().Title=="滚动后加载" && !below.Text.Contains("顶部按钮"),
                    "Scrolling returns visible controls, nearby text and lazy-loaded pictures from the new viewport");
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
                Console.WriteLine("Public browser passed: guest tab, real controls, POST site search, live SPA image, navigation and read failures.");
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
