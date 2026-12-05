using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ZhihuPet;

internal static class ManualCompactionTests
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private sealed class Provider : HttpMessageHandler
    {
        internal int Calls;
        internal bool Fail, Empty, ShelfFixture, ReportUsage = true;
        internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
        internal TaskCompletionSource<bool> Pause;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            string payload = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!payload.Contains("【整理请求】") && payload.Contains("刚来的新消息")) {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json.Serialize(new {
                    choices = new[] { new { message = new { content = "刚收到的新回复。" } } }
                }), Encoding.UTF8, "application/json") };
            }
            Entered.Set();
            var pause = Pause;
            if (pause != null) {
                using (token.Register(() => pause.TrySetCanceled())) await pause.Task.ConfigureAwait(false);
            }
            if (Fail) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var topic = new { id="new", title="书签", text="用户把书签留在窗边。", state="open",
                sources=ShelfFixture ? new[] {"r1","r2","r3","r4","r5","r6"} : new[] {"r1"} };
            string reply = Json.Serialize(new { topics = new[] {topic} });
            var choices = new[] { new { message = new { content = Empty ? "" : reply } } };
            string body = ReportUsage ? Json.Serialize(new { choices, usage = new { prompt_tokens=420, completion_tokens=Empty ? 0 : 33 } })
                : Json.Serialize(new { choices });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static void Check(bool condition, string label) { if (!condition) throw new Exception(label); }

    private static CompanionState ReadState(string dir)
    { return Json.Deserialize<CompanionState>(File.ReadAllText(Path.Combine(dir, "companion.json"))); }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T) yield return (T)root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void WaitFor(Window window, Func<bool> ready, string reason)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && watch.ElapsedMilliseconds < 6000) {
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            Thread.Sleep(10);
        }
        Check(ready(), reason);
    }

    private static void ClickVisible(Window window, string name)
    {
        Func<Button> control = () => Find<Button>(window).FirstOrDefault(b => b.IsVisible && b.IsEnabled &&
            (AutomationProperties.GetName(b) == name || Equals(b.Content, name)));
        WaitFor(window, () => control() != null, "Visible button: " + name);
        window.Dispatcher.BeginInvoke(new Action(delegate { control().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }));
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
    }

    private static void CheckReceiptWindow(CompanionService pet)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new ContextCompactionWindow(pet) { Opacity=0, ShowActivated=false };
        try {
            window.Show(); window.UpdateLayout();
            var run = Find<Button>(window).Single(b => AutomationProperties.GetName(b) == "开始整理");
            WaitFor(window, () => run.IsEnabled, "Eligible local preview enables the real confirmation button");
            Check(!Find<Button>(window).Any(b => b.IsVisible && AutomationProperties.GetName(b) == "查看已整理的话题"),
                "With no visible topic, the inspector takes no space in the compaction window");
            window.Dispatcher.BeginInvoke(new Action(delegate { run.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }));
            WaitFor(window, () => run.Visibility == Visibility.Collapsed, "Successful confirmation shows a receipt");
            var labels = Find<TextBlock>(window).Select(t => t.Text).ToList();
            Check(labels.Any(s => s.Contains("已整理 4 轮，保留最近 4 轮原话")) &&
                labels.Any(s => s.Contains("以后每轮少送约")) &&
                labels.Any(s => s.Contains("接口实测") && s.Contains("输入 420，输出 33 token")),
                "The WPF receipt distinguishes model cost from projected future savings");
            for (int visit = 0; visit < 2; visit++) {
                if (visit == 1) {
                    window.Close();
                    window = new ContextCompactionWindow(pet) { Opacity=0, ShowActivated=false };
                    window.Show(); window.UpdateLayout();
                }
                ClickVisible(window, "查看已整理的话题"); ClickVisible(window, "查看话题 书签");
                WaitFor(window, () => Find<TextBlock>(window).Any(t => t.Text == "当时的原话"), "A topic opens its own sources");
                var text = Find<TextBlock>(window).Select(t => t.Text).ToList();
                Check(text.Contains("用户把书签留在窗边。") && text.Any(s => s.StartsWith("我把第 0 张书签留在窗边。")) &&
                    text.Any(s => s.StartsWith("我记得你给书签选的颜色。")) && text.Any(s => s.StartsWith("你  ·  ") && s.Contains("（北京）")) &&
                    text.Any(s => s.StartsWith("知乎娘  ·  ") && s.Contains("（北京）")) && !text.Any(s => s.StartsWith("我把第 2 张书签")),
                    "The clicked topic pairs the model's note with a bounded page of verbatim sources, speakers and Beijing times");
                ClickVisible(window, "下一页");
                WaitFor(window, () => Find<TextBlock>(window).Any(t => t.Text.StartsWith("我把第 2 张书签")), "Paging reaches later originals");
            }
            pet.SelectPersona(pet.SavePersona(null, "另一个人", "另一份人设。"));
            WaitFor(window, () => Find<TextBlock>(window).Any(t => t.Text == "这篇短记已不可用"),
                "A persona switch clears an open detail view");
            Check(!Find<TextBlock>(window).Any(t => t.Text.Contains("窗边")), "The previous persona's note and source are both removed");
        }
        finally { window.Close(); app.Shutdown(); }
    }

    private static void InvalidateDuringCompaction(CompanionService pet, Provider provider, Action change, string reason)
    {
        var plan = pet.PreviewCompaction(3);
        var hold = new TaskCompletionSource<bool>(); provider.Pause = hold; provider.Entered.Reset();
        var pending = pet.CompactConversationAsync(plan, CancellationToken.None);
        try {
            Check(provider.Entered.Wait(3000), "Older request reached provider");
            change();
        } finally { hold.TrySetResult(true); provider.Pause = null; }
        Check(!pending.GetAwaiter().GetResult().Success && pet.GetContextUsage("").CoveredRounds == 0, reason);
    }

    private static CompanionService Seed(string dir)
    {
        var pet = new CompanionService("你是蓝墨。", dir);
        pet.StopMemoryLearning();
        pet.SaveProfileWithThinking(null, "本地接口", "http://127.0.0.1:35599/v1", "test", "", true, "off", 1000000);
        var state = ReadState(dir);
        var owner = state.Character(state.PersonaId);
        for (int i = 0; i < 8; i++) {
            string filler = new string((char)('甲' + i), 300);
            owner.Turns.Add(new ChatEntry { Role="user", Content="我把第 " + i + " 张书签留在窗边。" + filler,
                SentAtUtc=DateTime.UtcNow.AddMinutes(i * 2 - 20) });
            owner.Turns.Add(new ChatEntry { Role="assistant", Content="我记得你给书签选的颜色。" + filler,
                SentAtUtc=DateTime.UtcNow.AddMinutes(i * 2 - 19) });
        }
        owner.CompletedRounds = 8; state.ConversationRevision++;
        File.WriteAllText(Path.Combine(dir, "companion.json"), Json.Serialize(state));
        return pet;
    }

    [STAThread]
    public static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "deskpet-manual-compaction-" + Guid.NewGuid().ToString("N"));
        var field = typeof(CompanionService).GetField("Client", BindingFlags.Static | BindingFlags.NonPublic);
        var original = field.GetValue(null);
        try {
            var provider = new Provider();
            using (var client = new HttpClient(provider)) {
                field.SetValue(null, client);
                string dir = Path.Combine(root, "archive");
                var pet = Seed(dir);
                var words = pet.History.Select(t => t.Content).ToList();
                Check(!pet.PreviewCompaction(9).CanCompact && pet.PreviewCompaction(9).KeepRounds == 8,
                    "Keeping all rounds has a local explanation");
                var plan = pet.PreviewCompaction(3);
                Check(provider.Calls == 0 && plan.CanCompact && plan.KeepRounds == 3 && plan.CompactRounds == 5 &&
                    plan.EstimatedSavedTokens > 0 && pet.GetContextUsage("").Percent < 3,
                    "Below three percent, the local preview selects the same eligible early rounds without an API call");
                var invalid = pet.SavePersona(null, "另一人", "另一份人设");
                pet.SelectPersona(invalid);
                var result = pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
                Check(!result.Success && provider.Calls == 0, "Switching persona invalidates a pending preview before any request");
                pet.SelectPersona("default");
                plan = pet.PreviewCompaction(3);
                provider.Pause = new TaskCompletionSource<bool>(); provider.Entered.Reset();
                using (var cancel = new CancellationTokenSource()) {
                    var pending = pet.CompactConversationAsync(plan, cancel.Token);
                    Check(provider.Entered.Wait(3000), "Compaction reached the model");
                    var duplicate = pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
                    Check(!duplicate.Success && provider.Calls == 1, "Concurrent clicks send only one request");
                    cancel.Cancel(); result = pending.GetAwaiter().GetResult();
                    Check(!result.Success && pet.GetContextUsage("").CoveredRounds == 0, "Cancelling mid-request leaves the cursor in place");
                }
                provider.Pause = new TaskCompletionSource<bool>(); provider.Entered.Reset();
                var revoked = pet.CompactConversationAsync(plan, CancellationToken.None);
                Check(provider.Entered.Wait(3000), "Permission test reached provider");
                pet.Zhihu.Disconnect();
                Check(!revoked.GetAwaiter().GetResult().Success && pet.GetContextUsage("").CoveredRounds == 0,
                    "Changing account access cancels in-flight work without writing it");
                var other = new CompanionService("你是蓝墨。",dir);
                other.StopMemoryLearning();
                var api = other.ActiveProfile;
                InvalidateDuringCompaction(pet, provider, () => other.SavePersona("default", "蓝墨", "你是修改后的蓝墨。"),
                    "Editing the same persona ID invalidates old work across service instances");
                InvalidateDuringCompaction(pet, provider, () => other.SaveProfile(api.Id, api.Name, api.BaseUrl, "another-test", null),
                    "Changing the model on the same API ID invalidates old work");
                InvalidateDuringCompaction(pet, provider, () => other.SetThinkingMode(api.Id, "max"),
                    "Changing the active API's thinking setting invalidates an in-flight preview");
                InvalidateDuringCompaction(pet, provider, () => other.SendAsync("刚来的新消息", CancellationToken.None).GetAwaiter().GetResult(),
                    "A real exchange committed by another service instance stops the older result");
                plan = pet.PreviewCompaction(4);
                provider.Pause = null; provider.Fail = true;
                result = pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
                Check(!result.Success && pet.GetContextUsage("").CoveredRounds == 0 && words.SequenceEqual(pet.History.Take(16).Select(t => t.Content)),
                    "Network failure does not touch archive, progress or retryability");
                provider.Fail = false;
                provider.Empty = true;
                result = pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
                Check(!result.Success && result.Requests==1 && !result.Estimated && result.InputTokens==420 && result.OutputTokens==0,
                    "An empty but billed response retains the provider's receipt and does not advance the cursor");
                provider.Empty = false;
                result = pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
                Check(result.Success && result.Requests > 0 && !result.Estimated && result.InputTokens == 420 * result.Requests &&
                    result.OutputTokens == 33 * result.Requests && result.EstimatedSavedTokens > 0, "Actual compaction receives its own cost and future savings: " + result.Message);
                int calls = provider.Calls;
                Check(!pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult().Success && provider.Calls == calls,
                    "An already applied preview cannot charge again");
                var reopened = new CompanionService("你是蓝墨。",dir);
                reopened.StopMemoryLearning();
                var reading = reopened.GetContextUsage("");
                Check(reading.CoveredRounds == 5 && reading.IsEstimated && reading.LastReplyTokens != result.InputTokens &&
                    words.SequenceEqual(reopened.History.Take(16).Select(t => t.Content)) && reopened.History.Count == 18,
                    "Originals, newer messages and checkpoint survive restart; compaction cost stays out of chat usage");
                provider.ReportUsage = false;
                var next = reopened.PreviewCompaction(1);
                result = reopened.CompactConversationAsync(next, CancellationToken.None).GetAwaiter().GetResult();
                Check(result.Success && result.Estimated && result.InputTokens > 0 && result.OutputTokens > 0,
                    "A provider without usage receipts gets a labelled estimate: " + result.Message);
                provider.ReportUsage = true; provider.ShelfFixture = true;
                CheckReceiptWindow(Seed(Path.Combine(root,"window")));
            }
        }
        finally {
            field.SetValue(null, original);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        Console.WriteLine("Manual compaction preview, cost, cancellation, concurrency, access and durable archive passed.");
    }
}
