using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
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
        private sealed class DictationFixture : IDictation
        {
            internal int Calls;
            public void Start(Action<string> onText, Action<string> onFailure) { Calls++; onText("听写测试"); }
            public void Stop() { }
            public void Dispose() { }
        }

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

        private static void CheckTools(Window mini, DeskPanel panel)
        {
            var buttons = Find<Button>(mini).ToArray();
            string[] names = { "语音输入", "查看完整对话", "连接与人设设置", "收起（Esc）", "发送" };
            Check(buttons.Select(AutomationProperties.GetName).SequenceEqual(names), "Five actions in visual reading order");
            Check(buttons.All(b => b.Focusable && b.IsTabStop && b.ActualWidth >= 24 && b.ActualHeight >= 24 &&
                Equals(b.ToolTip, AutomationProperties.GetName(b))), "Named, keyboard reachable targets");
            var icons = buttons.Select(b => ((Image)b.Content).Source).ToArray();
            Check(icons.All(i => i is DrawingImage && i.IsFrozen) && icons.Distinct().Count() == buttons.Length,
                "Each action has its own scalable drawing");
            Check(!buttons.Last().IsEnabled, "Empty entry cannot be sent");
            // Exercise the same notification used by the speech recognizer, without requiring a microphone.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var listening = typeof(DeskPanel).GetField("listening", flags);
            var refresh = typeof(DeskPanel).GetMethod("ShowVoiceButtonState", flags);
            listening.SetValue(panel, true); refresh.Invoke(panel, null);
            Check(AutomationProperties.GetName(buttons[0]) == "停止听写" && ((Image)buttons[0].Content).Source != icons[0],
                "Listening shows a named stop action");
            listening.SetValue(panel, false); refresh.Invoke(panel, null);
            Check(((Image)buttons[0].Content).Source == icons[0], "Dictation ending restores the microphone");
        }

        private static void CheckCancel(Window mini, CompanionService service)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                service.SaveProfile(null, "慢速本地测试", "http://127.0.0.1:" + port, "test", "", true);
                Find<TextBox>(mini).Single().Text = "可取消的消息";
                Click(mini, "发送");
                var stop = Find<Button>(mini).Single(b => AutomationProperties.GetName(b) == "取消发送");
                Check(((Image)stop.Content).Source == ChatTools.StopSend && stop.IsEnabled, "In-flight send becomes stop");
                Click(mini, "取消发送");
                var time = System.Diagnostics.Stopwatch.StartNew();
                while (!Find<TextBox>(mini).Single().IsEnabled && time.ElapsedMilliseconds < 4000) Layout(mini);
                Check(Find<TextBox>(mini).Single().Text == "可取消的消息" &&
                    Find<Button>(mini).Any(b => AutomationProperties.GetName(b) == "发送" && ((Image)b.Content).Source == ChatTools.Send),
                    "Cancelling restores both the draft and send icon");
            }
            finally { listener.Stop(); }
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
                int microphonePrompts = 0;
                bool allowVoice = false;
                var dictation = new DictationFixture();
                var permissions = new DevicePermissions(temp,(window,feature) => {
                    Check(feature == DeviceFeature.Microphone, "Only microphone consent for dictation"); microphonePrompts++; return allowVoice;
                });
                panel = new DeskPanel(service,permissions,dictation) { Opacity = 0 };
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
                var hint = Find<TextBlock>(mini).Single(t => t.Text == "说点什么…");
                Check(input.FontFamily.Equals(Paper.Face) && hint.FontFamily.Equals(input.FontFamily) &&
                    hint.FontSize == input.FontSize && hint.FontWeight == input.FontWeight,
                    "The Chinese prompt and the text replacing it use the same bundled round typeface");
                string preview = Environment.GetEnvironmentVariable("ZHIHUDESKPET_MINI_PREVIEW");
                if (!string.IsNullOrWhiteSpace(preview))
                {
                    var snapshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(mini.ActualWidth * 2),
                        (int)Math.Ceiling(mini.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
                    snapshot.Render((Visual)mini.Content);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(snapshot));
                    using (var file = File.Create(preview)) png.Save(file);
                }
                Check(!panel.IsVisible && mini.Width <= 250 && mini.ActualHeight < 105, "Compact start");
                CheckTools(mini, panel);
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
                Check(!Find<TextBlock>(panel).Any(t => t.Text.Contains("deepseek-flash")), "Provider label stays out of the chat footer.");
                var mic = Find<Button>(panel).Single(b => Equals(b.Content,"语音"));
                mic.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                Check(microphonePrompts == 1 && permissions.Get(DeviceFeature.Microphone) == false &&
                    Find<TextBox>(panel).Any(t => t.Text == "下次还想聊的事" && t.IsEnabled), "Declining dictation preserves typed input.");
                panel.OpenMiniChat(area, toy);
                Layout(mini);
                Check(!panel.IsVisible && Find<TextBox>(mini).Single().Text == "下次还想聊的事", "Return to mini");
                Click(mini,"语音输入");
                Check(microphonePrompts == 1 && dictation.Calls == 0 && Find<TextBlock>(mini).Any(t => t.Text.Contains("键盘输入")), "Both chat surfaces share the microphone choice.");
                allowVoice = true; permissions.Set(DeviceFeature.Microphone,null);
                Click(mini, "语音输入"); Click(mini, "语音输入");
                Check(microphonePrompts == 2 && dictation.Calls == 2 && Find<TextBox>(mini).Single().Text.Contains("听写测试"),
                    "After one grant, each tap dictates directly into the editable draft.");
                Click(mini, "连接与人设设置");
                Check(!mini.IsVisible && panel.IsVisible, "Settings button opens full panel");
                panel.OpenMiniChat(area, toy);
                Layout(mini);
                Click(mini, "收起（Esc）");
                Check(!panel.IsMiniChatVisible, "Dismiss mini");
                panel.OpenMiniChat(area, toy);
                Check(panel.IsMiniChatVisible, "Reopen mini");
                CheckCancel(mini, service);
                var edge = DeskPanel.MiniPosition(new Rect(-1200, 0, 1200, 768),
                    new Rect(-110, 702, 105, 66), 248, 150);
                Check(edge.X <= -248 && edge.X >= -1200 && edge.Y + 150 <= 768, "Bottom/secondary monitor clamp");
                Console.WriteLine("Panel tests passed: compact layout, vector toolbar, dictation states, cancelled send, drafts, navigation and monitor placement.");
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
