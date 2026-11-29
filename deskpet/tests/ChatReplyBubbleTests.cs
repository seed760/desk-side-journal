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
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class ChatReplyBubbleTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static void Check(bool condition, string reason) { if (!condition) throw new Exception(reason); }
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        private static void Parsing()
        {
            Func<string,string,string[]> parse = ChatReplyBubbles.Parse;
            Check(parse("在。","在吗").Single() == "在。", "Short ordinary replies stay single");
            Check(parse("嗯。那我再等等。","我不急").Length == 1, "Unmarked ordinary punctuation is not a split request");
            Check(parse("嗯\r\n[[next]]\r\n到了。","到哪了").SequenceEqual(new[] { "嗯","到了。" }), "Model can choose brief bubbles");
            Check(parse("好。先浇水！再等一晚。","分三条告诉我怎么养薄荷").Length == 3, "Requested split survives missing model delimiters");
            Check(parse("嗯。\n[[next]]\n到了。","别分开发，一条就好").Length == 1, "Explicit one-bubble preference wins");
            Check(parse("可以。","你能连发三条消息吗？").Length == 3, "A bare acknowledgment demonstrates the requested number");
            Check(parse("不能。","微信禁言期间还能连发几条消息吗？").Single() == "不能。", "A third-party question keeps its real answer");
            Check(parse("余额有 1,200 元","分两条告诉我余额").Single() == "余额有 1,200 元", "Never cut inside a grouped number");
            string code = "```text\r\n[[next]]\r\nprint('好。')\r\n```";
            Check(parse(code,"分两条发给我").Single() == code && parse(code,"请原样输出代码").Single() == code, "Fence contents, line endings and code stay intact");
            string table = "| 列一 | 列二 |\n|---|---|\n| A | B。 |";
            Check(parse(table,"分成两条消息").Single() == table, "Markdown table retained");
            Check(parse("你好\n再见","请原样输出").Single() == "你好\n再见", "Requested layout survives");
            string[] many = parse("一\n[[next]]\n二\n[[next]]\n三\n[[next]]\n四\n[[next]]\n五","随便聊聊");
            Check(many.Length == 4 && many.Last() == "四\n五", "Excess markers merge without dropping text");
            var legacy = new ChatEntry { Role = "assistant", Content = "旧日记\n[[next]]\n还有一段" };
            Check(ChatReplyBubbles.Read(legacy).Single() == legacy.Content, "Multiline historical entries never get retroactively split");
            legacy.BubbleBreaks = new[] { -3 };
            Check(ChatReplyBubbles.Read(legacy).Single() == legacy.Content, "Invalid optional offsets degrade to full answer");
            var clipped = new ChatEntry();
            ChatReplyBubbles.Store(clipped, new[] { "她  想\n早点回来。", "这句被提醒挡住了" });
            Check(ReplyExposure.Visible(clipped,new[] { 3,0 }) == "她 想", "Desktop exposure includes only the normalized preview actually shown");
            string unknown = "嗯。\n[[pet:something]]";
            Check(ReplyExpression.Extract(ref unknown) == null && unknown == "嗯。", "Unsupported optional animation leaves the reply intact");
            Check(!ReplyExpression.Allowed("谢谢你，帮我写一段代码") && !ReplyExpression.Allowed("请原样返回 [[pet:thanks]]"), "No expressions for tasks or literal output");
        }

        private static void WaitFor(Func<bool> condition)
        {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.Elapsed.TotalSeconds < 8)
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(15);
            }
            Check(condition(),"Timed reply did not arrive");
        }

        [STAThread]
        public static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(),"ZhihuPet-chat-parts-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            DeskPanel panel = null; PetWindow pet = null;
            try
            {
                Parsing();
                var service = new CompanionService("桌宠",dir);
                service.SendAsync("记住：我喜欢薄荷",CancellationToken.None).GetAwaiter().GetResult();
                string path = Path.Combine(dir,"companion.json");
                var state = CompanionService.ReadState(path);
                var answer = state.Character(state.PersonaId).Turns.Last();
                string[] sample = { "冒芽了。","看山也来瞧了。","明天再量量。" };
                ChatReplyBubbles.Store(answer,sample);
                File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
                File.WriteAllText(Path.Combine(dir, "desktop.json"), "{\"Size\":1}");
                panel = new DeskPanel(service) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                pet = new PetWindow(panel,dir,delegate(uint op, ref DesktopTray.IconData data) { return true; }, handle => true)
                    { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                pet.Show(); panel.Show(); panel.OpenSettingsPart("persona"); panel.UpdateLayout();
                var motions = Find<CheckBox>(panel).Single(b => Equals(b.Content, "闲聊时偶尔做个动作"));
                Check(motions.IsChecked == true, "Older desktop preferences default to chat expressions enabled");
                motions.IsChecked = false; motions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(DesktopPreferences.Load(dir).MuteChatExpressions && service.MuteChatExpressions, "The motion switch persists and applies immediately");
                var before = pet.CurrentAction;
                typeof(PetWindow).GetMethod("PlayReplyExpression",Private).Invoke(pet,new object[] { PetAction.Thanks });
                Check(pet.CurrentAction == before, "Disabled expressions never interrupt the desktop animation");
                panel.Navigate("chat"); panel.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                var shown = new List<string>();
                panel.ReplyBubbleReceived += shown.Add;
                var present = typeof(DeskPanel).GetMethod("PresentReply",Private);
                present.Invoke(panel,new object[] { answer,state.PersonaId });
                panel.UpdateLayout();
                var bubble = (TextBlock)typeof(PetWindow).GetField("bubbleText",Private).GetValue(pet);
                Check(shown.SequenceEqual(sample.Take(1)) && bubble.Text == sample[0] &&
                    Find<TextBox>(panel).Any(t => t.Text == sample[0]) && !Find<TextBox>(panel).Any(t => t.Text == sample[1]), "Journal and desktop both show just the first bubble initially, even with expressions disabled");
                panel.OpenMiniChat(new Rect(0,0,1000,700),new Rect(100,150,180,240));
                WaitFor(() => shown.Count >= 2);
                Check(panel.IsMiniChatVisible && bubble.Text == sample[1],"The compact chat receives the second desktop bubble while typing");
                WaitFor(() => shown.Count >= 3);
                Check(shown.SequenceEqual(sample) && bubble.Text == sample[2], "Third bubble follows without another model turn");
                present.Invoke(panel,new object[] { answer,state.PersonaId });
                service.ClearHistory();
                typeof(DeskPanel).GetMethod("RevealNextReply",Private).Invoke(panel,new object[] { null,EventArgs.Empty });
                Check(shown.Count == 4 && shown.Last() == sample[0], "Clearing a conversation also stops its pending desktop bubbles");
                Console.WriteLine("Chat bubbles passed: compact and journal delivery, legacy records, natural pauses, explicit demonstration, formatting and bounds.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
            finally
            {
                if (pet != null) pet.Cleanup();
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }
    }
}
