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
                JournalFeedback.Play("button-tap");
                if (kanshanRunWindow == null)
                {
                    kanshanRunWindow = new KanshanRunWindow(page, dataDir) { Owner = this };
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

        internal static void RunStandalone()
        {
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            string page = FindPage(directory);
            if (page == null)
            {
                MessageBox.Show("缺少游戏文件，请将 minigames 文件夹与桌宠程序放在同一目录。", "看山快跑");
                return;
            }
            var app = new Application();
            app.Run(new KanshanRunWindow(page, ProjectStorage.DataPath(directory)));
        }

        internal KanshanRunWindow(string page, string dataDirectory)
        {
            this.page = page;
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
                core.Settings.IsWebMessageEnabled = false;
                core.ProcessFailed += delegate(object source, CoreWebView2ProcessFailedEventArgs e) {
                    if (!closed && (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                        e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)) ShowBrowserOption();
                };
                core.NewWindowRequested += delegate(object source, CoreWebView2NewWindowRequestedEventArgs e) {
                    e.Handled = true;
                };
                core.NavigationStarting += delegate(object source, CoreWebView2NavigationStartingEventArgs e) {
                    e.Cancel = e.Uri != Address;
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

        private void ShowBrowserOption()
        {
            view.Visibility = Visibility.Collapsed;
            notice.Visibility = Visibility.Visible;
            status.Text = "内置窗口未能载入游戏，可用默认浏览器继续。";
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
