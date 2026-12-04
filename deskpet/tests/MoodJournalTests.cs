using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ZhihuPet;

internal static class MoodJournalTests
{
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T) yield return (T)child;
            foreach (var item in Find<T>(child)) yield return item;
        }
    }

    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static void WaitFor(Func<bool> condition, string message)
    {
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && wait.Elapsed < TimeSpan.FromSeconds(8)) {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            Thread.Sleep(10);
        }
        Check(condition(), message);
    }

    private static string ReplyWhenCardIsVisible(TcpListener listener, ManualResetEventSlim ready,
        CountdownEvent arrived, Func<string,string> respond)
    {
        using (var peer = listener.AcceptTcpClient())
        using (var stream = peer.GetStream()) {
            stream.ReadTimeout = 5000;
            var header = new StringBuilder();
            for (int marker = 0; marker < 4;) {
                int b = stream.ReadByte();
                if (b < 0 || header.Length > 16384) throw new InvalidDataException("Invalid local request header.");
                header.Append((char)b);
                marker = b == "\r\n\r\n"[marker] ? marker + 1 : b == '\r' ? 1 : 0;
            }
            var lines = header.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Any(l => l.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)) {
                var proceed = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(proceed,0,proceed.Length);
            }
            var length = lines.Single(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            var body = new byte[Int32.Parse(length.Substring(length.IndexOf(':')+1))];
            for (int at = 0; at < body.Length;) {
                int count = stream.Read(body,at,body.Length-at); if (count == 0) throw new EndOfStreamException(); at += count;
            }
            string wire = Encoding.UTF8.GetString(body);
            arrived.Signal();
            if (!ready.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException("The mood page never opened.");
            string answer = respond(wire);
            var payload = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new { choices = new[] { new { message = new { content = answer } } } }));
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " + payload.Length + "\r\n\r\n");
            stream.Write(response,0,response.Length); stream.Write(payload,0,payload.Length);
            return wire;
        }
    }

    private static void ChatButtonChangesMood(string directory, bool recallPublicNote)
    {
        string words = recallPublicNote ? "纸灯的影子刚好停在空椅子上，像是有人留了座。" : "半边窗台分给你，过来一起听雨吧。";
        string detail = recallPublicNote ? "影子刚好停在空椅子上" : "过来一起听雨吧";
        string spoken = recallPublicNote ? "是谁先有了座位，灯还是影子？" : "那我挪过来一点。";
        string label = recallPublicNote ? "好奇 · 意外" : "安心";
        const string oldAnswer = "合成阅读摘录里有一枚青铜纽扣。";
        const string publicNote = "纸灯上有五瓣花纹。", isolated = "【本轮原话的心情判读】";
        var account = new ZhihuAccountService(directory, new ZhihuOfficialClient((u,k,t) =>
            Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        account.ConnectAsync("local-test-account",CancellationToken.None).GetAwaiter().GetResult();
        var service = new CompanionService("说话很轻的同桌。",directory,account);
        var server = new TcpListener(IPAddress.Loopback,0);
        server.Start();
        DeskPanel journal = null;
        var prior = SynchronizationContext.Current;
        try {
            service.SaveProfile(null,"测试接口","http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port,"local-test","",true);
            string path = Path.Combine(directory,"companion.json");
            var state = CompanionService.ReadState(path);
            state.LearningDay = BeijingTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            state.LearningAttempts = 6;
            var turns = state.Character(state.PersonaId).Turns;
            turns.Add(new ChatEntry { Role="user",Content="读过的文章里写了什么？" });
            turns.Add(new ChatEntry { Role="assistant",Content=oldAnswer,ReadingScope=account.ReadingScope });
            if (recallPublicNote) {
                turns[0].DiaryMessageId="u-lamp"; turns[1].DiaryMessageId="a-lamp";
                var diary=state.Character(state.PersonaId).Diary=new StoredDiary();
                diary.Pages.Add(new DiaryPage {Id="paper-lamp",Title="纸灯",Text=publicNote,Strength=83,
                    Kind="experience",Reason="我很喜欢灯上的图样。",EvidenceIds=new List<string>{"u-lamp"}});
            }
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state),Encoding.UTF8);
            journal = new DeskPanel(service) { ShowActivated=false, ShowInTaskbar=false, Opacity=0 };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(journal.Dispatcher));
            journal.Navigate("chat"); journal.Show(); journal.UpdateLayout();
            using (var ready = new ManualResetEventSlim())
            using (var arrived = new CountdownEvent(recallPublicNote ? 2 : 1)) {
                Func<string,string> reply = wire => {
                    if (recallPublicNote) return wire.Contains(isolated) ?
                        new JavaScriptSerializer().Serialize(new {feeling = new {first="好奇",second="意外",quote=detail,strength="明显"}}) : spoken;
                    return wire.Contains("【此刻的反应】") && wire.Contains(words) ? spoken+"\n[[feeling:安心||"+detail+"|轻]]" : spoken;
                };
                var pending = Enumerable.Range(0,arrived.InitialCount).Select(i =>
                    Task.Run(() => ReplyWhenCardIsVisible(server,ready,arrived,reply))).ToArray();
                Find<TextBox>(journal).Single(b => Equals(b.Tag,state.PersonaId)).Text = words;
                Find<Button>(journal).Single(b => Equals(b.Content,"发送")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(journal.WaitingForReply,"The ordinary Send button starts the conversation.");
                journal.OpenSettingsPart("relationship"); journal.UpdateLayout();
                var card = Find<MoodJournalCard>(journal).Single();
                WaitFor(() => Find<TextBlock>(card).Any(b => b.Text == "平常 · 暂无已记录的心情"),"The settings page opens at baseline before the reply.");
                WaitFor(() => arrived.IsSet,"All expected surface and isolated model requests are in flight together before either reply.");
                ready.Set();
                WaitFor(() => {
                    journal.UpdateLayout();
                    return !journal.WaitingForReply && Find<TextBlock>(card).Any(b => b.Text == label);
                }, "A reply to an ordinary invitation updates the already open mood page.");
                var latest = service.AffectFor(state.PersonaId,DateTime.UtcNow);
                var wires = Task.WhenAll(pending).GetAwaiter().GetResult();
                Check(wires.All(w => !w.Contains(oldAnswer)) && service.Transcript.Last().Content == spoken &&
                    latest.Joy > CharacterAffect.RestJoy && (recallPublicNote || latest.Concern < CharacterAffect.RestConcern) &&
                    Find<TextBlock>(card).Any(b => AutomationProperties.GetName(b) == "愉快 "+latest.Joy+" / 100") &&
                    Find<TextBlock>(card).Any(b => b.Text.Contains(detail) && b.Text.Contains("已记下一次感受")) &&
                    CompanionService.ReadState(path).LearningAttempts == 6, "A live Send shows the grounded numerical change without borrowing old reading or consuming a learning call.");
                if (recallPublicNote) {
                    string probe = wires.Single(w => w.Contains(isolated));
                    var envelope = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(probe);
                    var messages = ((System.Collections.IList)envelope["messages"]).Cast<Dictionary<string,object>>().ToArray();
                    var owner = CompanionService.ReadState(path).Character(state.PersonaId);
                    var entry = owner.Turns.Last();
                    Check(wires.Single(w => !w.Contains(isolated)).Contains(publicNote) && !probe.Contains(publicNote) &&
                        messages.Length == 2 && (string)messages[1]["content"] == words && entry.ReadingScope == account.ReadingScope &&
                        entry.DiaryPageIds.Contains("paper-lamp") && entry.MoodReview == "recorded" && owner.AffectEvents.Count == 1 &&
                        owner.Feeling.Quote == detail,
                        "Only the displayed reply sees the recalled public reading star; one isolated decision is committed with the successful scoped chat.");
                    CheckAllMeters(card,latest);
                }
            }
            journal.ShutdownPanel(); journal = null;
            var reopened = new CompanionService("说话很轻的同桌。",directory,account);
            journal = new DeskPanel(reopened) { ShowActivated=false, ShowInTaskbar=false, Opacity=0 };
            journal.OpenSettingsPart("relationship"); journal.Show(); journal.UpdateLayout();
            var restored = Find<MoodJournalCard>(journal).Single();
            Check(Find<TextBlock>(restored).Any(b => b.Text == label) &&
                Find<TextBlock>(restored).Any(b => b.Text.Contains(detail) && b.Text.Contains("聊天判读")), "Reopening the same store restores the displayed mood and its evidence.");
            if (recallPublicNote) {
                CheckAllMeters(restored,reopened.AffectFor(state.PersonaId,DateTime.UtcNow));
                Check(Find<TextBlock>(restored).Any(t => t.Text.Contains("已记下一次感受")), "The scoped chat review survives a fresh view and service.");
                return;
            }
            // Use the same store and window to exercise each persisted disposition, including a
            // latest row that is no longer visible to the account. Older versions lack this field.
            var cases = new Dictionary<string,string> {
                {"settled","这轮没有新的感受"}, {"unconfirmed","未取得能核对的感受"},
                {"unchanged","已核对，本轮未新增记录"}, {"skipped","这轮只接话，未判读心情"}
            };
            var updated = CompanionService.ReadState(path);
            var last = updated.Character(updated.PersonaId).Turns.Last();
            foreach (var pair in cases) {
                last.MoodReview = pair.Key;
                File.WriteAllText(path,new JavaScriptSerializer().Serialize(updated),Encoding.UTF8);
                restored.Refresh();
                Check(Find<TextBlock>(restored).Any(t => t.Text.Contains(pair.Value)), "The journal displays the saved decision: " + pair.Key);
            }
            last.ReadingScope = "unrelated-account";
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(updated),Encoding.UTF8);
            restored.Refresh();
            Check(!Find<TextBlock>(restored).Any(t => t.Text.Contains("聊天判读")), "A hidden account's turn cannot supply a visible review.");
            last.ReadingScope = null;
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(updated),Encoding.UTF8);
            reopened.ClearExperience(state.PersonaId); restored.Refresh();
            Check(!Find<TextBlock>(restored).Any(t => t.Text.Contains("聊天判读")), "Clearing also retires older chat decisions.");
        } finally {
            if (journal != null) journal.ShutdownPanel();
            server.Stop();
            SynchronizationContext.SetSynchronizationContext(prior);
        }
    }

    private static void CheckAllMeters(MoodJournalCard card, CharacterAffect affect)
    {
        var fields = Find<TextBlock>(card).Select(AutomationProperties.GetName).ToArray();
        var values = new Dictionary<string,int> {{"愉快",affect.Joy},{"精力",affect.Energy},{"好奇",affect.Curiosity},
            {"无聊",affect.Boredom},{"挂心",affect.Concern}};
        Check(affect.Joy > CharacterAffect.RestJoy && affect.Energy > CharacterAffect.RestEnergy &&
            affect.Curiosity > CharacterAffect.RestCuriosity && affect.Boredom < CharacterAffect.RestBoredom &&
            affect.Concern > CharacterAffect.RestConcern && values.All(v => fields.Contains(v.Key+" "+v.Value+" / 100")),
            "All five meters visibly move from their baseline to the attributed reaction.");
    }

    [STAThread]
    public static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string path = Path.Combine(Path.GetTempPath(), "ZhihuPet-mood-card-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try {
            var service = new CompanionService("说话安静，喜欢了解事情的来由。", path);
            string id = service.ActivePersona.Id;
            string store = Path.Combine(path, "companion.json");
            var state = CompanionService.ReadState(store);
            const string quote = "我给那盏陶灯烧出了第一抹天青色";
            // A pre-0.18 store contains one attributed feeling and no numeric ledger.
            Action<int> writeLegacyReaction = ageMinutes => {
                state.Character(id).Feeling = new CharacterFeeling { AtUtc = DateTime.UtcNow.AddMinutes(-ageMinutes),
                    First = "好奇", Second = "开心", Quote = quote, TurnId = "synthetic-turn" };
                File.WriteAllText(store, new JavaScriptSerializer().Serialize(state), new UTF8Encoding(false));
            };
            var journal = new DeskPanel(service);
            try {
                journal.OpenSettingsPart("relationship"); journal.Show(); journal.UpdateLayout();
                var card = Find<MoodJournalCard>(journal).Single();
                Check(Find<TextBlock>(card).Any(b => b.Text == "平常 · 暂无已记录的心情"), "An empty ledger is identified explicitly.");
                var clock = (DispatcherTimer)typeof(MoodJournalCard).GetField("clock", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(card);
                Check(clock.IsEnabled && clock.Interval == TimeSpan.FromMinutes(1), "An open neutral card checks the shared store.");
                writeLegacyReaction(3);
                // Simulate the visible card's next minute tick after another process writes a reaction.
                clock.Interval = TimeSpan.FromMilliseconds(20);
                WaitFor(() => Find<TextBlock>(card).Any(b => b.Text.Contains(quote)), "A previously neutral card sees the new record.");
                clock.Interval = TimeSpan.FromMinutes(1);
                journal.UpdateLayout();
                var labels = Find<TextBlock>(card).Select(AutomationProperties.GetName).ToArray();
                var snapshot = service.AffectFor(id, DateTime.UtcNow);
                Check(labels.Contains("好奇 " + snapshot.Curiosity + " / 100") && snapshot.Curiosity > 45 &&
                    labels.Count(v => v.EndsWith(" / 100")) == 5, "All five visible levels match the current character.");
                Check(Find<TextBlock>(card).Any(b => b.Text.Contains(quote)), "The journal shows the original evidence.");
                writeLegacyReaction(150); card.Refresh(); journal.UpdateLayout();
                Check(Find<TextBlock>(card).Any(b => b.Text == "最近的心情还有余温") &&
                    Find<TextBlock>(card).All(b => !b.Text.Contains(quote)) && service.AffectFor(id, DateTime.UtcNow).Curiosity > 45,
                    "After two hours, the levels can retain an influence without exposing the old quotation.");
                writeLegacyReaction(300); journal.Hide(); journal.Show(); journal.UpdateLayout();
                Check(Find<TextBlock>(card).Any(b => b.Text == "平常 · 上次的心情已平复") &&
                    Find<TextBlock>(card).Any(b => b.Text.StartsWith("最近一次变化")) &&
                    Find<TextBlock>(card).Any(b => AutomationProperties.GetName(b) == "好奇 45 / 100"),
                    "Reopening reads the settled baseline and an earlier contribution time without reviving its source.");
                var clear = Find<Button>(card).Single(b => Equals(b.Content, "把这页暂时放下"));
                Check(clear.IsVisible, "A prior verified feeling can be cleared.");
                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                journal.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                journal.UpdateLayout();
                card = Find<MoodJournalCard>(journal).Single();
                Check(!service.AffectFor(id, DateTime.UtcNow).CanClear &&
                    Find<TextBlock>(card).Any(b => b.Text == "平常 · 暂无已记录的心情") &&
                    Find<TextBlock>(card).All(b => !b.Text.Contains(quote) && !b.Text.Contains("最近一次变化")), "Clear removes the source, its time and its effect.");
                var toggle = Find<CheckBox>(card).Single();
                toggle.IsChecked = false; toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                journal.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                journal.UpdateLayout();
                card = Find<MoodJournalCard>(journal).Single();
                Check(!service.AffectFor(id, DateTime.UtcNow).Enabled &&
                    Find<TextBlock>(card).All(b => !AutomationProperties.GetName(b).EndsWith(" / 100")), "Pause hides the numeric gauges.");
                journal.OpenSettingsPart("persona"); journal.UpdateLayout();
                var editor = Find<TextBox>(journal).Single(b => b.MaxLength == 16000);
                Check(Find<Button>(journal).Any(b => Equals(b.Content, "从文件读入草稿")), "The persona editor has a file entry point.");
                string file = Path.Combine(path, "new-card.md");
                string original = service.ActivePersona.Prompt;
                const string rewritten = "我是收藏蓝色玻璃的小工匠。\n高兴时先说我最喜欢哪里。";
                File.WriteAllText(file, rewritten, new UTF8Encoding(false));
                DeskPanel.LoadPersonaDraft(editor, file);
                Check(editor.Text.Replace("\r\n", "\n") == rewritten && service.ActivePersona.Prompt == original, "Reading a card prepares an unsaved draft.");
                File.WriteAllText(file, new string('字', 16001));
                try { DeskPanel.LoadPersonaDraft(editor, file); throw new Exception("Overlong card accepted."); }
                catch (InvalidDataException) { }
                Check(editor.Text.Replace("\r\n", "\n") == rewritten, "An invalid card preserves the draft.");
                Find<Button>(journal).Single(b => Equals(b.Content, "保存并使用")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(service.ActivePersona.Id == id && service.ActivePersona.Prompt.Replace("\r\n", "\n") == rewritten,
                    "Save updates the same persona and keeps its settings.");
            } finally { journal.ShutdownPanel(); }
            ChatButtonChangesMood(Path.Combine(path,"chat"),false);
            ChatButtonChangesMood(Path.Combine(path,"recalled-star"),true);
            Console.WriteLine("Mood journal passed: real Send with scoped history and a recalled public star, simultaneous isolated judgment, five live and restored values, review status, fading, reset and persona drafts.");
        } finally { app.Shutdown(); Directory.Delete(path, true); }
    }
}
