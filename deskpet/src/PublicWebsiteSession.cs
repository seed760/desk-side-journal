using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal sealed class PublicWebsitePage
    {
        public string Url { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public bool More { get; set; }
        public List<ChatSource> Links { get; set; }
        public List<ChatSource> Images { get; set; }
        public List<PublicWebsiteControl> Controls { get; set; }
        public ZhihuPost Post { get; set; }
    }

    // One tool conversation owns one guest tab. Continuing a long page keeps its DOM and scroll position.
    internal sealed partial class PublicWebsiteSession : IPublicWebsiteSession, IPublicWebsiteControls
    {
        private readonly string directory;
        private readonly Func<string,Task<bool>> resolve;
        private readonly Action<CoreWebView2> onReady;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly SemaphoreSlim operations = new SemaphoreSlim(1);
        private readonly HashSet<string> observedImages = new HashSet<string>(StringComparer.Ordinal);
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private Dispatcher dispatcher;
        private HwndSource window;
        private CoreWebView2Controller controller;
        private CoreWebView2 browser;
        private string lastRequest, lastDocument;
        private int disposed;

        internal PublicWebsiteSession(string directory) : this(directory, null, null) {}
        internal PublicWebsiteSession(string directory, Func<string,Task<bool>> resolve, Action<CoreWebView2> onReady)
        {
            this.directory = directory;
            this.resolve = resolve == null ? new Func<string,Task<bool>>(new PublicWebsiteResolver().Allows) :
                url => resolve(new Uri(url).IdnHost.Trim('[', ']').TrimEnd('.'));
            this.onReady = onReady;
        }

        internal static bool AllowedAddress(string address) { return PublicWebsiteAddress.Allowed(address); }

        public Task<PublicWebsitePage> ReadAsync(string url, int part, CancellationToken token)
        {
            if (!AllowedAddress(url) || part < 1 || part > 1000)
                throw new InvalidOperationException("请提供公开 HTTP 或 HTTPS 网页及有效段号。");
            return Run(async cancel => {
                await OpenDocument(url, cancel);
                viewportObservation = false;
                return await ObservePage(part, cancel);
            }, token);
        }

        private long observation;
        private bool viewportObservation;
        private readonly string controlsKey = "deskpet" + Guid.NewGuid().ToString("N");
        private async Task<PublicWebsitePage> ObservePage(int part, CancellationToken token)
        {
            string script = PageScript.Replace("PART_NUMBER", part.ToString(CultureInfo.InvariantCulture))
                .Replace("VIEWPORT_ONLY", viewportObservation ? "true" : "false")
                .Replace("CONTROLS_SCRIPT", DescribeControls)
                .Replace("CONTROL_MAP", json.Serialize(controlsKey))
                .Replace("OBSERVATION_ID", json.Serialize("c" + (++observation).ToString(CultureInfo.InvariantCulture) + "-"));
            PublicWebsitePage page = null;
            for (int attempt = 0; attempt < 5; attempt++) {
                await WaitForNavigation(token);
                string raw = await UntilCanceled(browser.ExecuteScriptAsync(script), token);
                page = json.Deserialize<PublicWebsitePage>(raw);
                if (page != null && (!String.IsNullOrWhiteSpace(page.Text) ||
                    (page.Links != null && page.Links.Count > 0) || (page.Images != null && page.Images.Count > 0) ||
                    (page.Controls != null && page.Controls.Count > 0))) break;
                if (part > 1 || attempt == 4) break;
                await Task.Delay(250, token);
            }
            if (page == null || !AllowedAddress(page.Url) || page.Url != browser.Source)
                throw new InvalidOperationException("网页正在跳转或还没有可读内容，可以重新观察。");
            page.Links = (page.Links ?? new List<ChatSource>()).Where(link => link != null && AllowedAddress(link.Url)).ToList();
            page.Images = (page.Images ?? new List<ChatSource>()).Where(img => img != null && AllowedAddress(img.ThumbnailUrl)).ToList();
            page.Controls = page.Controls ?? new List<PublicWebsiteControl>();
            foreach (var image in page.Images) {
                image.Url = page.Url;
                image.Kind = "web";
                observedImages.Add(ImageKey(image));
            }
            if (String.IsNullOrWhiteSpace(page.Text) && page.Links.Count == 0 && page.Images.Count == 0 && page.Controls.Count == 0)
                throw new InvalidOperationException(part == 1 ? "网页已经打开，但暂未显示可读内容，可以再次观察。" : "这一段已经没有更多可读内容。");
            if (lastDocument != page.Url) { lastDocument = page.Url; lastRequest = page.Url; }
            return page;
        }

        private static string ImageKey(ChatSource source) { return source.Url + "\n" + source.ThumbnailUrl; }

        public Task<ChatImageAttachment> FetchImageAsync(ChatSource candidate, CancellationToken token)
        {
            return Run(async cancel => {
                if (candidate == null || !observedImages.Contains(ImageKey(candidate)))
                    throw new InvalidOperationException("这张图不在本次公开网页已经返回的候选中。");
                await OpenDocument(candidate.Url, cancel);
                return await CaptureImage(candidate, cancel);
            }, token);
        }

        private async Task<T> Run<T>(Func<CancellationToken,Task<T>> action, CancellationToken token)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(28));
                bool entered = false;
                try {
                    await operations.WaitAsync(deadline.Token).ConfigureAwait(false);
                    entered = true;
                    var app = Application.Current;
                    if (app == null || app.Dispatcher.HasShutdownStarted) throw new InvalidOperationException("内置浏览器当前不可用。");
                    dispatcher = app.Dispatcher;
                    return await dispatcher.InvokeAsync(async () => {
                        deadline.Token.ThrowIfCancellationRequested();
                        await EnsureBrowser(deadline.Token);
                        return await action(deadline.Token);
                    }).Task.Unwrap().ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    token.ThrowIfCancellationRequested();
                    lifetime.Token.ThrowIfCancellationRequested();
                    throw new TimeoutException("公开网页加载时间过长，可以稍后再试。");
                } catch (COMException) {
                    throw new InvalidOperationException("访客浏览器未能读取页面，请检查 Microsoft Edge WebView2 是否可用。");
                } finally { if (entered) operations.Release(); }
            }
        }

        private static async Task<T> UntilCanceled<T>(Task<T> pending, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (pending.IsCompleted) return await pending;
            var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => canceled.TrySetResult(true))) {
                await Task.WhenAny(pending, canceled.Task);
                token.ThrowIfCancellationRequested();
                return await pending;
            }
        }

        private async Task EnsureBrowser(CancellationToken token)
        {
            if (browser != null) return;
            var env = await UntilCanceled(CoreWebView2Environment.CreateAsync(null, Path.Combine(directory, "public-web"), null), token);
            token.ThrowIfCancellationRequested();
            var host = new HwndSource(new HwndSourceParameters("桌宠公开网页") {
                WindowStyle = unchecked((int)0x80000000), Width = 1024, Height = 768
            });
            CoreWebView2Controller view = null;
            try {
                var options = env.CreateCoreWebView2ControllerOptions();
                options.ProfileName = "DeskpetGuest";
                options.IsInPrivateModeEnabled = true;
                view = await env.CreateCoreWebView2ControllerAsync(host.Handle, options);
                token.ThrowIfCancellationRequested();
                view.ShouldDetectMonitorScaleChanges = false;
                view.RasterizationScale = 1;
                view.Bounds = new System.Drawing.Rectangle(0, 0, 1024, 768);
                view.IsVisible = true;
                var core = view.CoreWebView2;
                core.IsMuted = true;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.AreDefaultScriptDialogsEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.PermissionRequested += (s,e) => e.State = CoreWebView2PermissionState.Deny;
                core.NewWindowRequested += (s,e) => {
                    e.Handled = true;
                    if (e.IsUserInitiated && AllowedAddress(e.Uri)) core.Navigate(e.Uri);
                };
                core.DownloadStarting += (s,e) => e.Cancel = true;
                core.BasicAuthenticationRequested += (s,e) => e.Cancel = true;
                core.ClientCertificateRequested += (s,e) => { e.Cancel = true; e.Handled = true; };
                core.LaunchingExternalUriScheme += (s,e) => e.Cancel = true;
                core.NavigationStarting += OnNavigationStarting;
                core.NavigationCompleted += OnNavigationCompleted;
                core.FrameNavigationStarting += (s,e) => { if (e.Uri != "about:blank" && !AllowedAddress(e.Uri)) e.Cancel = true; };
                if (onReady != null) onReady(core);
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                core.WebResourceRequested += (s,e) => CheckResource(env, e);
                await UntilCanceled(core.CallDevToolsProtocolMethodAsync("Network.enable", "{}"), token);
                await UntilCanceled(core.CallDevToolsProtocolMethodAsync("Network.setBlockedURLs", "{\"urls\":[\"ws://*\",\"wss://*\",\"file://*\"]}"), token);
                controller = view; browser = core; window = host;
                view = null; host = null;
            } finally {
                if (view != null) view.Close();
                if (host != null) host.Dispose();
            }
        }

        private Task<bool> HostAllowed(string address)
        { return AllowedAddress(address) ? resolve(address) : Task.FromResult(false); }

        private async void CheckResource(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var deferral = e.GetDeferral();
            try {
                string address = e.Request.Uri;
                if ((address.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                    address.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) &&
                    e.ResourceContext != CoreWebView2WebResourceContext.Document) return;
                if (!await UntilCanceled(HostAllowed(address), lifetime.Token))
                    e.Response = env.CreateWebResourceResponse(null, 403, "Public address required", "");
            } catch (OperationCanceledException) {
                BlockResource(env, e);
            } catch (COMException) { BlockResource(env, e); }
              catch (InvalidOperationException) { BlockResource(env, e); }
            finally { try { deferral.Complete(); } catch (COMException) {} catch (InvalidOperationException) {} }
        }

        private static void BlockResource(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try { e.Response = env.CreateWebResourceResponse(null, 403, "Public address required", ""); }
            catch (COMException) {} catch (InvalidOperationException) {}
        }

        private async Task OpenDocument(string url, CancellationToken token)
        {
            if (!await UntilCanceled(HostAllowed(url), token)) throw new InvalidOperationException("网址未解析到可访问的公网地址。");
            if (browser.Source == lastDocument && (url == lastRequest || url == lastDocument)) return;
            lastRequest = lastDocument = null;
            var complete = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            ulong navigation = 0;
            EventHandler<CoreWebView2NavigationStartingEventArgs> starting = (s,e) => { if (navigation == 0) navigation = e.NavigationId; };
            EventHandler<CoreWebView2NavigationCompletedEventArgs> completed = (s,e) => { if (navigation == e.NavigationId) complete.TrySetResult(e); };
            var core = browser;
            core.NavigationStarting += starting;
            core.NavigationCompleted += completed;
            try {
                core.Navigate(url);
                var result = await UntilCanceled(complete.Task, token);
                if (!result.IsSuccess || result.HttpStatusCode >= 400 || !AllowedAddress(core.Source))
                    throw new InvalidOperationException("未能读取公开网页（" +
                        (result.HttpStatusCode >= 400 ? "HTTP " + result.HttpStatusCode : result.WebErrorStatus.ToString()) + "）。");
                lastRequest = url; lastDocument = core.Source;
            } finally {
                if (browser == core) {
                    core.NavigationStarting -= starting;
                    core.NavigationCompleted -= completed;
                    if (token.IsCancellationRequested) core.Stop();
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lifetime.Cancel();
            var ui = dispatcher;
            if (ui == null || ui.HasShutdownStarted) return;
            if (ui.CheckAccess()) Close();
            else ui.BeginInvoke(new Action(Close));
        }

        private void Close()
        {
            browser = null;
            if (controller != null) { controller.Close(); controller = null; }
            if (window != null) { window.Dispose(); window = null; }
            observedImages.Clear();
        }
    }
}
