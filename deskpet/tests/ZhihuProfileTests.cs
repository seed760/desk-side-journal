using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal static class ZhihuProfileTests
    {
        private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
        private static async Task Denied(Task work)
        {
            try { await work; } catch (InvalidOperationException) { return; }
            throw new Exception("Disabled or conflicting source yielded content");
        }
        private static async Task AccountTests(string dir)
        {
            var none = CancellationToken.None;
            var paths = new List<string>();
            const string pre = "{\"Code\":0,\"Data\":{\"Items\":[";
            var api = new ZhihuOfficialClient((u,key,t) => {
                paths.Add(u.PathAndQuery);
                if (u.AbsolutePath.EndsWith("/contents")) return Task.FromResult(pre +
                    "{\"Title\":\"我的手帐\",\"Summary\":\"自己写的文章摘要\",\"ContentType\":\"article\",\"Url\":\"https://zhuanlan.zhihu.com/p/123\"}," +
                    "{\"Title\":\"不能混进文章的数据\",\"ContentType\":\"pin\",\"Url\":\"https://www.zhihu.com/pin/123\"}],\"Paging\":{\"IsEnd\":false,\"NextOffset\":30}}}");
                if (u.AbsolutePath.EndsWith("/followees")) return Task.FromResult(pre +
                    "{\"Fullname\":\"示例作者\",\"Headline\":\"某课程的主讲老师\",\"Url\":\"https://www.zhihu.com/people/teacher\"}]}}");
                return Task.FromResult(pre+"]}}");
            });
            var acc = new ZhihuAccountService(dir,api);
            await acc.ConnectAsync("fixture-profile",none);
            Check(acc.ProfileAccess("favorites") && ZhihuAccountService.ProfileSources.Where(s=>s.Key!="favorites").All(s=>!acc.ProfileAccess(s.Key)),"Default and legacy source permissions");
            acc.SetProfileAccess("favorites",false);
            var before=paths.Count;
            await Denied(acc.FavoritesAsync("",none)); await Denied(acc.BrowseAsync(null,none));
            await Denied(acc.ListFoldersAsync(none)); await Denied(acc.SyncFavoritesNowAsync(none)); await Denied(acc.ReadProfileSourceAsync("article",none));
            Check(paths.Count==before && acc.CaptureReadingSource().Favorites.Count==0,"Closed sources produce no calls or cache");
            acc.SetProfileAccess("article",true);
            var articles=await acc.ReadProfileSourceAsync("article",none);
            Check(articles.Single().Title=="我的手帐" && paths.Last().Contains("ContentType=article"),"Official creator route requests a single allowed kind");
            before=paths.Count;
            await acc.ReadProfileSourceAsync("article",none);
            Check(before==paths.Count,"Content snapshots limit duplicate API calls");
            var page=await api.ProfilePageAsync("fixture","article","30",none);
            Check(paths.Last().Contains("Offset=30") && page.NextOffset==null,"Later offsets passed to official API; stalled cursor ends");
            acc.SetProfileAccess("followees",true);
            Check((await acc.ReadProfileSourceAsync("followees",none)).Single().Title=="示例作者","Followed user uses official names and links");
            var rows=Enumerable.Range(1,8).Select(i=>new ZhihuPost { Title="片段"+i, Url="https://zhuanlan.zhihu.com/p/"+i, Summary="测试摘要"+i }).ToList();
            string owner="https://www.zhihu.com/people/testing";
            acc.ProfileWebRead=(directory,key,cursor,allowed,who,sample,t)=>Task.FromResult(new ProfileWebPage { Owner=owner, Items=rows.Skip(sample%rows.Count).Take(2).ToList(),Next=null });
            acc.SetProfileAccess("votes",true);
            Check((await acc.ReadProfileSourceAsync("votes",none)).Select(p=>p.Title).SequenceEqual(new[]{"片段1","片段2"}) &&
                (await acc.ReadProfileSourceAsync("votes",none)).Select(p=>p.Title).SequenceEqual(new[]{"片段3","片段4"}),"Frequent approval sample rotates and never accumulates the whole feed");
            Check(Enumerable.Range(0,6).Select(i=>acc.NextProfileSource().Key).SequenceEqual(new[]{"votes","article","followees","votes","article","followees"}),"Fair rotation with an approval sample every third reading opportunity");
            var restarted=new ZhihuAccountService(dir,api);
            Check(!restarted.ProfileAccess("favorites") && restarted.ProfileAccess("votes") && restarted.ProfileAccess("article"),"Permissions survive restart");
            owner="https://www.zhihu.com/people/switched";
            await Denied(acc.ReadProfileSourceAsync("votes",none));
            var started=new TaskCompletionSource<bool>();
            var finish=new TaskCompletionSource<ProfileWebPage>();
            acc.ProfileWebRead=(directory,key,cursor,allowed,who,sample,t)=>{ started.SetResult(true);return finish.Task;};
            var inFlight=acc.ReadProfileSourceAsync("votes",none);
            await started.Task;
            acc.SetProfileAccess("votes",false);
            finish.SetResult(new ProfileWebPage { Owner=owner,Items=rows });
            try { await inFlight; throw new Exception("Superseded profile read"); } catch (OperationCanceledException) { }
            await acc.ConnectAsync("other-account",none);
            Check(!acc.ProfileAccess("votes") && !acc.ProfileAccess("article"),"A new official account receives separate permissions");
            int changes = 0, revision = acc.Revision;
            acc.Changed += delegate { changes++; };
            foreach (bool enabled in new[] { true,false }) {
                acc.SetAllProfileAccess(enabled);
                acc.SetAllProfileAccess(enabled);
                var reopened = new ZhihuAccountService(dir,api);
                Check(acc.Revision==++revision && changes==(enabled ? 1 : 2) &&
                    ZhihuAccountService.ProfileSources.All(s=>acc.ProfileAccess(s.Key)==enabled && reopened.ProfileAccess(s.Key)==enabled),
                    "A bulk change persists every permission atomically and repeated clicks do not notify twice");
            }
            acc.StopFavoritesSync();
        }

        private const string Owner = "https://www.zhihu.com/people/fixture";
        private static string Card(string label,string link,string text)
        {
            return "<article class='List-item'><div class='List-itemMeta'>"+label+"</div><h2><a href='"+link+"'>"+text+
                "</a></h2><div class='RichText'>这个是条目的实际摘录，而不是按钮标签。</div></article>";
        }
        private static async Task WebTests(string dir)
        {
            bool logged=true, voteTab=false, literalAlias=false, skipFirstVotes=false;
            var paths=new List<string>();
            Action<CoreWebView2> attach = core => {
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (sender,e)=>{
                    string path=new Uri(e.Request.Uri).PathAndQuery;
                    if (e.ResourceContext==CoreWebView2WebResourceContext.Document) paths.Add(path);
                    if (path=="/people/me") {
                        e.Response=literalAlias ? core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("<header>知乎</header>")),200,"OK","Content-Type: text/html; charset=utf-8") :
                            core.Environment.CreateWebResourceResponse(new MemoryStream(),302,"Found","Location: "+Owner);
                        return;
                    }
                    string html="<!doctype html><meta charset='utf-8'>" +
                        (logged && path=="/" ? "<div class='AppHeader-profile'><a href='/people/fixture'>我的主页</a></div>" : "") +
                        (logged?"<header class='ProfileHeader'><a href='/people/fixture/edit'>编辑个人资料</a></header>":"")+
                        "<nav class='ProfileMain-tabs'><a href='/people/fixture/activities'>动态</a><a href='/people/fixture/annotation'>划线 1</a>" +
                        (voteTab?"<a href='/people/fixture/upvoted'>赞同 2</a>":"")+"</nav>" +
                        "<aside class='Profile-sideColumn'><a href='/people/fixture/following/topics'>关注的话题 3</a></aside><main class='Profile-mainColumn'><section class='List'>";
                    if(path.Contains("activities")){
                        if(!skipFirstVotes || path.Contains("page=2"))
                            html+=Card("赞同了回答","/question/10/answer/20","赞同样本")+
                                Card("赞同了回答","/question/11/answer/21","第二条赞同")+Card("赞同了回答","/question/12/answer/22","第三条赞同");
                        html+=Card("发布了想法","/pin/30","自己的想法")+Card("回答了问题","/question/40/answer/50","不能出现的关闭栏目")+
                            "<div class='Pagination'><a rel='next' href='/people/fixture/activities?page=2'>下一页</a></div>";
                    } else if(path.Contains("upvoted")) {
                        foreach (var id in new[]{"82","83"})
                            html+="<div class='List-item'><div class='ContentItem AnswerItem'><meta itemprop='url' content='/question/41/answer/"+id+"'>"+
                                "<h2 class='ContentItem-title'><a href='/question/41'>同一问题的回答</a></h2><div class='RichText'>回答"+id+"</div></div></div>";
                    } else if(path.Contains("annotation")) html+=Card("划线","/question/24/answer/88","记录的划线");
                    else if(path.Contains("/following/topics")) html+=Card("","/topic/123","天文学");
                    html+="</section></main>";
                    if(path.Contains("upvoted"))
                        html+="<script>const l=document.querySelector('.List'), old=l.innerHTML;l.innerHTML='';"+
                            "const render=()=>{if(!document.hidden&&innerWidth>=800&&innerHeight>=500)l.innerHTML=old;};"+
                            "document.addEventListener('visibilitychange',render);setTimeout(render,180);</script>";
                    e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK","Content-Type: text/html; charset=utf-8");
                };
            };
            var none=CancellationToken.None;
            var approvals=await ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes,activities,pin",Owner,0,none,attach);
            Check(approvals.Items.Select(p=>p.Title).SequenceEqual(new[]{"赞同样本","第二条赞同"}) && approvals.Next.EndsWith("page=2"),"Approved entries and real pagination in WebView2");
            var nextSample=await ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes",Owner,2,none,attach);
            Check(nextSample.Items.First().Title=="第三条赞同" && nextSample.Items.Count==2,"Rotation is applied before excerpts leave the website renderer");
            var chatPage=await ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes",Owner,-1,none,attach);
            Check(chatPage.Items.Select(p=>p.Title).SequenceEqual(new[]{"赞同样本","第二条赞同","第三条赞同"}),
                "An explicit chat lookup keeps website order for pagination and excludes unrelated or disabled activity");
            var activity=await ZhihuProfileWeb.ReadOnDesktop(dir,"activities",approvals.Next,"activities,pin,votes",Owner,0,none,attach);
            Check(activity.Items.Single().Title=="自己的想法" && activity.Items.Single().ActivitySource=="pin" && paths.Contains("/people/fixture/activities?page=2"),"Mixed activities exclude votes and disabled categories even on the next page");
            var highlight=await ZhihuProfileWeb.ReadOnDesktop(dir,"highlights",null,"highlights",Owner,0,none,attach);
            Check(highlight.Items.Single().Title=="记录的划线" && paths.Contains("/people/fixture/annotation"),"Use the actual site tab link instead of guessing its path");
            var topics=await ZhihuProfileWeb.ReadOnDesktop(dir,"followedTopics",null,"followedTopics",Owner,0,none,attach);
            Check(topics.Items.Single().Url=="https://www.zhihu.com/topic/123","Subscribed topic has its own destination");
            skipFirstVotes=true;
            var secondPage=await ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes",Owner,0,none,attach);
            Check(secondPage.Items.Count==2 && paths.Last().EndsWith("page=2"),"Follow one actual next-page link when the first activity page has no approvals");
            skipFirstVotes=false;
            voteTab=true;
            var dedicated=await ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes",Owner,0,none,attach);
            Check(dedicated.Items.Select(p=>p.Url).SequenceEqual(new[]{"https://www.zhihu.com/question/41/answer/82","https://www.zhihu.com/question/41/answer/83"}) &&
                paths.Last()=="/people/fixture/upvoted","A virtualized approval tab renders in a visible viewport of the hidden host; distinct actual answers survive their shared heading");
            literalAlias=true;
            var alias=await ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes",Owner,0,none,attach);
            Check(alias.Owner==Owner && alias.Items.Count==2 && paths.Contains("/"),"A literal /people/me page resolves via the signed-in site's own profile menu");
            literalAlias=false;
            int at=paths.Count;
            await Denied(ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes","https://www.zhihu.com/people/another",0,none,attach));
            Check(!paths.Skip(at).Any(p=>p.Contains("activities")),"Changed browser account is stopped before loading the requested source");
            logged=false;
            await Denied(ZhihuProfileWeb.ReadOnDesktop(dir,"votes",null,"votes",null,0,none,attach));
        }

        [STAThread]
        internal static int Main()
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var dir=Path.Combine(Path.GetTempPath(),"ZhihuPet-profile-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try {
                Task.Run(() => AccountTests(dir)).GetAwaiter().GetResult();
                var task=app.Dispatcher.InvokeAsync(() => WebTests(dir)).Task.Unwrap();
                var elapsed=Stopwatch.StartNew();
                while(!task.IsCompleted && elapsed.Elapsed.TotalSeconds<105) {
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                    Thread.Sleep(15);
                }
                Check(task.IsCompleted,"Profile WebView2 timed out");
                task.GetAwaiter().GetResult();
                Console.WriteLine("Zhihu profile passed: per-source opt-in, official and web reads, pagination, mixed activities, sampling, cancellation and account isolation.");
                return 0;
            } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
            finally {
                app.Shutdown();
                // Edge can hold its isolated fixture profile briefly after a controller closes.
                for(int attempt=0;attempt<6;attempt++) {
                    try { Directory.Delete(dir,true); break; } catch(IOException) { Thread.Sleep(100); } catch(UnauthorizedAccessException) { Thread.Sleep(100); }
                }
            }
        }
    }
}
