using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class ZhihuReadingChoiceTests
{
    private static void Check(bool ok,string why) { if (!ok) throw new Exception(why); }
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    private static string Rows(params object[] rows) { return Json.Serialize(new {Code=0,Data=new {Items=rows}}); }
    private const string First="https://zhuanlan.zhihu.com/p/151";
    private const string Second="https://zhuanlan.zhihu.com/p/152";

    private static async Task Run(string dir)
    {
        var token=CancellationToken.None;
        string lastPath=null;
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((uri,k,c)=>{
            lastPath=uri.AbsolutePath;
            if (lastPath.EndsWith("/favlists")) return Task.FromResult(Rows());
            if (lastPath.EndsWith("/question_recommendations")) return Task.FromResult(Rows(
                new {Title="第一个问题",Url="https://www.zhihu.com/question/70"},
                new {Title="第二个问题",Url="https://www.zhihu.com/question/71"}));
            Check(lastPath.EndsWith("/question_answers") && Uri.UnescapeDataString(uri.Query).Contains("71"),"Model-picked question opened");
            return Task.FromResult(Rows(new {Summary="原文提到了气流和土坡。",Url="https://www.zhihu.com/question/71/answer/701"},
                new {Summary="原文还比较了风筝的尾巴。",Url="https://www.zhihu.com/question/71/answer/702"}));
        }));
        var pet=new CompanionService("你喜欢玩游戏，也会好奇别的事。",dir,account);
        pet.StopMemoryLearning();
        pet.SaveProfile(null,"选帖测试","http://127.0.0.1:28361/v1","test",null,true);
        await account.ConnectAsync("fixture",token);
        account.SetAllProfileAccess(false);
        var calls=new Queue<Func<string,string>>();
        var now=new DateTime(2026,11,25,4,0,0,DateTimeKind.Utc);
        using (var reader=new ZhihuReadingService(pet,()=>now,(model,system,input,budget,ct)=>{
            Check(calls.Count>0,"Unexpected model request");
            return Task.FromResult(calls.Dequeue()(input));
        })) {
            reader.SetEnabled(true);
            reader.SetPageRecommendations(new[] {
                new ZhihuKnowledgeCard {Title="游戏过关",Text="第一篇真实的游戏攻略。",Url=First},
                new ZhihuKnowledgeCard {Title="铜版藏书票",Text="第二篇真实的刻刀笔记。",Url=Second}
            },account.Revision);
            calls.Enqueue(input=>{
                Check(input.Contains("post1") && input.Contains("铜版藏书票") && !input.Contains("profile:"),"Authorized menu contains both real candidate excerpts");
                return "```json\n{\"pick\":\"post1\"}\n```";
            });
            calls.Enqueue(input=>{
                Check(input.Contains("第二篇真实的刻刀笔记") && !input.Contains("第一篇真实的游戏攻略"),"Chosen post alone reaches reflection");
                return "{\"reflection\":\"那把刻刀转弯的细节，我还挺想再看一次。\",\"remember\":true,\"share\":false}";
            });
            var result=await reader.ReadAsync(token);
            Check(result.Entry!=null && result.Entry.Url==Second && result.Entry.ModelSelected && result.Entry.Remembered &&
                !result.Entry.WantsToShare && reader.ChoiceCallsToday==1 && reader.ModelCallsToday==1 && reader.SearchesToday==0,
                "Model picks the second, low-keyword-affinity post and may remember without sharing");
            calls.Enqueue(input=>{
                var fields=Json.Deserialize<Dictionary<string,object>>(input);
                Check(!Json.Serialize(fields["choices"]).Contains("铜版藏书票") && Json.Serialize(fields["reading_archive"]).Contains("铜版藏书票"),
                    "Read post stays in the reading archive and leaves the new-post menu");
                return "{\"archive\":{\"query\":\"铜版\"}}";
            });
            calls.Enqueue(input=>{
                Check(input.Contains("p/152"),"On-demand old directory includes stable article id");
                return "{\"archive\":{\"id\":\"p/152\"}}";
            });
            calls.Enqueue(input=>{
                Check(input.Contains("那把刻刀转弯的细节") && input.Contains("第二篇真实的刻刀笔记"),"Model can read its original thought and then decline new reading");
                return "{\"pick\":\"skip\"}";
            });
            Check((await reader.ReadAsync(token)).Entry==null && reader.Recent().Count==1 && reader.ModelCallsToday==1,"Skip never reads a post");
            calls.Enqueue(input=>"{\"pick\":\"profile:votes\"}");
            Check((await reader.ReadAsync(token)).Entry==null && reader.SearchesToday==0,"Unavailable source cannot be opened");
            calls.Enqueue(input=>"{\"pick\":\"recommend\"}");
            calls.Enqueue(input=>{ Check(input.Contains("第二个问题"),"Actual recommended questions"); return "{\"pick\":\"q1\"}"; });
            calls.Enqueue(input=>{ Check(input.Contains("风筝的尾巴"),"Actual answer excerpts"); return "{\"pick\":\"post1\"}"; });
            calls.Enqueue(input=>"{\"reflection\":\"原来风筝尾巴还跟气流有关。\",\"remember\":false,\"share\":false}");
            var answer=await reader.ReadAsync(token);
            Check(answer.Entry!=null && answer.Entry.Url.EndsWith("/702") && !answer.Entry.Remembered &&
                reader.SearchesToday==2 && reader.ChoiceCallsToday==8,"Source, question, archive requests and answer all selected by model; separate budgets charge actual attempts");
            account.SetProfileAccess("votes",true);
            calls.Enqueue(input=>{
                Check(input.Contains("profile:votes"),"Granted section offered");
                account.SetProfileAccess("votes",false);
                return "{\"pick\":\"profile:votes\"}";
            });
            try {await reader.ReadAsync(token); throw new Exception("Revocation was ignored");} catch (OperationCanceledException) {}
            Check(reader.SearchesToday==2 && calls.Count==0,"Revocation cancels the planned read before dispatch");
            now=now.AddDays(1);
            Check(reader.ChoiceCallsToday==0 && reader.ModelCallsToday==0,"Beijing day rollover resets both model budgets");
            reader.SetPageRecommendations(new[]{new ZhihuKnowledgeCard{Title="游戏过关",Text="第一篇真实的游戏攻略。",Url=First}},account.Revision);
            calls.Enqueue(input=>"{\"pick\":\"post0\"}");
            calls.Enqueue(input=>"{\"reflection\":\"我想再琢磨这个细节。\",\"share\":false}");
            var incomplete=await reader.ReadAsync(token);
            Check(incomplete.Entry!=null && incomplete.Entry.Failures==1 && incomplete.Entry.Reflection==null && !incomplete.Entry.Remembered,
                "Missing memory decision leaves the reading pending");
            now=now.AddMinutes(6);
            calls.Enqueue(input=>"{\"reflection\":\"我想再琢磨这个细节。\",\"remember\":false,\"share\":false}");
            var retried=await reader.ReadAsync(token);
            Check(retried.Entry.Url==First && retried.Entry.Reflection!=null && !retried.Entry.Remembered && reader.ChoiceCallsToday==1,
                "Retry completes the existing reading without selecting a new post");
        }
        account.StopFavoritesSync();
    }

    public static int Main()
    {
        string dir=Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-choice-"+Guid.NewGuid().ToString("N"));
        try {Run(dir).GetAwaiter().GetResult(); Console.WriteLine("Reading choices passed: real menus, selected sources, skipped reads, private permissions, memory and quotas."); return 0;}
        catch (Exception e) {Console.Error.WriteLine(e);return 1;}
        finally {if (Directory.Exists(dir)) Directory.Delete(dir,true);}
    }
}
