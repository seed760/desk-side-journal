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
            internal bool DeviceFails;
            public void Start(Action<string> onText, Action<string> onFailure)
            { Calls++; if (DeviceFails) onFailure(VoiceInput.NoMicrophone); else onText("听写测试"); }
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

        private static void CheckContextMeter(Window window, CompanionService service)
        {
            var input = Find<TextBox>(window).Single(t => AutomationProperties.GetName(t) == "聊天输入框");
            var send = Find<Button>(window).Single(b => AutomationProperties.GetName(b) == "发送" || Equals(b.Content, "发送"));
            var ring = Find<ContextInkRing>(window).Single();
            var quill = Find<ContextQuill>(window).Single();
            double sendX = send.TranslatePoint(new Point(), window).X;
            Check(ring.TranslatePoint(new Point(ring.ActualWidth, 0), window).X <= sendX &&
                quill.TranslatePoint(new Point(), window).X >= input.TranslatePoint(new Point(input.ActualWidth, 0), window).X,
                "Meter sits left of send; the quill has its own space past the editable text");
            Check(!quill.IsHitTestVisible && !quill.Focusable && !ring.Focusable, "Meter does not capture editor input");

            string original = input.Text;
            double lastInk = -1;
            foreach (string text in new[] { original, new string('猫', 800), original }) {
                input.Text = text;
                var expected = service.GetContextUsage(text);
                double ink = 1 - Math.Min(1, expected.UsedTokens / (double)expected.CapacityTokens);
                // The Beijing clock in otherwise identical prompts can change by a few tokens between snapshots.
                double tolerance = 6.0 / expected.CapacityTokens;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while ((ring.ToolTip == null || Math.Abs(ink - quill.InkRemaining) > tolerance) && watch.ElapsedMilliseconds < 4000) {
                    Layout(window); System.Threading.Thread.Sleep(15);
                }
                Check(ring.ToolTip != null && Math.Abs(ink - quill.InkRemaining) <= tolerance,
                    "Visible ink tracks the actual context snapshot for this editor: " + window.Title + " draft=" + text.Length +
                    " expected=" + ink + " actual=" + quill.InkRemaining + " hint=" + ring.ToolTip);
                int shown = (int)Math.Round((1 - quill.InkRemaining) * expected.CapacityTokens);
                Check(((string)ring.ToolTip).Contains(" " + shown.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " / "),
                    "The number and ink come from exactly the same snapshot");
                if (lastInk >= 0) Check(text == original ? ink > lastInk : ink < lastInk, "Ink moves in both directions as the request size changes");
                lastInk = ink;
            }
            var sample = new ContextInkRing(true);
            var label = Find<TextBlock>(sample).Single();
            sample.ShowUsage(new ContextUsageSnapshot {UsedTokens=3000,CapacityTokens=1000000,IsEstimated=true,CapacityIsEstimated=true,LastReplyTokens=12100});
            Check(label.Text == "≈0.3%" && ((string)sample.ToolTip).Contains("预计") && ((string)sample.ToolTip).Contains("容量") &&
                ((string)sample.ToolTip).Contains("12,100") && ((string)sample.ToolTip).Contains("没有压缩摘要"),
                "Small percentages, estimated counts and estimated capacities remain legible");
            sample.ShowUsage(new ContextUsageSnapshot {UsedTokens=13996,CapacityTokens=1000000,CoveredRounds=13});
            Check(label.Text=="1.4%" && ((string)sample.ToolTip).Contains("上次聊天") &&
                ((string)sample.ToolTip).Contains("前 13 轮"), "Real low single-digit readings and actual compressed rounds are distinguishable");
            sample.ShowUsage(new ContextUsageSnapshot {UsedTokens=33132,CapacityTokens=1000000,IsSending=true});
            Check(label.Text=="3.3%" && ((string)sample.ToolTip).Contains("当前回合"),"Live measured input is identified");
            sample.ShowUsage(new ContextUsageSnapshot {UsedTokens=10000,CapacityTokens=10000});
            Check(label.Text == "100%" && ((string)sample.ToolTip).Contains("接口实测"), "Full circle can display an exact provider measurement");
            sample.ShowUsage(new ContextUsageSnapshot {UsedTokens=1,CapacityTokens=1000000,IsEstimated=true});
            Check(label.Text == "≈<0.1%", "Very small nonzero usage stays distinct from zero");
            // Count blue pixels in the real vector drawing, including its rotated glass clipping mask.
            double remaining = quill.InkRemaining;
            int lowInk = CountInkPixels(quill, .1), refilled = CountInkPixels(quill, .85);
            Check(refilled > lowInk + 20, "A smaller working context visibly refills the transparent barrel (" + lowInk + " to " + refilled + " pixels)");
            quill.SetInk(remaining);
            Layout(window);

            string preserved = input.Text;
            int caret = input.CaretIndex;
            var previewButton = Find<Button>(window).Single(b => AutomationProperties.GetName(b) == "预览上下文压缩");
            Check(previewButton.Focusable && previewButton.IsTabStop && previewButton.Content == ring,
                "The visible ink ring is the accessible compaction action");
            Click(window, "预览上下文压缩");
            var preview = window.OwnedWindows.OfType<ContextCompactionWindow>().Single();
            preview.Opacity = 0;
            Click(window, "预览上下文压缩");
            Check(window.OwnedWindows.OfType<ContextCompactionWindow>().Count() == 1, "Clicking twice keeps one preview");
            var keep = Find<TextBox>(preview).Single(t => AutomationProperties.GetName(t) == "保留最近几轮原话");
            preview.Dispatcher.BeginInvoke(new Action(delegate { keep.Text = "0"; })); Layout(preview);
            Check(Find<TextBlock>(preview).Any(t => t.Text.Contains("至少 1 轮")) &&
                !Find<Button>(preview).Single(b => AutomationProperties.GetName(b) == "开始整理").IsEnabled,
                "Invalid retention cannot be submitted");
            preview.Dispatcher.BeginInvoke(new Action(delegate { keep.Text = "1"; }));
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (!Find<TextBlock>(preview).Any(t => t.Text.Contains("当前没有更早的问答")) && deadline.ElapsedMilliseconds < 4000) {
                Layout(preview); System.Threading.Thread.Sleep(15);
            }
            Check(Find<TextBlock>(preview).Any(t => t.Text.Contains("当前没有更早的问答")), "Empty local preview explains why: " +
                String.Join(" · ", Find<TextBlock>(preview).Select(t => t.Text)));
            Click(preview, "关闭压缩预览");
            Check(!preview.IsVisible && preserved == input.Text && input.CaretIndex == caret,
                "Closing the preview preserves the chat draft and cursor in this editor");
        }

        private static void CheckBackgroundUsageChange(Window window, CompanionService service)
        {
            var ring = Find<ContextInkRing>(window).Single();
            string previousProfile = service.ActiveProfile.Id;
            System.Threading.Tasks.Task.Run(() => service.SaveProfile(null, "窗口测试", "http://127.0.0.1:9999/v1", "test", "", true)).Wait();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!Convert.ToString(ring.ToolTip).Contains("32,768") && watch.ElapsedMilliseconds < 4000) {
                Layout(window); System.Threading.Thread.Sleep(15);
            }
            Check(Convert.ToString(ring.ToolTip).Contains("32,768"), "Background service changes refresh the existing editor without typing");
            service.SelectProfile(previousProfile);
            watch.Restart();
            while (!Convert.ToString(ring.ToolTip).Contains("1,000,000") && watch.ElapsedMilliseconds < 4000) {
                Layout(window); System.Threading.Thread.Sleep(15);
            }
            Check(Convert.ToString(ring.ToolTip).Contains("1,000,000"), "The first profile's own capacity returns on the same editor");
        }

        private static int CountInkPixels(ContextQuill quill, double remaining)
        {
            quill.SetInk(remaining); quill.UpdateLayout();
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(quill.ActualWidth * 4),
                (int)Math.Ceiling(quill.ActualHeight * 4), 384, 384, PixelFormats.Pbgra32);
            var crop = new DrawingVisual();
            using (var dc = crop.RenderOpen())
                dc.DrawRectangle(new VisualBrush(quill) { Stretch = Stretch.Fill }, null, new Rect(new Point(), quill.RenderSize));
            image.Render(crop);
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            int count = 0;
            for (int i = 0; i < pixels.Length; i += 4)
                if (Math.Abs(pixels[i] - 233) <= 6 && Math.Abs(pixels[i + 1] - 205) <= 6 &&
                    Math.Abs(pixels[i + 2] - 140) <= 6 && pixels[i + 3] > 248) count++;
            return count;
        }

        private static void CheckTools(Window mini, DeskPanel panel)
        {
            // The context ring has its own dynamic tooltip and vector drawing, checked above.
            var buttons = Find<Button>(mini).Where(b => !(b.Content is ContextInkRing)).ToArray();
            string[] names = { "语音输入", "添加图片", "查看完整对话", "连接与人设设置", "收起（Esc）", "发送" };
            Check(buttons.Select(AutomationProperties.GetName).SequenceEqual(names), "Chat actions in visual reading order");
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

        private static void CheckCancel(Window mini, CompanionService service, DeskPanel panel, ChatImageAttachment picture)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                service.SaveProfile(null, "慢速本地测试", "http://127.0.0.1:" + port, "test", "", true);
                Find<TextBox>(mini).Single().Text = "可取消的消息";
                panel.SetDraftImage(picture); Layout(mini);
                Click(mini, "发送");
                var stop = Find<Button>(mini).Single(b => AutomationProperties.GetName(b) == "取消发送");
                Check(((Image)stop.Content).Source == ChatTools.StopSend && stop.IsEnabled, "In-flight send becomes stop");
                Click(mini, "取消发送");
                var time = System.Diagnostics.Stopwatch.StartNew();
                // The editor stays available for the next draft while cancellation finishes off the UI thread.
                while (panel.WaitingForReply && time.ElapsedMilliseconds < 4000) {
                    Layout(mini); System.Threading.Thread.Sleep(5);
                }
                Layout(mini);
                Check(Find<TextBox>(mini).Single().Text == "可取消的消息" && Find<TextBlock>(mini).Any(t => t.Text == picture.FileName) &&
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
                CheckContextMeter(mini, service);
                CheckBackgroundUsageChange(mini, service);
                var hint = Find<TextBlock>(mini).Single(t => t.Text == "说点什么…");
                Check(input.FontFamily.Equals(DesktopBalloon.Face) && hint.FontFamily.Equals(input.FontFamily) &&
                    hint.FontSize == input.FontSize && hint.FontWeight == input.FontWeight,
                    "The Chinese prompt and the text replacing it use the same external chat typeface");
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
                Check(two > initial + 8, "Second line grows (" + initial + " to " + two + ", editor " + input.ActualHeight + ")");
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
                CheckContextMeter(panel, service);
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
                dictation.DeviceFails = true;
                string draftBeforeFailure = Find<TextBox>(mini).Single().Text;
                Click(mini, "语音输入"); Layout(mini);
                var help = Find<WrapPanel>(mini).Single(p => p.IsVisible && p.Children.OfType<TextBlock>().Any(
                    t => t.Inlines.OfType<System.Windows.Documents.Hyperlink>().Any()));
                var links = help.Children.OfType<TextBlock>().SelectMany(t => t.Inlines.OfType<System.Windows.Documents.Hyperlink>()).ToList();
                var fallback = links.Single(h => h.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.Text.Contains("微软在线")));
                Check(links.Any(h => h.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.Text == "麦克风权限")) &&
                    Find<TextBox>(mini).Single().Text == draftBeforeFailure, "A device failure preserves the draft and offers working recovery links.");
                const BindingFlags voiceField = BindingFlags.Instance | BindingFlags.NonPublic;
                int launches = 0;
                Func<IntPtr,bool> simulatedShortcut = hwnd => {
                    Check(hwnd == new System.Windows.Interop.WindowInteropHelper(mini).Handle &&
                        System.Windows.Input.Keyboard.FocusedElement == Find<TextBox>(mini).Single(),
                        "The system shortcut is delivered only to the mini window with its draft focused.");
                    return ++launches == 1;
                };
                typeof(DeskPanel).GetField("openVoiceTyping", voiceField).SetValue(panel, simulatedShortcut);
                mini.Activate(); Layout(mini);
                bool ownsKeyboard = mini.IsActive;
                fallback.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent)); Layout(mini);
                if (ownsKeyboard) Check(launches == 1 && Find<TextBlock>(mini).Any(t => t.Text.Contains("已唤起")),
                    "A foreground chat starts Windows voice typing.");
                Click(mini, "语音输入"); Layout(mini);
                Check(new DevicePermissions(temp).PreferSystemTyping && dictation.Calls == 3 &&
                    Find<TextBlock>(mini).Any(t => t.IsVisible && t.Text.Contains("Win + H")) &&
                    Find<TextBox>(mini).Single().Text == draftBeforeFailure && service.Transcript.Count == 0,
                    "System typing stays selected, offers its manual shortcut, and never sends the draft.");
                var finish = links.Single(h => h.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.Text == "恢复回车发送"));
                finish.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent)); Layout(mini);
                Check(typeof(DeskPanel).GetField("systemDictationEditor", voiceField).GetValue(panel) == null &&
                    !help.IsVisible && Find<TextBox>(mini).Single().Text == draftBeforeFailure, "Finish restores Enter-to-send and retains the draft.");
                var localVoice = Find<Button>(mini).Single(b => AutomationProperties.GetName(b) == "语音输入")
                    .ContextMenu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "使用本机中文听写");
                dictation.DeviceFails = false; localVoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Layout(mini);
                Check(!permissions.PreferSystemTyping && dictation.Calls == 4, "Local dictation can be restored without another consent prompt.");
                Click(mini, "连接与人设设置");
                Check(!mini.IsVisible && panel.IsVisible, "Settings button opens full panel");
                panel.OpenMiniChat(area, toy);
                Layout(mini);
                Click(mini, "收起（Esc）");
                Check(!panel.IsMiniChatVisible, "Dismiss mini");
                panel.OpenMiniChat(area, toy);
                Check(panel.IsMiniChatVisible, "Reopen mini");
                string pngPath = Path.Combine(temp, "test-picture.png");
                using (var bitmap = new System.Drawing.Bitmap(100, 60)) bitmap.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
                var picture = ChatImageAttachment.Load(pngPath);
                Find<TextBox>(mini).Single().Text = ""; panel.SetDraftImage(picture); Layout(mini);
                Check(Find<Button>(mini).Single(b => AutomationProperties.GetName(b) == "发送").IsEnabled &&
                    Find<TextBlock>(mini).Any(t => t.Text == picture.FileName), "Image-only mini draft is previewed and sendable");
                Click(mini, "发送");
                Check(Find<TextBlock>(mini).Any(t => t.Text.Contains("密钥")) && Find<TextBlock>(mini).Any(t => t.Text == picture.FileName),
                    "No-key error preserves the image");
                Click(mini, "查看完整对话");
                Check(Find<TextBlock>(panel).Any(t => t.Text == picture.FileName), "Full chat shares the pending attachment");
                Click(panel, "移除图片");
                panel.OpenMiniChat(area, toy); Layout(mini);
                Check(!Find<Button>(mini).Any(b => AutomationProperties.GetName(b) == "移除图片") &&
                    !Find<Button>(mini).Single(b => AutomationProperties.GetName(b) == "发送").IsEnabled, "Removing picture clears draft across surfaces");
                CheckCancel(mini, service, panel, picture);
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
