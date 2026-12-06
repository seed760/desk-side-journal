using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal static class KanshanRunLauncherTests
    {
        private static void Check(bool yes, string reason)
        {
            if (!yes) throw new Exception(reason);
        }

        private static string MakeGame(string directory)
        {
            string game = Path.Combine(directory, "minigames", "kanshan-run");
            Directory.CreateDirectory(game);
            string page = Path.Combine(game, "index.html");
            File.WriteAllText(page, "<!doctype html><title>Runner</title><script src='runner.js'></script>");
            File.WriteAllText(Path.Combine(game, "runner.js"), "document.title = 'Kanshan offline';");
            return page;
        }

        private static void CheckPaths(string root)
        {
            string project = Path.Combine(root, "deskpet");
            string current = Path.Combine(project, "dist", "v" + ReleaseInfo.Version);
            string neighbor = Path.Combine(project, "dist", "v0.0.0");
            var source = MakeGame(project);
            Check(ArcadeWindow.FindPage(current, CoinGame.Runner) == null, "A similar folder name cannot supply an unrelated game.");
            File.WriteAllText(Path.Combine(project, "app.manifest"), "");
            Check(ArcadeWindow.FindPage(current, CoinGame.Runner) == source, "Find the game for the current source build.");
            Check(ArcadeWindow.FindPage(neighbor, CoinGame.Runner) == null, "Do not load another source version's game.");
            var bundled = MakeGame(current);
            Check(ArcadeWindow.FindPage(current, CoinGame.Runner) == bundled, "The executable's own bundle takes precedence.");
            Check(ArcadeWindow.FindPage(Path.Combine(root, "releases", "v" + ReleaseInfo.Version), CoinGame.Runner) == null,
                "An archived release does not inherit a game from the checkout.");
        }

        private static void Wait(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed < TimeSpan.FromSeconds(30))
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(15);
            }
            Check(ready(), reason);
        }

        private static string Script(WebView2 view, string script)
        {
            var result = view.ExecuteScriptAsync(script);
            Wait(() => result.IsCompleted, "The embedded page responded.");
            return result.GetAwaiter().GetResult();
        }

        private static void CheckDotMotion(WebView2 view)
        {
            foreach (var preference in new[] { "no-preference", "reduce" })
            {
                var media = view.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
                    "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"" + preference + "\"}]}");
                Wait(() => media.IsCompleted, "Apply the motion preference.");
                media.GetAwaiter().GetResult();
                Check(Script(view, @"(() => {
                    if (!matchMedia('(prefers-reduced-motion: " + preference + @")').matches) return false;
                    const background = () => getComputedStyle(document.body, '::before');
                    if (!background().backgroundImage.includes('radial-gradient')) return false;
                    const drift = document.body.getAnimations({ subtree: true }).find(a => a.animationName === 'dot-drift');
                    if (matchMedia('(prefers-reduced-motion: reduce)').matches)
                        return !drift && background().transform === 'none';
                    if (!drift) return false;

                    drift.pause();
                    const duration = drift.effect.getTiming().duration;
                    const [tileX, tileY] = background().backgroundSize.split(' ').map(parseFloat);
                    const panel = document.querySelector('.machine');
                    const bounds = JSON.stringify(panel.getBoundingClientRect());
                    function offset(fraction) {
                        drift.currentTime = duration * fraction;
                        return new DOMMatrixReadOnly(background().transform);
                    }
                    const start = offset(0), half = offset(.5), end = offset(1);
                    return duration >= 4000 && Math.abs(half.m41 - start.m41) === tileX / 2 &&
                        Math.abs(half.m42 - start.m42) === tileY / 2 &&
                        start.m41 === end.m41 && start.m42 === end.m42 &&
                        bounds === JSON.stringify(panel.getBoundingClientRect()) &&
                        document.documentElement.scrollWidth === document.documentElement.clientWidth;
                })()") == "true", "The dotted backdrop follows the system motion setting and loops behind a stationary game.");
            }
        }

        private static void CheckScenery(WebView2 view)
        {
            // Use the shipped renderer at the same position and clock so any differences
            // come from the environment, then advance only the clock to check snowfall.
            Check(Script(view, @"(() => {
                const canvas = document.createElement('canvas');
                canvas.width = KanshanRun.WIDTH;
                canvas.height = KanshanRun.HEIGHT;
                const ctx = canvas.getContext('2d', { willReadFrequently: true });
                function pixels(night, snow, time) {
                    KanshanScenery.draw(ctx, 6000, night, snow, time);
                    return ctx.getImageData(0, 0, canvas.width, canvas.height).data;
                }
                function skyLight(data) {
                    let sum = 0;
                    for (let i = 0; i < canvas.width * 60 * 4; i += 4)
                        sum += data[i] * .213 + data[i + 1] * .715 + data[i + 2] * .072;
                    return sum;
                }
                function different(a, b) {
                    return a.some((value, i) => Math.abs(value - b[i]) > 8);
                }
                function finishesSmoothly(finalSnow) {
                    const step = 1 / 72;
                    const before = pixels(1 - step, finalSnow ? 1 - step : step, 5);
                    const after = pixels(1, finalSnow, 5);
                    // Check mountain edges and translucent pine needles on the final fade frame.
                    return after.every((value, i) => Math.abs(value - before[i]) < 20);
                }
                const day = pixels(0, 0, 5), night = pixels(1, 0, 5);
                const daySnow = pixels(0, 1, 5), nightSnow = pixels(1, 1, 5);
                return skyLight(night) < skyLight(day) * .75 &&
                    skyLight(nightSnow) < skyLight(daySnow) * .75 &&
                    different(day, daySnow) && different(night, nightSnow) &&
                    different(daySnow, pixels(0, 1, 5.25)) && different(nightSnow, pixels(1, 1, 5.25)) &&
                    finishesSmoothly(0) && finishesSmoothly(1);
            })()") == "true", "The packaged day and night scenes animate snowfall and finish their transitions smoothly.");
        }

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
                var child=VisualTreeHelper.GetChild(root,i);
                if (child is T) yield return (T)child;
                foreach (var item in Find<T>(child)) yield return item;
            }
        }

        private static void CheckShopBalance(DeskPanel panel)
        {
            panel.Navigate("game"); panel.Show(); panel.UpdateLayout();
            var shop = Find<Button>(panel).Single(b => Equals(b.Content, "商店"));
            shop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.UpdateLayout();
            Check(Find<Border>(panel).Any(b => AutomationProperties.GetName(b) == "Token 币余额 3"),
                "The notebook shop shows the three coins earned in the real runner.");
            Check(!Find<Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "购买猫尾草").IsEnabled,
                "Three runner coins are below the price of a foxtail.");
        }

        private static void CheckPaymentRetry(string root)
        {
            var page = ArcadeWindow.FindPage(AppDomain.CurrentDomain.BaseDirectory, CoinGame.Runner);
            var receipt = Guid.NewGuid();
            int reservations = 0, attempts = 0;
            var window = new ArcadeWindow(CoinGame.Runner, page, root,
                game => { reservations++; return receipt; }, (game, round, coins) => {
                    Check(game == CoinGame.Runner && round == receipt && coins == 2, "Retry uses the same runner receipt.");
                    if (++attempts == 1) throw new IOException("simulated busy wallet");
                    return true;
                });
            try {
                window.Show();
                var view = ((Grid)window.Content).Children.OfType<WebView2>().Single();
                Wait(() => view.CoreWebView2 != null && view.CoreWebView2.DocumentTitle == "看山快跑 v0.5.0", "Open retry fixture.");
                Script(view, @"window.receipts=[];window.chrome.webview.addEventListener('message',e=>window.receipts.push(e.data));
                    window.chrome.webview.postMessage('start');window.chrome.webview.postMessage('finish:2')");
                Wait(() => Script(view, "window.receipts.includes('payment-pending')") == "true", "Failure is visible to the game.");
                Script(view, "window.chrome.webview.postMessage('finish:2');window.chrome.webview.postMessage('finish:2')");
                Wait(() => Script(view, "window.receipts.filter(x=>x==='paid:2').length===2") == "true",
                    "A retried or repeated result receives confirmation.");
                Check(reservations == 1 && attempts == 2, "One failed save and one successful save reserve one round and pay once.");
            } finally { window.Close(); }
        }

        private static void PrepareDistanceRuns(WebView2 view)
        {
            // Start beside the finish distance. The real physics step advances the
            // odometer, collides with the rock (when present), and updates the real HUD.
            Script(view, @"(() => {
                const start = KanshanRun.Game.prototype.start;
                KanshanRun.Game.prototype.start = function() {
                    start.call(this);
                    this.travel = window.nearDistance * 16 - 1;
                    this.distance = Math.floor(this.travel / 16);
                    this.nextObstacleAt = this.travel + 4000;
                    this.obstacles = [];
                    if (window.crashOnCrossing) this.placeObstacle('small', this.player.x - 8, this.speed);
                    this.tokens = [];
                    this.coins = 2;
                };
            })()");
        }

        private static void StartDistanceRun(WebView2 view, int target, bool crash)
        {
            Script(view, "window.nearDistance=" + target + "; window.crashOnCrossing=" + (crash ? "true" : "false") +
                "; document.getElementById('action').click()");
        }

        private static void CheckDistanceReceipt(string root)
        {
            string page = ArcadeWindow.FindPage(AppDomain.CurrentDomain.BaseDirectory, CoinGame.Runner);
            var service = new CompanionService("虚构的快跑测试", Path.Combine(root, "distance-save"));
            int failedLiveReports=0, finishAttempts=0, awards=0;
            service.AchievementsChanged += delegate { awards++; };
            var window = new ArcadeWindow(CoinGame.Runner, page, root, service.StartCoinRound,
                (game, round, coins, milestone) => {
                    if (milestone && ++finishAttempts==1) throw new IOException("simulated busy wallet");
                    return service.FinishArcadeRound(game, round, coins, milestone);
                }, delegate { failedLiveReports++; throw new IOException("simulated busy milestone store"); });
            try {
                window.Show();
                var view = ((Grid)window.Content).Children.OfType<WebView2>().Single();
                Wait(() => view.CoreWebView2!=null && view.CoreWebView2.DocumentTitle=="看山快跑 v0.5.0" &&
                    Script(view, "document.getElementById('action')?.disabled === false")=="true", "The distance fixture is playable.");
                PrepareDistanceRuns(view);
                StartDistanceRun(view,11125,true);
                Wait(() => Script(view,"document.getElementById('result').textContent.includes('11125 m，捡到 2 枚 Token（已结算到商店）')")=="true",
                    "The first collision really ends the run at 11125 m.");
                Check(failedLiveReports==0 && finishAttempts==0 && !service.IsAchievementUnlocked("run_11126"),
                    "Below 11126 m neither the live report nor the final receipt earns the achievement.");

                StartDistanceRun(view,11126,true);
                Wait(() => Script(view,"document.getElementById('result').textContent.includes('11126 m，捡到 2 枚 Token（钱包暂不可用）')")=="true",
                    "The same step crosses the target and collides; the failed receipt offers a retry.");
                Check(failedLiveReports>=1 && finishAttempts==1 && !service.IsAchievementUnlocked("run_11126"),
                    "A failed live write and a failed final save grant nothing prematurely.");
                Script(view, "document.getElementById('action').click()");
                Wait(() => Script(view,"document.getElementById('result').textContent.includes('已结算到商店')")=="true",
                    "The game's own retry can finish this run.");
                Script(view, @"window.confirmations=[];window.chrome.webview.addEventListener('message', e=>window.confirmations.push(e.data));
                    window.chrome.webview.postMessage('finish:2:distance')");
                Wait(() => Script(view, "window.confirmations.includes('paid:2')")=="true","The duplicate receives an acknowledgement.");
                Check(finishAttempts==2 && awards==1 && service.IsAchievementUnlocked("run_11126") && service.CoinPurse.Balance==4,
                    "The retried result saves the achievement and coins together, exactly once.");
            } finally { window.Close(); }
        }

        private static void CheckTray(Application app, string root)
        {
            string data = Path.Combine(root, "data");
            var service = new CompanionService("test", data);
            var panel = new DeskPanel(service);
            var pet = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false };
            try
            {
                pet.Show();
                var tray = (DesktopTray)typeof(PetWindow).GetField("tray",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pet);
                var items = tray.ContextMenuStrip.Items;
                var launch = items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "看山快跑");
                panel.Navigate("game"); panel.Show(); panel.UpdateLayout();
                Find<Button>(panel).Single(b => AutomationProperties.GetName(b) == "打开看山快跑")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var game = app.Windows.OfType<ArcadeWindow>().Single();
                var view = ((Grid)game.Content).Children.OfType<WebView2>().Single();
                Wait(() => view.CoreWebView2 != null && view.CoreWebView2.DocumentTitle == "看山快跑 v0.5.0",
                    "The notebook opens the latest branch runner with its production assets.");
                Wait(() => Script(view, "!!document.querySelector('#action') && !document.querySelector('#action').disabled") == "true",
                    "The finished sprite has loaded.");
                Check(game.Game == CoinGame.Runner && view.CoreWebView2.Source == "https://kanshan-run.invalid/index.html",
                    "The game has a private local origin and the correct wallet route.");
                CheckDotMotion(view);
                CheckScenery(view);
                // The first three coins are on the ground before the first rock. Drive the real
                // start button, then let engine.js and runner.js produce the result without input.
                var start = view.ExecuteScriptAsync(@"let startProbe=setInterval(()=>{
                    const action=document.getElementById('action'), overlay=document.getElementById('overlay');
                    if(!action || action.disabled || overlay.hidden) return;
                    if(action.textContent.includes('再跑一次')) { clearInterval(startProbe); return; }
                    if(action.textContent.includes('开始奔跑')) document.getElementById('sound').click();
                    if(action.textContent.includes('开始奔跑') || action.textContent.includes('继续奔跑')) action.click();
                },100);");
                try { Wait(() => {
                    // Some desktop sessions minimize newly launched windows. The game pauses on focus loss.
                    if (game.WindowState == WindowState.Minimized) launch.PerformClick();
                    return start.IsCompleted && service.CoinPurse.Balance == 3;
                }, "Starting a real run, collecting three coins and hitting a rock pays the purse."); }
                catch {
                    var probe=view.ExecuteScriptAsync(@"(()=>{
                        const text=id=>document.getElementById(id).textContent;
                        return {action:text('action'),status:text('message'),coins:text('coins'),distance:text('distance')};
                    })()");
                    Wait(()=>probe.IsCompleted,"Read final runner state");
                    Console.Error.WriteLine("Runner {0}; window={1}, purse={2}",probe.Result,game.WindowState,service.CoinPurse.Balance);
                    throw;
                }
                Wait(() => Script(view, "document.getElementById('result').textContent.includes('捡到 3 枚 Token（已结算到商店）')") == "true",
                    "The page confirms the real pickup count only after the payment receipt.");
                Script(view, "window.chrome.webview.postMessage('finish:3')");
                game.WindowState = WindowState.Minimized;
                launch.PerformClick();
                var current = view.ExecuteScriptAsync("document.getElementById('action').textContent.includes('再跑一次')");
                Wait(() => current.IsCompleted, "Read the resumed round.");
                Check(app.Windows.OfType<ArcadeWindow>().Single() == game &&
                    game.WindowState == WindowState.Normal && current.GetAwaiter().GetResult() == "true",
                    "Repeated tray clicks restore the same round.");
                Check(service.CoinPurse.Balance == 3, "Reopening an active window never pays again.");
                game.Close();
                launch.PerformClick();
                var fresh = app.Windows.OfType<ArcadeWindow>().Single();
                Check(fresh != game && fresh.Owner == pet, "Closing and reopening creates a fresh owned window.");
                var freshView = ((Grid)fresh.Content).Children.OfType<WebView2>().Single();
                Wait(() => freshView.CoreWebView2 != null && freshView.CoreWebView2.DocumentTitle == "看山快跑 v0.5.0",
                    "The renderer starts again after closing an earlier instance.");
                Wait(() => Script(freshView,"document.getElementById('action')?.disabled === false")=="true","Wait for the new runner sprite.");
                PrepareDistanceRuns(freshView);
                StartDistanceRun(freshView,11127,false);
                Wait(() => service.IsAchievementUnlocked("run_11126"), "Passing 11126 m earns the achievement during play.");
                Check(Script(freshView,"document.getElementById('overlay').hidden")=="true" && service.CoinPurse.Balance==3,
                    "A live runner milestone arrives before the final payout.");
                fresh.Close();
                CheckShopBalance(panel);
                CheckPaymentRetry(root);
                CheckDistanceReceipt(root);
            }
            finally { pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); }
        }

        [STAThread]
        internal static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "Kanshan-run-" + Guid.NewGuid().ToString("N"));
            try
            {
                CheckPaths(root);
                CheckTray(new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }, root);
                Console.WriteLine("Runner v0.5.0: scenery, tray, shop, live distance, final-frame crossing and retried settlement passed.");
                return 0;
            }
            catch (Exception ex)
            {
                for (; ex != null; ex = ex.InnerException)
                    Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message + Environment.NewLine + ex.StackTrace);
                return 1;
            }
            finally
            {
                // Edge can still be releasing its temporary profile after the WPF control is disposed.
                for (int attempt = 0; attempt < 40 && Directory.Exists(root); attempt++)
                {
                    try { Directory.Delete(root, true); }
                    catch (IOException) { Thread.Sleep(150); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(150); }
                }
            }
        }
    }
}
