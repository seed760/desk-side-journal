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
    internal static class KanshanGameLauncherTests
    {
        private static void Check(bool yes, string reason)
        {
            if (!yes) throw new Exception(reason);
        }

        private static string MakeGame(string directory, string folder)
        {
            string game = Path.Combine(directory, "minigames", folder);
            Directory.CreateDirectory(game);
            string page = Path.Combine(game, "index.html");
            File.WriteAllText(page, "<!doctype html><script src='game.js'></script>");
            File.WriteAllText(Path.Combine(game, "game.js"), "document.title = '" + folder + "';");
            return page;
        }

        private static void CheckPaths(string root)
        {
            string project = Path.Combine(root, "deskpet");
            string current = Path.Combine(project, "dist", "v" + ReleaseInfo.Version);
            string neighbor = Path.Combine(project, "dist", "v0.0.0");
            string folder = "kanshan-fight";
            var source = MakeGame(project, folder);
            Check(KanshanGameWindow.FindPage(current, folder) == null, "A similar folder name cannot supply an unrelated game.");
            File.WriteAllText(Path.Combine(project, "app.manifest"), "");
            Check(KanshanGameWindow.FindPage(current, folder) == source, "Find the game for the current source build.");
            Check(KanshanGameWindow.FindPage(neighbor, folder) == null, "Do not load another source version's game.");
            var bundled = MakeGame(current, folder);
            Check(KanshanGameWindow.FindPage(current, folder) == bundled, "The executable's own bundle takes precedence.");
            Check(KanshanGameWindow.FindPage(Path.Combine(root, "releases", "v" + ReleaseInfo.Version), folder) == null,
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

        private static WebView2 GameView(KanshanGameWindow window, string folder)
        {
            var view = ((Grid)window.Content).Children.OfType<WebView2>().Single();
            Wait(() => view.CoreWebView2 != null && view.CoreWebView2.DocumentTitle == folder,
                "Load the relative offline script for " + folder);
            Check(view.Source.Host == folder + ".invalid", "Keep a stable origin for " + folder);
            return view;
        }

        private static string RunScript(WebView2 view, string script)
        {
            var task = view.ExecuteScriptAsync(script);
            Wait(() => task.IsCompleted, "Complete the game window probe.");
            return task.GetAwaiter().GetResult();
        }

        private static void CheckMenus(Application app, string root)
        {
            string data = Path.Combine(root, "data");
            var service = new CompanionService("test", data);
            var panel = new DeskPanel(service);
            var pet = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false };
            var install = Path.Combine(root, "installed");
            try
            {
                pet.Show();
                var tray = (DesktopTray)typeof(PetWindow).GetField("tray",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pet);
                var items = tray.ContextMenuStrip.Items;
                int before = items.Count;
                pet.AddKanshanGames(install);
                Check(items.Count == before, "No entry for an absent game.");
                MakeGame(install, "kanshan-run");
                pet.AddKanshanGames(install);
                MakeGame(install, "kanshan-fight");
                pet.AddKanshanGames(install);
                Check(items.Count == before + 2, "One menu item per installed game.");
                items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "看山快跑").PerformClick();
                var runner = app.Windows.OfType<KanshanGameWindow>().Single();
                var runnerView = GameView(runner, "kanshan-run");
                Check(RunScript(runnerView, "localStorage.setItem('test-balance', '6'); 1") == "1", "Prepare the runner profile.");

                var menu = (ContextMenu)typeof(PetWindow).GetMethod("BuildPetMenu", BindingFlags.Instance |
                    BindingFlags.NonPublic).Invoke(pet, null);
                menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "看山快打").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var game = app.Windows.OfType<KanshanGameWindow>().Single(w => w.Title == "看山快打");
                var view = GameView(game, "kanshan-fight");
                Check(RunScript(view, "localStorage.getItem('test-balance')") == "null", "Games use separate storage.");
                Check(RunScript(view, "localStorage.setItem('test-balance', '50'); window.keepRound = 21") == "21",
                    "Establish an active round and a saved award.");
                game.WindowState = WindowState.Minimized;
                var launch = items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "看山快打");
                launch.PerformClick();
                Check(app.Windows.OfType<KanshanGameWindow>().Single(w => w.Title == "看山快打") == game &&
                    game.WindowState == WindowState.Normal && RunScript(view, "window.keepRound") == "21",
                    "The tray restores the round opened from the pet menu.");
                game.Close();
                launch.PerformClick();
                var fresh = app.Windows.OfType<KanshanGameWindow>().Single(w => w.Title == "看山快打");
                Check(fresh != game && fresh.Owner == pet, "Closing and reopening creates a fresh owned window.");
                var freshView = GameView(fresh, "kanshan-fight");
                Check(RunScript(freshView, "Number(localStorage.getItem('test-balance'))") == "50",
                    "The fight profile persists an award after reopening.");
                Check(RunScript(runnerView, "Number(localStorage.getItem('test-balance'))") == "6", "Runner stays open and unaffected.");
                fresh.Close();
                runner.Close();
            }
            finally { pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); }
        }

        [STAThread]
        internal static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "Kanshan-games-" + Guid.NewGuid().ToString("N"));
            try
            {
                CheckPaths(root);
                CheckMenus(new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }, root);
                Console.WriteLine("Kanshan game discovery, both menus, offline WebViews and persistent profiles passed.");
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
