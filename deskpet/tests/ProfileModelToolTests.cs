using System;
using System.Collections;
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
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ProfileModelToolTests
    {
        private static readonly CancellationToken None=CancellationToken.None;
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        private const string Owner="https://www.zhihu.com/people/profile-tool-test";

        private static void Check(bool yes,string why) { if (!yes) throw new Exception(why); }
        private static Dictionary<string,object> Args(string section,int page=1)
        { return new Dictionary<string,object>{{"section",section},{"page",page}}; }
        private static ZhihuPost Item(int index,string kind)
        { return new ZhihuPost {Title="纸签"+index, Summary="纸签摘录"+index, ActivitySource=kind, Url="https://www.zhihu.com/pin/"+index}; }

        private static async Task CheckTools(string dir)
        {
            int api=0, web=0;
            string empty=Json.Serialize(new { Code=0, Data=new { Items=new object[0] } });
            var client=new ZhihuOfficialClient((url,secret,token)=>{
                if (url.AbsolutePath.EndsWith("/collections")) {
                    return Task.FromResult(Json.Serialize(new { Code=0, Data=new { Items=new[]{
                        new { Title="围棋收藏", Summary="收藏的棋谱", Url="https://www.zhihu.com/pin/99", Author=new {Name="花园"} },
                        new { Title="画展收藏", Summary="参观时间", Url="https://www.zhihu.com/pin/88", Author=new {Name="美术社"} }} } }));
                }
                if (!url.AbsolutePath.EndsWith("/contents")) return Task.FromResult(empty);
                api++;
                bool second=url.Query.Contains("Offset=20");
                var rows=Enumerable.Range(second?4:1,3).Select(i=>new { ContentType="answer",Title="官方回答"+i,
                    Url="https://www.zhihu.com/question/100/answer/"+i,Summary="正文摘要"+i,Author=new {Name="作者"+i} }).ToArray();
                return Task.FromResult(Json.Serialize(new { Code=0, Data=new { Items=rows, Paging=new { IsEnd=second,NextOffset=second?null:"20" } } }));
            });
            var account=new ZhihuAccountService(dir,client);
            var pet=new CompanionService("伙伴",dir,account);
            try {
                Func<Dictionary<string,object>,Task<ChatEntry>> read=args=>pet.RunProfileToolAsync(args,account.Revision,None);
                Check((await read(Args("answer"))).Content.Contains("还没有连接"),"Distinguish a missing account");
                await account.ConnectAsync("fixture-credential",None);
                var noAccess=await read(Args("answer"));
                Check(noAccess.Content.Contains("关闭") && noAccess.Sources==null && api==0,"A disabled source is never touched");
                account.SetProfileAccess("answer",true);
                var permissions=await read(Args("permissions"));
                Check(permissions.Content.Contains("回答") && permissions.Sources==null && api==0 &&
                    permissions.ProfileRequestKey==ZhihuChatRequest.ChooseProfileSection,"Plain permissions never perform a page read and quick mode understands that receipt");
                var overview=await read(Args("overview"));
                Check(overview.ProfileRequestKey==ZhihuChatRequest.Overview && overview.Content.Contains("实际读到") &&
                    overview.Sources[0].Excerpt.Contains("正文摘要1") && overview.Sources[0].Excerpt.Contains("作者1") &&
                    overview.ProfilePermissions.SequenceEqual(new[]{"answer"}) && overview.ReadingScope==account.ReadingScope,
                    "Overview reports what was read, with the actual authorized title, author, link and excerpt");
                var next=await read(Args("answer",2));
                Check(next.Sources.Select(s=>s.Title).SequenceEqual(new[]{"官方回答4","官方回答5","官方回答6"}) &&
                    !next.Content.Contains("官方回答1") && next.Content.Contains("没有更多"),"Next page uses the official next offset");
                var keyword=Args("favorites"); keyword["keyword"]="花园";
                var favorites=await read(keyword);
                Check(favorites.Sources.Single().Title=="围棋收藏" && favorites.Content.Contains("最多20条") &&
                    favorites.ProfilePermissions.Single()=="favorites","A favorite keyword can match an author, within the actual official scope");
                account.SetProfileAccess("votes",true);
                string identity=Owner;
                account.ProfileWebRead=(directory,key,cursor,allowed,owner,sample,t)=>{
                    web++;
                    Check(sample<0,"User-requested likes retain source order");
                    var rows=key=="votes" ? Enumerable.Range(1,5).Select(i=>Item(i,"votes")).ToList() :
                        new List<ZhihuPost>{Item(21,"article"),Item(22,"pin"),Item(23,"votes"),Item(24,"unknown")};
                    return Task.FromResult(new ProfileWebPage{Owner=identity,Items=rows});
                };
                var likes=await read(Args("votes",2));
                Check(likes.Sources.Select(s=>s.Title).SequenceEqual(new[]{"纸签3","纸签4"}) && likes.ProfileWebOwner==Owner &&
                    likes.Content.Contains("下一页") && pet.CanUseProfileEntry(likes,account.ReadingScope),"Second page of likes and account binding");
                identity="https://www.zhihu.com/people/another";
                var switched=await read(Args("votes",2));
                Check(switched.Sources==null && switched.Content.Contains("账号已变化"),"Browser identity rechecked even for an identical request");
                identity=Owner;
                account.SetProfileAccess("activities",true); account.SetProfileAccess("pin",true);
                var mixed=await read(Args("activities"));
                Check(mixed.Sources.Single().Title=="纸签22" && mixed.ProfilePermissions.OrderBy(x=>x).SequenceEqual(new[]{"activities","pin"}),
                    "Activities bind the authorized child section and exclude likes and unrecognized entries");
                account.SetProfileAccess("pin",false);
                Check(!pet.CanUseProfileEntry(mixed,account.ReadingScope),"Revoke a child permission and prior private material becomes unavailable");
                var filtered=await read(Args("activities"));
                Check(filtered.Sources==null && filtered.Content.Contains("没有读到") && filtered.ProfileWebOwner==Owner,"An empty authorized page is different from an error");
                var called=new TaskCompletionSource<bool>();
                var resume=new TaskCompletionSource<ProfileWebPage>();
                account.ProfileWebRead=(d,k,c,a,o,s,t)=>{ called.SetResult(true);return resume.Task; };
                var pending=read(Args("votes")); await called.Task;
                account.SetProfileAccess("votes",false);
                resume.SetResult(new ProfileWebPage{Owner=Owner,Items=new List<ZhihuPost>{Item(42,"votes")}});
                try { await pending;throw new Exception("In-flight revocation returned stale data"); } catch(OperationCanceledException) {}
                int count=web;
                Check((await read(Args("invented"))).Sources==null && (await read(Args("activities",0))).Sources==null && web==count,
                    "Unknown sections and invalid pages do not visit an endpoint");
            } finally { account.StopFavoritesSync(); }
        }

        // Both real composers submit natural questions. Only the external HTTP transports are fixtures.
        private sealed class Model : HttpMessageHandler
        {
            internal int Calls, Returns, Page=1;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                var body=Json.Deserialize<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
                var messages=((IEnumerable)body["messages"]).Cast<Dictionary<string,object>>().ToArray();
                var last=messages.Last();
                object message;
                if (Equals(last["role"],"tool")) {
                    Returns++;
                    string evidence=(string)last["content"];
                    Check(Equals(last["tool_call_id"],"read-"+Page) && evidence.Contains("纸签摘录"+(Page==1?1:3)) &&
                        evidence.Contains("https://www.zhihu.com/pin/"+(Page==1?1:3)), "The model receives a tool message with the requested page's verified item");
                    message=new { role="assistant",content=Page==1?"看到了，你赞同了那篇纸签1。":"翻到了，下一页是纸签3。" };
                } else {
                    Calls++;
                    Check(body.ContainsKey("tools") && Json.Serialize(body["tools"]).Contains("read_zhihu_profile"),"Both chat interfaces offer the profile function");
                    message=new {role="assistant",content=(string)null,reasoning_content="fixture reasoning",
                        tool_calls=new[]{new {id="read-"+Page,type="function",function=new {name="read_zhihu_profile",arguments=Json.Serialize(Args("votes",Page))}}}};
                }
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Serialize(new {choices=new[]{new {message=message}}}),Encoding.UTF8,"application/json")};
            }
        }

        private static IEnumerable<Button> Buttons(DependencyObject item)
        {
            if (item is Button) yield return (Button)item;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)
                foreach(var button in Buttons(VisualTreeHelper.GetChild(item,i))) yield return button;
        }

        private static void Send(DeskPanel panel,string words)
        {
            var editor=(TextBox)typeof(DeskPanel).GetField("composer",Private).GetValue(panel);
            editor.Text=words;
            var task=(Task)typeof(DeskPanel).GetMethod("SendChatAsync",Private).Invoke(panel,new object[]{null});
            var until=DateTime.UtcNow.AddSeconds(12);
            while (!task.IsCompleted && DateTime.UtcNow<until) {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{})); Thread.Sleep(10);
            }
            Check(task.IsCompleted,"A model-driven UI turn must finish"); task.GetAwaiter().GetResult();
        }

        private static void CheckWindows(string dir,Application app)
        {
            var field=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
            var original=field.GetValue(null);
            var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var pet=new CompanionService("同桌",dir,account);
            account.ConnectAsync("fixture-credential",None).GetAwaiter().GetResult();
            account.SetProfileAccess("votes",true);
            int pages=0;
            account.ProfileWebRead=(d,k,c,a,o,s,t)=>{pages++;return Task.FromResult(new ProfileWebPage {
                Owner=Owner,Items=Enumerable.Range(1,4).Select(i=>Item(i,"votes")).ToList() });};
            pet.SaveProfile(null,"fixture","http://127.0.0.1:30001","fixture-model","",true);
            pet.SetEmotionalContinuity(pet.ActivePersona.Id,false);
            pet.StopMemoryLearning();
            using(var model=new Model()) using(var http=new HttpClient(model)) {
                field.SetValue(null,http);
                var panel=new DeskPanel(pet){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
                try {
                    panel.Show(); panel.Navigate("chat");panel.UpdateLayout();
                    Send(panel,"你帮我瞧瞧，最近我的主业上都给哪些帖子点过小蓝手？");
                    Check(pet.Transcript.Last().Content.Contains("纸签1") && pet.Transcript.Last().ProfileWebOwner==Owner &&
                        Buttons(panel).Any(b=>AutomationProperties.GetName(b)=="打开知乎原帖：纸签1"),
                        "Journal persists a source-bound model answer and presents its real clickable link");
                    typeof(DeskPanel).GetMethod("InitializeMiniWindow",Private).Invoke(panel,null);
                    var mini=app.Windows.Cast<Window>().Single(w=>w!=panel);mini.Opacity=0;
                    panel.OpenMiniChat(SystemParameters.WorkArea,new Rect(20,100,160,220));mini.UpdateLayout();
                    model.Page=2; Send(panel,"再往后翻一页呢？");
                    var last=pet.Transcript.Last();
                    Check(last.Content.Contains("纸签3") && last.Sources.First().Url.EndsWith("/3") &&
                        last.ProfilePermissions.Contains("votes") && model.Calls==2 && model.Returns==2 && pages==2,
                        "Mini-chat follow-up traverses the model, a fresh authorized page and the model again");
                    account.SetProfileAccess("votes",false);
                    Check(!pet.Transcript.Any(e=>e.Role=="assistant" && e.Content.Contains("纸签")),"Both model replies are hidden when their grant is withdrawn");
                } finally { panel.ShutdownPanel(); field.SetValue(null,original); }
            }
        }

        [STAThread]
        internal static int Main()
        {
            var dir=Path.Combine(Path.GetTempPath(),"profile-model-tools-"+Guid.NewGuid().ToString("N"));
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            try {
                Task.Run(()=>CheckTools(Path.Combine(dir,"service"))).GetAwaiter().GetResult();
                CheckWindows(Path.Combine(dir,"ui"),app);
                Console.WriteLine("Profile model tools passed: grants, live samples, real cursors, favorites, account switching, revoked access, journal and mini-chat.");
                return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
            finally {app.Shutdown();if (Directory.Exists(dir)) Directory.Delete(dir,true);}
        }
    }
}
