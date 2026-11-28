using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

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
                panel.Show(); panel.Navigate("chat"); Click(panel,source);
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
                Until(() => lastPage == post.Url);
                browser.Navigate(ZhihuBrowserWindow.HomeUrl); Until(() => lastPage == ZhihuBrowserWindow.HomeUrl);
                browser.WindowState = WindowState.Minimized;
                panel.OpenMiniChat(new Rect(0,0,800,600),new Rect(32,240,170,230));
                var mini = app.Windows.Cast<Window>().Single(w => w != panel && w != browser);
                Click(mini,source); Until(() => lastPage == post.Url);
                Check(postVisits == 2 && browser.WindowState == WindowState.Normal &&
                    app.Windows.OfType<ZhihuBrowserWindow>().Single() == browser,"Compact chat restores the same browser and opens the article.");
                panel.OpenSettingsPart("memory"); panel.Show(); panel.UpdateLayout();
                var star = Buttons(panel).Single(b => AutomationProperties.GetName(b).StartsWith("星点 · 知乎娘来信"));
                star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                browser.Navigate(ZhihuBrowserWindow.HomeUrl); Until(() => lastPage == ZhihuBrowserWindow.HomeUrl);
                Click(panel,"打开原帖 ↗"); Until(() => lastPage == post.Url);
                Check(postVisits == 3, "A letter's memory star also reopens its exact saved article.");
            }
            finally { panel.ShutdownPanel(); }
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
                try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
                catch (WebView2RuntimeNotFoundException) { Console.WriteLine("Browser host policy passed; Edge runtime unavailable for rendering."); return 0; }
                var hot = new List<ZhihuKnowledgeCard>();
                var home = new List<ZhihuKnowledgeCard>();
                window = new ZhihuBrowserWindow(data, ZhihuBrowserWindow.HotUrl, list => hot = list, list => home = list)
                    { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                window.BrowserReady += core => {
                    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
                        bool isHot = ZhihuBrowserWindow.IsHotPage(e.Request.Uri);
                        string html = "<html><meta charset='utf-8'><article><h2><a href='/question/" + (isHot ? "71" : "72") +
                            "'>夜里的星光从哪里来？</a></h2><p>星光来自恒星本身，穿过很远的距离才抵达地球。</p></article>" +
                            "<article><a href='https://example.org/question/9'>并非知乎原帖</a></article></html>";
                        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                            200,"OK","Content-Type: text/html; charset=utf-8");
                    };
                };
                window.Show(); Until(() => hot.Count > 0);
                Check(hot.Count == 1 && hot[0].Url == "https://www.zhihu.com/question/71" && hot[0].Text.Contains("恒星"), "Extract the hot topic and its own excerpt.");
                window.Navigate(ZhihuBrowserWindow.HomeUrl); Until(() => home.Count > 0);
                Check(home.Single().Url == "https://www.zhihu.com/question/72" && hot.Count == 1, "Homepage recommendations stay separate from public hot cards.");
                window.Close(); window = null;
                LetterLinks(Path.Combine(data,"letter"),app);
                Console.WriteLine("Embedded Edge rendered the hot list, home feed and a delivered letter's original article from journal, compact chat and memory."); return 0;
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
