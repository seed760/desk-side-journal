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
    { if (!condition) throw new Exception(detail); }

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
        Check(pet.IsAgendaQuestion("我今天有哪些待办？"),"The no-key UI must admit a local agenda read");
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
        Check(!pet.IsAgendaQuestion("今天有什么好吃的？") && !pet.IsAgendaQuestion("明天的天气怎么样？") &&
            !pet.IsAgendaQuestion("我朋友说“看看我的待办”") && !pet.IsAgendaQuestion("帮我翻译：待办还有哪些？"),
            "Unrelated day questions and other people's instructions must stay in normal chat");
        Check(!pet.IsAgendaQuestion("银行几点开门？") && !pet.IsAgendaQuestion("礼堂在哪里？"),"Unknown follow-up subject doesn't open the agenda");
        foreach (string other in new[]{"他说今天有哪些待办","我没让你看我的待办","请不要列出我的待办","明天我该做什么菜？","我今天该做什么样的蛋糕？"})
            Check(!pet.IsAgendaQuestion(other),"Unrelated words or negated access opened the agenda: "+other);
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
            QueryStore(Path.Combine(root,"local"));
            OpenChatWindows(app,Path.Combine(root,"windows"));
            Console.WriteLine("Agenda chat passed: Beijing dates, status, details, edits, no-key journal and mini chat, isolated history and restart.");
        } finally {
            app.Shutdown(); if (Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
