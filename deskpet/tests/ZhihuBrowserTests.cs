using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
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
                Console.WriteLine("Embedded Edge rendered fixtures for the real Zhihu hot and home origins and extracted distinct sources."); return 0;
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
