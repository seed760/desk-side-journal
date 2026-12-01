using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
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

        private static void CheckReachable(PetWindow pet, Rect area, FrameworkElement control, string message)
        {
            Rect bounds = control.TransformToAncestor(pet).TransformBounds(new Rect(control.RenderSize));
            bounds.Offset(pet.Left, pet.Top);
            area.Inflate(1, 1); // Window placement may round to a device pixel.
            Check(bounds.Width > 0 && bounds.Height > 0 && area.Contains(bounds), message + " " + bounds);
        }

        [STAThread]
        public static void Main()
        {
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-hover-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(data);
            var official = new ZhihuOfficialClient((uri, key, token) => {
                string items = "";
                if (uri.AbsolutePath.EndsWith("/collections"))
                    items = "{\"Title\":\"鸟类观察\",\"Url\":\"https://zhuanlan.zhihu.com/p/1\"}";
                if (uri.AbsolutePath.EndsWith("/zhihu_search"))
                    items = "{\"Title\":\"怎么分辨两种鸟？\",\"AuthorName\":\"飞羽\",\"Url\":\"https://www.zhihu.com/question/77?utm_source=fixture\"}";
                return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[" + items + "]}}");
            });
            var account = new ZhihuAccountService(data, official);
            var panel = new DeskPanel(new CompanionService("test persona", data, account));
            var pet = new PetWindow(panel, data);
            try
            {
                var scene = (Grid)((Viewbox)pet.Content).Child;
                var dock = scene.Children.OfType<Border>().Single(b => b.Child is WrapPanel);
                var buttons = ((WrapPanel)dock.Child).Children.OfType<Button>().ToList();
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
                RunDispatcher(TimeSpan.FromMilliseconds(20));
                var reply = scene.Children.OfType<Border>().Single(b => b.Child is TextBlock);
                Check(reply.IsVisible && ((TextBlock)reply.Child).Text == "看这里", "An awake launch shows just the short greeting");
                double width = figure.Width, height = figure.Height;
                Check(PetWindow.HitsKanshan(new Point(width * .16, height * .73), new Size(width, height)) &&
                    !PetWindow.HitsKanshan(new Point(width * .55, height * .36), new Size(width, height)),
                    "The Q figure places Kanshan beside the girl and outside her face");
                var heart = scene.Children.OfType<System.Windows.Shapes.Path>().Single();
                pet.GreetKanshan();
                RunDispatcher(TimeSpan.FromMilliseconds(230));
                Check(heart.Opacity > 0 && !heart.IsHitTestVisible && figure.Width == width && figure.Height == height &&
                    figure.RenderTransform.Value.IsIdentity,
                    "Greeting Kanshan shows a heart without resizing or blocking the figure");
                pet.GreetKanshan();
                RunDispatcher(TimeSpan.FromMilliseconds(1060));
                Check(heart.Opacity == 0, "A repeated tap completes and clears the greeting");
                pet.GreetKanshan();
                sleep.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(DesktopPreferences.Load(data).Sleeping && AutomationProperties.GetName(sleep).StartsWith("叫醒"),
                    "Sleep updates state and wake action");
                pet.GreetKanshan();
                RunDispatcher(TimeSpan.FromMilliseconds(250));
                Check(pet.CurrentAction == PetAction.Sleep && heart.Opacity == 0, "Sleep cancels and blocks greetings");
                pet.Hide(); pet.Recall();
                Check(reply.IsVisible && ((TextBlock)reply.Child).Text == "看这里" && DesktopPreferences.Load(data).Sleeping,
                    "Reopening a sleeping pet uses the opening greeting and preserves rest");
                sleep.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(!DesktopPreferences.Load(data).Sleeping, "Wake via same button");
                pet.Recall();
                Check(reply.IsVisible && ((TextBlock)reply.Child).Text == "看这里", "Relaunching the running pet uses the opening greeting");
                dock.Visibility = Visibility.Visible;
                buttons.Last().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(dock.Visibility != Visibility.Visible, "Escape command dismisses tools");

                var card = ZhihuKnowledgeSeeds.Create().First();
                pet.DisplayKnowledge(card);
                var tip = scene.Children.OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "KanshanKnowledge");
                var widgets = ((Grid)tip.Child).Children;
                Check(tip.Visibility == Visibility.Visible && widgets.OfType<TextBlock>().Any(t => t.Text == card.Text),
                    "Knowledge card renders its complete fact");
                var arrow = widgets.OfType<Button>().Single(b => Object.Equals(b.Content, "↗"));
                Check(Object.Equals(arrow.Tag, card.Url) && AutomationProperties.GetName(arrow).Contains(card.Title),
                    "Source arrow opens the displayed fact's own original answer");
                widgets.OfType<Button>().Single(b => Object.Equals(b.Content, "×"))
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(tip.Visibility == Visibility.Hidden, "Dismiss knowledge card");

                var hot = new ZhihuKnowledgeCard { Title = "怎么分辨两种鸟？", Text = "羽色接近时，可以对照鸟的嘴形和尾羽。", Url = "https://www.zhihu.com/question/77", Author = "飞羽" };
                panel.Knowledge.AcceptHotPage(new[] { hot });
                pet.RequestKnowledge(true);
                for (int i=0; i<40 && !tip.IsVisible; i++) RunDispatcher(TimeSpan.FromMilliseconds(50));
                Check(tip.Visibility == Visibility.Visible && Object.Equals(arrow.Tag,hot.Url) &&
                    widgets.OfType<TextBlock>().Any(t => t.Text.Contains("羽")), "Clicking Kanshan shows a public hot topic before connecting or enabling autonomous reading");

                var area = SystemParameters.WorkArea;
                ((TextBlock)reply.Child).Text = new String('聊', 34) + "…  ↗";
                foreach (double x in new[] { area.Left - 90, area.Right - pet.Width + 90 })
                foreach (double y in new[] { area.Top - 150, area.Bottom - pet.Height + 128 })
                {
                    pet.Left = x; pet.Top = y;
                    RunDispatcher(TimeSpan.FromMilliseconds(20));
                    dock.Visibility = tip.Visibility = reply.Visibility = Visibility.Visible;
                    pet.UpdateLayout();
                    foreach (var btn in buttons) CheckReachable(pet, area, btn, "Edge shortcut remains reachable");
                    CheckReachable(pet, area, reply, "Edge reply remains readable");
                    CheckReachable(pet, area, arrow, "Edge knowledge source remains reachable");
                }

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
                Console.WriteLine("Hover tests passed: Q-art toy hotspot, greeting animation, sleep/wake, knowledge card and shortcut lifecycle.");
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
