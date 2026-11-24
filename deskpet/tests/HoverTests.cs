using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class HoverTests
    {
        private static void Check(bool pass, string message)
        {
            if (!pass) throw new Exception(message);
        }

        private static void RunDispatcher(TimeSpan delay)
        {
            var loop = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = delay };
            timer.Tick += delegate { timer.Stop(); loop.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(loop);
        }

        [STAThread]
        public static void Main()
        {
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-hover-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(data);
            var panel = new DeskPanel(new CompanionService("test persona", data));
            var pet = new PetWindow(panel, data);
            try
            {
                var scene = (Grid)((Viewbox)pet.Content).Child;
                var dock = scene.Children.OfType<Border>().Single(b => b.Child is StackPanel);
                var buttons = ((StackPanel)dock.Child).Children.OfType<Button>().ToList();
                Check(buttons.Count == 7, "Seven hover commands");
                string[] names = { "L", "D", "F", "G", "W", "Z", "Esc" };
                for (int i = 0; i < buttons.Count; i++)
                {
                    var keyName = AutomationProperties.GetName(buttons[i]);
                    Check(keyName.EndsWith(names[i]), "Visible key matches shortcut");
                }
                var sleep = buttons.Single(b => AutomationProperties.GetName(b).EndsWith("Z"));
                var figure = scene.Children.OfType<Image>().Single();
                // WPF advances animation clocks on a presented visual tree.
                pet.Opacity = 0; pet.IsHitTestVisible = false; pet.Topmost = false;
                pet.Show();
                var idle = figure.Source;
                double width = figure.Width, height = figure.Height;
                Check(PetWindow.HitsKanshan(new Point(width * .43, height * .42), new Size(width, height)) &&
                    !PetWindow.HitsKanshan(new Point(width * .45, height * .18), new Size(width, height)),
                    "The same layout places the toy hotspot on the plush and excludes the face");
                var motion = KanshanHug.Motion;
                Check(motion.IsFrozen && motion.KeyFrames.Count == 15 && motion.FillBehavior == FillBehavior.Stop &&
                    motion.Duration.TimeSpan == TimeSpan.FromMilliseconds(1360), "One full hug, hold, and release");
                for (int i = 0; i < 8; i++)
                {
                    var sprite = (BitmapSource)motion.KeyFrames[i].Value;
                    Check(sprite.IsFrozen && sprite.PixelWidth == 328 && sprite.PixelHeight == 565 &&
                        motion.KeyFrames[i].KeyTime.TimeSpan == TimeSpan.FromMilliseconds(80 * i) &&
                        Object.ReferenceEquals(sprite, motion.KeyFrames[14 - i].Value), "Consistent registered frame " + i);
                }
                pet.PlayHug();
                RunDispatcher(TimeSpan.FromMilliseconds(80));
                Check(figure.Source != idle && figure.Width == width && figure.Height == height, "Playing keeps the pet anchored");
                pet.PlayHug();
                RunDispatcher(TimeSpan.FromMilliseconds(1580));
                Check(figure.Source == idle, "A repeated tap still restores the idle PNG");
                pet.PlayHug();
                sleep.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(DesktopPreferences.Load(data).Sleeping && AutomationProperties.GetName(sleep).StartsWith("叫醒"),
                    "Sleep updates state and wake action");
                pet.PlayHug();
                Check(figure.Source == idle, "Sleep cancels and blocks hugs");
                sleep.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(!DesktopPreferences.Load(data).Sleeping, "Wake via same button");
                dock.Visibility = Visibility.Visible;
                buttons.Last().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(dock.Visibility != Visibility.Visible, "Escape command dismisses tools");

                var card = ZhihuKnowledgeSeeds.Create().First();
                pet.DisplayKnowledge(card);
                var tip = scene.Children.OfType<Border>().Single(b => b.Child is Grid);
                var widgets = ((Grid)tip.Child).Children;
                Check(tip.Visibility == Visibility.Visible && widgets.OfType<TextBlock>().Any(t => t.Text == card.Text),
                    "Knowledge card renders its complete fact");
                var arrow = widgets.OfType<Button>().Single(b => Object.Equals(b.Content, "↗"));
                Check(Object.Equals(arrow.Tag, card.Url) && AutomationProperties.GetName(arrow).Contains(card.Title),
                    "Source arrow opens the displayed fact's own original answer");
                widgets.OfType<Button>().Single(b => Object.Equals(b.Content, "×"))
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(tip.Visibility == Visibility.Hidden, "Dismiss knowledge card");

                // Exercise Win32 hook creation/teardown on an invisible test HWND. The guard always reports
                // an editing target, so this test never binds a real user's bare-letter shortcuts.
                using (var source = new HwndSource(new HwndSourceParameters("ZhihuPet-HoverTest") { WindowStyle = 0 }))
                using (var keys = new HoverShortcuts(source, () => false, k => { throw new Exception("Unexpected action"); }, () => { }))
                {
                    keys.SetActive(true); keys.Refresh();
                    Check(!HoverShortcuts.Keys.Any(keys.Available), "Blocked input focus must leave all keys free");
                    keys.SetActive(false); keys.Refresh();
                    Check(!HoverShortcuts.Keys.Any(keys.Available), "Leaving hover disarms keys");
                }
                Console.WriteLine("Hover tests passed: toy hotspot, hug timing, idle restore, action hints, sleep/wake, knowledge card and shortcut lifecycle.");
            }
            finally
            {
                pet.Hide(); pet.Cleanup(); panel.ShutdownPanel();
                foreach (string file in Directory.GetFiles(data)) File.Delete(file);
                Directory.Delete(data);
            }
        }
    }
}
