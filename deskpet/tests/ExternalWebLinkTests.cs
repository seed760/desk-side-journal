using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal static class ExternalWebLinkTests
    {
        private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
        private static void Until(Func<bool> done, string why)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.Elapsed.TotalSeconds < 30) {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(15);
            }
            Check(done(), why);
        }

        [STAThread] internal static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "deskpet-manual-link-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(data);
            try {
                const string url = "https://example.org/read?q=one%26two#p2";
                var owner = new Window { Width = 270, Height = 100, ShowInTaskbar = false };
                var button = new Button { Content = "打开" };
                owner.Content = button;
                owner.Show();
                int launches = 0;
                ExternalWebLink.Bind(button, url, data, link => { Check(link == url, "Keep the query and fragment intact."); launches++; });
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(launches == 1 && owner.OwnedWindows.Count == 0, "The normal path requests the system browser only once.");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var page = owner.OwnedWindows.OfType<ExternalWebWindow>().Single();
                Check(launches == 1 && page.IsVisible && page.InitialAddress == url, "Retrying an unconfirmed handoff actually opens the link here.");
                CoreWebView2 live = null;
                int code = 503, received = 0;
                page.BrowserReady += core => {
                    live = core;
                    core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
                        var body = new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><title>Link destination</title><p id='result'>opened by the link</p>"));
                        e.Response = core.Environment.CreateWebResourceResponse(body, code, code == 200 ? "OK" : "Unavailable", "Content-Type: text/html; charset=utf-8");
                        if (e.ResourceContext == CoreWebView2WebResourceContext.Document) received++;
                    };
                };
                var layout = (DockPanel)page.Content;
                var status = layout.Children.OfType<TextBlock>().Single();
                var address = layout.Children.OfType<TextBox>().Single();
                Until(() => status.Text.Contains("503"), "A real navigation failure is visible, with the URL still available.");
                Check(address.Text == url && address.IsReadOnly, "The full failed address can be selected and copied.");
                code = 200;
                var retry = layout.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b => (string)b.Content == "重试");
                retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => live != null && status.Text.StartsWith("已打开 "), "Retry loaded a real document in the visible WebView.");
                var rendered = live.ExecuteScriptAsync("document.getElementById('result').textContent");
                Until(() => rendered.IsCompleted, "The visible renderer responded.");
                Check(rendered.Result == "\"opened by the link\"" && received >= 2 && live.Source == url, "Read the expected document, fragment and query after retry.");
                Check(!live.Settings.AreHostObjectsAllowed && !live.Settings.IsWebMessageEnabled &&
                    Directory.Exists(Path.Combine(data, "human-web")) && !Directory.Exists(Path.Combine(data, "public-web")) &&
                    !Directory.Exists(Path.Combine(data, "zhihu-web")), "The user's web page has its own profile and no model bridge.");
                var menu = ContextMenuService.GetContextMenu(button);
                menu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "在手记中打开")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(owner.OwnedWindows.Count == 1, "Repeated navigation reuses the visible fallback.");
                page.Close();
                ExternalWebLink.Open(owner, "file:///C:/not-a-web-page", data, delegate { throw new Exception("Launched a file"); });
                Check(owner.OwnedWindows.Count == 0, "Non-web schemes cannot reach either browser.");
                ExternalWebLink.Open(owner, "https://example.com/", data, delegate { throw new Win32Exception(1155); });
                Check(owner.OwnedWindows.OfType<ExternalWebWindow>().Single().InitialAddress == "https://example.com/",
                    "A rejected Windows handoff opens the exact URL immediately.");
                owner.Close();
                Console.WriteLine("External links passed: Windows failure, silent retry, real WebView 503/retry/content, URL integrity and isolated profile.");
                return 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally {
                app.Shutdown();
                // WebView2 can keep its temporary profile open for a short time after disposal.
                for (int i = 0; i < 30 && Directory.Exists(data); i++) {
                    try { Directory.Delete(data, true); } catch (IOException) { Thread.Sleep(100); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(100); }
                }
            }
        }
    }
}
