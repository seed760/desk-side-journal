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
            const string stamp="【手记·知乎娘回复｜北京时间 2026-12-02 00:16】";
            Check(parse(stamp+"\r\n给你留着。\n[[next]]\n【手记·知乎娘回复｜时间未记录】\n纸还挺厚。","你看").SequenceEqual(new[]{"给你留着。","纸还挺厚。"}) &&
                parse("第一张。\n\n"+stamp+"\n第二张。","你看").SequenceEqual(new[]{"第一张。","第二张。"}),"Remove a machine header only at the start of each ordinary bubble");
            Check(parse(stamp+"\n就是这样的标记。","解释一下时间戳的样式").Single().StartsWith(stamp) &&
                parse(stamp,"请抄写上一条的第一行").Single()==stamp &&
                parse("这是原来的行：\n"+stamp+"\n括号是蓝的。","你看").Single().Contains(stamp) &&
                parse(stamp+" 后面有正文","你看").Single().StartsWith(stamp),"Literal requests, examples in prose and non-header lines survive");
            Check(parse("嗯。那我再等等。","我不急").Length == 1, "Unmarked ordinary punctuation is not a split request");
            Check(parse("嗯\r\n[[next]]\r\n到了。","到哪了").SequenceEqual(new[] { "嗯","到了。" }), "Model can choose brief bubbles");
            Check(parse("我看见了。\n[[next]]右边那个折角。","你看").SequenceEqual(new[] { "我看见了。","右边那个折角。" }),
                "A marker attached to the next sentence is a bubble break in ordinary speech");
            const string quoteWithMarker = "```text\n[[next]]藏在引文里。\n```";
            Check(parse(quoteWithMarker,"翻一翻").Single() == quoteWithMarker &&
                parse("把 [[next]] 放在这里。","聊聊").Single() == "把 [[next]] 放在这里。",
                "Literal markers inside code or in the middle of prose are preserved");
            string[] screenshot = { "还是一样，我能翻到的只有这些。", "主页那边的赞同、动态，一条都没有。" };
            string raw = String.Join("\r\n　\r\n\r\n",screenshot);
            Check(parse(raw,"现在呢现在呢").SequenceEqual(screenshot), "Plain paragraphs in the screenshot become two nonempty messages");
            Check(parse("第一行\r\n第二行","好呀").Single() == "第一行\r\n第二行", "A single CRLF is not a paragraph break");
            string quote = "她当时说：“先看湖蓝。”\n\n嗯，我也选它。";
            Check(parse(quote,"你觉得呢").Length == 2, "Inline quotes preserve their text without obscuring a separate thought");
            const string quotedBlock = "她说：「第一段。\n\n第二段。」";
            Check(parse(quotedBlock,"聊聊吧").Single() == quotedBlock, "A quotation spanning a paragraph keeps its own line breaks");
            Check(parse("\n[[next]]\n \n[[next]]\n真的。\n\n还有一句。\n[[next]]\n", "好呀")
                .SequenceEqual(new[] {"真的。","还有一句。"}), "Mixed empty model separators never create a blank bubble");
            Check(parse("好。先浇水！再等一晚。","分三条告诉我怎么养薄荷").Length == 3, "Requested split survives missing model delimiters");
            Check(parse("嗯。\n[[next]]\n到了。","别分开发，一条就好").Length == 1, "Explicit one-bubble preference wins");
            Check(parse("可以。","你能连发三条消息吗？").Length == 3, "A bare acknowledgment demonstrates the requested number");
            Check(parse("不能。","微信禁言期间还能连发几条消息吗？").Single() == "不能。", "A third-party question keeps its real answer");
            Check(parse("余额有 1,200 元","分两条告诉我余额").Single() == "余额有 1,200 元", "Never cut inside a grouped number");
            string code = "```text\r\n[[next]]\r\nprint('好。')\r\n```";
            Check(parse(code,"分两条发给我").Single() == code && parse(code,"请原样输出代码").Single() == code, "Fence contents, line endings and code stay intact");
            string table = "| 列一 | 列二 |\n|---|---|\n| A | B。 |";
            Check(parse(table,"分成两条消息").Single() == table, "Markdown table retained");
            string list = "我会这样做。\n\n1. 先洗菜\n\n2. 再切菜";
            Check(parse(list,"你有什么建议").Single() == list && parse(raw,"请逐字照录").Single() == raw &&
                parse(raw,"只发一条").Length == 1, "Lists, literal layout and explicit single-bubble preference are preserved");
            Check(parse("你好\n再见","请原样输出").Single() == "你好\n再见", "Requested layout survives");
            var lines = "一二三四五六七八九十".Select(c => c + "。").ToArray();
            Check(parse(String.Join("\n[[next]]\n",lines),"随便聊聊").SequenceEqual(lines), "Ten deliberate breaks are preserved");
            string[] many = parse(String.Join("\n\n",lines) + "\n\n再补一句。","随便聊聊");
            Check(many.Length == 10 && many.Last() == "十。\n再补一句。", "Excess breaks merge without dropping text");
            Check(parse("可以。","你能连发 10 个气泡吗？").Length == 10 &&
                parse("好。","能不能分七条发？").Length == 7, "Arabic and Chinese counts from two through ten");
            Check(parse("薄荷可以扦插。","把薄荷养护分成十条消息告诉我").Single() == "薄荷可以扦插。",
                "A substantive answer is never padded with demonstration messages");
            Check(parse(String.Join("",lines),"请分十条说说薄荷的事").SequenceEqual(lines),
                "An explicit ten-part request can split natural sentence boundaries");
            var legacy = new ChatEntry { Role = "assistant", Content = "旧日记\n[[next]]\n还有一段" };
            Check(ChatReplyBubbles.Read(legacy, "回顾一下").Single() == legacy.Content, "Old literal marker data has no inferred protocol delimiters");
            legacy.BubbleBreaks = new[] { -3 };
            Check(ChatReplyBubbles.Read(legacy).Single() == legacy.Content, "Invalid optional offsets degrade to full answer");
            var old = new ChatEntry { Role = "assistant", Content = raw };
            Check(ChatReplyBubbles.Read(old,"现在呢现在呢").SequenceEqual(screenshot) &&
                ChatReplyBubbles.Read(old,"按原格式").Single() == raw && old.BubbleBreaks == null && old.Content == raw,
                "Old prose splits for display only using its own question");
            Check(ReplyExposure.Visible(old,new[] {2}) == "还是",
                "A previous-version desktop preview is still measured against its original single bubble");
            old.ProfileRequestKey = "votes";
            Check(ChatReplyBubbles.Read(old,"我知乎里赞同的帖子").Single() == raw,"A structured profile receipt retains its original layout");
            var clipped = new ChatEntry();
            ChatReplyBubbles.Store(clipped, new[] { "她  想\n早点回来。", "这句被提醒挡住了" });
            Check(ReplyExposure.Visible(clipped,new[] { 3,0 }) == "她 想", "Desktop exposure includes only the normalized preview actually shown");
            string unknown = "嗯。\n[[pet:something]]";
            Check(ReplyExpression.Extract(ref unknown) == null && unknown == "嗯。", "Unsupported optional animation leaves the reply intact");
            foreach (var gesture in new Dictionary<string,PetAction> {{"thanks",PetAction.Thanks},{"think",PetAction.Think},
                {"wave",PetAction.Wave},{"comfort",PetAction.Comfort},{"dejected",PetAction.Dejected},{"stomp",PetAction.Stomp}}) {
                string message="我在。\n[[pet:"+gesture.Key+"]]";
                Check(ReplyExpression.Extract(ref message)==gesture.Value && message=="我在。","Preserve the model's chosen gesture: "+gesture.Key);
            }
            var quotedCode="```text\n[[pet:wave]]\n```";
            string withAction=quotedCode+"\n[[pet:think]]",inside="```text\n[[pet:wave]]";
            Check(ReplyExpression.Extract(ref withAction)==PetAction.Think && withAction==quotedCode &&
                ReplyExpression.Extract(ref inside)==null && inside.EndsWith("[[pet:wave]]"),"Read metadata after a closed code block and preserve quoted tags");
            var tagName=ReplyExpression.TagName("请原样返回 [[pet:thanks]]");
            string literal="例子\n[[pet:thanks]]",quoted=literal+"\n[["+tagName+":thanks]]";
            Check(ReplyExpression.Extract(ref literal,tagName)==null && literal.EndsWith("[[pet:thanks]]") &&
                ReplyExpression.Extract(ref quoted,tagName)==PetAction.Thanks && quoted==literal,"A literal example can coexist with the same chosen action");
            string only="[[pet:think]]";
            bool missingSpeech=false;
            try { ReplyExpression.Extract(ref only); } catch(InvalidDataException) { missingSpeech=true; }
            Check(missingSpeech,"An empty model draft consisting of an action tag cannot be delivered as speech");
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
                var turns = state.Character(state.PersonaId).Turns;
                var answer = turns.Last();
                var oldText = "以前在小窗聊过的第一段。\r\n\r\n后来补上的第二段。";
                turns.InsertRange(0,new[] {
                    new ChatEntry {Role="user", Content="刚才聊到哪里了？"},
                    new ChatEntry {Role="assistant", Content=oldText}
                });
                string[] sample = { "冒芽了。","看山也来瞧了。","贴近点。","你看。","在左边。","有两片。","真的。","好小。","我想画下来。","明天再量量。" };
                ChatReplyBubbles.Store(answer,sample);
                File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
                File.WriteAllText(Path.Combine(dir, "desktop.json"), "{\"Size\":1}");
                panel = new DeskPanel(service) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                pet = new PetWindow(panel,dir,delegate(uint op, ref DesktopTray.IconData data) { return true; }, handle => true)
                    { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                pet.Show(); panel.Show(); panel.OpenSettingsPart("persona"); panel.UpdateLayout();
                var motions = Find<CheckBox>(panel).Single(b => Equals(b.Content, "让她在回复时自己选动作"));
                Check(motions.IsChecked == true, "Older desktop preferences default to chat expressions enabled");
                motions.IsChecked = false; motions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(DesktopPreferences.Load(dir).MuteChatExpressions && service.MuteChatExpressions, "The motion switch persists and applies immediately");
                var before = pet.CurrentAction;
                typeof(PetWindow).GetMethod("PlayReplyExpression",Private).Invoke(pet,new object[] { PetAction.Thanks });
                Check(pet.CurrentAction == before, "Disabled expressions never interrupt the desktop animation");
                panel.Navigate("chat"); panel.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Check(oldText.Split(new[] {"\r\n\r\n"},StringSplitOptions.None).All(part =>
                    Find<TextBox>(panel).Count(t => t.Text == part) == 1) &&
                    !Find<TextBox>(panel).Any(t => t.Text == oldText),
                    "The journal shows two real message cards when reopening an old two-paragraph reply");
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
                Check(bubble.Text == sample[2], "Third bubble follows without another model turn");
                var tick = typeof(DeskPanel).GetMethod("RevealNextReply",Private);
                for (int i = shown.Count; i < sample.Length; i++) tick.Invoke(panel,new object[] {null,EventArgs.Empty});
                Check(shown.SequenceEqual(sample) && bubble.Text == sample.Last(),
                    "The pet and compact chat deliver all ten parts in order on the same timer");
                present.Invoke(panel,new object[] {answer,state.PersonaId});
                tick.Invoke(panel,new object[] {null,EventArgs.Empty});
                var exposure=(ReplyExposure)typeof(DeskPanel).GetMethod("InterruptReplyPresentation",Private).Invoke(panel,null);
                Check(ReplyExposure.Visible(answer,exposure.Lengths)==String.Join("\n",sample.Take(2)),
                    "Replying early only carries the two visible bubbles of ten into the next turn");
                present.Invoke(panel,new object[] { answer,state.PersonaId });
                panel.DesktopPrefs.MuteChatExpressions=false;
                pet.Hide(); pet.Show();
                var pressing=typeof(PetWindow).GetField("pressing",Private);
                var waitingMotion=typeof(PetWindow).GetField("deferredExpression",Private);
                var play=typeof(PetWindow).GetMethod("PlayReplyExpression",Private);
                var resume=typeof(PetWindow).GetMethod("TryDeferredExpression",Private);
                pressing.SetValue(pet,true);
                play.Invoke(pet,new object[]{PetAction.Comfort});
                Check(Equals(waitingMotion.GetValue(pet),PetAction.Comfort) && pet.CurrentAction!=PetAction.Comfort,
                    "A gesture waits while the user holds the pet");
                pressing.SetValue(pet,false); resume.Invoke(pet,null);
                Check(waitingMotion.GetValue(pet)==null && pet.CurrentAction==PetAction.Comfort,"Releasing the pet starts the current reply's exact action");
                pressing.SetValue(pet,true);
                play.Invoke(pet,new object[]{PetAction.Stomp});
                service.ClearHistory();
                pressing.SetValue(pet,false); resume.Invoke(pet,null);
                Check(waitingMotion.GetValue(pet)==null && pet.CurrentAction!=PetAction.Stomp,"A cleared reply cannot play its previously deferred action");
                tick.Invoke(panel,new object[] { null,EventArgs.Empty });
                Check(shown.Count == sample.Length+3 && shown.Last() == sample[0], "Clearing a conversation also stops its pending desktop bubbles");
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
