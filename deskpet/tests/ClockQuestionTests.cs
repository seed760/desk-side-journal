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
                "你看这里是几点了","知乎娘，想问下这会儿是啥时候了？"}) {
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
                string answer = ask(q);
                Check(answer.Contains("北京时间 00:00") && answer.Contains("校对周报") && answer.Contains("00:25"),"Mixed local query lost part: "+q);
            }
            Check(ask("第一项几点截止？").Contains("00:25"),"Still follows the mixed reply's task references");
            foreach (string other in new[]{"纽约现在几点？","你觉得我今天几点睡？","你知道我昨天几点到的吗？","现在几点开门？",
                "下午三点提前二十分钟是几点","不知道现在几点也挺好。","不要告诉我现在几点。","帮我翻译：现在几点？",
                "事情是什么时候？","这件事是什么时候发生的，知知？","那个品牌叫知知","请问什么时候？","知乎娘，纽约现在几点？",
                "领导问：现在几点了？","现在几点，我该带伞吗？","今天星期几，告诉我周末怎么玩？","现在几点，看看我的待办，另外写一首诗"}) {
                Check(!pet.IsLocalFactQuestion(other),"Ordinary or mixed conversation routed as a pure fact: "+other);
            }
            AddOldRound(dir,"下面是我领导发过来的原话","你发过来。",now);
            Check(!pet.IsLocalFactQuestion(screenshot),"Pasted text announced in the preceding turn is another person's question");
            Check(pet.History.Any(t => t.Content.Contains("北京时间 14:13") && t.Role=="assistant" && t.ExcludeFromContext),
                "Local answer retained in journal and excluded from replay");
            Console.WriteLine("Local clock passed: exact screenshot, stale history, no-key chat, mixed questions, quote boundaries, Beijing 14:13 and midnight.");
        } catch (Exception ex) {
            Console.Error.WriteLine(ex.GetBaseException().Message); Environment.ExitCode=1;
        } finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
