using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZhihuPet
{
    internal static class ZhihuBrowserTests
    {
        private static void Check(bool yes, string why) { if (!yes) throw new Exception(why); }
        private static void Until(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.ElapsedMilliseconds < 25000)
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(15);
            }
            Check(ready(), "The embedded browser did not render and extract the expected official page.");
        }

        private static IEnumerable<Button> Buttons(DependencyObject root)
        {
            if (root is Button) yield return (Button)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var b in Buttons(VisualTreeHelper.GetChild(root,i))) yield return b;
        }

        private static void Click(Window page, string name)
        {
            page.UpdateLayout();
            Buttons(page).Single(b => b.IsVisible && AutomationProperties.GetName(b) == name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void CheckLayout(ZhihuBrowserWindow window, CoreWebView2 core)
        {
            var root = (Grid)window.Content;
            var grid = ((DrawingBrush)root.Background).Transform as TranslateTransform;
            Check(grid != null && grid.HasAnimatedProperties == SystemParameters.ClientAreaAnimation, "Use the journal's moving grid and reduced motion preference.");
            var talk = Buttons(root).Single(b => AutomationProperties.GetName(b) == "和知乎娘聊聊这篇帖子");
            Check(!talk.IsEnabled && !Buttons(root).Any(b => Equals(b.Content, "在浏览器打开")), "The feed requires opening a post before discussing it.");
            var page = (WebView2)((Border)((Grid)root.Children[0]).Children[1]).Child;
            window.Width = Math.Min(window.Width,448); window.Height = Math.Min(window.Height,420); window.UpdateLayout();
            Until(() => page.ZoomFactor < .5);
            var measure = core.ExecuteScriptAsync("document.documentElement.scrollWidth - document.documentElement.clientWidth");
            Until(() => measure.IsCompleted);
            Check(Int32.Parse(measure.GetAwaiter().GetResult()) <= 1, "The fixed-width desktop feed fits the narrow viewport.");
            var lastNav = Buttons(root).Single(b => Equals(b.Content, "刷新"));
            Check(talk.TranslatePoint(new Point(),root).Y >= lastNav.TranslatePoint(new Point(0,lastNav.ActualHeight),root).Y &&
                Buttons(root).All(b => b.TranslatePoint(new Point(b.ActualWidth,0),root).X <= root.ActualWidth + 1),
                "Narrow browser wraps its actions and exposes every button.");
            window.Width = Math.Min(980,SystemParameters.WorkArea.Width - 20); window.UpdateLayout();
            var expectedZoom = Math.Min(1,page.ActualWidth / 1066);
            Until(() => page.ZoomFactor >= expectedZoom - .01);
            Check(root.ActualWidth < 560 || talk.TranslatePoint(new Point(),root).Y == lastNav.TranslatePoint(new Point(),root).Y,
                "Wide window puts discussion and navigation in one row.");
            window.WindowState = WindowState.Minimized;
            Check(!grid.HasAnimatedProperties, "Grid suspends on minimize.");
            window.WindowState = WindowState.Normal;
        }

        private static void CheckReflowingPage(ZhihuBrowserWindow window, CoreWebView2 core)
        {
            var page = (WebView2)((Border)((Grid)((Grid)window.Content).Children[0]).Children[1]).Child;
            window.Width = 460; window.Height = 390; window.UpdateLayout();
            var elapsed = Stopwatch.StartNew();
            Until(() => elapsed.ElapsedMilliseconds >= 400);
            var ready = core.ExecuteScriptAsync("document.documentElement.scrollWidth - document.documentElement.clientWidth");
            Until(() => ready.IsCompleted);
            Check(ready.Result == "0" && Math.Abs(page.ZoomFactor - 1) < .01,
                "A responsive page preserves normal type at the same narrow size.");
            string preview = Environment.GetEnvironmentVariable("ZHIHU_BROWSER_LAYOUT_PREVIEW");
            if (String.IsNullOrWhiteSpace(preview)) return;
            var shell = (FrameworkElement)window.Content;
            var capture = new RenderTargetBitmap((int)Math.Ceiling(shell.ActualWidth),
                (int)Math.Ceiling(shell.ActualHeight),96,96,PixelFormats.Pbgra32);
            capture.Render(shell);
            // The native WebView has its own compositor; layer its capture at the actual WPF content bounds.
            using (var stream = new MemoryStream())
            {
                var shot = core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
                Until(() => shot.IsCompleted); shot.GetAwaiter().GetResult(); stream.Position = 0;
                var web = BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                var overlay = new DrawingVisual();
                using (var dc = overlay.RenderOpen())
                    dc.DrawImage(web,new Rect(page.TranslatePoint(new Point(),shell),page.RenderSize));
                capture.Render(overlay);
            }
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(capture));
            using (var file = File.Create(preview)) png.Save(file);
        }

        private static void LetterLinks(string data, Application app)
        {
            var account = new ZhihuAccountService(data,new ZhihuOfficialClient((uri,key,ct) =>
                Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            account.ConnectAsync("browser-fixture",CancellationToken.None).GetAwaiter().GetResult();
            var service = new CompanionService("桌宠",data,account);
            var post = new ZhihuPost { Title = "六年编程路的回顾", Url = "https://zhuanlan.zhihu.com/p/42" };
            Check(service.DeliverLetter(service.GetReadingPersona(),account.ReadingScope,post,"我读了两遍。\n这句话很像你。",
                ZhihuOfficialClient.PostKey(post.Url),DateTime.UtcNow) == LetterDelivery.Added,"Prepare a linked letter.");
            var panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            string source = "打开知乎原帖：" + post.Title;
            try
            {
                panel.Show(); panel.Navigate("chat"); Click(panel,"一起看知乎");
                var browser = app.Windows.OfType<ZhihuBrowserWindow>().Single();
                browser.Opacity = 0; browser.ShowInTaskbar = false;
                int postVisits = 0;
                string lastPage = null;
                browser.BrowserReady += core => {
                    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
                        string html = "<html><title>阅读原帖</title><p>固定的离线页面</p></html>";
                        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                            200,"OK","Content-Type: text/html; charset=utf-8");
                    };
                    core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e) {
                        if (!e.IsSuccess) return;
                        lastPage = core.Source;
                        if (lastPage == post.Url) postVisits++;
                    };
                };
                Until(() => lastPage == ZhihuBrowserWindow.HomeUrl);
                Click(panel, source); Until(() => lastPage == post.Url);
                var discuss = Buttons(browser).Single(b => AutomationProperties.GetName(b) == "和知乎娘聊聊这篇帖子");
                Check(discuss.IsEnabled, "Discussion is available on a loaded article.");
                browser.WindowState = WindowState.Minimized;
                Click(panel, "一起看知乎");
                Check(lastPage == post.Url && postVisits == 1 && browser.WindowState == WindowState.Normal,
                    "Together resumes the article and restores the existing window.");
                browser.Navigate(ZhihuBrowserWindow.HomeUrl); Until(() => lastPage == ZhihuBrowserWindow.HomeUrl);
                browser.WindowState = WindowState.Minimized;
                panel.OpenMiniChat(new Rect(0,0,800,600),new Rect(32,240,170,230));
                var mini = app.Windows.Cast<Window>().Single(w => w != panel && w != browser);
                Click(mini,source); Until(() => lastPage == post.Url);
                Check(postVisits == 2 && browser.WindowState == WindowState.Normal &&
                    app.Windows.OfType<ZhihuBrowserWindow>().Single() == browser,"Compact chat restores the same browser and opens the article.");
                panel.ShowJournal(new Rect(0,0,1000,780),new Point(10,10),true,delegate { panel.Navigate("chat"); });
                Buttons(panel).First(b=>AutomationProperties.GetName(b)=="打开她的世界").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var world=panel.OwnedWindows.OfType<DiaryWorldWindow>().Single();
                Click(world,"查找日记");
                var note=service.GetDiaryLibrary(service.ActivePersona.Id).Pages.Single(p=>p.NotebookSource!=null && p.NotebookSource.Url==post.Url);
                Click(world,"翻开日记 · "+note.Title);
                browser.Navigate(ZhihuBrowserWindow.HomeUrl); Until(() => lastPage == ZhihuBrowserWindow.HomeUrl);
                Click(world,"打开原帖 ↗"); Until(() => lastPage == post.Url);
                Check(postVisits == 3, "A letter's memory star also reopens its exact saved article.");
            }
            finally { panel.ShutdownPanel(); }
        }

        private static void BrowserCall(CoreWebView2 core, string method, object args)
        {
            var call = core.CallDevToolsProtocolMethodAsync(method, new JavaScriptSerializer().Serialize(args));
            Until(() => call.IsCompleted);
            call.GetAwaiter().GetResult();
        }

        private static void ClickPageLink(CoreWebView2 core, string url, bool newTab)
        {
            string href = new JavaScriptSerializer().Serialize(url);
            BrowserCall(core, "Runtime.evaluate", new {expression =
                "(() => {document.body.innerHTML='<a id=link>外站</a>'; const a=document.getElementById('link');" +
                "a.style.cssText='position:fixed;top:0;left:0;width:120px;height:60px';a.href=" + href +
                ";a.target='" + (newTab ? "_blank" : "_self") + "';})()", userGesture=false});
            foreach (string phase in new[] {"mousePressed", "mouseReleased"})
                BrowserCall(core,"Input.dispatchMouseEvent",new { type=phase, x=15, y=15, button="left", clickCount=1 });
        }

        private static void CheckOutboundNavigation(CoreWebView2 core, List<string> opened)
        {
            const string article = "https://example.org/article?q=a%2Bb&chapter=1#sources";
            string wrapped = "https://link.zhihu.com/?target=" + Uri.EscapeDataString(article);
            Check(ZhihuOutboundLink.Destination(wrapped)==article && ZhihuOutboundLink.Destination(article)==article &&
                ZhihuOutboundLink.Destination("https://link.zhihu.com/?target=file%3A%2F%2F%2FC%3A%2Fnotes.html")==null &&
                ZhihuOutboundLink.Destination(wrapped+"&target="+Uri.EscapeDataString(article))==null &&
                ZhihuOutboundLink.Destination("https://link.zhihu.com/?target=http%3A%2F%2Flocalhost%2F")==null,
                "The official wrapper is decoded once and local or ambiguous destinations never open.");
            bool scriptCancelled=false;
            core.NavigationStarting+=(s,e)=>{ if (e.Uri=="https://example.org/automatic") scriptCancelled=e.Cancel; };
            BrowserCall(core,"Runtime.evaluate",new {expression="setTimeout(()=>{location.href='https://example.org/automatic'},100)",userGesture=false});
            Until(()=>scriptCancelled);
            Check(opened.Count==0,"A script tried to open an external browser: "+String.Join(", ",opened));
            Until(()=>core.Source==ZhihuBrowserWindow.HomeUrl);
            ClickPageLink(core,article,false);
            Until(()=>opened.Count==1);
            ClickPageLink(core,wrapped,true);
            Until(()=>opened.Count==2);
            ClickPageLink(core,wrapped,false);
            Until(()=>opened.Count==3);
            Check(opened.All(url=>url==article) && core.Source==ZhihuBrowserWindow.HomeUrl,
                "Trusted same-window and new-tab links reach the exact public page while the original Zhihu page stays put.");
        }

        [STAThread]
        internal static int Main()
        {
            var data = Path.Combine(Path.GetTempPath(), "ZhihuPet-web-test-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ZhihuBrowserWindow window = null;
            try
            {
                Check(!ZhihuBrowserWindow.Allowed("https://zhihu.com.example.org/hot") &&
                    !ZhihuBrowserWindow.IsHotPage("https://www.zhihu.com/signin?next=/hot") &&
                    !ZhihuBrowserWindow.Allowed("file:///C:/test.html"), "Reject non-Zhihu hosts, redirects and local files.");
                foreach (var work in new[] { new Rect(0,0,640,432), new Rect(-1680,120,1680,900), new Rect(1920,-160,2560,1400) })
                {
                    var initial = ZhihuBrowserWindow.InitialBounds(work);
                    Check(work.Contains(initial) && Math.Abs((initial.Left + initial.Width/2) - (work.Left + work.Width/2)) < 1,
                        "Browser initially fits even small or secondary monitor work areas.");
                }
                try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
                catch (WebView2RuntimeNotFoundException) { Console.WriteLine("Browser host policy passed; Edge runtime unavailable for rendering."); return 0; }
                var hot = new List<ZhihuKnowledgeCard>();
                var home = new List<ZhihuKnowledgeCard>();
                var opened = new List<string>();
                window = new ZhihuBrowserWindow(data, ZhihuBrowserWindow.HotUrl, list => hot = list, list => home = list, opened.Add)
                    { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                CoreWebView2 renderer = null;
                window.BrowserReady += core => {
                    renderer = core;
                    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
                        bool isHot = ZhihuBrowserWindow.IsHotPage(e.Request.Uri);
                        string style = isHot ? "body{min-width:1032px}" : "body{font:15px 'Microsoft YaHei',sans-serif;color:#28465f;background:#fff}article{padding:14px}h2{font-size:19px}p{line-height:1.8}a{color:#2463a2}";
                        string html = "<!doctype html><html><meta charset='utf-8'><style>" + style + "</style><article><h2><a href='/question/" + (isHot ? "71" : "72") +
                            "'>夜里的星光从哪里来？</a></h2><p>星光来自恒星本身，穿过很远的距离才抵达地球。</p></article>" +
                            "<article hidden><a href='https://example.org/question/9'>外部链接</a></article></html>";
                        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                            200,"OK","Content-Type: text/html; charset=utf-8");
                    };
                };
                window.Show(); Until(() => hot.Count > 0);
                Check(hot.Count == 1 && hot[0].Url == "https://www.zhihu.com/question/71" && hot[0].Text.Contains("恒星"), "Extract the hot topic and its own excerpt.");
                CheckLayout(window,renderer);
                window.Navigate(ZhihuBrowserWindow.HomeUrl); Until(() => home.Count > 0);
                Check(home.Single().Url == "https://www.zhihu.com/question/72" && hot.Count == 1, "Homepage recommendations stay separate from public hot cards.");
                CheckReflowingPage(window,renderer);
                CheckOutboundNavigation(renderer,opened);
                window.Close(); window = null;
                LetterLinks(Path.Combine(data,"letter"),app);
                Console.WriteLine("Embedded Edge opened clicked external links, kept script redirects inside the reader policy, and rendered original Zhihu articles from journal, compact chat and memory."); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                if (window != null) window.Close(); app.Shutdown();
                for (int tries = 0; Directory.Exists(data) && tries < 50; tries++)
                {
                    try { Directory.Delete(data,true); }
                    catch (IOException) { Thread.Sleep(100); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(100); }
                }
            }
        }
    }
}
