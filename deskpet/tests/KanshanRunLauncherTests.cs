using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
            Check(KanshanRunWindow.FindPage(current) == null, "A similar folder name cannot supply an unrelated game.");
            File.WriteAllText(Path.Combine(project, "app.manifest"), "");
            Check(KanshanRunWindow.FindPage(current) == source, "Find the game for the current source build.");
            Check(KanshanRunWindow.FindPage(neighbor) == null, "Do not load another source version's game.");
            var bundled = MakeGame(current);
            Check(KanshanRunWindow.FindPage(current) == bundled, "The executable's own bundle takes precedence.");
            Check(KanshanRunWindow.FindPage(Path.Combine(root, "releases", "v" + ReleaseInfo.Version)) == null,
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
                int before = items.Count;
                pet.AddKanshanRun(Path.Combine(root, "missing"));
                Check(items.Count == before, "No entry for an absent game.");
                // This test EXE sits in a temporary installation with only the shipped runtime files.
                var launch = items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "看山快跑");
                launch.PerformClick();
                var game = app.Windows.OfType<KanshanRunWindow>().Single();
                var view = ((Grid)game.Content).Children.OfType<WebView2>().Single();
                Wait(() => view.CoreWebView2 != null && view.CoreWebView2.DocumentTitle.StartsWith("看山快跑"),
                    "The real packaged game loaded in the tray window.");
                Wait(() => Script(view, "!!document.querySelector('#action') && !document.querySelector('#action').disabled") == "true",
                    "The real sprite loaded and the start button is enabled.");
                Check(view.CoreWebView2.Source == "https://kanshan-run.invalid/index.html", "The native window hosts the local bundle.");
                CheckDotMotion(view);
                CheckScenery(view);
                // Send both presses between physics updates, as can happen on a 30 Hz display.
                // Observe the page's live game so this covers the keyboard handler as well as physics.
                Check(Script(view, @"(() => {
                    window.keepRound = 21;
                    document.querySelector('#action').click();
                    const prototype = KanshanRun.Game.prototype;
                    const jump = prototype.jump;
                    let game;
                    prototype.jump = function () { game = this; return jump.call(this); };
                    const key = (type, code) => document.querySelector('#screen').dispatchEvent(
                        new KeyboardEvent(type, { code, bubbles: true, cancelable: true }));
                    try {
                        key('keydown', 'ArrowUp');
                        key('keyup', 'ArrowUp');
                        game.tick(0.1);
                        key('keydown', 'ArrowDown');
                        key('keydown', 'ArrowUp');
                        game.tick(1 / 120);
                        return game.phase === 'running' && !game.player.grounded &&
                            game.player.y > KanshanRun.GROUND - 10 && game.velocityY < 0;
                    } finally {
                        key('keyup', 'ArrowUp');
                        key('keyup', 'ArrowDown');
                        prototype.jump = jump;
                    }
                })()") == "true", "An immediate drop then jump relaunches the runner through the page controls.");
                Wait(() => Script(view, "Number(document.querySelector('#coins').textContent)>0") == "true",
                    "The bundled game runs and collects the first token.");
                Wait(() => Script(view, "document.querySelector('#action').getAttribute('aria-keyshortcuts') === 'R'") == "true",
                    "After the first crash the retry button advertises R.");
                Check(Script(view, @"(() => {
                    const screen = document.querySelector('#screen');
                    const key = (code, options = {}) => {
                        for (const type of ['keydown', 'keyup'])
                            screen.dispatchEvent(new KeyboardEvent(type, { code, bubbles: true, cancelable: true, ...options }));
                    };
                    const retry = document.querySelector('#retry-key');
                    const distance = document.querySelector('#distance');
                    const score = distance.textContent;
                    for (const code of ['Space', 'ArrowUp', 'KeyW']) key(code);
                    key('KeyR', { repeat: true });
                    key('KeyR', { ctrlKey: true });
                    if (retry.hidden || distance.textContent !== score) return false;
                    key('KeyR');
                    return retry.hidden && document.querySelector('#overlay').hidden &&
                        distance.textContent === '0' && document.querySelector('#coins').textContent === '0';
                })()") == "true", "Only a new R shortcut restarts the crashed round and clears its score.");
                game.WindowState = WindowState.Minimized;
                launch.PerformClick();
                var current = view.ExecuteScriptAsync("window.keepRound");
                Wait(() => current.IsCompleted, "Read the resumed round.");
                Check(app.Windows.OfType<KanshanRunWindow>().Single() == game &&
                    game.WindowState == WindowState.Normal && current.GetAwaiter().GetResult() == "21",
                    "Repeated tray clicks restore the same round.");
                game.Close();
                launch.PerformClick();
                var fresh = app.Windows.OfType<KanshanRunWindow>().Single();
                Check(fresh != game && fresh.Owner == pet, "Closing and reopening creates a fresh owned window.");
                var freshView = ((Grid)fresh.Content).Children.OfType<WebView2>().Single();
                Wait(() => freshView.CoreWebView2 != null && freshView.CoreWebView2.DocumentTitle.StartsWith("看山快跑"),
                    "The renderer starts again after closing an earlier instance.");
                fresh.Close();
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
                Console.WriteLine("Kanshan runner discovery, tray, WebView and window lifetime passed.");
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
