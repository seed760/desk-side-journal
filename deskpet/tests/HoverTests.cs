using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace ZhihuPet
{
    internal static class HoverTests
    {
        private static void Check(bool pass, string message)
        {
            if (!pass) throw new Exception(message);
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
                sleep.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(DesktopPreferences.Load(data).Sleeping && AutomationProperties.GetName(sleep).StartsWith("叫醒"),
                    "Sleep updates state and wake action");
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
                Console.WriteLine("Hover tests passed: seven action hints, sleep/wake, dismiss, blocked-focus lifecycle.");
            }
            finally
            {
                pet.Cleanup(); panel.ShutdownPanel();
                foreach (string file in Directory.GetFiles(data)) File.Delete(file);
                Directory.Delete(data);
            }
        }
    }
}
