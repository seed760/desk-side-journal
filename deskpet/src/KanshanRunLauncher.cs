using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private KanshanRunWindow kanshanRunWindow;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            AddKanshanRun(AppDomain.CurrentDomain.BaseDirectory);
        }

        internal void AddKanshanRun(string executableDirectory)
        {
            var page = KanshanRunWindow.FindPage(executableDirectory);
            if (page == null) return;

            var items = tray.ContextMenuStrip.Items;
            var item = new Forms.ToolStripMenuItem("看山快跑");
            var separator = items.OfType<Forms.ToolStripSeparator>().FirstOrDefault();
            items.Insert(separator == null ? items.Count : items.IndexOf(separator), item);
            item.Click += delegate {
                JournalFeedback.Play("mouse-click");
                if (kanshanRunWindow == null)
                {
                    kanshanRunWindow = new KanshanRunWindow(page, dataDir, panel.StartRunnerRound, panel.FinishRunnerRound) { Owner = this };
                    kanshanRunWindow.Closed += delegate { kanshanRunWindow = null; };
                    kanshanRunWindow.Show();
                }
                if (kanshanRunWindow.WindowState == WindowState.Minimized)
                    kanshanRunWindow.WindowState = WindowState.Normal;
                kanshanRunWindow.Activate();
            };
        }
    }

    internal sealed class KanshanRunWindow : Window
    {
        private const string Host = "kanshan-run.invalid";
        private const string Address = "https://" + Host + "/index.html";
        private readonly WebView2 view = new WebView2();
        private readonly StackPanel notice = new StackPanel {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        private readonly TextBlock status = Paper.Text("正在打开看山快跑…", 16);
        private readonly string page, profile;
        private readonly Func<Guid> startRound;
        private readonly Action<Guid, int> finishRound;
        private Guid round;
        private bool closed;

        internal static string FindPage(string executableDirectory)
        {
            string game = Path.Combine("minigames", "kanshan-run", "index.html");
            var location = new DirectoryInfo(executableDirectory);
            string bundled = Path.Combine(location.FullName, game);
            if (File.Exists(bundled)) return bundled;

            // A source build runs at deskpet/dist/v<version>. A packaged copy only uses its own assets.
            var dist = location.Parent;
            if (dist == null || !String.Equals(dist.Name, "dist", StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(location.Name, "v" + ReleaseInfo.Version, StringComparison.OrdinalIgnoreCase)) return null;
            var project = dist.Parent;
            if (project == null || !String.Equals(project.Name, "deskpet", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(project.FullName, "app.manifest"))) return null;
            string source = Path.Combine(project.FullName, game);
            return File.Exists(source) ? source : null;
        }

        internal KanshanRunWindow(string page, string dataDirectory, Func<Guid> startRound, Action<Guid, int> finishRound)
        {
            this.page = page;
            this.startRound = startRound;
            this.finishRound = finishRound;
            profile = Path.Combine(dataDirectory, "kanshan-run-web");
            Title = "看山快跑";
            var work = SystemParameters.WorkArea;
            Width = Math.Min(1080, work.Width);
            Height = Math.Min(760, work.Height);
            MinWidth = Math.Min(400, Width);
            MinHeight = Math.Min(360, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var layout = new Grid { Background = Paper.Canvas };
            layout.Children.Add(view);
            notice.Children.Add(status);
            layout.Children.Add(notice);
            Content = layout;
            Loaded += Start;
            Closed += delegate { closed = true; view.Dispose(); };
        }

        private async void Start(object sender, RoutedEventArgs args)
        {
            Loaded -= Start;
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, profile, null);
                if (closed) return;
                await view.EnsureCoreWebView2Async(environment);
                if (closed) return;
                var core = view.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping(Host, Path.GetDirectoryName(page),
                    CoreWebView2HostResourceAccessKind.Deny);
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = true;
                core.WebMessageReceived += OnGameMessage;
                core.ProcessFailed += delegate(object source, CoreWebView2ProcessFailedEventArgs e) {
                    if (!closed && (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                        e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)) ShowBrowserOption();
                };
                core.NewWindowRequested += delegate(object source, CoreWebView2NewWindowRequestedEventArgs e) {
                    e.Handled = true;
                };
                core.NavigationStarting += delegate(object source, CoreWebView2NavigationStartingEventArgs e) {
                    e.Cancel = e.Uri != Address;
                    if (!e.Cancel) round = Guid.Empty;
                };
                core.NavigationCompleted += delegate(object source, CoreWebView2NavigationCompletedEventArgs e) {
                    if (closed) return;
                    if (!e.IsSuccess || e.HttpStatusCode >= 400) { ShowBrowserOption(); return; }
                    notice.Visibility = Visibility.Collapsed;
                    if (IsActive) view.Focus();
                };
                core.Navigate(Address);
            }
            catch (Exception)
            {
                if (!closed) ShowBrowserOption();
            }
        }

        private void OnGameMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (closed || e.Source != Address) return;
            string message;
            try { message = e.TryGetWebMessageAsString(); }
            catch (ArgumentException) { return; }
            if (message == "start") { round = startRound(); return; }
            int coins;
            if (round == Guid.Empty || !message.StartsWith("finish:", StringComparison.Ordinal) ||
                !int.TryParse(message.Substring(7), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out coins)) return;
            finishRound(round, coins);
            round = Guid.Empty;
        }

        private void ShowBrowserOption()
        {
            view.Visibility = Visibility.Collapsed;
            notice.Visibility = Visibility.Visible;
            status.Text = "可用默认浏览器继续游玩。Token 币仅在内置游戏窗口结算。";
            if (notice.Children.Count > 1) return;
            var open = Paper.Button("用浏览器打开", delegate {
                try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }); Close(); }
                catch (Win32Exception) { status.Text = "浏览器未能打开。游戏文件位于 " + page; }
            }, true);
            open.HorizontalAlignment = HorizontalAlignment.Center;
            open.Margin = new Thickness(0, 12, 0, 0);
            notice.Children.Add(open);
        }
    }
}
