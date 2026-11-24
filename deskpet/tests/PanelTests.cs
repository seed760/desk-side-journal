using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class PanelTests
    {
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var item in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return item;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            window.UpdateLayout();
        }

        private static void Click(Window window, string accessibleName)
        {
            var button = Find<Button>(window).Single(item => AutomationProperties.GetName(item) == accessibleName);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Layout(window);
        }

        [STAThread]
        public static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string temp = Path.Combine(Path.GetTempPath(), "ZhihuDeskPet-input-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            try
            {
                var service = new CompanionService("测试人设", temp);
                panel = new DeskPanel(service) { Opacity = 0 };
                var area = SystemParameters.WorkArea;
                var toy = new Rect(area.Right - 145, area.Bottom - 280, 140, 270);
                // Keep the two integration-test windows invisible to the user.
                var init = typeof(DeskPanel).GetMethod("InitializeMiniWindow",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                init.Invoke(panel, null);
                var mini = app.Windows.Cast<Window>().Single(w => w != panel);
                mini.Opacity = 0;
                panel.OpenMiniChat(area, toy);
                Layout(mini);
                var input = Find<TextBox>(mini).Single();
                string preview = Environment.GetEnvironmentVariable("ZHIHUDESKPET_MINI_PREVIEW");
                if (!string.IsNullOrWhiteSpace(preview))
                {
                    var snapshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(mini.ActualWidth),
                        (int)Math.Ceiling(mini.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    snapshot.Render((Visual)mini.Content);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(snapshot));
                    using (var file = File.Create(preview)) png.Save(file);
                }
                Check(!panel.IsVisible && mini.Width <= 250 && mini.ActualHeight < 105, "Compact start");
                double initial = mini.ActualHeight;
                input.Text = "第一行\r\n第二行";
                Layout(mini);
                double two = mini.ActualHeight;
                Check(two > initial + 8, "Second line grows");
                input.Text = new string('知', 180);
                Layout(mini);
                double capped = mini.ActualHeight;
                Check(capped > two && capped < initial + 105, "Wrapped input grows and stays bounded: " + capped);
                input.Text = new string('学', 500);
                Layout(mini);
                Check(mini.ActualHeight == capped, "Maximum input height");
                input.Text = "下次还想聊的事";
                Layout(mini);
                Check(mini.ActualHeight == initial, "Shrinks on delete");
                Click(mini, "发送");
                Check(input.Text == "下次还想聊的事" && Find<TextBlock>(mini).Any(t => t.Text.Contains("密钥")), "No-key hint preserves draft");
                Click(mini, "查看完整对话");
                Check(panel.IsVisible && !mini.IsVisible, "History opens as full panel");
                Layout(panel);
                Check(Find<TextBox>(panel).Any(t => t.Text == "下次还想聊的事"), "Draft shared with history");
                panel.OpenMiniChat(area, toy);
                Layout(mini);
                Check(!panel.IsVisible && Find<TextBox>(mini).Single().Text == "下次还想聊的事", "Return to mini");
                panel.Navigate("settings");
                Check(!mini.IsVisible, "Tools release mini window");
                panel.OpenMiniChat(area, toy);
                Layout(mini);
                Click(mini, "收起（Esc）");
                Check(!panel.IsMiniChatVisible, "Dismiss mini");
                panel.OpenMiniChat(area, toy);
                Check(panel.IsMiniChatVisible, "Reopen mini");
                var edge = DeskPanel.MiniPosition(new Rect(-1200, 0, 1200, 768),
                    new Rect(-110, 702, 105, 66), 248, 150);
                Check(edge.X <= -248 && edge.X >= -1200 && edge.Y + 150 <= 768, "Bottom/secondary monitor clamp");
                Console.WriteLine("Panel tests passed: compact window, wrapping, cap, shrink, draft, missing key, history, dismiss, monitor placement.");
                return 0;
            }
            catch (Exception ex)
            {
                for (Exception item = ex; item != null; item = item.InnerException)
                    Console.Error.WriteLine(item.GetType().FullName + ": " + item.Message + "\n" + item.StackTrace);
                return 1;
            }
            finally
            {
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(temp))
                {
                    foreach (string file in Directory.GetFiles(temp)) File.Delete(file);
                    Directory.Delete(temp);
                }
            }
        }
    }
}
