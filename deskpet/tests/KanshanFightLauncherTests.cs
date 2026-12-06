using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;

namespace ZhihuPet
{
    internal static class KanshanFightLauncherTests
    {
        private static void Check(bool condition, string why)
        {
            if (!condition) throw new Exception(why);
        }

        private static IEnumerable<T> Find<T>(DependencyObject node) where T : DependencyObject
        {
            if (node is T) yield return (T)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
        }

        private static void Wait(Func<bool> done, string why)
        {
            var watch = Stopwatch.StartNew();
            while (!done()) {
                if (watch.Elapsed.TotalSeconds > 45) throw new Exception(why);
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(30);
            }
        }

        private static string Script(WebView2 view, string script)
        {
            var pending = view.ExecuteScriptAsync(script);
            Wait(() => pending.IsCompleted, "The fight page did not respond.");
            return pending.GetAwaiter().GetResult();
        }

        private static void Click(DeskPanel panel, string name)
        {
            panel.UpdateLayout();
            var button = Find<Button>(panel).Single(b => AutomationProperties.GetName(b) == name || Equals(b.Content, name));
            Check(button.IsEnabled, name + " should be available.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.UpdateLayout();
        }

        private static void PlayToResult(WebView2 view, int round, bool attack)
        {
            // Start from the real round button. Reapply held controls after a focus-loss pause
            // so that WebView focus changes on a test desktop don't alter the first bout.
            Script(view, @"(() => {
                const act = document.getElementById('action');
                act.click();
                window.driveBout = setInterval(() => {
                    if (document.getElementById('message').textContent === '暂停' &&
                        !document.getElementById('overlay').hidden) act.click();
                    if (document.getElementById('overlay').hidden && " + (attack ? "true" : "false") + @") {
                        for (const code of ['ArrowRight','KeyJ'])
                            window.dispatchEvent(new KeyboardEvent('keydown', {code, bubbles:true}));
                    }
                }, 80);
            })()");
            var expectedChip = "document.querySelector('[data-round=\"" + round + "\"]').dataset.result";
            try {
                Wait(() => Script(view, "!!(" + expectedChip + ") && !document.getElementById('action').disabled") == "true",
                    "The round did not reach the confirmed result screen.");
            } finally {
                Script(view, "clearInterval(window.driveBout)");
            }
            Check(Script(view, expectedChip) == (attack ? "\"win\"" : "\"loss\""),
                "The completed round has the expected winner.");
        }

        private static void Exercise(Application app, string data)
        {
            var service = new CompanionService("虚构的快打测试", data);
            var panel = new DeskPanel(service);
            var pet = new PetWindow(panel, data) { ShowActivated = false };
            try {
                pet.Show();
                pet.OpenPage("game");
                Click(panel, "打开看山快打");
                var fight = app.Windows.OfType<Window>().Single(w => w.Title == "看山快打");
                var view = ((Grid)fight.Content).Children.OfType<WebView2>().Single();
                Wait(() => view.CoreWebView2 != null && view.CoreWebView2.DocumentTitle.StartsWith("看山快打") &&
                    Script(view, "document.getElementById('action')?.textContent.includes('上擂台')") == "true",
                    "The bundled fight never reached its start screen.");
                Check(view.Source.Host == "kanshan-fight.invalid" &&
                    Script(view, "!document.body.innerText.includes('我的蓝币') && !document.getElementById('balance')") == "true",
                    "The journal opens the fight itself, without a separate balance.");
                Script(view, "document.getElementById('sound').click()");
                Click(panel, "商店");
                fight.Activate();
                PlayToResult(view, 1, true);
                Check(Script(view, "document.getElementById('detail').textContent.includes('50 Token 币已存入商店')") == "true" &&
                    service.CoinPurse.Balance == 50, "One actual KO awards 50 in the shared wallet immediately.");
                panel.UpdateLayout();
                Check(Find<Border>(panel).Any(b => AutomationProperties.GetName(b) == "Token 币余额 50"),
                    "A shop left open behind the fight displays the earnings.");
                Script(view, "window.chrome.webview.postMessage('finish:50')");
                PlayToResult(view, 2, false);
                PlayToResult(view, 3, false);
                Check(Script(view, "document.getElementById('message').textContent === '三局收官' && document.getElementById('detail').textContent.includes('共获 50')") == "true" &&
                    service.CoinPurse.Balance == 50, "Two losses and a replayed finish never increase the balance.");
                fight.Close();
                Click(panel, "游戏"); Click(panel, "打开看山快打");
                Check(app.Windows.OfType<Window>().Any(w => w.Title == "看山快打" && w != fight) &&
                    new CompanionService("虚构的快打测试", data).CoinPurse.Balance == 50, "Reopening uses the saved shared balance.");
            } finally { pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); }
        }

        [STAThread]
        internal static int Main()
        {
            var data = Path.Combine(Path.GetTempPath(), "Kanshan-fight-" + Guid.NewGuid().ToString("N"));
            try {
                Exercise(new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }, data);
                Console.WriteLine("Kanshan fight: journal launch, three real bouts, shared shop payout, duplicate and restart passed.");
                return 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally {
                // Edge may need a moment to finish releasing the profile.
                for (int i = 0; i < 40 && Directory.Exists(data); i++) {
                    try { Directory.Delete(data, true); }
                    catch (IOException) { Thread.Sleep(150); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(150); }
                }
            }
        }
    }
}
