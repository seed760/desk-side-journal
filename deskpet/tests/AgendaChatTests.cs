using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ZhihuPet;

internal static class AgendaChatTests
{
    private static void Check(bool condition,string detail)
    { if (!condition) { Console.Error.WriteLine(detail); throw new Exception(detail); } }

    private static void QueryStore(string directory)
    {
        // Both dates are December 1 in UTC. Beijing midnight falls between them.
        var now = new DateTimeOffset(2026,12,1,16,15,0,TimeSpan.Zero);
        var store = new AgendaStore(directory);
        var initial = store.AddRange(new[]{
            new AgendaDraft { Title="补交说明", Due=now.AddMinutes(-25) },
            new AgendaDraft { Title="项目周报", Category="工作", Project="海鸥计划", People="小陈", Location="B305", Notes="只交纸本", Due=now.AddMinutes(12) },
            new AgendaDraft { Title="领取资料", Due=now.AddDays(1) },
            new AgendaDraft { Title="参观纸厂", Due=now.AddDays(2) },
            new AgendaDraft { Title="看画展", Category="生活" },
            new AgendaDraft { Title="更新样稿", Due=now.AddDays(3) }
        },now.AddDays(-1));
        string report = initial.Single(i => i.Title=="项目周报").Id;
        store.SetDone(initial.Single(i => i.Title=="更新样稿").Id,true);
        store.Advance(now,new List<AgendaItem>());
        string file = Path.Combine(directory,"agenda.json"), before = File.ReadAllText(file);
        var pet = new CompanionService("普通角色",directory);
        Func<string,string> ask = q => pet.SendAsync(q,CancellationToken.None,now.UtcDateTime).GetAwaiter().GetResult();
        Check(pet.IsLocalFactQuestion("我今天有哪些待办？"),"The no-key UI must admit a local agenda read");
        string first = ask("我今天有哪些待办？");
        Check(first.Contains("项目周报") && first.Contains("2026-12-02 00:27") && !first.Contains("补交说明") && !first.Contains("领取资料"),
            "Today uses the agenda file, Beijing date and deadline");
        pet = new CompanionService("普通角色",directory);
        Check(pet.History.Count==2 && pet.History[1].Role=="assistant" && pet.History[1].AgendaItemIds.Single()==report,"Restart and reload the saved reply");
        string tomorrow = ask("那明天呢？");
        Check(tomorrow.Contains("领取资料") && !tomorrow.Contains("项目周报"),"Follow-up takes today's fresh snapshot");
        Check(ask("几时截止？").Contains("2026-12-03 00:15"),"Short follow-up about the only displayed task");
        Check(ask("最近截止的是哪一条？").Contains("项目周报") && !pet.History.Last().Content.Contains("领取资料"),"Nearest upcoming deadline");
        Check(!ask("列出设计组的待办").Contains("项目周报"),"Unknown directory does not widen into the full agenda");
        Check(ask("列出工作类待办").Contains("项目周报") && !pet.History.Last().Content.Contains("看画展"),"Match the named category");
        string adjacent = ask("今天和明天有哪些待办？");
        Check(adjacent.Contains("项目周报") && adjacent.Contains("领取资料") && !adjacent.Contains("参观纸厂"),"Combine two requested calendar dates");
        string separate = ask("今天和后天有哪些待办？");
        Check(separate.Contains("项目周报") && !separate.Contains("领取资料") && separate.Contains("参观纸厂"),"Non-adjacent dates do not select intervening days");
        Check(ask("未定截止时间的待办有哪些").Contains("看画展"),"No deadline");
        Check(ask("已经完成的待办有哪些").Contains("更新样稿"),"Manual completion");
        string late = ask("逾期的待办呢？");
        Check(late.Contains("补交说明") && late.Contains("自动划去") && !late.Contains("更新样稿"),"Due-time crossing is not manual completion");
        string noResult = ask("我待办里的「报销车票」几点截止？");
        Check(!noResult.Contains("项目周报") && noResult.Contains("没有找到"),"Missing named task must not disclose everything");
        string detail = ask("我待办里的「项目周报」找谁，在哪交？");
        Check(detail.Contains("小陈") && detail.Contains("B305") && detail.Contains("只交纸本"),"Selected people, place and notes");
        Check(File.ReadAllText(file)==before,"Reading reminders cannot mark them seen, auto-close or reschedule");

        store.Edit(report,new AgendaDraft { Title="项目周报", People="小李", Location="B307", Due=now.AddHours(3) },now);
        Check(ask("第一项的详情呢？").Contains("B307") && !pet.History.Last().Content.Contains("B305"),"An edit is visible on the next lookup");
        Check(!pet.IsLocalFactQuestion("今天有什么好吃的？") && !pet.IsLocalFactQuestion("明天的天气怎么样？") &&
            !pet.IsLocalFactQuestion("我朋友说“看看我的待办”") && !pet.IsLocalFactQuestion("帮我翻译：待办还有哪些？"),
            "Unrelated day questions and other people's instructions must stay in normal chat");
        Check(!pet.IsLocalFactQuestion("银行几点开门？") && !pet.IsLocalFactQuestion("礼堂在哪里？"),"Unknown follow-up subject doesn't open the agenda");
        foreach (string other in new[]{"他说今天有哪些待办","我没让你看我的待办","请不要列出我的待办","明天我该做什么菜？","我今天该做什么样的蛋糕？"})
            Check(!pet.IsLocalFactQuestion(other),"Unrelated words or negated access opened the agenda: "+other);
        Check(ask("把我的待办全部删除").Contains("手记的「待办」页") && store.Read().Count==6,"A chat read never changes tasks");
        Check(ask("项目周报什么时候截止？").Contains("03:15"),"Named deadline without the word agenda");
        store.Delete(report);
        Check(!ask("第一项的详情呢？").Contains("B307"),"A deleted task must not reappear from previous text");
        var state = CompanionService.ReadState(Path.Combine(directory,"companion.json"));
        var owner = state.Character(state.PersonaId);
        bool scoped;
        var context = pet.Context(owner,"陪我聊一会儿",false,null,new List<MemoryNode>(),out scoped);
        Check(!context.Any(m => m["content"].Contains("项目周报") || m["content"].Contains("B305")) && owner.Memories.Count==0 &&
            owner.Turns.Where(t => t.Role=="user").All(t => t.ExcludeFromContext && t.LearningReviewed) &&
            pet.Transcript.Any(t => t.Content.Contains("B305")), "Retain the conversation locally, outside model replay and learning");
    }

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static void ReadAccessConversation(string directory)
    {
        const string question = "你现在能看见我待办的内容吗";
        const string retry = "现在呢 还是看不到吗";
        const string correction = "不是啦 我是问你能不能看到我待办里的内容";
        var now = new DateTimeOffset(2026,12,1,6,13,0,TimeSpan.Zero);
        var pet = new CompanionService("普通角色",directory);
        var store = new AgendaStore(directory);
        Func<string,string> ask = text => pet.SendAsync(text,CancellationToken.None,now.UtcDateTime).GetAwaiter().GetResult();
        Check(!pet.IsLocalFactQuestion(retry),"A bare visibility question needs an agenda conversation");
        Check(ask(question).Contains("空"),"An empty but readable agenda is identified");
        store.AddRange(new[]{
            new AgendaDraft {Title="交蓝签草稿",Category="工作",Due=now.AddHours(1)},
            new AgendaDraft {Title="还漫画",Category="生活",Due=now.AddDays(1)}
        },now);
        string first = ask(question);
        Check(first.Contains("能看到") && first.Contains("交蓝签草稿") && first.Contains("还漫画"),
            "The screenshot's first message should show real titles, not a false empty search: "+first);
        store.Add("取书票",null,now);
        string again = ask(retry);
        Check(again.Contains("取书票") && again.Contains("还漫画"),"A retry reads the updated file: "+again);
        string clarified = ask(correction);
        Check(clarified.Contains("能看到") && clarified.Contains("取书票"),"Conversational correction can reopen the agenda");
        var oldTurns = new List<ChatEntry> {
            new ChatEntry {Role="user",Content=question},
            new ChatEntry {Role="assistant",Content="手记里没有找到符合条件的待办。",AgendaItemIds=new string[0]}
        };
        Check(AgendaChat.Parse(retry,oldTurns).Answer(directory,now.UtcDateTime).Content.Contains("取书票"),
            "A retry can recover immediately from the old empty result after upgrade");
        var clockOnly = AgendaChat.Parse("那你知道我这边现在几点了吗",oldTurns);
        Check(clockOnly==null || clockOnly.Answer(directory,now.UtcDateTime)==null,
            "A clock question after a local list must not return agenda contents");
        foreach (string request in new[]{"你能读取我的待办清单吗？","我的日程你看得到吗？","能不能查看一下我的待办事项？","我的待办里都写了些什么？",
            "你能看到我待办里都有哪些东西吗","你这边能看见我的待办吗","你能看到我的待办吗 里面都有啥","你能读到我写在待办里的那些事吗",
            "你能看看我待办里有哪些事吗","今天是不是有待办","今天的任务安排你能读到吗"})
            Check(ask(request).Contains("交蓝签草稿"),"Natural overview request: "+request);
        string tomorrow = ask("现在能看见我明天的待办吗？");
        Check(tomorrow.Contains("还漫画") && !tomorrow.Contains("交蓝签草稿"),"An access question keeps its explicit date");
        string retryTomorrow = ask("再看看呢？");
        Check(retryTomorrow.Contains("还漫画") && !retryTomorrow.Contains("交蓝签草稿"),"Refreshing a date must retain that date");
        string work = ask("你看得到工作目录里的待办吗？");
        Check(work.Contains("交蓝签草稿") && !work.Contains("还漫画"),"An access question keeps its named folder");
        string byPriority = ask("帮我读一下待办，整理成三项优先级");
        Check(byPriority.Contains("交蓝签草稿") && byPriority.Contains("还漫画") && byPriority.Contains("没有记录优先级"),
            "A priority request should show the actual tasks and the available ordering");
        Check(!ask("能看见「并不存在」这条待办吗？").Contains("交蓝签草稿"),"An unknown requested task cannot broaden access");
        foreach (string topic in new[]{"现在能看到我的屏幕吗？","这张图还是看不到吗？","不要再看我的待办","不用帮我查看待办","我不是要你看我的待办",
            "解释‘你能看到我的待办吗’这句话","我不是想让你查我的待办","这件事是什么时候发生的，知知？"})
            Check(!pet.IsLocalFactQuestion(topic),"Do not read the agenda for "+topic);
        foreach (var item in store.Read()) store.SetDone(item.Id,true);
        string done = ask(question);
        Check(done.Contains("交蓝签草稿") && done.Contains("已完成"),"Visibility includes real, completed-only journal rows");
        Check(ask("我的待办里都写了些什么？").Contains("交蓝签草稿"),"A general inventory includes completed-only rows");
        foreach (var item in store.Read()) store.Delete(item.Id);
        Check(ask(retry).Contains("空"),"A refresh must not repeat a deleted title");
        using (var busy = new FileStream(Path.Combine(directory,"agenda.json.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
            string failed = ask(question);
            Check(failed.Contains("没能读到") && !failed.Contains("空"),"A read error is distinguishable from an empty agenda");
        }
        store.Add("重新读到这一项",null,now);
        Check(ask(retry).Contains("重新读到这一项"),"A retry after a transient file error can read the recovered store");
    }

    private static void SendFromPanel(DeskPanel panel,string question)
    {
        var composer = (TextBox)typeof(DeskPanel).GetField("composer",Private).GetValue(panel);
        composer.Text = question;
        var send = (Task)typeof(DeskPanel).GetMethod("SendChatAsync",Private).Invoke(panel,new object[]{null});
        DateTime until = DateTime.UtcNow.AddSeconds(8);
        while (!send.IsCompleted && DateTime.UtcNow<until) {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{})); Thread.Sleep(10);
        }
        Check(send.IsCompleted,"Chat UI send timed out"); send.GetAwaiter().GetResult();
    }

    private static void OpenChatWindows(Application app,string directory)
    {
        var pet = new CompanionService("普通角色",directory);
        new AgendaStore(directory).Add("校对绘本封面",null,DateTimeOffset.UtcNow);
        var panel = new DeskPanel(pet) {Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        try {
            panel.Show(); panel.Navigate("chat"); panel.UpdateLayout();
            SendFromPanel(panel,"我的待办里有什么？");
            Check(pet.History.Last().Content.Contains("校对绘本封面"),"Journal sent a no-key query");
            typeof(DeskPanel).GetMethod("InitializeMiniWindow",Private).Invoke(panel,null);
            var mini=app.Windows.Cast<Window>().Single(w => w != panel); mini.Opacity=0;
            panel.OpenMiniChat(SystemParameters.WorkArea,new Rect(100,100,140,270)); mini.UpdateLayout();
            SendFromPanel(panel,"那截止未定的呢？");
            Check(pet.History.Count==4 && pet.History.Last().Content.Contains("校对绘本封面"),"Pet mini chat shares the journal's follow-up");
        } finally { panel.ShutdownPanel(); }
    }

    [STAThread]
    public static void Main()
    {
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        string root=Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-agenda-chat-"+Guid.NewGuid().ToString("N"));
        try {
            ReadAccessConversation(Path.Combine(root,"visibility"));
            QueryStore(Path.Combine(root,"local"));
            OpenChatWindows(app,Path.Combine(root,"windows"));
            Console.WriteLine("Agenda chat passed: Beijing dates, status, details, edits, no-key journal and mini chat, isolated history and restart.");
        } catch (Exception error) {
            Console.Error.WriteLine(error.GetBaseException().Message);
            throw;
        } finally {
            app.Shutdown(); if (Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
