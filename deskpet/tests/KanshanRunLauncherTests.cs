using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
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

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
                var child=VisualTreeHelper.GetChild(root,i);
                if (child is T) yield return (T)child;
                foreach (var item in Find<T>(child)) yield return item;
            }
        }

        private static void BuyCandy(DeskPanel panel, CompanionService service)
        {
            var who=service.ActivePersona.Id;
            int score=service.RelationshipFor(who).Score;
            int joy=service.AffectFor(who,DateTime.UtcNow).Joy;
            panel.Navigate("game"); panel.Show(); panel.UpdateLayout();
            var candy=Find<Button>(panel).Single(b=>Equals(b.Content,"送奶糖 · 3"));
            Check(candy.IsEnabled && Find<TextBlock>(panel).Any(t=>t.Text=="Token 币  3"),"Runner earnings can be spent in the notebook game page");
            candy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.UpdateLayout();
            Check(service.CoinPurse.Balance==0 && service.AffectFor(who,DateTime.UtcNow).Joy>joy &&
                service.RelationshipFor(who).Score==score,"Buying candy with real runner coins lifts mood and preserves intimacy");
            Check(Find<TextBlock>(panel).Any(t=>t.Text=="已送出奶糖。") && Find<TextBlock>(panel).Any(t=>t.Text=="Token 币  0") &&
                !Find<Button>(panel).Single(b=>Equals(b.Content,"送奶糖 · 3")).IsEnabled,"The purchase updates the visible balance, feedback and affordability");
        }

        private static void CheckTray(Application app, string root)
        {
            string data = Path.Combine(root, "data");
            var service = new CompanionService("test", data);
            var panel = new DeskPanel(service);
            var pet = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false };
            var install = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runner-fixture");
            try
            {
                pet.Show();
                var tray = (DesktopTray)typeof(PetWindow).GetField("tray",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pet);
                var items = tray.ContextMenuStrip.Items;
                int before = items.Count;
                pet.AddKanshanRun(Path.Combine(root,"empty-install"));
                Check(items.Count == before, "No entry for an absent game.");
                pet.AddKanshanRun(install);
                var launch = items.OfType<Forms.ToolStripMenuItem>().Last(i => i.Text == "看山快跑");
                launch.PerformClick();
                var game = app.Windows.OfType<KanshanRunWindow>().Single();
                var view = ((Grid)game.Content).Children.OfType<WebView2>().Single();
                Wait(() => view.CoreWebView2 != null && view.CoreWebView2.DocumentTitle == "看山快跑",
                    "The runner opens its production offline page and relative assets.");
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
                var result = view.ExecuteScriptAsync("document.getElementById('result').textContent.includes('捡到 3 枚 Token') && document.getElementById('message').textContent==='撞到啦！'");
                Wait(() => result.IsCompleted, "The visible result is available");
                Check(result.GetAwaiter().GetResult()=="true","The game and the purse report the same three coins");
                game.WindowState = WindowState.Minimized;
                launch.PerformClick();
                var current = view.ExecuteScriptAsync("document.getElementById('action').textContent.includes('再跑一次')");
                Wait(() => current.IsCompleted, "Read the resumed round.");
                Check(app.Windows.OfType<KanshanRunWindow>().Single() == game &&
                    game.WindowState == WindowState.Normal && current.GetAwaiter().GetResult() == "true",
                    "Repeated tray clicks restore the same round.");
                Check(service.CoinPurse.Balance == 3, "Reopening an active window never pays again.");
                game.Close();
                launch.PerformClick();
                var fresh = app.Windows.OfType<KanshanRunWindow>().Single();
                Check(fresh != game && fresh.Owner == pet, "Closing and reopening creates a fresh owned window.");
                var freshView = ((Grid)fresh.Content).Children.OfType<WebView2>().Single();
                Wait(() => freshView.CoreWebView2 != null && freshView.CoreWebView2.DocumentTitle == "看山快跑",
                    "The renderer starts again after closing an earlier instance.");
                fresh.Close();
                BuyCandy(panel,service);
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
                Console.WriteLine("Kanshan runner discovery, tray launch, three real pickups, collision payout, window lifetime and notebook candy purchase passed.");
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
