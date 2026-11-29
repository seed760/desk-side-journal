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
        string words, string receipt, string spoken)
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
            if (!ready.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException("The mood page never opened.");
            // This model only returns an attributed feeling if the application actually asked for one.
            string answer = wire.Contains("【此刻的反应】") && wire.Contains(words) ? spoken + "\n" + receipt : spoken;
            var payload = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new { choices = new[] { new { message = new { content = answer } } } }));
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " + payload.Length + "\r\n\r\n");
            stream.Write(response,0,response.Length); stream.Write(payload,0,payload.Length);
            return wire;
        }
    }

    private static void ChatButtonChangesMood(string directory)
    {
        const string words = "半边窗台分给你，过来一起听雨吧。", detail = "过来一起听雨吧", spoken = "那我挪过来一点。";
        const string oldAnswer = "合成阅读摘录里有一枚青铜纽扣。";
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
            state.LearningDay = DateTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            state.LearningAttempts = 6;
            var turns = state.Character(state.PersonaId).Turns;
            turns.Add(new ChatEntry { Role="user",Content="读过的文章里写了什么？" });
            turns.Add(new ChatEntry { Role="assistant",Content=oldAnswer,ReadingScope=account.ReadingScope });
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state),Encoding.UTF8);
            journal = new DeskPanel(service) { ShowActivated=false, ShowInTaskbar=false, Opacity=0 };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(journal.Dispatcher));
            journal.Navigate("chat"); journal.Show(); journal.UpdateLayout();
            using (var ready = new ManualResetEventSlim()) {
                var request = Task.Run(() => ReplyWhenCardIsVisible(server,ready,words,"[[feeling:安心||"+detail+"|轻]]",spoken));
                Find<TextBox>(journal).Single(b => Equals(b.Tag,state.PersonaId)).Text = words;
                Find<Button>(journal).Single(b => Equals(b.Content,"发送")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(journal.WaitingForReply,"The ordinary Send button starts the conversation.");
                journal.OpenSettingsPart("memory"); journal.UpdateLayout();
                var card = Find<MoodJournalCard>(journal).Single();
                WaitFor(() => Find<TextBlock>(card).Any(b => b.Text == "平常 · 暂无已记录的心情"),"The settings page opens at baseline before the reply.");
                ready.Set();
                WaitFor(() => {
                    journal.UpdateLayout();
                    return !journal.WaitingForReply && Find<TextBlock>(card).Any(b => b.Text == "安心");
                }, "A reply to an ordinary invitation updates the already open mood page.");
                var latest = service.AffectFor(state.PersonaId,DateTime.UtcNow);
                Check(!request.GetAwaiter().GetResult().Contains(oldAnswer) && service.Transcript.Last().Content == spoken &&
                    latest.Joy > CharacterAffect.RestJoy && latest.Concern < CharacterAffect.RestConcern &&
                    Find<TextBlock>(card).Any(b => AutomationProperties.GetName(b) == "愉快 "+latest.Joy+" / 100") &&
                    Find<TextBlock>(card).Any(b => b.Text.Contains(detail)) &&
                    CompanionService.ReadState(path).LearningAttempts == 6, "A live Send shows the grounded numerical change without borrowing old reading or consuming a learning call.");
            }
            journal.ShutdownPanel(); journal = null;
            var reopened = new CompanionService("说话很轻的同桌。",directory,account);
            journal = new DeskPanel(reopened) { ShowActivated=false, ShowInTaskbar=false, Opacity=0 };
            journal.OpenSettingsPart("memory"); journal.Show(); journal.UpdateLayout();
            var restored = Find<MoodJournalCard>(journal).Single();
            Check(Find<TextBlock>(restored).Any(b => b.Text == "安心") &&
                Find<TextBlock>(restored).Any(b => b.Text.Contains(detail)), "Reopening the same store restores the displayed mood and its evidence.");
        } finally {
            if (journal != null) journal.ShutdownPanel();
            server.Stop();
            SynchronizationContext.SetSynchronizationContext(prior);
        }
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
                journal.OpenSettingsPart("memory"); journal.Show(); journal.UpdateLayout();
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
            ChatButtonChangesMood(Path.Combine(path,"chat"));
            Console.WriteLine("Mood journal passed: real Send button with scoped history and exhausted learning, live refresh and restart, five values, fading, reset and persona card drafts.");
        } finally { app.Shutdown(); Directory.Delete(path, true); }
    }
}
