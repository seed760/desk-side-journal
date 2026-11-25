using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZhihuPet
{
    internal sealed class ZhihuBrowserWindow : Window
    {
        internal const string HotUrl = "https://www.zhihu.com/hot";
        internal const string HomeUrl = "https://www.zhihu.com/";
        private readonly WebView2 view = new WebView2();
        private readonly TextBlock status = Paper.Text("", 12, Paper.Soft);
        private readonly DispatcherTimer scan = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly Action<List<ZhihuKnowledgeCard>> acceptHot, acceptHome;
        private string destination;
        private int remaining, generation;
        private bool closed, inspecting;
        private readonly string profileFolder;

        internal ZhihuBrowserWindow(string data, string address, Action<List<ZhihuKnowledgeCard>> accept,
            Action<List<ZhihuKnowledgeCard>> recommend)
        {
            acceptHot = accept;
            acceptHome = recommend;
            profileFolder = Path.Combine(data, "zhihu-web");
            destination = Allowed(address) ? address : HotUrl;
            Title = "知乎 · 看山的书桌";
            Width = Math.Min(920, SystemParameters.WorkArea.Width);
            Height = Math.Min(680, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Paper.Canvas;
            var layout = new DockPanel();
            var bar = new WrapPanel { Margin = new Thickness(10, 5, 10, 5) };
            bar.Children.Add(Paper.Button("热榜", delegate { Navigate(HotUrl); }));
            bar.Children.Add(Paper.Button("首页推荐", delegate { Navigate(HomeUrl); }));
            bar.Children.Add(Paper.Button("后退", delegate { if (view.CoreWebView2 != null && view.CanGoBack) view.GoBack(); }));
            bar.Children.Add(Paper.Button("刷新", delegate { if (view.CoreWebView2 != null) view.Reload(); }));
            bar.Children.Add(Paper.Button("在浏览器打开", OpenExternal));
            DockPanel.SetDock(bar, Dock.Top); layout.Children.Add(bar);
            status.Margin = new Thickness(12, 3, 10, 6);
            DockPanel.SetDock(status, Dock.Bottom); layout.Children.Add(status);
            layout.Children.Add(view); Content = layout;
            scan.Tick += async delegate { await InspectHotPage(); };
            Loaded += async delegate { await StartAsync(); };
            Closed += delegate { closed = true; generation++; scan.Stop(); view.Dispose(); };
        }

        internal static bool Allowed(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
                uri.UserInfo.Length == 0 && (uri.Host == "zhihu.com" || uri.Host.EndsWith(".zhihu.com", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsHotPage(string address)
        {
            if (!Allowed(address)) return false;
            var u = new Uri(address);
            return (u.Host == "www.zhihu.com" || u.Host == "zhihu.com") && u.AbsolutePath.TrimEnd('/') == "/hot";
        }

        private static bool IsHomePage(string address)
        {
            if (!Allowed(address)) return false;
            var u = new Uri(address);
            return (u.Host == "www.zhihu.com" || u.Host == "zhihu.com") && u.AbsolutePath == "/";
        }

        internal void Navigate(string address)
        {
            if (closed || !Allowed(address)) return;
            destination = address;
            if (view.CoreWebView2 != null) view.CoreWebView2.Navigate(address);
        }

        private void OpenExternal()
        {
            string address = view.Source == null ? destination : view.Source.AbsoluteUri;
            if (!Allowed(address)) return;
            try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
            catch (Win32Exception) { status.Text = "请检查 Windows 的默认浏览器设置。"; }
        }

        // Raised before the first navigation so offline tests can supply the real renderer with a fixed response.
        internal event Action<CoreWebView2> BrowserReady;
        private async Task StartAsync()
        {
            try
            {
                status.Text = "正在打开知乎…";
                var env = await CoreWebView2Environment.CreateAsync(null, profileFolder, null);
                if (closed) return;
                await view.EnsureCoreWebView2Async(env);
                if (closed) return;
                var core = view.CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) {
                    e.Handled = true; if (Allowed(e.Uri)) Navigate(e.Uri);
                };
                core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) {
                    if (!Allowed(e.Uri)) { e.Cancel = true; return; }
                    scan.Stop(); generation++; status.Text = "正在打开知乎…";
                };
                core.SourceChanged += delegate { PageChanged(); };
                core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e) {
                    if (closed) return;
                    if (e.IsSuccess) PageChanged();
                    else
                    {
                        scan.Stop();
                        status.Text = e.HttpStatusCode == 403
                            ? "知乎暂未开放该页。可以先从「首页推荐」登录，再点热榜。"
                            : "网页未载入，可以刷新或在浏览器打开。";
                    }
                };
                var ready = BrowserReady; if (ready != null) ready(core);
                Navigate(destination);
            }
            catch (Exception)
            {
                if (!closed) status.Text = "内置浏览器未能启动。请检查 Microsoft Edge WebView2 运行时，也可以点「在浏览器打开」。";
            }
        }

        private void PageChanged()
        {
            if (closed) return;
            generation++; scan.Stop();
            string address = view.CoreWebView2.Source;
            if (IsHotPage(address) || IsHomePage(address))
            {
                remaining = 12;
                status.Text = IsHotPage(address) ? "正在读取本页的公开热榜…" : "知乎首页 · 正在载入推荐";
                scan.Start();
            }
            else if (Allowed(address))
            {
                var uri = new Uri(address);
                status.Text = uri.AbsolutePath == "/signin" ? "请在知乎网页里登录，完成后可打开热榜或首页推荐。" : "知乎网页 · " + uri.Host;
            }
        }

        // Return visible topic links and their associated excerpt, never page HTML or browser profile data.
        private const string HotScript = @"(() => {
            const hot = location.pathname.replace(/\/$/, '') === '/hot';
            if (!hot && location.pathname !== '/') return [];
            const cards = [], seen = new Set();
            const links = hot ? '.HotItem a[href],.HotList-item a[href],main article h2 a[href],article h2 a[href]' :
                '.TopstoryItem h2 a[href],.ContentItem-title a[href],article h2 a[href]';
            for (const a of document.querySelectorAll(links)) {
                if (!a.getClientRects().length || !a.href || seen.has(a.href)) continue;
                const box = a.closest('section,article,.HotItem,.HotList-item,.ContentItem,.TopstoryItem,li') || a;
                const title = ((box.querySelector('h2,h3,.HotItem-title') || a).innerText || '').trim();
                if (title.length < 3 || !/\/question\/\d+|\/p\/\d+/.test(a.pathname)) continue;
                const excerpt = box.querySelector('.HotItem-excerpt,.RichContent-inner,.RichText,p');
                const text = ((excerpt && excerpt.innerText) || '').trim();
                if (text.length < 12 || text === title) continue;
                cards.push({Title:title.slice(0,160), Text:text.slice(0,240), Url:a.origin+a.pathname});
                seen.add(a.href);
                if (cards.length >= 20) break;
            }
            return cards;
        })()";

        private async Task InspectHotPage()
        {
            if (closed || inspecting || view.CoreWebView2 == null) return;
            string address = view.CoreWebView2.Source;
            bool hot = IsHotPage(address);
            if (!hot && !IsHomePage(address)) return;
            int current = generation;
            inspecting = true;
            try
            {
                string json = await view.ExecuteScriptAsync(HotScript);
                if (closed || current != generation || address != view.CoreWebView2.Source) return;
                var found = new JavaScriptSerializer().Deserialize<List<ZhihuKnowledgeCard>>(json);
                var cards = (found ?? new List<ZhihuKnowledgeCard>()).Where(c => c != null &&
                    ZhihuOfficialClient.IsPostUrl(c.Url) && !String.IsNullOrWhiteSpace(c.Title)).Take(20).ToList();
                if (cards.Count > 0)
                {
                    if (hot) acceptHot(cards); else acceptHome(cards);
                    scan.Stop();
                    status.Text = hot ? "看山已读到本页 " + cards.Count + " 个热门话题。" : "知乎首页推荐";
                }
                else if (--remaining <= 0)
                {
                    scan.Stop(); status.Text = "本页还没有可读条目。若知乎提示登录或验证，请按网页提示操作，再点刷新。";
                }
            }
            catch (Exception ex)
            {
                if (!(ex is COMException || ex is InvalidOperationException || ex is ArgumentException || ex is IOException)) throw;
                if (!closed && current == generation) { scan.Stop(); status.Text = "这次未读到热榜，可点刷新再试。"; }
            }
            finally { inspecting = false; }
        }
    }
}
