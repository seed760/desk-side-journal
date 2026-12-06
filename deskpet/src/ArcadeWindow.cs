using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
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
        private readonly Dictionary<CoinGame, ArcadeWindow> arcadeWindows = new Dictionary<CoinGame, ArcadeWindow>();

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            panel.ArcadeRequested += OpenArcade;
            if (ArcadeWindow.FindPage(AppDomain.CurrentDomain.BaseDirectory, CoinGame.Runner) != null)
                AddRunnerTrayEntry();
        }

        private void AddRunnerTrayEntry()
        {
            var items = tray.ContextMenuStrip.Items;
            var item = new Forms.ToolStripMenuItem("看山快跑");
            var separator = items.OfType<Forms.ToolStripSeparator>().FirstOrDefault();
            items.Insert(separator == null ? items.Count : items.IndexOf(separator), item);
            item.Click += delegate {
                JournalFeedback.Play("mouse-click");
                OpenArcade(CoinGame.Runner);
            };
        }

        private void OpenArcade(CoinGame game)
        {
            ArcadeWindow window;
            if (!arcadeWindows.TryGetValue(game, out window))
            {
                var page = ArcadeWindow.FindPage(AppDomain.CurrentDomain.BaseDirectory, game);
                if (page == null)
                {
                    MessageBox.Show("找不到游戏文件，请将 minigames 文件夹与桌宠程序放在一起。", "小游戏");
                    return;
                }
                window = new ArcadeWindow(game, page, dataDir, panel.StartArcadeRound, panel.FinishArcadeRound,panel.ReachedRunnerDistance) { Owner = this };
                arcadeWindows.Add(game, window);
                window.Closed += delegate { arcadeWindows.Remove(game); };
                window.Show();
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        private void CloseArcades()
        {
            panel.ArcadeRequested -= OpenArcade;
            foreach (var open in arcadeWindows.Values.ToArray()) open.Close();
        }
    }

    internal sealed class ArcadeWindow : Window
    {
        private readonly WebView2 view = new WebView2();
        private readonly StackPanel notice = new StackPanel {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        private readonly TextBlock status;
        private readonly string page, profile, host, address;
        private readonly Func<CoinGame, Guid> startRound;
        private readonly Func<CoinGame, Guid, int, bool, bool> finishRound;
        private readonly Action reachedDistance;
        private Guid round;
        private int? paidCoins;
        private bool closed, playing;

        internal CoinGame Game { get; private set; }

        private static string GameFolder(CoinGame game)
        {
            switch (game) {
                case CoinGame.Runner: return "kanshan-run";
                case CoinGame.Fight: return "kanshan-fight";
                default: throw new ArgumentOutOfRangeException("game");
            }
        }

        internal static string FindPage(string executableDirectory, CoinGame kind)
        {
            string game = Path.Combine("minigames", GameFolder(kind), "index.html");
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

        internal ArcadeWindow(CoinGame game, string page, string dataDirectory, Func<CoinGame, Guid> startRound,
            Func<CoinGame, Guid, int, bool> finishRound)
            : this(game,page,dataDirectory,startRound,(g,id,coins,master)=>finishRound(g,id,coins),null) {}

        internal ArcadeWindow(CoinGame game, string page, string dataDirectory, Func<CoinGame, Guid> startRound,
            Func<CoinGame, Guid, int, bool, bool> finishRound,Action reachedDistance)
        {
            Game = game;
            this.page = page;
            this.startRound = startRound;
            this.finishRound = finishRound;
            this.reachedDistance=reachedDistance;
            string folder = GameFolder(game);
            profile = Path.Combine(dataDirectory, folder + "-web");
            host = folder + ".invalid";
            address = "https://" + host + "/index.html";
            Title = game == CoinGame.Runner ? "看山快跑" : "看山快打";
            status = Paper.Text("正在打开" + Title + "…", 16);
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
                    e.Cancel = e.Uri != address;
                    if (!e.Cancel) { playing = false; round = Guid.Empty; paidCoins = null; }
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

        private void OnGameMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (closed || e.Source != address) return;
            string message;
            try { message = e.TryGetWebMessageAsString(); }
            catch (ArgumentException) { return; }
            if (message == "start") {
                if (!playing) { playing = true; paidCoins = null; }
                return;
            }
            int distance;
            if (Game==CoinGame.Runner && playing && reachedDistance!=null && message.StartsWith("distance:",StringComparison.Ordinal) &&
                int.TryParse(message.Substring(9),NumberStyles.None,CultureInfo.InvariantCulture,out distance) && distance>=11126) {
                try { reachedDistance(); }
                catch (IOException) { view.CoreWebView2.PostWebMessageAsString("retry-distance"); }
                catch (UnauthorizedAccessException) { view.CoreWebView2.PostWebMessageAsString("retry-distance"); }
                return;
            }
            bool milestone = Game == CoinGame.Fight && message == "finish:50:kungfu" ||
                Game == CoinGame.Runner && message.EndsWith(":distance", StringComparison.Ordinal);
            if (milestone) message = message.Substring(0, message.LastIndexOf(':'));
            int coins;
            if (!message.StartsWith("finish:", StringComparison.Ordinal) ||
                !int.TryParse(message.Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out coins)) return;
            if (playing)
            {
                try {
                    // An abandoned game has no payout. Reserve its receipt when the result actually arrives,
                    // and keep that receipt for another attempt if the save is temporarily unavailable.
                    if (round == Guid.Empty) round = startRound(Game);
                    if (finishRound(Game, round, coins, milestone)) { paidCoins = coins; playing = false; round = Guid.Empty; }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (playing) view.CoreWebView2.PostWebMessageAsString("payment-pending");
            else if (paidCoins == coins) view.CoreWebView2.PostWebMessageAsString("paid:" + coins.ToString(CultureInfo.InvariantCulture));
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
