using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal sealed partial class ZhihuBrowserWindow : Window
    {
        internal const string HotUrl = "https://www.zhihu.com/hot";
        internal const string HomeUrl = "https://www.zhihu.com/";
        private readonly WebView2 view = new WebView2();
        private readonly TextBlock status = Paper.Text("", 12, Paper.Soft);
        private readonly Button discuss, back;
        private readonly DispatcherTimer scan = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer fitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        private readonly Action<List<ZhihuKnowledgeCard>> acceptHot, acceptHome;
        private string destination;
        private int remaining, generation;
        private bool closed, inspecting;
        private bool pageReady;
        private ulong navigationId;
        private double fittedZoom = 1, contentWidth;
        private int fitRevision;
        private readonly string profileFolder;
        private readonly Action<string> openExternal;

        internal ZhihuBrowserWindow(string data, string address, Action<List<ZhihuKnowledgeCard>> accept,
            Action<List<ZhihuKnowledgeCard>> recommend, Action<string> openExternal = null)
        {
            acceptHot = accept;
            acceptHome = recommend;
            profileFolder = Path.Combine(data, "zhihu-web");
            this.openExternal = openExternal ?? (url => ExternalWebLink.Open(this, url, data));
            destination = Allowed(address) ? address : HotUrl;
            Title = "知乎 · 看山的书桌";
            WindowStartupLocation = WindowStartupLocation.Manual;
            var shell = new Grid { ClipToBounds = true };
            NotebookArt.ApplyMovingGrid(this, shell);
            var layout = new Grid();
            layout.RowDefinitions.Add(Paper.Row()); layout.RowDefinitions.Add(Paper.Row(true)); layout.RowDefinitions.Add(Paper.Row());
            shell.Children.Add(layout);
            var bar = new Grid();
            bar.ColumnDefinitions.Add(Paper.Col(true)); bar.ColumnDefinitions.Add(Paper.Col());
            bar.RowDefinitions.Add(Paper.Row()); bar.RowDefinitions.Add(Paper.Row());
            var navigation = new WrapPanel();
            back = Paper.Button("后退", delegate { if (view.CoreWebView2 != null && view.CanGoBack) view.GoBack(); });
            back.IsEnabled = false;
            navigation.Children.Add(back);
            navigation.Children.Add(Paper.Button("首页推荐", delegate { Navigate(HomeUrl); }));
            navigation.Children.Add(Paper.Button("热榜", delegate { Navigate(HotUrl); }));
            navigation.Children.Add(Paper.Button("刷新", delegate { if (view.CoreWebView2 != null) view.Reload(); }));
            foreach (Button b in navigation.Children) b.Margin = new Thickness(0, 0, 4, 4);
            bar.Children.Add(navigation);
            discuss = Paper.Button("和知乎娘聊聊这篇帖子", async delegate { await DiscussCurrentPostAsync(); }, true);
            AutomationProperties.SetName(discuss, "和知乎娘聊聊这篇帖子");
            ToolTipService.SetShowOnDisabled(discuss, true);
            discuss.HorizontalAlignment = HorizontalAlignment.Right; discuss.Margin = new Thickness(0, 0, 0, 4);
            UpdateDiscussButton(); Paper.Put(bar, discuss, 0, 1); Paper.Put(layout, bar);
            var page = Paper.Card(view, new Thickness(1), Paper.White, Paper.Line, 3);
            Paper.Put(layout, page, 1);
            status.Margin = new Thickness(4, 4, 4, 0); Paper.Put(layout, status, 2);
            Action fit = delegate {
                bool compact = shell.ActualWidth < 560;
                layout.Margin = compact ? new Thickness(6) : new Thickness(14, 11, 14, 7);
                Grid.SetColumnSpan(navigation, compact ? 2 : 1);
                Grid.SetColumn(discuss, compact ? 0 : 1); Grid.SetRow(discuss, compact ? 1 : 0);
                Grid.SetColumnSpan(discuss, compact ? 2 : 1);
                discuss.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            };
            shell.SizeChanged += delegate { fit(); };
            fitTimer.Tick += async delegate { fitTimer.Stop(); await FitPageWidthAsync(); };
            view.SizeChanged += delegate { QueuePageFit(); };
            Content = shell;
            SourceInitialized += delegate {
                var screen = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
                var transform = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                var work = new Rect(transform.Transform(new Point(screen.Left, screen.Top)),
                    transform.Transform(new Point(screen.Right, screen.Bottom)));
                var bounds = InitialBounds(work);
                Left = bounds.Left; Top = bounds.Top; Width = bounds.Width; Height = bounds.Height;
            };
            scan.Tick += async delegate { await InspectHotPage(); };
            Loaded += async delegate { await StartAsync(); };
            Closed += delegate { closed = true; generation++; scan.Stop(); fitTimer.Stop(); view.Dispose(); };
        }

        internal static Rect InitialBounds(Rect work)
        {
            double width = Math.Min(1350, work.Width * .94), height = Math.Min(980, work.Height * .94);
            return new Rect(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height);
        }

        private void QueuePageFit()
        {
            fitRevision++; fitTimer.Stop();
            if (pageReady && !closed) fitTimer.Start();
        }

        private async Task FitPageWidthAsync()
        {
            if (!pageReady || closed || view.ActualWidth < 1 || Math.Abs(view.ZoomFactor - fittedZoom) > .015) return;
            int revision = fitRevision;
            try
            {
                // Responsive pages retain their normal type size. A fixed desktop layout may overflow
                // its viewport; measure its real CSS width and leave room for the vertical scrollbar.
                string raw = await view.ExecuteScriptAsync(
                    "[document.documentElement.scrollWidth, document.documentElement.clientWidth]");
                if (closed || !pageReady || revision != fitRevision || Math.Abs(view.ZoomFactor - fittedZoom) > .015) return;
                var sizes = new JavaScriptSerializer().Deserialize<double[]>(raw);
                if (sizes == null || sizes.Length != 2 || sizes[1] <= 0) return;
                if (sizes[0] > sizes[1] + 1) contentWidth = sizes[0] + 18;
                double next = contentWidth == 0 ? 1 : Math.Max(.25, Math.Min(1, view.ActualWidth / contentWidth));
                if (Math.Abs(next - fittedZoom) < .004) return;
                fittedZoom = next; view.ZoomFactor = next;
            }
            catch (Exception ex)
            {
                if (!(ex is COMException || ex is InvalidOperationException || ex is ArgumentException)) throw;
            }
        }

        private void UpdateDiscussButton()
        {
            discuss.IsEnabled = pageReady && view.CoreWebView2 != null && IsDiscussionPost(view.CoreWebView2.Source);
            discuss.ToolTip = discuss.IsEnabled ? "把正在读的帖子带到手记里聊" : "先打开一篇知乎帖子";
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

        private bool HandOffLink(string address, bool userInitiated)
        {
            string target = ZhihuOutboundLink.Destination(address);
            if (target == address && Allowed(address)) return false;
            if (userInitiated) {
                if (!PublicWebsiteAddress.Allowed(target)) status.Text = "这条链接没有可打开的公开网页地址。";
                else {
                    // Dispatch after the WebView event returns. The system opener or its fallback
                    // can activate a window, while this authenticated page remains at the original post.
                    Dispatcher.BeginInvoke(new Action(delegate {
                        if (closed) return;
                        if (Allowed(target)) Navigate(target);
                        else openExternal(target);
                    }));
                }
            }
            return true;
        }

        // Chromium can mark a page's own location.assign() as user-initiated. Put genuine
        // outbound anchor clicks through the browser's popup path, where the native host
        // can hand off the address without loading it in the signed-in profile.
        private const string RouteOutboundClicks = @"(() => {
            if (window !== window.top) return;
            function route(e) {
                if (!e.isTrusted || e.defaultPrevented || (e.button !== 0 && e.button !== 1)) return;
                const a = e.composedPath().find(el => el instanceof HTMLAnchorElement && el.href);
                if (!a) return;
                const url = new URL(a.href, document.baseURI);
                if (!['http:', 'https:'].includes(url.protocol)) return;
                if (url.protocol === 'https:' && !url.port && !url.username && !url.password &&
                    url.hostname !== 'link.zhihu.com' &&
                    (url.hostname === 'zhihu.com' || url.hostname.endsWith('.zhihu.com'))) return;
                e.preventDefault();
                e.stopImmediatePropagation();
                window.open(url.href, '_blank', 'noopener');
            }
            window.addEventListener('click', route, true);
            window.addEventListener('auxclick', route, true);
        })();";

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
                await core.AddScriptToExecuteOnDocumentCreatedAsync(RouteOutboundClicks);
                if (closed) return;
                core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) {
                    e.Handled = true;
                    if (!HandOffLink(e.Uri, e.IsUserInitiated)) Navigate(e.Uri);
                };
                core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) {
                    if (HandOffLink(e.Uri, false)) { e.Cancel = true; return; }
                    navigationId = e.NavigationId; pageReady = false; QueuePageFit(); UpdateDiscussButton();
                    contentWidth = 0;
                    if (Math.Abs(view.ZoomFactor - fittedZoom) < .015) { fittedZoom = 1; view.ZoomFactor = 1; }
                    scan.Stop(); generation++; status.Text = "正在打开知乎…";
                };
                core.HistoryChanged += delegate { if (!closed) back.IsEnabled = view.CanGoBack; };
                core.SourceChanged += delegate { PageChanged(); };
                core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e) {
                    if (closed || e.NavigationId != navigationId) return;
                    pageReady = e.IsSuccess && e.HttpStatusCode < 400;
                    UpdateDiscussButton();
                    if (pageReady) PageChanged();
                    else
                    {
                        scan.Stop();
                        status.Text = e.HttpStatusCode == 403
                            ? "知乎暂未开放该页。可以先从「首页推荐」登录，再点热榜。"
                            : "网页未载入，请点「刷新」再试。";
                    }
                };
                var ready = BrowserReady; if (ready != null) ready(core);
                Navigate(destination);
            }
            catch (Exception)
            {
                if (!closed) status.Text = "内置浏览器未能启动。请检查 Microsoft Edge WebView2 运行时，再重新打开书桌。";
            }
        }

        private void PageChanged()
        {
            if (closed) return;
            generation++; scan.Stop(); UpdateDiscussButton(); QueuePageFit();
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
