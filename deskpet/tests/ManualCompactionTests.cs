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
        internal int ReviewInputLimit;
        internal Func<string,string> AgreementReply;
        internal Func<Dictionary<string,object>,string> ReviewReply;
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
            string reply;
            if (payload.Contains("【约定复核】")) {
                var envelope = (Dictionary<string,object>)Json.DeserializeObject(payload);
                var messages = ((object[])envelope["messages"]).Cast<Dictionary<string,object>>().ToList();
                if (ReviewInputLimit>0) {
                    var actual=messages.Select(m=>m.ToDictionary(pair=>pair.Key,pair=>(string)pair.Value));
                    Check(ContextWindowBudget.MeasureMessages(actual)<=ReviewInputLimit,"Each review and open request must fit the configured input allowance.");
                }
                var question = messages.Last(m => Equals(m["role"],"user") && ((string)m["content"]).TrimStart().StartsWith("{"));
                reply = ReviewReply == null ? "{\"agreements\":[]}" :
                    ReviewReply((Dictionary<string,object>)Json.DeserializeObject((string)question["content"]));
            } else reply = AgreementReply==null ? Json.Serialize(new { topics = new[] {topic}, agreements = new object[0] }) : AgreementReply(payload);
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
            Check(Find<TextBlock>(window).Any(t=>t.Text.Contains("预计少送约") && t.Text.Contains("约定目录和工具的实际变化另计")),
                "The preview distinguishes the summary saving estimate from later catalogue and tool overhead");
            Check(!Find<Button>(window).Any(b => b.IsVisible && AutomationProperties.GetName(b) == "查看已整理的话题"),
                "With no visible topic, the inspector takes no space in the compaction window");
            window.Dispatcher.BeginInvoke(new Action(delegate { run.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }));
            WaitFor(window, () => run.Visibility == Visibility.Collapsed, "Successful confirmation shows a receipt");
            var labels = Find<TextBlock>(window).Select(t => t.Text).ToList();
            Check(labels.Any(s => s.Contains("已整理 4 轮，保留最近 4 轮原话")) &&
                labels.Any(s => s.Contains("估计少送约") && s.Contains("约定目录和工具的实际变化另计")) &&
                labels.Any(s => s.Contains("本次复核 0 页约定，写入或更新 0 处") && s.Contains("接口实测") && s.Contains("输入 420，输出 33 token")),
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

    private static CompanionService Seed(string dir,ZhihuAccountService account=null)
    {
        var pet = new CompanionService("你是蓝墨。", dir, account);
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

    private static void AgreementAtCompaction(string dir,Provider provider)
    {
        var pet=Seed(dir);
        var path=Path.Combine(dir,"companion.json");
        var state=ReadState(dir);
        var owner=state.Character("default");
        owner.Turns[0].Content="平时叫我蓝蓝吧。";
        owner.Turns[1].Content="好，蓝蓝。";
        owner.Turns[0].DiaryMessageId="first";
        owner.Diary=new StoredDiary();
        owner.Diary.Pages.Add(new DiaryPage {Id="notebook-page",Title="窗边的新称呼",Text="今天一起看了书签。",Kind="experience",
            EvidenceIds=new List<string>{"first"},Strength=38,Reason="那天的经历"});
        File.WriteAllText(path,Json.Serialize(state));
        var plan=pet.PreviewCompaction(3);
        provider.AgreementReply=payload=>"{\"topics\":[]}";
        var rejected=pet.CompactConversationAsync(plan,CancellationToken.None).GetAwaiter().GetResult();
        Check(!rejected.Success && rejected.Requests==2 && ReadState(dir).Character("default").Continuity==null,
            "Omitting the agreement decision gets one correction attempt and never implicitly approves advancing the cursor");
        Func<string,string,string,string> rule=(id,quote,line)=>Json.Serialize(new {page=id,agreement=new {
            status="active",scope="daily",duration="ongoing",kind="permission",speaker="user",line=line,reason="对方说了可以这样称呼。",
            quotes=new[]{new {id="r1",quote=quote}},daily_basis=new {id="r1",quote=quote}}});
        provider.AgreementReply=payload=>"{\"agreements\":["+rule("d1","没有说过的话","她允许我叫她蓝蓝。")+"],\"topics\":[]}";
        rejected=pet.CompactConversationAsync(plan,CancellationToken.None).GetAwaiter().GetResult();
        Check(!rejected.Success && pet.GetDiaryWorld("default").Pages.Single().Agreement==null,"An invented quote cannot promote an old star");
        provider.AgreementReply=payload=>{
            Check(payload.Contains("窗边的新称呼"),"Ordinary stars sharing evidence are offered for promotion during the original summary request");
            return "{\"agreements\":["+rule("d1","平时叫我蓝蓝吧","她允许我平时叫她蓝蓝。")+"],\"topics\":[]}";
        };
        var saved=pet.CompactConversationAsync(plan,CancellationToken.None).GetAwaiter().GetResult();
        var actual=ReadState(dir).Character("default"); var page=actual.Diary.Pages.Single();
        Check(saved.Success && saved.Requests==2 && saved.UpdatedAgreements==1 && saved.ActiveUpdatedAgreements==1 &&
            saved.PendingAgreementSources==0 && page.Id=="notebook-page" && page.Title=="窗边的新称呼" && page.Strength==38 &&
            page.Agreement.Speaker=="user" && page.Agreement.Quotes.Single().Id=="first" && page.Revisions.Count==1 &&
            actual.Continuity.LegacyAgreementEnd==0 && actual.Continuity.CoveredTurns==10,"Existing star and cursor commit in the same compression transaction");
        // Repeat from the pre-compaction fixture. A correction should only have to replace the troublesome agreement.
        File.WriteAllText(path,Json.Serialize(state));
        string valid=rule("d1","平时叫我蓝蓝吧","她允许我平时叫她蓝蓝。");
        string missingScene=valid.Replace("\"scope\":\"daily\"","\"scope\":\"scene\"");
        provider.AgreementReply=payload=>{
            if (!payload.Contains("【格式核对】")) return "{\"agreements\":["+missingScene+"],\"topics\":[]}";
            Check(payload.Contains("replace_agreement") && payload.Contains("她允许我平时叫她蓝蓝。") && payload.Contains("scene 适用场合"),
                "The correction request includes its earlier draft, the specific scene field, and the local replacement option");
            return "{\"replace_agreement\":"+valid+"}";
        };
        var fixedResult=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
        Check(fixedResult.Success && fixedResult.Requests==3 && ReadState(dir).Character("default").Diary.Pages.Single().Agreement.Scope=="daily",
            "The failed draft does not leak into the committed diary after a targeted correction");
        File.WriteAllText(path,Json.Serialize(state));
        string newStar=rule("new","平时叫我蓝蓝吧","她允许我平时叫她蓝蓝。").Replace("\"page\":\"new\"",
            "\"page\":\"new\",\"title\":\"平常的称呼\",\"text\":\"对方告诉我平时喜欢怎样称呼。\",\"strength\":0.82");
        provider.AgreementReply=payload=>{
            if (!payload.Contains("【格式核对】")) return "{\"agreements\":["+newStar+"],\"topics\":[]}";
            Check(payload.Contains("strength 是记忆度") && payload.Contains("replace_agreement"),
                "Compaction also identifies the fractional score in the affected agreement");
            return "{\"replace_agreement\":"+newStar.Replace("0.82","82")+"}";
        };
        fixedResult=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
        Check(fixedResult.Success && fixedResult.Requests==3 && ReadState(dir).Character("default").Diary.Pages.Any(p=>p.Strength==82 && p.Agreement!=null),
            "Only the whole-number score selected by the model is saved");
        File.WriteAllText(path,Json.Serialize(state));
        string badDays=valid.Replace("\"status\":\"active\"","\"status\":\"active\",\"deadline\":{\"source\":\"r1\",\"days\":0.9,\"clock\":\"12:00\"}");
        provider.AgreementReply=payload=>"{\"agreements\":["+badDays+"],\"topics\":[]}";
        rejected=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
        Check(!rejected.Success && rejected.Requests==2 && rejected.Message.Contains("deadline.days") &&
            ReadState(dir).Character("default").Continuity==null,
            "An invalid nested integer can be reported twice without advancing the compression cursor");
        string badSignals=valid.Replace("\"status\":\"active\"","\"status\":\"active\",\"signals\":[{\"quote\":\"蓝蓝\"}]");
        provider.AgreementReply=payload=>"{\"agreements\":["+badSignals+"],\"topics\":[]}";
        rejected=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
        Check(!rejected.Success && rejected.Requests==2 && rejected.Message.Contains("agreement.signals[0]") &&
            ReadState(dir).Character("default").Continuity==null,
            "An object used as a string signal stays a recoverable compaction format error");
        const string example="刚才是在演练台词，不是我们约好的称呼。";
        owner.Turns[12].Content=example;
        foreach (bool useExisting in new[]{true,false}) {
            File.WriteAllText(path,Json.Serialize(state));
            provider.AgreementReply=payload=>"{\"agreements\":["+(useExisting ? valid : newStar.Replace("0.82","82"))+"],\"topics\":[]}";
            provider.ReviewReply=body=>{
                var star=Rows(body,"catalog").Single();
                var original=Rows(body,"conversation").Single(row=>((string)row["words"]).Contains(example));
                return Json.Serialize(new {agreements=new object[0],discard=new[]{new {page=star["page"],source=original["id"],quote=example,reason="是练习台词。"}}});
            };
            var dropped=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
            var survivor=ReadState(dir).Character("default").Diary.Pages.Single();
            Check(dropped.Success && dropped.UpdatedAgreements==0 && survivor.Id=="notebook-page" && survivor.Agreement==null,
                "Later retained context can reject a new proposal without deleting an existing ordinary page or committing a spurious star. "+dropped.Message);
        }
        provider.ReviewReply=null;
        provider.AgreementReply=null;
    }

    private static void PromiseWithLocalBackdrop(string dir,Provider provider)
    {
        var pet=Seed(dir);
        var path=Path.Combine(dir,"companion.json");
        var state=ReadState(dir);
        var owner=state.Character("default");
        owner.PauseEmotionalContinuity=true;
        owner.Turns[0].DiaryMessageId="window-seat";
        owner.Diary=new StoredDiary();
        owner.Diary.Pages.Add(new DiaryPage{Id="local-sky",Kind="experience",Strength=83,Title="窗边的位置",
            Text="我有时回想起那个窗台。",Reason="下午的光很好",EvidenceIds=new List<string>{"window-seat"}});
        File.WriteAllText(path,Json.Serialize(state));
        const string vow="我答应你，明天写一封纸信给你。";
        provider.AgreementReply=payload=>{
            Check(payload.Contains("窗边的位置"),"An ordinary chat really included the local inner diary.");
            return vow;
        };
        var sent=pet.SendTurnAsync("要不要给我写一封纸信？",CancellationToken.None,DateTime.UtcNow,null).GetAwaiter().GetResult();
        Check(sent.DiaryBackdropOnly && sent.DiaryPageIds.Contains("local-sky") && sent.Content==vow,
            "A spoken answer records that the diary was present only as background.");
        pet.ConfirmDiaryExposure("default",sent.DiaryMessageId,null);
        state=ReadState(dir); owner=state.Character("default");
        owner.Turns.Add(new ChatEntry{Role="user",Content="那我去上课了。",SentAtUtc=DateTime.UtcNow});
        owner.Turns.Add(new ChatEntry{Role="assistant",Content="回见。",SentAtUtc=DateTime.UtcNow,DiaryShown=new[]{-1}});
        owner.CompletedRounds++; state.ConversationRevision++;
        string original=Json.Serialize(state);
        File.WriteAllText(path,original);
        provider.AgreementReply=payload=>{
            var m=((object[])((Dictionary<string,object>)Json.DeserializeObject(payload))["messages"]).Cast<Dictionary<string,object>>();
            const string marker="本次移出的原话：";
            string line=m.SelectMany(x=>((string)x["content"]).Split('\n')).First(x=>x.StartsWith(marker,StringComparison.Ordinal));
            var rows=((object[])Json.DeserializeObject(line.Substring(marker.Length))).Cast<Dictionary<string,object>>();
            string id=(string)rows.Single(x=>Equals(x["speaker"],"assistant") && ((string)x["words"]).Contains(vow))["id"];
            return Json.Serialize(new {topics=new object[0],agreements=new[]{new {page="new",title="一封纸信",text="我答应自己来写。",strength=49,
                agreement=new {status="active",scope="scene",duration="once",kind="promise",speaker="assistant",line="我答应明天写信给对方。",scene="明天写信时",
                    reason="是我亲口答应的",quotes=new[]{new {id,quote=vow}}}}}});
        };
        var result=pet.CompactConversationAsync(pet.PreviewCompaction(1),CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Success && pet.GetDiaryWorld("default").Pages.Single(p=>p.Agreement!=null).Agreement.Quotes.Single().Id==sent.DiaryMessageId,
            "An independent assistant promise survives compaction alongside an unrelated local diary. "+result.Message);

        owner.Diary.Pages.Single().CatalogLine=vow;
        File.WriteAllText(path,Json.Serialize(state));
        var echo=pet.CompactConversationAsync(pet.PreviewCompaction(1),CancellationToken.None).GetAwaiter().GetResult();
        Check(!echo.Success && pet.GetDiaryWorld("default").Pages.All(p=>p.Agreement==null),"Repeating the existing directory line cannot prove a new promise.");

        foreach (string scenario in new[]{"revoked","edited","circular"}) {
            state=Json.Deserialize<CompanionState>(original); owner=state.Character("default");
            var page=owner.Diary.Pages.Single();
            if (scenario=="revoked") page.ContextAccess=new ChatEntry{ReadingScope="withdrawn-account"};
            if (scenario=="edited") page.UserEdited=true;
            if (scenario=="circular") page.EvidenceIds.Add(sent.DiaryMessageId);
            File.WriteAllText(path,Json.Serialize(state));
            bool checkedWire=false;
            provider.AgreementReply=payload=>{
                Check(!payload.Contains(vow),"A revoked, hand-edited or circular background cannot make the assistant line portable: "+scenario);
                checkedWire=true;
                return "{\"topics\":[],\"agreements\":[]}";
            };
            result=pet.CompactConversationAsync(pet.PreviewCompaction(1),CancellationToken.None).GetAwaiter().GetResult();
            Check(checkedWire && result.Success,"Other portable sources can still compact. "+scenario+" "+result.Message);
        }
        provider.AgreementReply=null;
    }

    private static Dictionary<string,object>[] Rows(Dictionary<string,object> body,string key)
    { return ((object[])body[key]).Cast<Dictionary<string,object>>().ToArray(); }

    private static void ReviewWholeAgreementShelf(string dir,Provider provider)
    {
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((url,key,ct)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        var pet=Seed(dir,account);
        account.ConnectAsync("synthetic-compaction",CancellationToken.None).GetAwaiter().GetResult();
        account.SetProfileAccess("favorites",true);
        string path=Path.Combine(dir,"companion.json");
        var state=ReadState(dir);
        var owner=state.Character("default");
        owner.Continuity=new ConversationContinuity {CoveredTurns=4,Topics=new List<ConversationTopic>()};
        owner.Diary=new StoredDiary();
        const string before="我读到这个时有时会觉得有点远";
        const string after="后来我想了想，你可以按照自己的节奏来。";
        string[] promises={"我答应寄一张明信片。","我答应下次借你那本书。"};
        const string cancelBoth="这两个承诺都取消吧。";
        const string together="下次我们互相借一本书吧。";
        owner.Turns[0].Content=before+"。"+promises[0]+together;
        owner.Turns[0].DiaryMessageId="before-the-checkpoint";
        owner.Turns[1].Content=promises[1];
        owner.Turns[1].DiaryMessageId="her-old-promise";
        owner.Turns[10].Content=cancelBoth;
        owner.Turns[10].DiaryMessageId="cancel-both";
        owner.Turns[12].Content=after;
        owner.Turns[12].DiaryMessageId="recent-permission";
        owner.Turns[13].Content="明白了。未展示的尾句不要外发。";
        owner.Turns[13].DiaryShown=new[]{4};
        owner.Turns[14].PreviousVisibleLengths=new[]{4};
        var originalQuote=new AgreementQuote {Id="before-the-checkpoint",Quote=before,Role="user"};
        var expected=new HashSet<string>();
        const string target="瓶中信里的小习惯";
        const string privatePage="只有收藏授权时可见的约定";
        const string privateQuote="收藏里的这件事只在私下说。";
        owner.Turns[3].DiaryMessageId="account-only";
        owner.Turns[3].Content=privateQuote;
        owner.Turns[3].ReadingScope=account.ReadingScope;
        owner.Turns[3].ProfilePermissions=new[]{"favorites"};
        for (int i=0;i<15;i++) {
            string title=i==0 ? target : "旧页"+i;
            var page=new DiaryPage {Id="previous-page-"+i,Title=title,Text="曾经的经历",Kind="experience",Strength=18,
                EvidenceIds=new List<string>{originalQuote.Id},
                Agreement=new LivingAgreement {Status=i==13 ? "ended" : "active",Scope="scene",Scene="两个人谈心时",
                    Duration="ongoing",Kind="boundary",Speaker="user",Line=i==0 ? "他曾经在意这件事。" : title+"（"+new string('蓝',54)+"）",
                    Reason="当时一起说过。",Quotes=new List<AgreementQuote>{originalQuote}}};
            if (i==0) page.Agreement.Care=originalQuote;
            if (i==1 || i==2) {
                page.Agreement.Kind="promise"; page.Agreement.Line=promises[i-1];
                var origin=i==1 ? owner.Turns[0] : owner.Turns[1];
                page.EvidenceIds=new List<string>{origin.DiaryMessageId};
                page.Agreement.Speaker=origin.Role;
                page.Agreement.Quotes=new List<AgreementQuote>{new AgreementQuote {Id=origin.DiaryMessageId,Role=origin.Role,Quote=promises[i-1]}};
                if (i==2) {
                    page.Agreement.Speaker="both";
                    page.EvidenceIds.Add(originalQuote.Id);
                    page.Agreement.Quotes.Add(new AgreementQuote {Id=originalQuote.Id,Role="user",Quote=together});
                }
            }
            if (i==14) page.ContextAccess=new ChatEntry {ReadingScope="revoked-test-account"};
            owner.Diary.Pages.Add(page);
            if (i<13) expected.Add(title);
        }
        owner.Diary.Pages.Add(new DiaryPage {Id="scoped-page",Title=privatePage,Text=privateQuote,Kind="experience",Strength=20,
            EvidenceIds=new List<string>{"account-only"},Agreement=new LivingAgreement {
                Status="active",Scope="scene",Scene="谈及收藏时",Duration="ongoing",Kind="boundary",Speaker="assistant",
                Line=privateQuote,Reason="当时可以看到这条收藏。",Quotes=new List<AgreementQuote>{
                    new AgreementQuote{Id="account-only",Role="assistant",Quote=privateQuote}}}});
        expected.Add(privatePage);
        File.WriteAllText(path,Json.Serialize(state));
        var plan=pet.PreviewCompaction(3);
        Check(plan.CanCompact && plan.CompactRounds==3,"Fixture retains the later permission, with a checkpoint before the older local dialogue.");
        int reviewCalls=0;
        provider.ReviewReply=body=>{
            reviewCalls++;
            return "{\"agreements\":[{\"page\":\"unknown-star\"}]}";
        };
        var rejected=pet.CompactConversationAsync(plan,CancellationToken.None).GetAwaiter().GetResult();
        Check(!rejected.Success && reviewCalls==2 && ReadState(dir).Character("default").Continuity.CoveredTurns==4 &&
            ReadState(dir).Character("default").Diary.Pages[0].Agreement.Line=="他曾经在意这件事。",
            "Two invalid review decisions keep both the old understanding and the same compression checkpoint.");
        using (var cancel=new CancellationTokenSource()) {
            provider.ReviewReply=body=>{cancel.Cancel(); return "{\"agreements\":[]}";};
            var stopped=pet.CompactConversationAsync(plan,cancel.Token).GetAwaiter().GetResult();
            Check(!stopped.Success && ReadState(dir).Character("default").Continuity.CoveredTurns==4,
                "Cancellation during the agreement review leaves the successful topic pass uncommitted.");
        }
        var seen=new HashSet<string>();
        bool opened=false;
        bool sentMisplacedCall=false,correctedMisplacedCall=false;
        string newLine="他愿意让我自行决定，也记得他以前为什么在意。";
        provider.ReviewReply=body=>{
            var shelf=Rows(body,"catalog");
            foreach (var p in shelf) seen.Add((string)p["title"]);
            if (shelf.Any(p=>Equals(p["title"],privatePage))) {
                Check(shelf.Length==1,"An account-bound star is reviewed in isolation from ordinary stars.");
            } else Check(!Json.Serialize(body).Contains(privateQuote),"Account-bound words cannot enter a portable star review.");
            Check(!Json.Serialize(body).Contains("未展示的尾句"),"A partially displayed retained reply stays clipped in the review.");
            var page=shelf.FirstOrDefault(p=>Equals(p["title"],target));
            if (page==null) return "{\"agreements\":[]}";
            string id=(string)page["page"];
            if (!sentMisplacedCall) { sentMisplacedCall=true; return "<|DSML|function_calls><|DSML|invoke name=\"open\"/></|DSML|function_calls>"; }
            if (body["correction"]!=null) correctedMisplacedCall=true;
            if (!opened) {
                opened=true;
                return Json.Serialize(new {open=new[]{id}});
            }
            Check(Json.Serialize(body["opened"]).Contains(before),"Opening the selected old star exposes the actual earlier reason.");
            var permission=Rows(body,"conversation").Single(row=>((string)row["words"]).Contains(after));
            Check(Equals(permission["retained"],true),"The only new evidence for this revision is still in the retained window.");
            string source=(string)permission["id"];
            var changes=new List<object>{new {page=id,agreement=new {
                status="active",scope="scene",scene="两个人谈心时",duration="ongoing",kind="permission",speaker="user",
                line=newLine,reason="后来他给我自由。",quotes=new[]{new {id=source,quote=after}}}}};
            var both=Rows(body,"conversation").Single(row=>((string)row["words"]).Contains(cancelBoth));
            foreach (var promised in shelf.Where(p=>Equals(p["kind"],"promise")))
                changes.Add(new {page=promised["page"],agreement=new {status="ended",speaker="user",reason="他明确取消了这两件事。",quotes=new[]{new {id=both["id"],quote=cancelBoth}}}});
            return Json.Serialize(new {agreements=changes});
        };
        var completed=pet.CompactConversationAsync(plan,CancellationToken.None).GetAwaiter().GetResult();
        var saved=ReadState(dir).Character("default");
        Check(completed.Success && correctedMisplacedCall && opened && seen.SetEquals(expected) && saved.Diary.Pages.Count==16 && saved.Continuity.CoveredTurns==10,
            "Review all eligible old stars even above the default chat directory quota; exclude ended and inaccessible stars. "+completed.Message);
        var changed=saved.Diary.Pages.Single(p=>p.Title==target);
        Check(changed.Id=="previous-page-0" && changed.Agreement.Line==newLine &&
            changed.Agreement.Care.Quote==before && changed.Agreement.Quotes.Any(q=>q.Id=="recent-permission" && q.Quote==after) &&
            saved.Turns[12].Content==after && changed.Revisions.Count==1,
            "The same old star keeps its earlier care and quotes a retained user message without moving the raw chat cursor past it.");
        var ended=saved.Diary.Pages.Where(p=>p.Agreement.Kind=="promise").ToList();
        Check(ended.Count==2 && ended.All(p=>p.Agreement.Status=="ended" && p.Agreement.Quotes.Single().Id=="cancel-both" &&
            p.Agreement.Quotes.Single().Role=="user" && p.Text=="曾经的经历" && p.Revisions.Count==1) &&
            ended.Single(p=>p.Agreement.Line==promises[1]).Agreement.Speaker=="both",
            "One party can retire two promises with a single later sentence while the original speakers, diary pages and revisions survive.");
        account.SetProfileAccess("favorites",false);
        var visible=pet.GetDiaryWorld("default").Pages;
        Check(visible.Any(p=>p.Id==changed.Id) && visible.All(p=>p.Title!=privatePage),"Revocation hides only the account-bound star.");
        // Force both axes to span requests. Every catalogue group must see the dialogue on both sides of the cut.
        state.Api(state.ApiId).ContextWindowTokens=8192;
        owner.Diary.Pages.RemoveAll(p=>!expected.Contains(p.Title) || p.Title==privatePage);
        for (int i=0;i<32;i++) {
            var extra=owner.Diary.Pages[1].CopyForAgreement();
            extra.Id="long-directory-"+i;
            extra.Title="额外的旧约定"+i;
            owner.Diary.Pages.Add(extra);
        }
        owner.Turns[4].Content="较早的一句话。"+new string('林',5400);
        File.WriteAllText(path,Json.Serialize(state));
        var firstHalf=new HashSet<string>(); var lastHalf=new HashSet<string>();
        int groups=0,segments=0;
        provider.AgreementReply=payload=>"{\"topics\":[],\"agreements\":[]}";
        provider.ReviewReply=body=>{
            var names=Rows(body,"catalog").Select(row=>(string)row["title"]).ToArray();
            var words=Rows(body,"conversation");
            if ((int)body["segment"]==1) groups++;
            segments=Math.Max(segments,(int)body["segments"]);
            if (words.Any(row=>((string)row["words"]).Contains("较早的一句话"))) firstHalf.UnionWith(names);
            if (words.Any(row=>Equals(row["retained"],true) && ((string)row["words"]).Contains(after))) lastHalf.UnionWith(names);
            return "{\"agreements\":[]}";
        };
        var segmented=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
        var all=owner.Diary.Pages.Select(p=>p.Title);
        Check(segmented.Success && segmented.ReviewedAgreementPages==owner.Diary.Pages.Count && groups>1 && segments>1 &&
            firstHalf.SetEquals(all) && lastHalf.SetEquals(all),"Every star group sees both early and retained speech even in a small context. "+segmented.Message);
        state.Api(state.ApiId).ContextWindowTokens=4096;
        owner.Diary.Pages.RemoveAll(p=>p.Id!="previous-page-0");
        var wide=owner.Diary.Pages.Single();
        // Long yet valid title, agreement and scope leave little room for dialogue in a 4096-token window.
        wide.Title=new string('雾',105)+"《藏书票》";
        wide.Agreement.Line=new string('林',139);
        wide.Agreement.Scene=new string('泉',90);
        owner.Turns[4].Content="较早的一句话。";
        string longRetained=String.Concat(Enumerable.Repeat("蓝色的尾羽🪶。",320))+"最后一句仍在这里";
        owner.Turns[12].Content=longRetained;
        File.WriteAllText(path,Json.Serialize(state));
        bool askedForQuote=false,receivedQuote=false;
        var delivered=new StringBuilder();
        var countedParts=new HashSet<int>();
        provider.ReviewInputLimit=ContextWindowBudget.InputLimit(state.Api(state.ApiId))-640;
        provider.ReviewReply=body=>{
            var star=Rows(body,"catalog").Single();
            if (countedParts.Add((int)body["segment"])) {
                foreach (var row in Rows(body,"conversation").Where(r=>Equals(r["retained"],true))) {
                    string words=(string)row["words"];
                    Check(!Char.IsLowSurrogate(words[0]) && !Char.IsHighSurrogate(words[words.Length-1]),"A split must preserve the emoji code point.");
                    delivered.Append(words);
                }
            }
            if (!askedForQuote) { askedForQuote=true; return Json.Serialize(new {open=new[]{star["page"]}}); }
            receivedQuote|=Json.Serialize(body["opened"]).Contains(before);
            return "{\"agreements\":[]}";
        };
        var small=pet.CompactConversationAsync(pet.PreviewCompaction(3),CancellationToken.None).GetAwaiter().GetResult();
        Check(small.Success && receivedQuote && countedParts.Count>1 && delivered.ToString().Contains(longRetained),
            "The minimum supported window still reviews an entire long retained message and opens old evidence for a wide star. "+small.Message);
        provider.ReviewInputLimit=0;
        provider.AgreementReply=null;
        provider.ReviewReply=null;
    }

    private static void StandaloneAgreementBeforeSeventyFiveRounds(string dir,Provider provider)
    {
        var pet=Seed(dir);
        string path=Path.Combine(dir,"companion.json");
        var state=ReadState(dir);
        var owner=state.Character("default");
        const string promise="以后写信时就这样称呼我";
        const string privateReply="已撤销的收藏内容";
        owner.Turns[0].Content=promise; owner.Turns[0].DiaryMessageId="local-user";
        owner.Turns[1].Content=privateReply; owner.Turns[1].ReadingScope="withdrawn"; owner.Turns[1].DiaryMessageId="private-answer";
        owner.Turns[1].ContextReceipt=new ChatContextReceipt {ProfileKey="test",Tokens=1200,Revision=3};
        while (owner.CompletedRounds<78) {
            owner.Turns.Add(new ChatEntry {Role="user",Content="刚刚回来"});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="欢迎回来"});
            owner.CompletedRounds++;
        }
        File.WriteAllText(path,Json.Serialize(state));
        provider.AgreementReply=payload=>{
            Check(payload.Contains(promise) && !payload.Contains(privateReply),"Only the independently authored user message was sent");
            return Json.Serialize(new {topics=new object[0],agreements=new[]{new {page="new",title="写信的称呼",text="他告诉我以后写信时可以用这个称呼。",
                strength=60,agreement=new {status="active",scope="scene",duration="ongoing",kind="permission",speaker="user",
                    line="写信时可以用这个称呼。",scene="以后我们写信时",reason="是对方亲口说的。",quotes=new[]{new {id="r1",quote=promise}}}}}});
        };
        var preview=pet.PreviewCompaction(75);
        var result=pet.CompactConversationAsync(preview,CancellationToken.None).GetAwaiter().GetResult();
        Check(preview.CompactRounds==3 && result.Success,"Verified user quote can create a star even when the reply is unavailable. "+result.Message);
        var reopened=new CompanionService("蓝纸",dir);
        var star=reopened.GetDiaryLibrary("default").Pages.Single(p=>p.Agreement!=null && p.Agreement.InForce(DateTime.UtcNow));
        var receipt=reopened.DiaryReceipt("default",new[]{star.Id});
        Check(reopened.GetDiaryEvidence("default",star.Id).Single().Text==promise && !receipt.ExcludeFromContext &&
            receipt.ReadingScope==null && receipt.ProfilePermissions==null && reopened.GetLegacyAgreementBatch("default").Sources.Count==0,
            "The star reopens with its own quote and can be recalled independently of the answer");
        state=ReadState(dir); owner=state.Character("default"); owner.Diary.Pages.Clear();
        owner.Continuity.LegacyStandaloneAgreementEnd=null;
        File.WriteAllText(path,Json.Serialize(state));
        var retry=reopened.GetLegacyAgreementBatch("default");
        Check(retry.Sources.Single().Id=="local-user" && retry.Previous.All(x=>x.Text!=privateReply),
            "An already-compressed old checkpoint can recover the independently verified side of the exchange");
        Check(reopened.ApplyDiaryWork("default",retry,new DiaryPage[0],new DiaryLink[0]) && reopened.GetLegacyAgreementBatch("default").Sources.Count==0,
            "Even a model decision that nothing qualifies completes this targeted check once");
        foreach (string blocked in new[]{"older-format","quoted","attachment","missing-image","shared-post","content-source","withdrawn"}) {
            var before=Json.Deserialize<CompanionState>(Json.Serialize(state));
            var q=before.Character("default").Turns[0];
            var a=before.Character("default").Turns[1];
            if (blocked=="older-format") a.ContextReceipt=null;
            if (blocked=="quoted") q.ForwardedQuote=true;
            if (blocked=="attachment") q.PictureId="attachment";
            if (blocked=="missing-image") q.Content=ChatImageAttachment.TranscriptText("看这里");
            if (blocked=="shared-post") q.DiscussionExcerpt="摘录";
            if (blocked=="content-source") q.MemoryIds=new List<string>{"unknown"};
            if (blocked=="withdrawn") q.DiarySuperseded=true;
            File.WriteAllText(path,Json.Serialize(before));
            Check(reopened.GetLegacyAgreementBatch("default").Sources.Count==0,"A legacy receipt cannot free material with a missing or restricted origin: "+blocked);
        }
        provider.AgreementReply=null;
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
                Check(!result.Success && result.Requests==2 && !result.Estimated && result.InputTokens==840 && result.OutputTokens==0,
                    "Two empty but billed responses keep both provider receipts and do not advance the cursor");
                provider.Empty = false;
                result = pet.CompactConversationAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
                Check(result.Success && result.Requests > 0 && !result.Estimated && result.InputTokens == 420 * result.Requests &&
                    result.OutputTokens == 33 * result.Requests && result.EstimatedSavedTokens > 0, "Actual compaction receives its own cost and future savings: " + result.Message);
                var latestCompaction=ModelUsageLedger.Read(dir,BeijingTime.Today,null).Where(r=>r.Activity=="手动压缩").GroupBy(r=>r.ActivityId).First();
                Check(latestCompaction.Count()==result.Requests && latestCompaction.Sum(r=>r.Input)==result.InputTokens &&
                    latestCompaction.Sum(r=>r.Output)==result.OutputTokens,"Accounted manual compaction matches its existing provider receipts");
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
                AgreementAtCompaction(Path.Combine(root,"agreement"),provider);
                PromiseWithLocalBackdrop(Path.Combine(root,"ordinary-inner-star"),provider);
                StandaloneAgreementBeforeSeventyFiveRounds(Path.Combine(root,"standalone-agreement"),provider);
                ReviewWholeAgreementShelf(Path.Combine(root,"whole-agreement-shelf"),provider);
            }
        }
        finally {
            field.SetValue(null, original);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        Console.WriteLine("Manual compaction preview, cost, cancellation, concurrency, access and durable archive passed.");
    }
}
