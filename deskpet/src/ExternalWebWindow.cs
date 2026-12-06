using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZhihuPet
{
    // Only the person at the desktop controls this window. Keep its cookies separate from
    // the pet's public browsing tools and from the signed-in Zhihu reading window.
    internal sealed class ExternalWebWindow : Window
    {
        internal readonly string InitialAddress;
        private readonly string profile;
        private readonly WebView2 browser = new WebView2();
        private readonly TextBox address = Paper.Input();
        private readonly TextBlock status = Paper.Text("", 12, Paper.Soft);
        private readonly Button back;
        private bool starting, closed;
        internal event Action<CoreWebView2> BrowserReady;

        internal ExternalWebWindow(string directory, string url)
        {
            InitialAddress = url;
            profile = Path.Combine(directory, "human-web");
            Title = "手记网页 · " + new Uri(url).IdnHost;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(1040, area.Width * .94);
            Height = Math.Min(800, area.Height * .90);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var shell = new DockPanel { Background = Paper.White, LastChildFill = true };
            var tools = new WrapPanel { Margin = new Thickness(8, 6, 8, 0) };
            back = Paper.Button("后退", delegate { if (browser.CanGoBack) browser.GoBack(); });
            back.IsEnabled = false;
            tools.Children.Add(back);
            tools.Children.Add(Paper.Button("重试", async delegate { await LoadPage(); }));
            tools.Children.Add(Paper.Button("用系统浏览器打开", delegate {
                try { ExternalWebLink.OpenSystem(address.Text); status.Text = "已请求系统浏览器打开此页。"; }
                catch (Exception ex) {
                    if (!(ex is Win32Exception || ex is InvalidOperationException || ex is IOException ||
                        ex is UnauthorizedAccessException || ex is System.Security.SecurityException)) throw;
                    status.Text = "系统浏览器没有接收网址。可在此页继续，或复制网址。";
                }
            }));
            tools.Children.Add(Paper.Button("复制网址", delegate {
                try { Clipboard.SetText(address.Text); status.Text = "已复制网址。"; }
                catch (ExternalException) { address.Focus(); address.SelectAll(); status.Text = "剪贴板正忙，可以按 Ctrl+C 再复制。"; }
            }));
            foreach (Button b in tools.Children) b.Margin = new Thickness(0, 0, 5, 3);
            DockPanel.SetDock(tools, Dock.Top); shell.Children.Add(tools);
            address.Text = url; address.IsReadOnly = true;
            address.Margin = new Thickness(8, 2, 8, 6);
            System.Windows.Automation.AutomationProperties.SetName(address, "当前网页地址");
            DockPanel.SetDock(address, Dock.Top); shell.Children.Add(address);
            status.Margin = new Thickness(10, 5, 10, 5);
            DockPanel.SetDock(status, Dock.Bottom); shell.Children.Add(status);
            shell.Children.Add(browser); Content = shell;
            Loaded += async delegate { await LoadPage(); };
            Closed += delegate { closed = true; browser.Dispose(); };
        }

        private async Task LoadPage()
        {
            if (closed || starting) return;
            starting = true;
            try {
                if (browser.CoreWebView2 == null) {
                    status.Text = "正在打开手记网页…";
                    var environment = await CoreWebView2Environment.CreateAsync(null, profile, null);
                    if (closed) return;
                    await browser.EnsureCoreWebView2Async(environment);
                    if (closed) return;
                    var core = browser.CoreWebView2;
                    core.Settings.AreHostObjectsAllowed = false;
                    core.Settings.IsWebMessageEnabled = false;
                    core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) {
                        if (!PublicWebsiteAddress.Allowed(e.Uri)) { e.Cancel = true; return; }
                        address.Text = e.Uri;
                        status.Text = "正在载入 " + new Uri(e.Uri).IdnHost + "…";
                    };
                    core.SourceChanged += delegate {
                        if (PublicWebsiteAddress.Allowed(core.Source)) address.Text = core.Source;
                    };
                    core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e) {
                        if (closed) return;
                        if (e.IsSuccess && e.HttpStatusCode < 400) {
                            status.Text = "已打开 " + new Uri(address.Text).IdnHost;
                            Title = String.IsNullOrWhiteSpace(core.DocumentTitle) ? "手记网页" : core.DocumentTitle + " · 手记网页";
                        } else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) {
                            status.Text = "网页未载入（" + (e.HttpStatusCode >= 400 ? "HTTP " + e.HttpStatusCode : e.WebErrorStatus.ToString()) +
                                "）。可以重试或复制网址。";
                        }
                    };
                    core.HistoryChanged += delegate { back.IsEnabled = !closed && browser.CanGoBack; };
                    core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) {
                        // Let Edge keep opener relationships for sign-in popups after a user gesture.
                        if (!e.IsUserInitiated || !(e.Uri == "about:blank" || PublicWebsiteAddress.Allowed(e.Uri))) e.Handled = true;
                    };
                    var ready = BrowserReady;
                    if (ready != null) ready(core);
                }
                var current = browser.CoreWebView2;
                // Navigating to the same fragment can stay inside the failed document.
                if (current.Source == address.Text) current.Reload();
                else current.Navigate(address.Text);
            } catch (Exception ex) {
                if (closed) return;
                if (!(ex is WebView2RuntimeNotFoundException || ex is COMException || ex is IOException ||
                    ex is InvalidOperationException || ex is UnauthorizedAccessException || ex is DllNotFoundException ||
                    ex is BadImageFormatException || ex is ArgumentException || ex is NotSupportedException)) throw;
                status.Text = "手记网页未能启动。可复制上方网址，或检查 Microsoft Edge WebView2 后重试。";
            } finally { starting = false; }
        }
    }
}
