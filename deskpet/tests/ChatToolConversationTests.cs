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
using ZhihuPet;

internal static class ChatToolConversationTests
{
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    private static readonly CancellationToken None=CancellationToken.None;
    private static void Check(bool ok,string why) { if (!ok) throw new Exception(why); }
    private static HttpResponseMessage Body(HttpStatusCode status,string json)
    { return new HttpResponseMessage(status){Content=new StringContent(json,Encoding.UTF8,"application/json")}; }
    private static HttpResponseMessage Message(object message)
    { return Body(HttpStatusCode.OK,Json.Serialize(new { choices=new[]{new {message=message}} })); }
    private static object Call(string id,string name,object args)
    { return new {id=id,type="function",function=new {name=name,arguments=Json.Serialize(args)}}; }
    private static HttpResponseMessage Calls(params object[] calls)
    { return Message(new {role="assistant",content=(string)null,reasoning_content="INTERNAL-TOOL-THOUGHT",tool_calls=calls}); }
    private static HttpResponseMessage Speech(string text)
    { return Message(new {role="assistant",content=text}); }
    private static Dictionary<string,object>[] Messages(Dictionary<string,object> payload)
    { return ((object[])payload["messages"]).Cast<Dictionary<string,object>>().ToArray(); }

    private sealed class ChatApi : HttpMessageHandler
    {
        internal readonly Queue<Func<Dictionary<string,object>,HttpResponseMessage>> Expected=new Queue<Func<Dictionary<string,object>,HttpResponseMessage>>();
        internal int Requests;
        internal void Next(HttpResponseMessage response) { Expected.Enqueue(p=>response); }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Requests++;
            Check(Expected.Count>0,"Unexpected model request #"+Requests);
            var payload=(Dictionary<string,object>)Json.DeserializeObject(await request.Content.ReadAsStringAsync());
            return Expected.Dequeue()(payload);
        }
    }

    private sealed class PublicIndex : HttpMessageHandler
    {
        internal readonly List<string> Queries=new List<string>();
        internal int ImageRequests;
        internal bool HasPhotos;
        internal Action AfterQuery;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.RequestUri.Host=="commons.wikimedia.org") {
                ImageRequests++;
                return Task.FromResult(Body(HttpStatusCode.OK,"{\"batchcomplete\":true}"));
            }
            if (request.RequestUri.Host=="api.openverse.org" && HasPhotos) {
                ImageRequests++;
                return Task.FromResult(Body(HttpStatusCode.OK,Json.Serialize(new {results=new[]{
                    new{id="11000000-0000-0000-0000-000000000001",title="星星",foreign_landing_url="https://example.org/first",license="cc0",creator="A"},
                    new{id="11000000-0000-0000-0000-000000000002",title="星云",foreign_landing_url="https://example.org/second",license="by",creator="B"}
                }})));
            }
            Check(request.RequestUri.Host=="wiby.me" && request.Headers.Authorization==null,"Public transport receives only a public search");
            Queries.Add(Uri.UnescapeDataString(request.RequestUri.Query.Substring(3)));
            if (AfterQuery!=null) AfterQuery();
            return Task.FromResult(Body(HttpStatusCode.OK,Json.Serialize(new[]{new {URL="https://example.org/conan",
                Title="柯南展览",Snippet="展览新增了一张铅笔线稿。"}})));
        }
    }

    private sealed class Pages : IPublicWebsiteSession
    {
        internal const string Start="https://example.org/visit";
        internal const string Next="http://public.example.org/notebook";
        internal readonly ChatSource Photo=new ChatSource{Title="小桥",Url=Next,ThumbnailUrl="https://example.org/bridge.png"};
        internal readonly List<string> Reads=new List<string>();
        internal Action AfterRead;
        internal bool Closed;
        public Task<PublicWebsitePage> ReadAsync(string url,int part,CancellationToken token)
        {
            Check(!Closed && part==1,"Same active browser takes every step");
            Reads.Add(url);
            if (AfterRead!=null) AfterRead();
            if (url==Start) return Task.FromResult(new PublicWebsitePage{Url=url,Title="散步",Text="沿河走。",Links=new List<ChatSource>{
                new ChatSource{Title="第二站",Url=Next}}});
            Check(url==Next,"Second navigation follows the observed link");
            return Task.FromResult(new PublicWebsitePage{Url=url,Title="河谷",Text="桥上的铭文是云雀。",Images=new List<ChatSource>{Photo}});
        }
        public Task<ChatImageAttachment> FetchImageAsync(ChatSource candidate,CancellationToken token)
        {
            Check(!Closed && candidate==Photo,"Only the original page image is decoded by the visitor browser");
            using(var png=Art.Open("pet.portrait")) return Task.FromResult(ChatImageAttachment.Load(png,"bridge.png",8000000));
        }
        public void Dispose() { Closed=true; }
    }

    private static async Task Browse(string dir,ChatApi api)
    {
        var pet=new CompanionService("访客",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"BROWSER-FIXTURE",true);
        var prefs=new DesktopPreferences{SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Autonomous,ModelProfile=false};
        prefs.Save(dir);
        var pages=new Pages();
        pet.OpenPublicBrowser=d=>pages;
        Func<string,Task<ChatEntry>> send=t=>pet.SendTurnAsync(t,None,DateTime.UtcNow,null);
        api.Expected.Enqueue(p=>{
            var schema=Json.Serialize(p["tools"]);
            Check(schema.Contains("browse_public_web") && !schema.Contains("search_public") && !schema.Contains("browse_zhihu_site"),
                "A direct URL works with search and the account both off");
            return Calls(Call("outside","browse_public_web",new{url=Pages.Start}));
        });
        api.Expected.Enqueue(p=>{
            string receipt=(string)Messages(p).Last()["content"];
            Check(receipt.Contains("沿河走") && receipt.Contains(Pages.Next),"Actual page text and followable link reach the model");
            return Calls(Call("follow","browse_public_web",new{url=Pages.Next,part=1}));
        });
        api.Expected.Enqueue(p=>{
            string receipt=(string)Messages(p).Last()["content"];
            Check(receipt.Contains("云雀") && receipt.Contains("pageimg1"),"Observed second page and genuine photo candidate");
            return Calls(Call("read-photo","fetch_image",new{id="pageimg1"}));
        });
        api.Expected.Enqueue(p=>{
            Check(Json.Serialize(Messages(p).Last()["content"]).Contains("data:image/png;base64,"),"Actual decoded pixels are sent to the model");
            return Calls(Call("send-photo","send_image",new{id="pageimg1"}));
        });
        api.Next(Speech("铭文是云雀。这张是那座桥。"));
        var reply=await send("我直接给你链接："+Pages.Start+"，能打开吗？");
        Check(reply.Content.Contains("云雀") && pages.Reads.SequenceEqual(new[]{Pages.Start,Pages.Next}) && pages.Closed &&
            ChatSource.Displayed(reply.Sources).First().Kind=="browser" && reply.Sources[0].Url==Pages.Next && reply.Sources[0].ThumbnailUrl==null &&
            File.Exists(pet.ChatPicturePath(reply.PictureId)) && new CompanionService("访客",dir).History.Last().PictureId==reply.PictureId,
            "Normal sent turn persists the actual external-page image and its clickable origin");

        prefs.ImageGrade=UsageGrade.Off; prefs.Save(dir);
        int requests=api.Requests;
        Check((await send("联网搜柯南")).Content.Contains("搜索已关闭") && (await send("给我韦布的照片")).Content.Contains("图片已关闭") &&
            requests==api.Requests,"Off blocks both legacy network shortcuts");
        pages=new Pages();
        api.Next(Calls(Call("sight","browse_public_web",new{url=Pages.Next})));
        api.Expected.Enqueue(p=>{
            Check(!Json.Serialize(p["tools"]).Contains("fetch_image") && !((string)Messages(p).Last()["content"]).Contains("pageimg"),
                "Public page reading stays available when image tools and candidates are disabled");
            return Speech("这次只读了铭文。");
        });
        await send("查一下 "+Pages.Next+" 上面写的是什么");
        pages=new Pages();
        pages.AfterRead=()=>{ prefs.AllowPublicBrowsing=false; prefs.Save(dir); };
        int turns=pet.History.Count;
        api.Next(Calls(Call("cancel-browser","browse_public_web",new{url=Pages.Start})));
        try { await send(Pages.Start+" 你能打开吗"); throw new Exception("Expected in-flight revocation"); }
        catch(OperationCanceledException) {}
        Check(pages.Closed && pet.History.Count==turns,"Browser is released and no obsolete reply is saved after revocation");
        prefs.ModelProfile=true; prefs.Save(dir);
        api.Expected.Enqueue(p=>{
            Check(!Json.Serialize(p["tools"]).Contains("browse_public_web"),"Disabled public browser disappears from the model");
            return Calls(Call("forged","browse_public_web",new{url=Pages.Next}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("未执行"),"A forced unavailable browser call is blocked");
            return Speech("这次没有打开。");
        });
        var closed=await send("读读这个网址 "+Pages.Next);
        Check(closed.Sources==null && pages.Reads.Count==1 && api.Expected.Count==0,"Disabled browser did not navigate");
    }

    private static async Task Run(string dir,ChatApi api,PublicIndex index,HttpClient webClient)
    {
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((uri,key,token)=>Task.FromResult(
            uri.AbsolutePath.EndsWith("/collections") ? Json.Serialize(new {Code=0,Data=new {Items=new[]{new {
                Title="未公开的收藏标题",Url="https://www.zhihu.com/question/345/answer/345",Summary="关于纸雕灯。"
            }}}}) : "{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        var pet=new CompanionService("我的同桌",dir,account);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"MODEL-FIXTURE",true);
        pet.WebSearch=new WebSearchClient(null,webClient);
        Func<string,Task<ChatEntry>> send=t=>pet.SendTurnAsync(t,None,DateTime.UtcNow,null);

        api.Expected.Enqueue(p=>{
            var names=((object[])p["tools"]).Cast<Dictionary<string,object>>().Select(d=>(string)((Dictionary<string,object>)d["function"])["name"]);
            Check(names.OrderBy(s=>s).SequenceEqual(new[]{"browse_public_web","fetch_image","read_zhihu_profile","search_history","search_images","search_public","send_image"}) &&
                (string)p["reasoning_effort"]=="high" && ((string)Messages(p).Last()["content"]).Contains("搜搜柯南"),
                "Mixed colloquial message and the available tools reach the default official model");
            return Calls(Call("go","search_public",new {query="柯南",source="web"}));
        });
        api.Expected.Enqueue(p=>{
            var msgs=Messages(p);
            var previous=msgs[msgs.Length-2];
            var result=msgs.Last();
            Check((string)previous["role"]=="assistant" && (string)previous["reasoning_content"]=="INTERNAL-TOOL-THOUGHT" &&
                ((object[])previous["tool_calls"]).Length==1 && (string)result["role"]=="tool" && (string)result["tool_call_id"]=="go" &&
                ((string)result["content"]).Contains("铅笔线稿") && ((string)result["content"]).Contains("https://example.org/conan") &&
                ((string)result["content"]).Contains("最多展示三张来源卡"),
                "The actual index evidence, ID and original reasoning are replayed in the same model conversation");
            return Speech("找到了，展览新增了一张铅笔线稿。");
        });
        var answer=await send("现在肯定可以调用搜索了吧，搜搜柯南");
        Check(index.Queries.SequenceEqual(new[]{"柯南"}) && answer.Sources.Single().Title=="柯南展览" && answer.SearchAttempts.Single().Outcome=="found" &&
            answer.Content.Contains("线稿") && !File.ReadAllText(Path.Combine(dir,"companion.json")).Contains("INTERNAL-TOOL-THOUGHT"),
            "Normal SendTurn saves real sources and receipts, never hidden reasoning");
        api.Next(Speech("嗯，我听着。"));
        await send("我们继续聊书签吧。");
        api.Next(Calls(Call("old","search_history",new {})));
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("柯南"),"Search history survives intervening ordinary dialogue");
            return Speech("上次查到了一个网页。");
        });
        var history=await send("十点钟对年轻人还早啦 这次是无法调用 还是说能调用但没有返回值");
        Check(index.Queries.Count==1 && history.SearchAttempts==null,"A status question produces no new provider call/receipt");
        api.Next(Calls(Call("retry","search_public",new {query="柯南",source="web"}),
            Call("retry-again","search_public",new {source="web",query="柯南"})));
        api.Expected.Enqueue(p=>{
            var last=Messages(p).Reverse().Take(2).ToArray();
            Check(last.Select(m=>(string)m["tool_call_id"]).SequenceEqual(new[]{"retry-again","retry"}),"One tool response per call ID");
            return Speech("我刚又查了一遍。");
        });
        var retried=await send("这次请实际再试一次。");
        Check(index.Queries.Count==2 && retried.SearchAttempts.Count==1,"Explicit new turn searches again, duplicate calls within it reuse one receipt");

        await account.ConnectAsync("ACCOUNT-FIXTURE",None);
        account.SetAllProfileAccess(false); account.SetProfileAccess("favorites",true);
        api.Next(Calls(Call("page","read_zhihu_profile",new {section="favorites",page=1})));
        api.Expected.Enqueue(p=>{
            var data=(string)Messages(p).Last()["content"];
            Check(data.Contains("未公开的收藏标题") && !data.Contains("ACCOUNT-FIXTURE"),"Only permitted account evidence reaches the follow-up");
            return Calls(Call("private-leak","search_public",new {source="web",query="未公开的收藏标题"}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("未发出搜索"),"Private profile result is refused as a public query");
            return Speech("看到了，你收藏的这篇写了纸雕灯。");
        });
        var privateReply=await send("怎么样，现在我们的主页那一栏能看到点什么了？");
        Check(privateReply.ProfilePermissions.SequenceEqual(new[]{"favorites"}) && privateReply.ProfileRequestKey=="favorites" &&
            privateReply.Sources.Single().Url.EndsWith("/345") && privateReply.SearchAttempts.Single().Outcome=="unsent" &&
            index.Queries.Count==2,"Scoped profile and refused outbound operation are saved accurately");
        account.SetProfileAccess("favorites",false);
        Check(!pet.Transcript.Any(t=>t.Content.Contains("纸雕灯")),"Revoking access removes model-written private answers from the visible conversation");

        api.Next(Body(HttpStatusCode.BadRequest,"{\"error\":{\"message\":\"Unknown parameter: tools\"}}"));
        var compat=await send("联网搜柯南");
        Check(compat.Content.Contains("没有接受工具调用") && index.Queries.Count==3 && compat.Sources.Count==1,"Explicit lack of tool support falls back once");
        int historyCount=pet.History.Count;
        api.Next(Body(HttpStatusCode.Unauthorized,"invalid key"));
        try { await send("联网搜柯南"); throw new Exception("Expected auth failure"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("401"),"Ordinary authentication errors stay visible"); }
        Check(index.Queries.Count==3 && pet.History.Count==historyCount,"No direct fallback or partial turn for authentication failure");

        using(var cancel=new CancellationTokenSource()) {
            api.Next(Calls(Call("cancel","search_public",new {query="柯南",source="web"})));
            index.AfterQuery=cancel.Cancel;
            try { await pet.SendTurnAsync("搜搜柯南",cancel.Token,DateTime.UtcNow,null); throw new Exception("Expected cancellation"); }
            catch(OperationCanceledException) {}
            finally { index.AfterQuery=null; }
            Check(pet.History.Count==historyCount,"Cancellation between execution and synthesis does not store an unfinished turn");
        }
        api.Next(Calls(Call("good","search_public",new {query="柯南",source="web"})));
        api.Next(Body(HttpStatusCode.ServiceUnavailable,"timeout"));
        var degraded=await send("搜搜柯南");
        Check(degraded.Content.Contains("没有完成回复") && degraded.SearchAttempts.Single().Outcome=="found" &&
            degraded.Sources.Count==1 && index.Queries.Count==5,"A failed final model call retains the factual result without re-executing");
        api.Expected.Enqueue(p=>{
            var guide=(string)Messages(p).First()["content"];
            Check(guide.Contains("search_images") && !guide.Contains("[[web_search]]"),"An appearance question can select the public image tool");
            return Calls(Call("look","search_images",new {query="red panda"}));
        });
        api.Next(Speech("这次图库里没有图片。"));
        var visual=await send("大熊猫长什么样？");
        Check(index.ImageRequests==1 && visual.WasImageSearch && visual.SearchAttempts.Single().Outcome=="empty","Model-selected Commons search retains the truthful outcome");
        int beforeLoop=api.Requests;
        for (int i=0;i<4;i++) api.Next(Calls(Call("again"+i,"search_history",new {})));
        api.Expected.Enqueue(p=>{
            Check(!p.ContainsKey("tools") && Messages(p).Count(m=>(string)m["role"]=="tool")==4,"Repeated requests stop at four rounds");
            return Speech("这轮不重复查了。");
        });
        await send("帮我核对刚刚的查询。");
        Check(api.Requests==beforeLoop+5 && index.Queries.Count==5,"Even a looping model gets a bounded final pass");
        new DesktopPreferences{QuickChatLookup=true,AllowPublicBrowsing=false}.Save(dir);
        int before=api.Requests;
        var fast=await send("联网搜柯南");
        Check(api.Requests==before && fast.Sources.Count==1 && index.Queries.Count==6 && api.Expected.Count==0,
            "User-selected fast mode does the explicit search from the same send path with zero model calls");
        index.HasPhotos=true;
        string[] imageNames={"fetch_image","search_images","send_image"};
        api.Expected.Enqueue(p=>{
            var names=((object[])p["tools"]).Cast<Dictionary<string,object>>().Select(d=>(string)((Dictionary<string,object>)d["function"])["name"]);
            Check(names.OrderBy(n=>n).SequenceEqual(imageNames),"Independent switches can offer only pictures");
            return Calls(Call("pics","search_images",new{query="Orion Nebula",library="openverse"}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("img2"),"The model is offered multiple candidates");
            return Calls(Call("get","fetch_image",new{id="img2"}));
        });
        int downloads=0;
        pet.ReadImage=(ss,ct)=>{
            Check(ss.Single().Url=="https://example.org/second","The model's selected candidate is the one fetched");
            downloads++; using(var png=Art.Open("pet.portrait"))
                return Task.FromResult(ChatImageAttachment.Load(png,"sample.png",8000000));
        };
        api.Expected.Enqueue(p=>{
            var observation=(object[])Messages(p).Last()["content"];
            Check(Json.Serialize(observation).Contains("data:image/png;base64,"),"The model receives actual pixels for the selected image");
            return Calls(Call("show","send_image",new{id="img2"}));
        });
        api.Next(Speech(""));
        var photo=await send("没事 你现在能发图片吗 随便到网上找一张你感兴趣的图片发我");
        Check(photo.Content=="给你。" && downloads==1 && File.Exists(pet.ChatPicturePath(photo.PictureId)) && photo.Sources.Single().ImageCredit.Contains("B") &&
            photo.Sources.Single().Url.EndsWith("/second") && photo.WasImageSearch &&
            new CompanionService("测试",dir).History.Last().PictureId==photo.PictureId,"An empty caption after send_image retains the selected photo and credit with no internal receipts");
        api.Next(Calls(Call("browse","search_images",new{query="Orion Nebula",library="openverse"})));
        api.Next(Calls(Call("view","fetch_image",new{id="img2"})));
        api.Next(Speech(""));
        var fetchedOnly=await send("你自己先看看图。");
        Check(fetchedOnly.PictureId==null && fetchedOnly.Content=="图取到了，这次没发出来。" && downloads==2,
            "A successful fetch alone and empty final speech never claim delivery or expose candidate notes");
        api.Next(Calls(Call("unknown","send_image",new{id="img2"})));
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("不在本轮"),"Candidate numbers cannot be guessed or reused across turns");
            return Speech("我重新挑。");
        });
        Check((await send("再来一张")).PictureId==null && downloads==2,"A failed send cannot fabricate an attachment");
        foreach(var profileOnly in new[]{true,false}) {
            new DesktopPreferences{ModelImages=false,ModelSearch=!profileOnly,ModelProfile=profileOnly,AllowPublicBrowsing=false}.Save(dir);
            api.Expected.Enqueue(p=>{
                var names=((object[])p["tools"]).Cast<Dictionary<string,object>>().Select(d=>(string)((Dictionary<string,object>)d["function"])["name"]).ToArray();
                Check(names.SequenceEqual(profileOnly ? new[]{"read_zhihu_profile"} : new[]{"search_public","search_history"}),"Only user-enabled schemas are advertised");
                return Calls(Call("unavailable","send_image",new{id="portrait"}));
            });
            api.Expected.Enqueue(p=>{
                Check(((string)Messages(p).Last()["content"]).Contains("未执行"),"Unadvertised image tool is blocked at execution as well");
                return Speech("嗯。");
            });
            Check((await send("咱们接着聊聊。")).Artwork==null,"No stale art on a disabled image path");
        }
        new DesktopPreferences().Save(dir);
        var zhihu=pet.Profiles.Single(p=>new Uri(p.BaseUrl).Host=="developer.zhihu.com");
        pet.SaveProfile(zhihu.Id,zhihu.Name,zhihu.BaseUrl,zhihu.Model,"ZHIHU-MODEL-FIXTURE",true);
        api.Expected.Enqueue(p=>{
            Check(p.Keys.OrderBy(k=>k).SequenceEqual(new[]{"messages","model","stream"}),"Zhihu official retains exactly its documented request shape");
            return Speech("收到了。");
        });
        await send("第一次练习");
    }

    public static void Main()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Deskpet-chat-tools-"+Guid.NewGuid().ToString("N"));
        var field=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
        var original=field.GetValue(null);
        try { using(var api=new ChatApi()) using(var http=new HttpClient(api)) using(var index=new PublicIndex()) using(var web=new HttpClient(index)) {
            field.SetValue(null,http); Run(dir,api,index,web).GetAwaiter().GetResult();
            Browse(Path.Combine(dir,"public-browser"),api).GetAwaiter().GetResult();
            Console.WriteLine("Normal chat tool protocol, source/receipt persistence, scope revocation, retries, fallback and quick mode passed.");
        }} finally { field.SetValue(null,original); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
