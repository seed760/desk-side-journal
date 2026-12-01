using System;
using System.Collections.Generic;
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
        private readonly Dictionary<string, Action> openKanshanGame = new Dictionary<string, Action>();

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            AddKanshanGames(AppDomain.CurrentDomain.BaseDirectory);
        }

        internal void AddKanshanGames(string executableDirectory)
        {
            RegisterKanshanGame(executableDirectory, "kanshan-run", "看山快跑");
            RegisterKanshanGame(executableDirectory, "kanshan-fight", "看山快打");
        }

        private void RegisterKanshanGame(string executableDirectory, string folder, string title)
        {
            var page = KanshanGameWindow.FindPage(executableDirectory, folder);
            if (page == null || openKanshanGame.ContainsKey(title)) return;
            KanshanGameWindow window = null;
            Action open = delegate {
                if (window == null)
                {
                    window = new KanshanGameWindow(page, dataDir, folder, title) { Owner = this };
                    window.Closed += delegate { window = null; };
                    window.Show();
                }
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
            };
            openKanshanGame.Add(title, open);
            var items = tray.ContextMenuStrip.Items;
            var item = new Forms.ToolStripMenuItem(title);
            var separator = items.OfType<Forms.ToolStripSeparator>().FirstOrDefault();
            items.Insert(separator == null ? items.Count : items.IndexOf(separator), item);
            item.Click += delegate {
                JournalFeedback.Play("button-tap");
                open();
            };
        }
    }

    internal sealed class KanshanGameWindow : Window
    {
        private readonly string host, address;
        private readonly WebView2 view = new WebView2();
        private readonly StackPanel notice = new StackPanel {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        private readonly TextBlock status;
        private readonly string page, profile;
        private bool closed;

        internal static string FindPage(string executableDirectory, string folder)
        {
            string game = Path.Combine("minigames", folder, "index.html");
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

        internal KanshanGameWindow(string page, string dataDirectory, string folder, string title)
        {
            this.page = page;
            host = folder + ".invalid";
            address = "https://" + host + "/index.html";
            profile = Path.Combine(dataDirectory, folder + "-web");
            Title = title;
            status = Paper.Text("正在打开" + title + "…", 16);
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
                core.SetVirtualHostNameToFolderMapping(host, Path.GetDirectoryName(page),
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
                    e.Cancel = e.Uri != address;
                };
                core.NavigationCompleted += delegate(object source, CoreWebView2NavigationCompletedEventArgs e) {
                    if (closed) return;
                    if (!e.IsSuccess || e.HttpStatusCode >= 400) { ShowBrowserOption(); return; }
                    notice.Visibility = Visibility.Collapsed;
                    if (IsActive) view.Focus();
                };
                core.Navigate(address);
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
