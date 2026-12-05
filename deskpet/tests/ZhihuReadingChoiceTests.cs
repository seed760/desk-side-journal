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

    private sealed class Guest : IPublicWebsiteSession
    {
        internal readonly List<string> Visits=new List<string>();
        internal bool Closed;
        internal Action BeforeRead;
        public Task<PublicWebsitePage> ReadAsync(string url,int part,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Visits.Add(url+"#"+part);
            if (BeforeRead!=null) BeforeRead();
            var page=new PublicWebsitePage {Url=url, Title="本机样本", Text="这页只展示列表和标题。"};
            if (url==ZhihuBrowserWindow.HomeUrl) {
                page.More=part==1;
                page.Links=new List<ChatSource>{new ChatSource {Title=part==1 ? "第一段见到的标题" : "翻开第二段才见到的标题",
                    Url=part==1 ? "https://www.zhihu.com/question/171" : First}};
            } else if (url.EndsWith("/171")) {
                page.Post=new ZhihuPost{Url=url,Title="只看见标题",Summary="这个问题的标题是：只看见标题"};
            } else {
                string title=url==First ? "铜版小画" : "石版小画";
                page.Text="页面上还有别的回答和推荐";
                page.Post=new ZhihuPost{Url=url,Title=title,Summary=title+"的原文讲到换纸和墨痕。"};
            }
            return Task.FromResult(page);
        }
        public Task<ChatImageAttachment> FetchImageAsync(ChatSource source,CancellationToken token)
        {throw new Exception("Unexpected artwork fetch");}
        public void Dispose() { Closed=true; }
    }

    private static async Task BrowserReading(string dir)
    {
        var token=CancellationToken.None;
        var prefs=new DesktopPreferences{AllowZhihuReading=true};
        prefs.Save(dir);
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,c)=>Task.FromResult(Rows())));
        var pet=new CompanionService("我喜欢版画。",dir,account);
        pet.StopMemoryLearning();
        pet.SaveProfile(null,"测试","http://127.0.0.1:28612/v1","test",null,true);
        await account.ConnectAsync("local-browser-fixture",token);
        var guest=new Guest();
        pet.OpenPublicBrowser=d=>guest;
        var steps=new Queue<Func<string,string>>();
        Func<string,int,string> open=(url,part)=>Json.Serialize(new {action="open",url,part});
        const string stop="{\"action\":\"stop\"}";
        var now=new DateTime(2026,12,1,2,0,0,DateTimeKind.Utc);
        using(var reader=new ZhihuReadingService(pet,()=>now,(m,s,input,n,c)=>{
            Check(steps.Count>0,"Unexpected model request");
            return Task.FromResult(steps.Dequeue()(input));
        })) {
            Check((await reader.ReadAsync(token)).Entry==null && guest.Visits.Count==0,"Stop grade sends zero backend requests");
            reader.SetEnabled(true);
            steps.Enqueue(i=>open(ZhihuBrowserWindow.HomeUrl,1));
            steps.Enqueue(i=>{Check(i.Contains("第一段见到的标题"),"First page reaches model");return open("https://www.zhihu.com/question/171",1);});
            steps.Enqueue(i=>{Check(i.Contains("\"post_excerpt\":null"),"Title-only question never becomes an excerpt");return open(ZhihuBrowserWindow.HomeUrl,2);});
            steps.Enqueue(i=>{Check(i.Contains("翻开第二段才见到的标题"),"Second page reaches model");return open(First,1);});
            steps.Enqueue(i=>open(First,2));
            steps.Enqueue(i=>{Check(i.Contains("还没有心得"),"She can read another section of the same post before taking a note");return "{\"action\":\"reflect\"}";});
            steps.Enqueue(i=>{Check(i.Contains("铜版小画的原文") && !i.Contains("页面上还有别的回答"),"Confirmed excerpt is separate from page chrome");
                return "{\"reflection\":\"我想留下纸上那道墨痕。\",\"remember\":true,\"share\":true}";});
            steps.Enqueue(i=>{Check(i.Contains("铜版小画的原文") && i.Contains("继续看"),"Can read again after reflection");return open(Second,1);});
            steps.Enqueue(i=>"{\"action\":\"reflect\"}");
            steps.Enqueue(i=>"{\"reflection\":\"这个想法先搁在手帐里。\",\"remember\":false,\"share\":false}");
            steps.Enqueue(i=>stop);
            var read=await reader.ReadAsync(token);
            var first=reader.ArchiveEntry("p/151");
            Check(read.Entry.Url==Second && first!=null && first.Remembered && first.WantsToShare && !first.LetterShown &&
                !read.Entry.Remembered && reader.ArchivePage().Total==2 && pet.CountUnreadLetters(false)==0 &&
                reader.ChoiceCallsToday==9 && reader.ModelCallsToday==2 && reader.SearchesToday==6 && guest.Closed,
                "One reading opportunity can browse, think, skip, save two real posts and send zero letters");
            steps.Enqueue(i=>stop);
            Check((await reader.ReadAsync(token)).Entry==null && guest.Visits.Count==6 && steps.Count==0,
                "A fresh opportunity can end before opening a page");

            steps.Enqueue(i=>open(ZhihuBrowserWindow.HomeUrl,1));
            guest.BeforeRead=()=>reader.SetEnabled(false);
            try { await reader.ReadAsync(token); throw new Exception("Disabled read completed"); } catch(OperationCanceledException) {}
            Check(steps.Count==0 && reader.ArchivePage().Total==2,"Closing reading while browser works discards its observation");
            reader.SetEnabled(true);
            guest.BeforeRead=null;
            const string owner="https://www.zhihu.com/people/local-fixture";
            const string signedUrl="https://zhuanlan.zhihu.com/p/168";
            int signedReads=0;
            account.WebsiteRead=(d,o,url,part,avatar,ct)=>{
                if(url=="identity") return Task.FromResult(new WebsitePage {Owner=owner});
                signedReads++;
                return Task.FromResult(new WebsitePage {Owner=owner,Url=signedUrl,Title="登录页",Text="本人推荐",
                    Post=new ZhihuPost {Url=signedUrl,Title="墨色",Summary="登录阅读页真实留下的摘录"}});
            };
            await account.SetWebsiteBrowsingAsync(true,token);
            steps.Enqueue(i=>{Check(i.Contains("已授权的知乎网站"),"Signed-in site used when granted");return open(signedUrl,1);});
            steps.Enqueue(i=>"{\"action\":\"reflect\"}");
            steps.Enqueue(i=>"{\"reflection\":\"我喜欢墨色还浅的时候。\",\"remember\":false,\"share\":false}");
            steps.Enqueue(i=>stop);
            var signed=await reader.ReadAsync(token);
            Check(signedReads==1 && first.Url!=signed.Entry.Url && signed.Entry.ArchivePermissions.Contains(account.WebsitePermission) &&
                reader.ArchiveEntry("p/168")!=null && reader.ArchivePage().Total==3,"Signed-in observations carry the actual binding");
            var restored=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,c)=>Task.FromResult(Rows())));
            var afterRestart=new CompanionService("虚构人设",dir,restored);
            afterRestart.StopMemoryLearning();
            int checks=0;
            restored.WebsiteRead=(d,o,url,part,avatar,ct)=>{
                Check(url=="identity","Rechecking a reading only checks the authorized identity");
                return Task.FromResult(new WebsitePage{Owner=++checks==1 ? "https://www.zhihu.com/people/different" : owner});
            };
            using (var old=new ZhihuReadingService(afterRestart)) {
                int readsAtRestart=old.SearchesToday;
                Check(old.ArchivePage().Total==2 &&
                    !await old.VerifyArchiveWebsiteAsync(afterRestart.ActivePersona.Id,restored.Revision,token) &&
                    old.ArchiveEntry("p/168")==null,"Different signed-in owner cannot read a previous account's private archive");
                Check(await old.VerifyArchiveWebsiteAsync(afterRestart.ActivePersona.Id,restored.Revision,token) &&
                    old.ArchiveEntry("p/168")!=null && checks==2 && old.SearchesToday==readsAtRestart,
                    "A deliberate archive lookup restores authorized past readings after restart without starting a new reading");
            }
            restored.StopFavoritesSync();
            await account.SetWebsiteBrowsingAsync(false,token);
            Check(reader.ArchiveEntry("p/168")==null && reader.ArchivePage().Total==2 && steps.Count==0,"Revocation immediately removes signed-in reading from the visible archive");
            const string noThought="https://zhuanlan.zhihu.com/p/170";
            now=now.AddDays(1);
            steps.Enqueue(i=>open(noThought,1));
            steps.Enqueue(i=>{Check(i.Contains("石版小画的原文"),"Actual excerpt reached her before she stopped");return stop;});
            await reader.ReadAsync(token);
            var skim=reader.ArchiveEntry("p/170");
            Check(skim!=null && skim.ReflectionVersion==ReadingEntry.ExcerptOnly && skim.Reflection==null && !skim.OnlyTitle &&
                reader.ModelCallsToday==0 && !skim.Remembered && !skim.WantsToShare,
                "A genuinely viewed excerpt stays findable with no paid reflection, invented thought or unsolicited letter");
            steps.Enqueue(i=>stop);
            Check((await reader.ReadAsync(token)).Entry==null && reader.ModelCallsToday==0 && steps.Count==0,
                "Her choice to put down a post does not force a reflection on the next opportunity");
        }
        account.StopFavoritesSync();
    }
    private static async Task Run(string dir)
    {
        // With both kinds of web access disabled only the permitted feed interfaces remain.
        new DesktopPreferences {AllowPublicBrowsing=false, AllowZhihuReading=true}.Save(dir);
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
        try {Run(dir).GetAwaiter().GetResult(); BrowserReading(Path.Combine(dir,"browser")).GetAwaiter().GetResult(); Console.WriteLine("Reading choices passed: menus, guest and signed-in pages, continued reading, declined reads, permissions, memory and quotas."); return 0;}
        catch (Exception e) {Console.Error.WriteLine(e);return 1;}
        finally {if (Directory.Exists(dir)) Directory.Delete(dir,true);}
    }
}
