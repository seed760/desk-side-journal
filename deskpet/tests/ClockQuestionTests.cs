using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class ClockQuestionTests
{
    private static void Check(bool ok, string reason)
    { if (!ok) throw new Exception(reason); }

    private static void AddOldRound(string directory, string question, string answer, DateTime when)
    {
        string path = Path.Combine(directory,"companion.json");
        var state = CompanionService.ReadState(path);
        var owner = state.Character(state.PersonaId);
        owner.Turns.Add(new ChatEntry { Role="user", Content=question, SentAtUtc=when });
        owner.Turns.Add(new ChatEntry { Role="assistant", Content=answer, SentAtUtc=when });
        owner.CompletedRounds++;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
    }

    private static void PreviousRound(string dir)
    {
        var pet = new CompanionService("虚构的桌宠",dir);
        string path = Path.Combine(dir,"companion.json");
        DateTime last = new DateTime(2026,12,1,15,58,0,DateTimeKind.Utc);
        DateTime now = last.AddMinutes(65);
        string exact = "嗯 你现在能知道我们上次说话是什么时候吗";
        Func<string,string> ask = q => pet.SendAsync(q,CancellationToken.None,now).GetAwaiter().GetResult();
        Func<string,string> local = q => {
            Check(pet.IsLocalFactQuestion(q,now),"Chat window would block without API key: "+q);
            return ask(q);
        };
        Check(!pet.IsLocalFactQuestion("隔了多久"),"An elapsed-time follow-up has no subject in an empty notebook");
        Check(local(exact).Contains("查不到"),"No earlier conversation; the current input is not the previous one");
        pet.ClearHistory();
        AddOldRound(dir,"晚点把书拿过来","我记着啦",last);
        var state=CompanionService.ReadState(path);
        var owner=state.Character(state.PersonaId);
        owner.Turns[1].SentAtUtc=last.AddMinutes(3);
        owner.Letters=new System.Collections.Generic.List<ChatLetter> { new ChatLetter { Receipt="quiet:"+Guid.NewGuid().ToString("N"),
            Body="第一次见到会开花的石头。",MemoryId="fiction",AfterRound=owner.CompletedRounds, SentAtUtc=now.AddMinutes(-1) } };
        long expectedRound=owner.CompletedRounds;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        string answer=local(exact);
        Check(answer.Contains("北京时间 2026年12月1日 23:58") && answer.Contains("2026年12月2日 00:01") &&
            !answer.Contains("01:02") && !answer.Contains("石头"),"Direct screenshot question must use the journal, not the latest letter: "+answer);
        var saved=pet.History.Last();
        Check(saved.ExcludeFromContext && saved.ConversationTimeRound==expectedRound,"Read-only receipt anchors follow-ups without entering ordinary chat");
        pet=new CompanionService("重开",dir);
        foreach(string q in new[]{"那具体几点呢？","上次聊天是什么时候","我们上次是什么时候聊天的？","我们上次聊天距现在多久了", "距离上次聊天多久了？","咱俩多久没说话了？",
            "你上次跟我聊天是什么时候","你还记得上一次和我聊天的时间吗","我们最后一次聊天是在什么时候","我上次找你是什么时候","我们上次说话到现在有多久了"}) {
            string line=local(q);
            Check(line.Contains("23:58") && (!q.Contains("多久") || line.Contains("1 小时 5 分钟")),q+" => "+line);
        }
        Check(local("我上一条消息是几点发的？").Contains("01:03"),"A literal last message includes the most recent time question");
        now=now.AddDays(1);
        pet=new CompanionService("隔天重开",dir);
        Check(!PreviousChatTime.IsQuestion("具体几点呢",CompanionService.ReadState(path).Character(pet.ActivePersona.Id),now) &&
            local("具体几点呢")=="现在是北京时间 01:03。", "Reopening the next day must not reuse yesterday's lookup for a bare clock question");
        foreach(string q in new[]{"上次聊了什么？","你上次写给我的信是什么时候？","你上次发消息是什么时候？","我和小陈上次说话是什么时候？","你上次和小刘聊天是什么时候","小美上次找你是什么时候",
            "他问：我们上次说话是什么时候？","翻译“我们上次说话是什么时候”","我们上次聊天是什么时候？再给我写首诗。",
            "你知道我们上次是几点到站的吗","记得我们上次聊天的内容吗","我不知道我们上次聊天是什么时候"}) {
            Check(!pet.IsLocalFactQuestion(q),"Ordinary request mistaken for a timestamp lookup: "+q);
        }
        string before=pet.ActivePersona.Id;
        string other=pet.SavePersona(null,"另一本手记","这是另一个测试角色");
        pet.SelectPersona(other);
        Check(local(exact).Contains("查不到"),"Another persona has no access to this time");
        pet.SelectPersona(before);
        // A new dated conversation is a new reference. A hidden private round cannot supply timing.
        AddOldRound(dir,"我来取书啦","给",now.AddMinutes(-4));
        AddOldRound(dir,"虚构的私人话题","答复",now.AddMinutes(-1));
        state=CompanionService.ReadState(path); owner=state.Character(before);
        owner.Turns.Last().ReadingScope="other-account";
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        Check(local(exact).Contains("00:59"),"Ignore hidden history just like the visible journal");
        AddOldRound(dir,"一段测试用的旧交谈","一次有据可查的答复",now.AddMinutes(-2));
        state=CompanionService.ReadState(path); owner=state.Character(before);
        owner.Turns.Last().ExcludeFromContext=true;
        owner.Turns.Last().RelationshipKey="forgotten-moment";
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        string visibleTime=local("我们上次聊天是什么时候");
        Check(visibleTime.Contains("01:01") && !visibleTime.Contains("旧交谈") && !visibleTime.Contains("答复"),
            "A forgotten relationship remains visible in the journal; disclose only the timestamp, not its retired words");
        now=now.AddMinutes(5);
        Check(local("具体几点呢")=="现在是北京时间 01:08。","Five minutes begins a new group for a bare question");
        AddOldRound(dir,"这是一轮没有时间戳的旧记录","收到了",now);
        state=CompanionService.ReadState(path); owner=state.Character(before);
        owner.Turns[owner.Turns.Count-2].SentAtUtc=null; owner.Turns.Last().SentAtUtc=null;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        Check(local(exact).Contains("没留下") && local("那是几点？").Contains("没留下"),"Do not substitute an older stamped round for undated history");
        AddOldRound(dir,"下面是我领导发过来的原话","你发过来。",now);
        Check(!pet.IsLocalFactQuestion(exact),"A forwarded question is not this user's query");
        pet.ClearHistory();
        Check(local(exact).Contains("查不到"),"A cleared transcript cannot be recovered from previous answers or letters");
    }

    private static void QuotedRound(string dir)
    {
        var pet=new CompanionService("虚构角色，会故意把每个时间都说成五点。",dir);
        DateTime now=new DateTime(2026,12,2,4,0,0,DateTimeKind.Utc), earlier=now.AddHours(-15);
        string path=Path.Combine(dir,"companion.json");
        const string caption="不对，我发错演出票了。抱歉，我说的是这件事";
        const string link="https://www.zhihu.com/question/12345/answer/54321";
        AddOldRound(dir,"［图片］ "+caption,"我看到那只纸船了。",earlier);
        var state=CompanionService.ReadState(path); var owner=state.Character(state.PersonaId);
        owner.Turns[1].SentAtUtc=earlier.AddMinutes(2);
        owner.Turns[1].Sources=new System.Collections.Generic.List<ChatSource> { new ChatSource {Title="做一艘蓝色纸船", Url=link},
            null, new ChatSource {Title="格式错误的隐藏门票",Url="not-a-zhihu-url"},
            new ChatSource {Title="第四张隐藏的紫色门票",Url="https://www.zhihu.com/question/321/answer/456"} };
        owner.Letters=new System.Collections.Generic.List<ChatLetter> {
            new ChatLetter {Receipt="quiet:"+Guid.NewGuid().ToString("N"),Body="蓝纸卷起来很像浪。",SentAtUtc=earlier.AddMinutes(9)} };
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        for(int i=0;i<13;i++) AddOldRound(dir,"之后去看第"+i+"个沙丘","好。",earlier.AddHours(2).AddMinutes(i));
        Func<string,string> local=q=>{
            Check(pet.IsLocalFactQuestion(q,now),"Quoted question must be available without a model key: "+q);
            return pet.SendAsync(q,CancellationToken.None,now).GetAwaiter().GetResult();
        };
        string q1="好 你现在对一下这条是什么时候发的“"+caption+"”";
        Check(local(q1).Contains("你发这条消息的时间是北京时间 2026年12月1日 21:00") &&
            local(q1).Contains("21:00"),"A dated caption beyond twelve rounds resolves to the same record on repeat");
        Check(local("我上次说「"+caption+"」是什么时候？").Contains("21:00"),"Explicit sender of an old image caption");
        Check(local("你说“我看到那只纸船了”是几点？").Contains("我发这条回复的时间是北京时间 2026年12月1日 21:02"),"The assistant's own later timestamp");
        Check(local("“"+link+"”是什么时候发的？").Contains("21:02") &&
            local("“蓝纸卷起来很像浪。”是什么时候发的？").Contains("这封来信的时间是北京时间 2026年12月1日 21:09"),"A link or a letter owns its own timestamp");
        Check(local("「第四张隐藏的紫色门票」是什么时候发的").Contains("没找到") &&
            local("「格式错误的隐藏门票」是什么时候发的").Contains("没找到"),"Only links the notebook actually rendered have a lookup time");
        Check(local("「好。」是什么时候发的").Contains("多条") && local("「窗边那张橙色票根」是什么时候发的").Contains("没找到"),"Repeated and missing text cannot receive a guessed time");
        AddOldRound(dir,"信封上贴着银色海星","那一笔少了点墨。",earlier);
        state=CompanionService.ReadState(path); owner=state.Character(state.PersonaId);
        owner.Turns[owner.Turns.Count-2].SentAtUtc=null;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        Check(local("我说“信封上贴着银色海星”是什么时候？").Contains("没留下"),"Legacy text has no fabricated timestamp");
        AddOldRound(dir,"帮我看看下周的校对安排","先校对青花图案。",earlier.AddMinutes(15));
        state=CompanionService.ReadState(path); owner=state.Character(state.PersonaId);
        owner.Turns[owner.Turns.Count-2].ExcludeFromContext=owner.Turns.Last().ExcludeFromContext=true;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        Check(local("「帮我看看下周的校对安排」是什么时候发的").Contains("21:15"),"A visible legacy local answer is outside replay but still dated in the notebook");
        AddOldRound(dir,"蓝伞还在车站吗","带回来了。",earlier);
        state=CompanionService.ReadState(path); owner=state.Character(state.PersonaId);
        owner.Turns.Last().ReadingScope="other-account";
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        Check(local("「蓝伞还在车站吗」是什么时候发的").Contains("没找到"),"Revoked text is unavailable to quoted lookup");
        string other=pet.SavePersona(null,"新角色","这是另一份手记。"); pet.SelectPersona(other);
        Check(local(q1).Contains("没找到"),"Selected character owns the quoted record");
        foreach(string text in new[]{"帮我翻译“什么时候发的？”","如果有人问“信封”的发送时间该怎么回答？","“信封”是几点发的？再解释一下故事。"})
            Check(!pet.IsLocalFactQuestion(text,now),"Quoting a time query or asking for another task stays in chat: "+text);
    }

    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-clock-"+Guid.NewGuid().ToString("N"));
        try {
            var pet = new CompanionService("喜欢用玩笑接话的角色",dir);
            DateTime now = new DateTime(2026,12,1,6,13,0,DateTimeKind.Utc);
            AddOldRound(dir,"我刚才说我这儿凌晨零点半","现在肯定比刚才晚了。",now.AddMinutes(-5));
            string screenshot = "那你知道我这边现在几点了吗";
            Func<string,string> ask = q => pet.SendAsync(q,CancellationToken.None,now).GetAwaiter().GetResult();
            foreach (string q in new[]{screenshot,"你能告诉我现在几点了吗？","你知道我这边现在是什么时间吗",
                "想问下现在几点了","你说刚才是零点半，那现在到底几点了","我不是想让你查我的待办，我想知道现在几点了",
                "请问现在是什么时间","报个时","北京时间是多少？","现在是什么时候了","现在几点啦，知知",
                "你看这里是几点了","知乎娘，想问下这会儿是啥时候了？","我更改了一下设置 现在你能知道几点了吗",
                "如实回答就好 不要猜测 现在几点了","我刚把系统设置改好了。你现在能告诉我几点了吗？",
                "我更新了软件，现在可以告诉我几点几分吗？",
                "不要乱猜，请准确回答：现在几点啦？","我重新打开了程序现在你读得到几点吗",
                "我刚写完报告，现在到底几点了？","换完接口了，现在你看得到几点了吗？","现在几点了，如实回答就好。不要猜测。"}) {
                Check(pet.IsLocalFactQuestion(q),"No-key window denied: "+q);
                Check(ask(q)=="现在是北京时间 14:13。","Clock guessed or returned a stale time: "+q);
            }
            foreach (string q in new[]{"今天是什么日期？","今天是几月几日","今天周几","今天几号，星期几？"}) {
                string answer = ask(q);
                Check(answer.Contains("星期二") && (q=="今天周几" || answer.Contains("12月1日")),q+" => "+answer);
            }
            string both = ask("你那边现在是几月几号、几点几分？");
            Check(both.Contains("14:13") && both.Contains("2026年12月1日"),"Report both requested fields");
            now = new DateTime(2026,12,1,15,59,0,DateTimeKind.Utc);
            Check(ask("今天几号？现在几点？").Contains("星期二，23:59"),"Pre-midnight Beijing wall time");
            now = now.AddMinutes(1);
            pet = new CompanionService("重开",dir);
            Check(ask("今天几号？现在几点？").Contains("2026年12月2日，星期三，00:00"),"Fresh after restart and midnight");

            var store = new AgendaStore(dir);
            var stamp = new DateTimeOffset(now);
            store.Add("校对周报", stamp.AddMinutes(25), stamp);
            foreach (string q in new[]{"现在几点了？顺便看看我今天有哪些待办？","我今天有哪些待办？顺便告诉我现在几点。"}) {
                Check(!pet.IsLocalFactQuestion(q),"A mixed clock and agenda question must reach the conversation model in full: "+q);
            }
            Check(!pet.IsLocalFactQuestion("第一项几点截止？"),"A task follow-up uses the model's live task list");
            Check(ChatClock.Answer("不要猜测，我的待办明天几点截止？",now)==null,"The time of a task is not the current clock");
            foreach (string other in new[]{"纽约现在几点？","你觉得我今天几点睡？","你知道我昨天几点到的吗？","现在几点开门？",
                "下午三点提前二十分钟是几点","不知道现在几点也挺好。","不要告诉我现在几点。","帮我翻译：现在几点？",
                "事情是什么时候？","这件事是什么时候发生的，知知？","那个品牌叫知知","请问什么时候？","知乎娘，纽约现在几点？",
                "领导问：现在几点了？","现在几点，我该带伞吗？","今天星期几，告诉我周末怎么玩？","现在几点，看看我的待办，另外写一首诗",
                "我刚改了设置，东京现在几点了？","请如实回答就好，我昨天几点开始改设置？",
                "我更改了一下设置，先告诉我怎么备份，再告诉我现在几点。",
                "他让我如实回答就好，不要猜测，现在几点了？","请翻译‘如实回答就好，不要猜测，现在几点了’",
                "我刚更新了设置 现在几点了 还要不要改回来？","我刚到了东京，现在几点了？","我已经问过他了，现在几点了？",
                "我想让你告诉我几点到站，现在几点了？","我把时区改成纽约了，现在几点了？","你刚说了什么，现在几点？"}) {
                Check(!pet.IsLocalFactQuestion(other),"Ordinary or mixed conversation routed as a pure fact: "+other);
            }
            AddOldRound(dir,"下面是我领导发过来的原话","你发过来。",now);
            Check(!pet.IsLocalFactQuestion(screenshot),"Pasted text announced in the preceding turn is another person's question");
            Check(pet.History.Any(t => t.Content.Contains("北京时间 14:13") && t.Role=="assistant" && t.ExcludeFromContext),
                "Local answer retained in journal and excluded from replay");
            PreviousRound(Path.Combine(dir,"previous-round"));
            QuotedRound(Path.Combine(dir,"quoted-time"));
            Console.WriteLine("Local clock passed: current and previous Beijing times, screenshot wording, no-key chat, follow-ups, midnight, letters, privacy, restart and legacy history.");
        } catch (Exception ex) {
            Console.Error.WriteLine(ex.GetBaseException().Message); Environment.ExitCode=1;
        } finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
