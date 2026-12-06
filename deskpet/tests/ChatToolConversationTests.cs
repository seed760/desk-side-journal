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

    private static string Notes(Dictionary<string,object> payload)
    {
        var messages=Messages(payload);
        return (string)messages.Single(m=>Equals(m["role"],"user") && m["content"] is string &&
            ((string)m["content"]).StartsWith("【本轮手记】"))["content"];
    }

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
        internal string LastImageQuery;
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
                LastImageQuery=Uri.UnescapeDataString(request.RequestUri.Query.Split('&').Single(p=>p.StartsWith("q=")).Substring(2));
                return Task.FromResult(Body(HttpStatusCode.OK,Json.Serialize(new {results=new[]{
                    new{id="11000000-0000-0000-0000-000000000001",title="小鸟游六花",foreign_landing_url="https://example.org/first",license="cc0",creator="A"},
                    new{id="11000000-0000-0000-0000-000000000002",title="古河渚 · CLANNAD",foreign_landing_url="https://example.org/second",license="by",creator="B"}
                }})));
            }
            Check(request.RequestUri.Host=="wiby.me" && request.Headers.Authorization==null,"Public transport receives only a public search");
            Queries.Add(Uri.UnescapeDataString(request.RequestUri.Query.Substring(3)));
            if (AfterQuery!=null) AfterQuery();
            return Task.FromResult(Body(HttpStatusCode.OK,Json.Serialize(new[]{new {URL="https://example.org/conan",
                Title="柯南展览",Snippet="展览新增了一张铅笔线稿。"}})));
        }
    }

    private sealed class Pages : IPublicWebsiteSession, IPublicWebsiteControls
    {
        internal const string Start="https://example.org/visit";
        internal const string Next="http://public.example.org/notebook";
        internal const string Gallery="https://xn--pssy23gqgbz2d718b.com/";
        internal const string Trail="https://reader.example.org/stop/";
        internal readonly ChatSource Photo=new ChatSource{Title="小桥",Url=Next,ThumbnailUrl="https://example.org/bridge.png"};
        internal readonly ChatSource Drawing=new ChatSource{Title="Claude娘铅笔画",Url=Gallery,ThumbnailUrl="https://pictures.example.net/sketch.png"};
        internal readonly List<string> Reads=new List<string>();
        internal readonly List<string> Gestures=new List<string>();
        internal Action AfterRead;
        internal bool Closed;
        public Task<PublicWebsitePage> ReadAsync(string url,int part,CancellationToken token)
        {
            Check(!Closed && part==1,"Same active browser takes every step");
            Reads.Add(url);
            if (AfterRead!=null) AfterRead();
            if (url.StartsWith(Trail,StringComparison.Ordinal)) return Task.FromResult(new PublicWebsitePage{
                Url=url,Title="沿途站点"+url.Substring(Trail.Length),Text="下一站"});
            if (url==Gallery) return Task.FromResult(GalleryPage("挑一个分类"));
            if (url==Start) return Task.FromResult(new PublicWebsitePage{Url=url,Title="散步",Text="沿河走。",Links=new List<ChatSource>{
                new ChatSource{Title="第二站",Url=Next}}});
            Check(url==Next,"Second navigation follows the observed link");
            return Task.FromResult(new PublicWebsitePage{Url=url,Title="河谷",Text="桥上的铭文是云雀。",Images=new List<ChatSource>{Photo}});
        }
        private PublicWebsitePage GalleryPage(string text)
        {
            return new PublicWebsitePage{Url=Gallery,Title="同人画集",Text=text,
                Controls=new List<PublicWebsiteControl>{new PublicWebsiteControl{Role="tab",Name="人物",Id="chars"}},
                Images=text=="画好了" ? new List<ChatSource>{Drawing} : null};
        }
        public Task<PublicWebsitePage> InteractAsync(string action,string target,string text,CancellationToken token)
        {
            Check(!Closed && Reads.Last()==Gallery,"The current gallery tab received the model's gesture");
            Gestures.Add(action);
            if (action=="click") {
                Check(target=="chars","Model clicked the actual observed category");
                if (Gestures.Count(a=>a=="click")==2) throw new InvalidOperationException("旧控件已经替换");
                return Task.FromResult(GalleryPage("人物已选"));
            }
            Check(action=="observe","Model can observe a changing gallery twice");
            return Task.FromResult(GalleryPage(Gestures.Count(a=>a=="observe")==1 ? "正在画" : "画好了"));
        }
        public Task<ChatImageAttachment> FetchImageAsync(ChatSource candidate,CancellationToken token)
        {
            Check(!Closed && (candidate==Photo || candidate==Drawing),"Only the original page image is decoded by the visitor browser");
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

        prefs.SearchGrade=UsageGrade.Quick; prefs.Save(dir);
        pages=new Pages();
        api.Expected.Enqueue(p=>{
            var tools=Json.Serialize(p["tools"]);
            Check(tools.Contains("browse_public_web") && tools.Contains("search_images") && !tools.Contains("search_public"),
                "A named website and image task offers exactly the enabled autonomous tools");
            return Calls(Call("named-site","browse_public_web",new{url=Pages.Next}));
        });
        api.Next(Speech("找到了，我先看看这页。"));
        await send("联网搜一下之前的网站，在站里挑张云雀的图片给我");
        Check(pages.Reads.SequenceEqual(new[]{Pages.Next}),"A combined named-site and picture request reaches the model instead of the fast keyword provider");
        prefs.SearchGrade=UsageGrade.Off; prefs.ImageGrade=UsageGrade.Off; prefs.Save(dir);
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
        await Revisit(Path.Combine(dir,"revisit"),api);
    }

    private static string Result(Dictionary<string,object> payload)
    { return (string)Messages(payload).Last()["content"]; }

    private static async Task Revisit(string dir,ChatApi api)
    {
        var pet=new CompanionService("小画室",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"BROWSER-FIXTURE",true);
        new DesktopPreferences{SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Autonomous,ModelProfile=false}.Save(dir);
        Func<string,Task<ChatEntry>> send=text=>pet.SendTurnAsync(text,None,DateTime.UtcNow,null);
        var pages=new Pages();
        pet.OpenPublicBrowser=d=>pages;
        // This matches an older transcript. The user pasted a URL, but it has no browser receipt or source card.
        api.Next(Speech("我记下了。"));
        var old=await send("这是我逛的那个画站 "+Pages.Gallery+" 今天先聊别的吧");
        Check(old.BrowserVisits==null && old.Sources==null && pages.Reads.Count==0,"Pasting an address alone did not create a visit");
        const int trailLength=13;
        for(int n=1;n<=trailLength;n++) api.Next(Calls(Call("step"+n,"browse_public_web",new{url=Pages.Trail+n})));
        api.Next(Speech("我把这段路走完了。"));
        var tour=await send("我们顺着这条路走到尽头吧。");
        Check(tour.BrowserVisits.Select(s=>s.Url).SequenceEqual(pages.Reads) && tour.BrowserVisits.Count==trailLength &&
            tour.Sources.Count==3 && tour.Sources.All(s=>s.Url!=Pages.Trail+"1"),"All successful pages survive independently of the three displayed source cards");

        // Include two legacy turns, one ordinary browser source and one turn derived from a private account.
        string path=Path.Combine(dir,"companion.json");
        var saved=CompanionService.ReadState(path);
        var turns=saved.Character(saved.PersonaId).Turns;
        turns.Add(new ChatEntry{Role="user",Content="我们先前走过另一条路"});
        turns.Add(new ChatEntry{Role="assistant",Content="到过。",Sources=new List<ChatSource>{
            new ChatSource{Kind="browser",Title="从前的公园",Url="https://park.example.org/old"}}});
        turns.Add(new ChatEntry{Role="user",Content="看看收藏里的地址"});
        turns.Add(new ChatEntry{Role="assistant",Content="看过了。",ReadingScope="old-private-binding",BrowserVisits=new List<ChatSource>{
            new ChatSource{Kind="browser",Title="私有阅读",Url="https://private-evidence.example.org/private"}}});
        File.WriteAllText(path,Json.Serialize(saved));

        pet=new CompanionService("小画室",dir);
        pet.StopMemoryLearning(); pages=new Pages(); pet.OpenPublicBrowser=d=>pages;
        api.Next(Calls(Call("old-sites","browse_public_web",new{action="history"})));
        api.Expected.Enqueue(p=>{
            string receipt=Result(p);
            Check(receipt.Contains(Pages.Trail+trailLength) && receipt.Contains("park.example.org/old") &&
                !receipt.Contains("private-evidence.example.org"),"A restart preserves undisplayed visits and old browser cards but excludes private reading turns");
            return Calls(Call("older-sites","browse_public_web",new{action="history",part=2}));
        });
        api.Expected.Enqueue(p=>{
            Check(Result(p).Contains(Pages.Trail+"1\""),"An early unshown visit remains accessible on the second page");
            return Calls(Call("name","browse_public_web",new{action="history",text="蓝色大肥鱼"}));
        });
        api.Expected.Enqueue(p=>{
            string receipt=Result(p);
            Check(receipt.Contains(Pages.Gallery) && receipt.Contains("用户贴过") && receipt.Contains("蓝色大肥鱼") &&
                !receipt.Contains(Pages.Trail),"Unicode site name recalls an old user-pasted Punycode URL");
            return Calls(Call("reopen","browse_public_web",new{action="open",url=Pages.Gallery}));
        });
        api.Expected.Enqueue(p=>{
            Check(Result(p).Contains("chars") && Result(p).Contains("人物"),"Real control names and handles reach the next model call");
            return Calls(Call("c1","browse_public_web",new{action="click",target="chars"}));
        });
        api.Expected.Enqueue(p=>{
            Check(Result(p).Contains("人物已选"),"First click changed the page");
            return Calls(Call("c2","browse_public_web",new{action="click",target="chars"}));
        });
        api.Expected.Enqueue(p=>{
            Check(Result(p).Contains("旧控件已经替换"),"The second identical click was executed instead of replaying cached success");
            return Calls(Call("o1","browse_public_web",new{action="observe"}));
        });
        api.Expected.Enqueue(p=>{
            Check(Result(p).Contains("正在画") && !Result(p).Contains("pageimg1"),"An early observation saw the unfinished result");
            return Calls(Call("o2","browse_public_web",new{action="observe"}));
        });
        api.Expected.Enqueue(p=>{
            Check(Result(p).Contains("画好了") && Result(p).Contains("pageimg1"),"A second observation of the same page saw the new image");
            return Calls(Call("get-drawing","fetch_image",new{id="pageimg1"}));
        });
        api.Expected.Enqueue(p=>{
            Check(Json.Serialize(Messages(p).Last()["content"]).Contains("data:image/png;base64,"),"The selected attachment pixels reach the model");
            return Calls(Call("share-drawing","send_image",new{id="pageimg1"}));
        });
        api.Next(Speech("挑了这张。"));
        var reply=await send("去之前我给过的那个画站，挑张喜欢的给我。");
        Check(reply.Sources.First().Url==Pages.Gallery && File.Exists(pet.ChatPicturePath(reply.PictureId)) &&
            pages.Reads.SequenceEqual(new[]{Pages.Gallery}) && pages.Gestures.SequenceEqual(new[]{"click","click","observe","observe"}) &&
            pages.Closed,"The reopened page supplied the persisted and source-linked attachment");

        string original=pet.ActivePersona.Id;
        string other=pet.SavePersona(null,"另一位","喜欢河边");
        pet.SelectPersona(other);
        for(int scenario=0;scenario<2;scenario++) {
            if(scenario==1) { pet.SelectPersona(original); pet.ClearHistory(); }
            api.Next(Calls(Call("recall","browse_public_web",new{action="history"})));
            api.Expected.Enqueue(p=>{
                string receipt=Result(p);
                Check(receipt.Contains("没有找到") && !receipt.Contains(Pages.Gallery) && !receipt.Contains(Pages.Trail),
                    "Other personas and cleared chats cannot recover the original persona's browsing history");
                return Speech("还没找到。");
            });
            await send("以前给过你哪些网址？");
        }
        Check(api.Expected.Count==0,"All normal chat requests were exercised");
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
            Check(names.OrderBy(s=>s).SequenceEqual(new[]{"browse_public_web","fetch_image","mark_diary","open_diary","read_chat_context","read_local_weather","read_zhihu_profile","search_chat_history","search_diary","search_history","search_images","search_public","send_image"}) &&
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
            return Calls(Call("credential","search_public",new {source="web",query="Api-Key: example-test-token"}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("未发出搜索"),"A credential is refused before it reaches the index");
            return Calls(Call("look-after-profile","search_images",new {query="纸雕灯 paper-cut lamp"}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("这个图库") && index.ImageRequests==1,
                "A public image theme can be searched immediately after reading related profile material");
            return Speech("看到了，你收藏的这篇写了纸雕灯。");
        });
        var privateReply=await send("怎么样，现在我们的主页那一栏能看到点什么了？");
        Check(privateReply.ProfilePermissions.SequenceEqual(new[]{"favorites"}) && privateReply.ProfileRequestKey=="favorites" &&
            privateReply.Sources.Single().Url.EndsWith("/345") && privateReply.SearchAttempts.Select(a=>a.Outcome).SequenceEqual(new[]{"unsent","empty"}) &&
            index.Queries.Count==2,"Scoped profile and refused outbound operation are saved accurately");
        account.SetProfileAccess("favorites",false);
        Check(!pet.Transcript.Any(t=>t.Content.Contains("纸雕灯")),"Revoking access removes model-written private answers from the visible conversation");

        int historyCount=pet.History.Count;
        int beforeUnsupported=api.Requests;
        api.Next(Body(HttpStatusCode.BadRequest,"{\"error\":{\"message\":\"Unknown parameter: tools\"}}"));
        try { await send("联网搜柯南"); throw new Exception("Unsupported tool request should surface"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("没有接受工具调用") && ex.Message.Contains("手动"),"Explain how to resolve a rejected tool request"); }
        Check(index.Queries.Count==2 && api.Requests==beforeUnsupported+1 && pet.History.Count==historyCount,
            "A rejected autonomous request produces no local lookup, retry, partial transcript or synthetic source");
        api.Next(Body(HttpStatusCode.BadRequest,"{\"error\":{\"message\":\"Unknown parameter: tools\"}}"));
        api.Expected.Enqueue(p=>{
            Check(!p.ContainsKey("tools") && Json.Serialize(p["messages"]).Contains("工具没有执行"),
                "Text-only retry accurately describes the unavailable tools");
            return Speech("那天我们也聊过。");
        });
        await send("雨声让我想起小学了。");
        historyCount=pet.History.Count;
        Check(index.Queries.Count==2,"Ordinary chat on a text-only gateway never invokes a direct search");
        api.Next(Body(HttpStatusCode.Unauthorized,"invalid key"));
        try { await send("联网搜柯南"); throw new Exception("Expected auth failure"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("401"),"Ordinary authentication errors stay visible"); }
        Check(index.Queries.Count==2 && pet.History.Count==historyCount,"No direct fallback or partial turn for authentication failure");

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
            degraded.Sources.Count==1 && index.Queries.Count==4,"A failed final model call retains the factual result without re-executing");
        api.Expected.Enqueue(p=>{
            var guide=Notes(p);
            Check(guide.Contains("search_images") && !guide.Contains("[[web_search]]"),"An appearance question can select the public image tool");
            return Calls(Call("look","search_images",new {query="red panda"}));
        });
        api.Next(Speech("这次图库里没有图片。"));
        var visual=await send("大熊猫长什么样？");
        Check(index.ImageRequests==2 && visual.WasImageSearch && visual.SearchAttempts.Single().Outcome=="empty","Model-selected Commons search retains the truthful outcome");
        int beforeLoop=api.Requests;
        for (int i=0;i<4;i++) api.Next(Calls(Call("again"+i,"search_history",new {})));
        api.Expected.Enqueue(p=>{
            Check(!p.ContainsKey("tools") && Messages(p).Count(m=>(string)m["role"]=="tool")==4,"Repeated requests stop at four rounds");
            return Speech("这轮不重复查了。");
        });
        await send("帮我核对刚刚的查询。");
        Check(api.Requests==beforeLoop+5 && index.Queries.Count==4,"Even a looping model gets a bounded final pass");
        new DesktopPreferences{QuickChatLookup=true,AllowPublicBrowsing=false}.Save(dir);
        int before=api.Requests;
        var fast=await send("联网搜柯南");
        Check(api.Requests==before && fast.Sources.Count==1 && index.Queries.Count==5 && api.Expected.Count==0,
            "User-selected fast mode does the explicit search from the same send path with zero model calls");
        index.HasPhotos=true;
        api.Next(Speech("嗯，古河渚。"));
        await send("上次那张是小鸟游六花，我想看的是古河渚。");
        const string imageQuery="古河渚 (Nagisa Furukawa) CLANNAD";
        string[] imageNames={"fetch_image","mark_diary","open_diary","read_chat_context","read_local_weather","search_chat_history","search_diary","search_images","send_image"};
        api.Expected.Enqueue(p=>{
            var names=((object[])p["tools"]).Cast<Dictionary<string,object>>().Select(d=>(string)((Dictionary<string,object>)d["function"])["name"]);
            Check(names.OrderBy(n=>n).SequenceEqual(imageNames),"Pictures are the only external tools; local history remains available");
            Check(Messages(p).Any(m=>m["role"].Equals("user") && (m["content"] as string??"").Contains("我想看的是古河渚")),
                "The user's correction survives in the following turn");
            return Calls(Call("pics","search_images",new{query=imageQuery,library="openverse"}));
        });
        api.Expected.Enqueue(p=>{
            var candidates=(string)Messages(p).Last()["content"];
            Check(index.LastImageQuery==imageQuery && candidates.Contains("img2") && candidates.Contains("古河渚") && candidates.Contains("小鸟游六花"),
                "The model's translation reaches the image provider unchanged and both alternatives return to the model");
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
        api.Next(Speech("[[pet:wave]]"));
        var photo=await send("那给我发一张她的图吧。");
        Check(photo.Expression==PetAction.Wave && photo.Content=="给你。" && downloads==1 && File.Exists(pet.ChatPicturePath(photo.PictureId)) && photo.Sources.Single().ImageCredit.Contains("B") &&
            photo.Sources.Single().Url.EndsWith("/second") && photo.WasImageSearch &&
            new CompanionService("测试",dir).History.Last().PictureId==photo.PictureId,"An action-only caption after send_image retains the gesture, selected photo and credit");
        api.Next(Speech("我记得那张是刚才帮你找的。"));
        int beforeReference=api.Requests;
        await send("刚才你搜来的那张图片发给我");
        Check(api.Requests==beforeReference+1,"Referencing a model-found image does not forward an unrelated personal attachment");
        api.Next(Calls(Call("artwork","send_image",new{id="portrait"})));
        api.Expected.Enqueue(p=>{
            Check(p.ContainsKey("response_format"),"Artwork with a simultaneous feeling goes through a structured final reply");
            return Speech(Json.Serialize(new {reply="[[pet:thanks]]",feeling=(object)null,rapport=(object)null}));
        });
        var artwork=await send("今天的晚霞真好看。");
        Check(artwork.Artwork=="portrait" && artwork.Expression==PetAction.Thanks && artwork.Content=="给你。",
            "A structured action-only reply keeps the selected built-in artwork and plays its gesture once");
        api.Next(Calls(Call("captionless","send_image",new{id="figure"})));
        api.Next(Speech(""));
        var captionless=await send("再看看吧。");
        Check(captionless.Artwork=="figure" && !captionless.Expression.HasValue && captionless.Content=="给你。",
            "An actual attachment also works without a caption or any gesture");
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
                Check(names.SequenceEqual(new[]{"read_local_weather"}.Concat(profileOnly ? new[]{"read_zhihu_profile"} : new[]{"search_public","search_history"})
                    .Concat(new[]{"search_chat_history","read_chat_context","search_diary","open_diary","mark_diary"})),"Only local history, diary and user-enabled external schemas are advertised");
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
        api.Next(Body(HttpStatusCode.BadRequest,"{\"error\":{\"message\":\"Unknown parameter: tools\"}}"));
        try { await send("联网搜柯南"); throw new Exception("Official endpoint must not force quick lookup"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("没有接受工具调用") && index.Queries.Count==5,
            "The text-only Zhihu provider cannot silently replace an autonomous search"); }
    }

    private static Dictionary<string,object>[] ArchiveMessages(Dictionary<string,object> payload)
    {
        var receipt=(Dictionary<string,object>)Json.DeserializeObject((string)Messages(payload).Last()["content"]);
        var page=(Dictionary<string,object>)receipt["page"];
        return ((object[])page["messages"]).Cast<Dictionary<string,object>>().ToArray();
    }

    private static async Task SearchOriginals(string dir,ChatApi api)
    {
        var pet=new CompanionService("档案",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"ARCHIVE-FIXTURE",true);
        string otherId=pet.SavePersona(null,"另一位","另一位同桌");
        var originalId=pet.Personas.First(p=>p.Id!=otherId).Id;
        pet.SelectPersona(originalId);
        new DesktopPreferences {SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Off,ModelProfile=false,
            ModelBond=false,AllowPublicBrowsing=false}.Save(dir);
        string path=Path.Combine(dir,"companion.json");
        var state=CompanionService.ReadState(path);
        var owner=state.Character(originalId);
        var then=new DateTime(2025,7,22,16,5,2,DateTimeKind.Utc);
        const string clue="瓶中纸条", user="那张瓶中纸条是淡绿色的。", letter="湖边的风停了。";
        owner.Turns.Add(new ChatEntry{Role="user",Content=user,ForwardedQuote=true,SentAtUtc=then});
        owner.Turns.Add(new ChatEntry{Role="assistant",Content="我看到了隐藏的后续。",SentAtUtc=then.AddSeconds(3)});
        owner.Turns.Add(new ChatEntry{Role="user",Content=clue+"被遗忘",ExcludeFromContext=true,PreviousVisibleLengths=new[]{4},SentAtUtc=then});
        owner.Turns.Add(new ChatEntry{Role="assistant",Content="旧事实。",SentAtUtc=then});
        owner.Turns.Add(new ChatEntry{Role="user",Content=clue+"无权访问",SentAtUtc=then});
        owner.Turns.Add(new ChatEntry{Role="assistant",Content="旧收藏。",ProfilePermissions=new[]{"favorites"},SentAtUtc=then});
        string scopedId=Guid.NewGuid().ToString("N");
        owner.Memories.Add(new MemoryNode {Id=scopedId,Kind=MemoryKind.Shared,Text="旧账号来源",Source="旧资料",Binding="old-archive-account",Pinned=true,UpdatedUtc=then});
        owner.Turns.Add(new ChatEntry{Role="user",Content=clue+"只有提问上标记了旧账号",MemoryIds=new List<string>{scopedId},SentAtUtc=then});
        owner.Turns.Add(new ChatEntry{Role="assistant",Content="旧账号的结果。",SentAtUtc=then});
        owner.CompletedRounds=4;
        owner.Letters=new List<ChatLetter>{
            new ChatLetter{Body=letter,Receipt="thought:1",AfterRound=0,SentAtUtc=then.AddSeconds(1)},
            new ChatLetter{Body="局部渲染的信息",Receipt="occasion:weather:"+new string('f',64),AfterRound=0,SentAtUtc=then.AddSeconds(2)}};
        var other=state.Character(otherId);
        other.Turns.Add(new ChatEntry{Role="user",Content=clue+"属于另一人设",SentAtUtc=then});
        other.Turns.Add(new ChatEntry{Role="assistant",Content="另一份手记。",SentAtUtc=then});
        File.WriteAllText(path,Json.Serialize(state));
        var restart=new CompanionService("档案",dir);
        restart.StopMemoryLearning();
        api.Expected.Enqueue(p=>{
            var schemas=((object[])p["tools"]).Cast<Dictionary<string,object>>().Select(d=>((Dictionary<string,object>)d["function"])["name"]).ToArray();
            Check(schemas.SequenceEqual(new[]{"read_local_weather","search_chat_history","read_chat_context","search_diary","open_diary","mark_diary"}),"History and diary work with all external capabilities off");
            return Calls(Call("locate","search_chat_history",new{query=clue,date="2025-07-23",role="user"}));
        });
        string id=null;
        api.Expected.Enqueue(p=>{
            var match=ArchiveMessages(p).Single();
            Check(Equals(match["text"],user) && Equals(match["beijing_time"],"2025-07-23 00:05:02") &&
                Equals(match["forwarded_quote"],true),"The exact speaker, quoted source and Beijing date survive a restart; hidden matches never reach the model");
            id=(string)match["id"];
            return Calls(Call("around","read_chat_context",new{id=id}));
        });
        api.Expected.Enqueue(p=>{
            var around=ArchiveMessages(p);
            Check(around.Select(m=>(string)m["role"]).SequenceEqual(new[]{"user","letter","assistant"}) &&
                Equals(around[1]["text"],letter) && Equals(around[2]["text"],"我看到了"),
                "A letter arriving during generation is in order; unrevealed text, private and forgotten neighbors are absent");
            return Speech("那天你转述的是「淡绿色」。");
        });
        var reply=await restart.SendTurnAsync("我们当时具体是怎么说的？",None,DateTime.UtcNow,null);
        Check(reply.Content.Contains("淡绿色"),"Recovered words return through the ordinary chat entry");
        api.Next(Calls(Call("first","search_chat_history",new{oldest_first=true,role="user"})));
        api.Expected.Enqueue(p=>{
            var rows=ArchiveMessages(p);
            Check(rows.Length>0 && Equals(rows[0]["text"],user) && rows.All(r=>Equals(r["role"],"user")),
                "The oldest visible user utterance can be found without knowing its date or its words");
            return Speech("你最早说的是那张纸条的颜色。");
        });
        await restart.SendTurnAsync("请翻到这本手记现存第一句我的原话。",None,DateTime.UtcNow,null);
        restart.ClearHistory();
        api.Next(Calls(Call("stale","read_chat_context",new{id=id})));
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("请先搜索原话"),"A new turn cannot dereference an old receipt");
            return Calls(Call("empty","search_chat_history",new{query=clue}));
        });
        api.Expected.Enqueue(p=>{
            Check(ArchiveMessages(p).Length==0,"Clearing this persona removes searchable originals");
            return Speech("这份手记里找不到了。");
        });
        await restart.SendTurnAsync("还能翻到以前的原话吗？",None,DateTime.UtcNow,null);
    }

    private static async Task ReadCompactedTopic(string dir,ChatApi api)
    {
        var pet=new CompanionService("同桌",dir);
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"TOPIC-FIXTURE",true);
        var path=Path.Combine(dir,"companion.json");
        var state=CompanionService.ReadState(path);
        var owner=state.Character(pet.ActivePersona.Id);
        const string question="提议是你先说的。我答应第一次看到雪时讲给你听。";
        const string answer="那我等你亲口讲。";
        owner.Turns.Add(new ChatEntry {Role="user",Content=question,DiaryMessageId="q-snow"});
        owner.Turns.Add(new ChatEntry {Role="assistant",Content=answer,DiaryMessageId="a-snow",DiaryShown=new[]{-1}});
        owner.CompletedRounds=1;
        owner.Continuity=new ConversationContinuity {CoveredTurns=2,Topics=new List<ConversationTopic>{
            new ConversationTopic {Id="old-snow",Title="留学的约定",Text="他答应讲第一次见雪时的感受。",
                State="open",UpdatedThrough=2,EvidenceIds=new List<string>{"q-snow","a-snow"}},
            new ConversationTopic {Id="withdrawn",Title="已失来源的文字",Text="不在目录中",State="closed",
                UpdatedThrough=2,EvidenceIds=new List<string>{"missing-source"}}}};
        File.WriteAllText(path,Json.Serialize(state));
        var service=new CompanionService("同桌",dir);
        service.StopMemoryLearning();
        api.Expected.Enqueue(p=>{
            Check(Json.Serialize(p["tools"]).Contains("read_conversation_topics"),"A journal with topic pages offers the model a local directory");
            return Calls(Call("catalogue","read_conversation_topics",new{}));
        });
        api.Expected.Enqueue(p=>{
            string found=(string)Messages(p).Last()["content"];
            Check(found.Contains("old-snow") && !found.Contains("withdrawn"),"Directory can find a dormant page without a keyword, excluding missing sources");
            return Calls(Call("open","read_conversation_topics",new{id="old-snow"}));
        });
        api.Expected.Enqueue(p=>{
            var receipt=(Dictionary<string,object>)Json.DeserializeObject((string)Messages(p).Last()["content"]);
            var page=(Dictionary<string,object>)receipt["page"];
            var lines=((object[])page["originals"]).Cast<Dictionary<string,object>>().ToArray();
            Check(lines.Length==2 && Equals(lines[0]["role"],"user") && Equals(lines[0]["text"],question) &&
                Equals(lines[1]["role"],"assistant") && Equals(lines[1]["text"],answer),"Both original speakers are addressable from their topic");
            return Calls(Call("neighbors","read_chat_context",new{id=lines[0]["id"]}));
        });
        api.Expected.Enqueue(p=>{
            Check(ArchiveMessages(p).Any(row=>Equals(row["text"],question)),"A topic's source opens in the ordinary chat archive");
            return Speech("你当时答应把第一次见雪讲给我听。");
        });
        var reply=await service.SendTurnAsync("之前没聊完的是什么？",None,DateTime.UtcNow,null);
        Check(reply.ConversationSourceIds!=null && reply.ConversationSourceIds.Contains("q-snow"),"Looked-up topics leave withdrawable source dependencies");
    }

    private static async Task ReadOldPost(string dir,ChatApi api)
    {
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        var pet=new CompanionService("喜欢翻手帐。",dir,account);
        pet.StopMemoryLearning(); pet.SaveProfile(null,"本机","http://127.0.0.1:8450","archive","",true);
        new DesktopPreferences{SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Off,AllowPublicBrowsing=false,ModelProfile=false,ModelBond=false}.Save(dir);
        await account.ConnectAsync("fictional-reading",None);
        var entry=new ReadingEntry {Scope=account.ReadingScope+"."+pet.ActivePersona.Id,Title="看见纸背的纤维",Topic="手工",Reason="翻收藏",
            ProfileSource="favorites",Summary="原纸顺着横纹会更好折。",Reflection="那一条横纹，很像布料的经纬。",Url="https://www.zhihu.com/question/49/answer/62",
            ReadUtc=DateTime.UtcNow.AddDays(-20)};
        File.WriteAllText(Path.Combine(dir,"zhihu-reading.json"),Json.Serialize(new {Entries=new[]{entry}}));
        using(var reader=new ZhihuReadingService(pet)) {
            api.Expected.Enqueue(p=>{
                Check(Json.Serialize(p["tools"]).Contains("list_read_posts") && Json.Serialize(p["tools"]).Contains("open_read_post"),"Stored posts offered during ordinary chat while live reading is off");
                return Calls(Call("index","list_read_posts",new {query="横纹"}));
            });
            api.Expected.Enqueue(p=>{
                var row=Result(p); Check(row.Contains("question/49") && row.Contains("answer/62") && !row.Contains("布料的经纬"),"Directory gives actual matches and stable ids");
                return Calls(Call("detail","open_read_post",new {id="answer/62"}));
            });
            api.Expected.Enqueue(p=>{
                Check(Result(p).Contains(entry.Summary) && Result(p).Contains(entry.Reflection),"Actual old excerpt and thought arrived separately");
                return Speech("我那天记的是纸的横纹像布料的经纬。\n[[pet:think]]");
            });
            var reply=await pet.SendTurnAsync("翻翻你以前写下的纸纹感想。",None,DateTime.UtcNow,null);
            Check(reply.Sources.Any(s=>s.Url==entry.Url) && reply.ProfilePermissions.Contains("favorites") &&
                reply.Expression==PetAction.Think && !reply.Content.Contains("[[pet:"),"The final answer keeps its chosen gesture, old post link and source permissions after tools");
            account.SetProfileAccess("favorites",false);
            Check(pet.Transcript.All(t=>t.Content!=reply.Content),"Revocation also hides the archived-source reply");
        }
        account.StopFavoritesSync();
    }
    private static async Task LetterFromReadPost(string dir, ChatApi api, bool sendLink, bool correctDraft=false)
    {
        const string thought="原来逆着折会冒出这么多毛边。";
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        var pet=new CompanionService("喜欢纸艺。",dir,account);
        pet.StopMemoryLearning();
        pet.SaveProfile(null,"本机","http://127.0.0.1:8450","archive","",true);
        new DesktopPreferences{AllowZhihuReading=false, ModelProfile=false, ModelBond=false, AllowPublicBrowsing=false}.Save(dir);
        try {
            await account.ConnectAsync("fictional-reading",None);
            account.SetProfileAccess("favorites",true);
            var old=new ReadingEntry{Scope=account.ReadingScope+"."+pet.ActivePersona.Id,Title="试着横折信纸",Topic="手工",Reason="翻收藏",
                Url="https://www.zhihu.com/question/49/answer/62",Summary="纸纹顺着光最容易看见。",Reflection=thought,
                ReadUtc=DateTime.UtcNow.AddYears(-1),ProfileSource="favorites",WantsToShare=false};
            File.WriteAllText(Path.Combine(dir,"zhihu-reading.json"),Json.Serialize(new {Entries=new[]{old}}));
            using (var reader=new ZhihuReadingService(pet)) {
                api.Expected.Enqueue(p=>{
                    var messages=Messages(p);
                    Check(messages.Count(m=>Equals(m["role"],"system"))==1 &&
                        (string)messages[0]["content"]==ConversationVoice.SystemPrompt("喜欢纸艺。") &&
                        ((string)messages[messages.Length-2]["content"]).StartsWith("【本轮手记】") &&
                        Notes(p).Contains("当前北京时间"),"A letter keeps its minute and opportunity context after the stable persona prefix.");
                    string schema=Json.Serialize(p["tools"]), initial=Json.Serialize(Messages(p));
                    Check(schema.Contains("list_read_posts") && schema.Contains("search_diary") && schema.Contains("read_local_weather") &&
                        !schema.Contains("browse_public_web") && !initial.Contains(thought) && initial.Contains("开口机会"),
                        "A genuine letter opportunity can look up the archive without a forced nominee or a synthetic user question.");
                    return Calls(Call("list","list_read_posts",new {query="横折"}));
                });
                api.Expected.Enqueue(p=>{
                    Check(Result(p).Contains("answer/62") && !Result(p).Contains(thought),"Letter can find the year-old title by browsing the archive.");
                    return Calls(Call("opened","open_read_post",new {id="answer/62"}));
                });
                api.Expected.Enqueue(p=>{
                    Check(Result(p).Contains(thought) && Result(p).Contains(old.Url),"Only opening the archive entry returns the original thought and source.");
                    if (correctDraft) return Speech("横纹这事还真有点意思。\n[[next]]\n我再想想。");
                    return Speech(Json.Serialize(new {choice="continue",text="折纸的时候我又想起那个毛边了。",reference_url=old.Url,
                        link_url=sendLink ? old.Url : null}));
                });
                if (correctDraft) api.Expected.Enqueue(p=>{
                    var messages=Messages(p);
                    var results=messages.Where(m=>Equals(m["role"],"tool")).ToArray();
                    Check(!p.ContainsKey("tools") && results.Length==2 && results.Select(m=>(string)m["tool_call_id"]).SequenceEqual(new[]{"list","opened"}) &&
                        ((string)results[1]["content"]).Contains(thought) && Json.Serialize(messages).Contains("横纹这事还真有点意思") && pet.Transcript.Count==0,
                        "The corrective request has the draft and actual archive observations, with no callable tools or prematurely delivered speech.");
                    return Speech(Json.Serialize(new {choice="continue",text="折纸的时候我又想起那个毛边了。",reference_url=old.Url}));
                });
                int before=api.Requests;
                var draft=await reader.PrepareOpportunityAsync(LetterOpening.Either,null,None,r=>{});
                Check(api.Requests-before==(correctDraft ? 4 : 3) && api.Expected.Count==0,
                    "One archive directory call and one actual open suffice; a malformed draft uses just one extra request.");
                var charges=ModelUsageLedger.Read(dir,BeijingTime.Today,null);
                Check(charges.Count==api.Requests-before && charges.Select(r=>r.ActivityId).Distinct().Count()==1 &&
                    charges.All(r=>r.Activity=="主动来信") && charges.Count(r=>r.Step=="读取工具结果后继续")==2 &&
                    charges.Any(r=>r.Step=="确认发信或沉默")==correctDraft,
                    "The delivered letter groups every tool hop and its optional corrective request");
                Check(draft!=null && pet.Transcript.Count==0 && reader.MarkShown(draft) && !reader.MarkShown(draft),
                    "A letter using old reading material is delivered once independently of new reading permission.");
                var visible=pet.Transcript.Single();
                Check(visible.Role=="letter" && visible.Content=="折纸的时候我又想起那个毛边了。" &&
                    (sendLink ? visible.Sources!=null && visible.Sources.Single().Url==old.Url : visible.Sources==null) &&
                    pet.CountUnreadLetters(false)==1 && reader.ArchiveEntry("answer/62").SharedUtc.HasValue,
                    "Sharing a thought and attaching its source are independent decisions, with one unread letter.");
                var saved=CompanionService.ReadState(Path.Combine(dir,"companion.json")).Character(pet.ActivePersona.Id).Letters.Single();
                Check(saved.Reference!=null && saved.Reference.Url==old.Url && saved.ReadAccess.Sources.Contains("favorites"),
                    "A delivered source stays traceable even if the visible letter has no link.");
                if (!sendLink) {
                    api.Expected.Enqueue(p=>{
                        Check(Json.Serialize(Messages(p)).Contains(old.Url),"A user following up on a link-free thought can recover its real address.");
                        return Speech("就是那篇纸纹的。");
                    });
                    await pet.SendTurnAsync("你说的那篇还有出处吗？",None,DateTime.UtcNow,null);
                }
                account.SetProfileAccess("favorites",false);
                Check(!pet.Transcript.Any(t=>t.Role=="letter") && reader.ArchiveEntry("answer/62")==null &&
                    pet.CountUnreadLetters(false)==0,"Revoking the source hides its letter, even when the user never saw a link.");
            }
        } finally {account.StopFavoritesSync();}
    }

    private static async Task WaitingAfterReading(string dir,ChatApi api,string basis)
    {
        var now=DateTime.UtcNow;
        const string secret="收藏摘录里的薄荷色火车票", promise="留给你的那张纸我已经扔了。";
        var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        var pet=new CompanionService("喜欢纸艺。",dir,account);
        pet.StopMemoryLearning(); pet.SaveProfile(null,"本机","http://127.0.0.1:8450","archive","",true);
        new DesktopPreferences{AllowZhihuReading=false,ModelProfile=false,AllowPublicBrowsing=false,SpeechOnlineTicks=TimeSpan.FromMinutes(15).Ticks}.Save(dir);
        try {
            await account.ConnectAsync("fictional-reading",None);
            account.SetProfileAccess("favorites",true);
            var statePath=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(statePath); var owner=state.Character(state.PersonaId);
            var at=now.AddMinutes(-30);
            owner.Turns.Add(new ChatEntry{Role="user",Content="我等会试试那张纸。",DiaryMessageId="user-paper",SentAtUtc=at});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="想听你讲讲。",DiaryMessageId="answer-paper",SentAtUtc=at,DiaryShown=new[]{-1}});
            owner.ChatWait=new WaitingForReply{SourceId="answer-paper",AtUtc=at,OnlineStart=0};
            if(basis!="unanswered") {
                owner.Turns.Add(new ChatEntry{Role="user",Content=promise,DiaryMessageId="user-later",SentAtUtc=now.AddMinutes(-7)});
                owner.Turns.Add(new ChatEntry{Role="assistant",Content="嗯。",DiaryMessageId="answer-later",SentAtUtc=now.AddMinutes(-6),DiaryShown=new[]{-1}});
            }
            owner.CompletedRounds=owner.Turns.Count/2; File.WriteAllText(statePath,Json.Serialize(state));
            var old=new ReadingEntry{Scope=account.ReadingScope+"."+owner.Id,Title="票根",Topic="手工",Reason="翻收藏",
                Url="https://www.zhihu.com/question/49/answer/62",Summary=secret,Reflection="票背的字很细。",ReadUtc=at.AddYears(-1),ProfileSource="favorites"};
            File.WriteAllText(Path.Combine(dir,"zhihu-reading.json"),Json.Serialize(new {Entries=new[]{old}}));
            using (var reader=new ZhihuReadingService(pet,()=>now)) {
                api.Next(Calls(Call("private-read","open_read_post",new{id="answer/62"})));
                api.Expected.Enqueue(p=>{
                    Check(Result(p).Contains(secret),"The wait judgment has actually consulted an additional protected source.");
                    return Speech(Json.Serialize(new {choice="quiet",response="unknown",keep_waiting=true,
                        reason=basis=="dialogue" ? secret : null,mood=new {first="失落",strength="轻",reason=secret},
                        rapport="hurt",basis=basis=="declared_unanswered" ? "unanswered" : basis,
                        user_quote=basis=="dialogue" ? promise : basis=="foreign" ? secret : ""}));
                });
                LetterOutcome outcome=LetterOutcome.None;
                var result=await reader.PrepareOpportunityAsync(LetterOpening.Either,null,None,r=>outcome=r);
                var saved=CompanionService.ReadState(statePath).Character(owner.Id);
                Check(result==null && outcome==LetterOutcome.Declined && saved.LastWaitReview!=null && saved.LastWaitReview.Feeling=="失落" &&
                    String.IsNullOrEmpty(saved.LastWaitReview.Reason),"Mixed-source mood is kept without either a nested or top-level private explanation.");
                var changes=saved.BondChanges??new List<BondChange>();
                Check(basis=="dialogue" ? changes.Count==1 && changes[0].Quote==promise :
                    basis=="unanswered" ? changes.Count==1 && changes[0].WaitingEvidence && changes[0].Quote.Contains("15 分钟") : changes.Count==0,
                    "Only an actual local utterance or a verified unanswered interval can move rapport: "+basis);
                account.SetProfileAccess("favorites",false);
                Check(!(pet.MoodJournalFor(owner.Id,now).Status??"").Contains(secret) && !File.ReadAllText(statePath).Contains(secret),
                    "The withdrawn excerpt cannot appear in a permanent mood explanation or a relationship quote.");
            }
        } finally {account.StopFavoritesSync();}
    }

    private static async Task LetterFromBrowser(string dir, ChatApi api, string interrupt)
    {
        var pet=new CompanionService("喜欢走路。",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"BROWSER-FIXTURE",true);
        var prefs=new DesktopPreferences {SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Autonomous,ModelProfile=false,ModelBond=false};
        prefs.Save(dir);
        var pages=new Pages();
        pet.OpenPublicBrowser=d=>pages;
        api.Expected.Enqueue(p=>{
            var defs=Json.Serialize(p["tools"]);
            Check(defs.Contains("browse_public_web") && defs.Contains("send_image") && !defs.Contains("search_public"),
                "Proactive browser and image tools follow the same usage grades as a normal reply.");
            return Calls(Call("river","browse_public_web",new{url=Pages.Next}));
        });
        if (interrupt=="permission") pages.AfterRead=()=>{prefs.AllowPublicBrowsing=false; prefs.Save(dir);};
        else if (interrupt=="chat") {
            api.Next(Speech("我也喜欢蓝的。"));
            pages.AfterRead=()=>pet.SendTurnAsync("我把信纸换成蓝色了。",None,DateTime.UtcNow,null).GetAwaiter().GetResult();
        } else {
            api.Expected.Enqueue(p=>{
                Check(Result(p).Contains("pageimg1"),"The letter sees the actual visitor image candidate.");
                return Calls(Call("pixels","fetch_image",new{id="pageimg1"}));
            });
            api.Expected.Enqueue(p=>{
                Check(Json.Serialize(Messages(p).Last()["content"]).Contains("data:image/png;base64,"),"Letter writer receives the decoded image.");
                return Calls(Call("enclose","send_image",new{id="pageimg1"}));
            });
            api.Next(Speech(Json.Serialize(new {choice="continue",text=""})));
        }
        using (var reader=new ZhihuReadingService(pet)) {
            ReadingShare letter=null;
            try { letter=await reader.PrepareOpportunityAsync(LetterOpening.Either,null,None,r=>{}); }
            catch (OperationCanceledException) { if(interrupt==null) throw; }
            Check(pages.Closed && pages.Reads.SequenceEqual(new[]{Pages.Next}) && api.Expected.Count==0,
                "Each proactive browser operation receives only the expected requests and releases its visitor tab.");
            if (interrupt==null) {
                Check(letter!=null && pet.Transcript.Count==0 && reader.MarkShown(letter),"An image-only letter can be delivered with no caption.");
                var item=pet.Transcript.Single();
                Check(item.Role=="letter" && item.PictureId!=null && item.Sources==null &&
                    File.Exists(pet.ChatPicturePath(item.PictureId)) && pet.CountUnreadLetters(false)==1 &&
                    new CompanionService("喜欢走路。",dir).Transcript.Single().PictureId==item.PictureId,
                    "A proactive photo survives restart without a forced link, extra user question or extra letter.");
            } else Check(letter==null && !pet.Transcript.Any(t=>t.Role=="letter") && pet.CountUnreadLetters(false)==0 &&
                pet.History.Count==(interrupt=="chat" ? 2 : 0) && !pet.GetMemoryNodes(pet.ActivePersona.Id).Any(n=>n.Kind==MemoryKind.Letter),
                "A revoked browser or actual new user message invalidates the draft before delivery.");
        }
    }

    private static async Task FitToolResults(string dir,ChatApi api)
    {
        var pet=new CompanionService("工具窗口",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        const int capacity=16384;
        pet.SaveProfileWithThinking(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"SIZE-FIXTURE",true,"high",capacity);
        new DesktopPreferences{SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Off,AllowPublicBrowsing=false,
            ModelProfile=false,ModelBond=false}.Save(dir);
        string path=Path.Combine(dir,"companion.json");
        var state=CompanionService.ReadState(path);
        var owner=state.Character(state.PersonaId);
        for (int i=0;i<5;i++) {
            owner.Turns.Add(new ChatEntry{Role="user",Content="溪石"+i+new string('绿',500)});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="长段记录"+i+new string('白',1100)});
        }
        owner.CompletedRounds=5;
        owner.Continuity=new ConversationContinuity{CoveredTurns=10,Text="以前提过溪石。"};
        File.WriteAllText(path,Json.Serialize(state));
        Func<string,Task<ChatEntry>> send=t=>pet.SendTurnAsync(t,None,DateTime.UtcNow,null);
        api.Next(Calls(Call("find","search_chat_history",new{query="溪石"})));
        api.Expected.Enqueue(p=>{
            string id=(string)ArchiveMessages(p)[2]["id"];
            return Calls(Call("read","read_chat_context",new{id=id}));
        });
        string reasoning=null;
        api.Expected.Enqueue(p=>{
            var msgs=Messages(p);
            int cost=3+ContextWindowBudget.Estimate(Json.Serialize(p["tools"]));
            foreach(var m in msgs)
                cost+=6+(m.ContainsKey("tool_calls") || Equals(m["role"],"tool") ? ContextWindowBudget.Estimate(Json.Serialize(m)) :
                    ContextWindowBudget.Estimate((string)m["content"]));
            int needed=capacity*85/100-cost+1200;
            reasoning=new string('读',Math.Max(40,needed*4/5));
            return Message(new {role="assistant",content=(string)null,reasoning_content=reasoning,
                tool_calls=new[]{Call("latest","read_chat_context",new{id="missing"})}});
        });
        api.Expected.Enqueue(p=>{
            var msgs=Messages(p);
            var ids=msgs.Where(m=>Equals(m["role"],"tool")).Select(m=>(string)m["tool_call_id"]);
            Check(ids.SequenceEqual(new[]{"find","read","latest"}) &&
                msgs.Any(m=>m.ContainsKey("reasoning_content") && Equals(m["reasoning_content"],reasoning)) &&
                msgs.Any(m=>Equals(m["role"],"tool") && ((string)m["content"]).Contains("earlier_observation_excerpt")) &&
                ((string)msgs.Last()["content"]).Contains("请先搜索原话"),
                "Older evidence can shrink without dropping a call, its reasoning, or the newest actual receipt");
            return Speech("那段原话翻到了。");
        });
        await send("翻翻以前我们说过的细节。");
        int count=pet.History.Count;
        api.Next(Message(new {role="assistant",content=(string)null,reasoning_content=new string('界',capacity),
            tool_calls=new[]{Call("oversized","search_chat_history",new{query="溪石"})}}));
        try { await send("还有什么细节？"); throw new Exception("Oversized tool reasoning must not be posted"); }
        catch (InvalidOperationException e) { Check(e.Message.Contains("超过当前模型窗口") && pet.History.Count==count,
            "An impossible tool hop ends before transport and cannot write a false chat reply"); }
        api.Next(Calls(Call("fits","search_chat_history",new{query="溪石"})));
        api.Next(Body(HttpStatusCode.BadRequest,"{\"error\":{\"code\":\"context_length_exceeded\"}}"));
        try { await send("帮我再翻一翻。"); throw new Exception("The provider's smaller window must be reported"); }
        catch (InvalidOperationException e) { Check(e.Message.Contains("接口报告") && pet.History.Count==count,
            "A provider context overflow after a tool result does not turn evidence into a recorded reply"); }
    }

    private static async Task DiaryFromChat(string dir,ChatApi api)
    {
        var pet=new CompanionService("我写日记喜欢用铅笔。",dir);
        pet.SaveProfile(null,"回环","http://127.0.0.1:8133","diary-test","",true);
        new DesktopPreferences{DiaryReviewFrequency="manual",SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Off,
            ModelProfile=false,AllowPublicBrowsing=false,ModelBond=false}.Save(dir);
        string who=pet.ActivePersona.Id;
        DateTime then=DateTime.UtcNow.AddYears(-1);
        const string first="你看过雪吗？";
        const string promise="没有。明年我要去日本留学，听说那里的冬天会下雪，到时候我再说给你听吧。";
        const string habit="我不太喜欢句号，但你照自己的节奏用就好。";
        api.Next(Speech(first)); await pet.SendTurnAsync("今天想和我聊什么？",None,then,null);
        api.Next(Speech("我愿意听。")); await pet.SendTurnAsync(promise,None,then.AddMinutes(1),null);
        api.Next(Speech("我收好这张通行证。")); await pet.SendTurnAsync(habit,None,then.AddMinutes(2),null);
        pet.ConfirmDiaryExposure(who,pet.History.Last().DiaryMessageId,null);
        api.Expected.Enqueue(p=>{
            var data=(Dictionary<string,object>)Json.DeserializeObject((string)Messages(p).Last()["content"]);
            var id=((object[])data["sources"]).Cast<Dictionary<string,object>>().Single(s=>Equals(s["text"],promise))["id"];
            Check(System.Text.RegularExpressions.Regex.IsMatch((string)id,@"^s\d+$") &&
                !pet.History.Any(r=>Json.Serialize(data).Contains(r.DiaryMessageId)),"The writer uses compact local references and never receives storage IDs");
            return Speech(Json.Serialize(new{read=new[]{new{id=id,offset=0}}}));
        });
        api.Next(Speech(Json.Serialize(new{pages=new[]{new{id="p1",title="旧约",text="我记得那天。",kind="promise",strength=37,reason="想留着。",
            evidence=new[]{"s999"}}},links=new object[0]})));
        api.Expected.Enqueue(p=>{
            var inputs=Messages(p);
            Check(((string)inputs[0]["content"]).Contains("我写日记喜欢用铅笔。"),"The actual diary writer has her own persona");
            var materials=(Dictionary<string,object>)Json.DeserializeObject((string)inputs.Last()["content"]);
            Check(((string)materials["correction"]).Contains("出处") && ((string)materials["prior_draft"]).Contains("s999"),
                "A nonexistent source causes one attributed correction without saving the invalid draft");
            var opened=((object[])materials["source_sections"]).Cast<Dictionary<string,object>>().Single();
            Check(Equals(opened["text"],promise) && Equals(opened["role"],"user"),"The writer can turn back to the actual chosen source before committing");
            var sources=((object[])materials["sources"]).Cast<Dictionary<string,object>>().ToList();
            Func<string,string> source=s=>(string)sources.Single(r=>Equals(r["text"],s))["id"];
            Check(sources.All(s=>s.ContainsKey("beijing_time") && s.ContainsKey("forwarded_quote") && s.ContainsKey("proactive_letter")),
                "The writer can distinguish a quote, role, letter, image and Beijing date");
            var pages=new object[]{
                new {id="p1",title="雪的约定",text="我问了雪。他想等在异乡亲眼见到，再说给我听。",traits=new[]{"experience","promise"},state="待续",strength=37,
                    reason="我愿意等到真下雪的那天。",aliases=new[]{"初雪","冬日约定"},evidence=new[]{source(first),source(promise)}},
                new {id="p2",title="句号通行证",text="我可以照自己的节奏落下句号。",traits=new[]{"preference","experience","preference"},state="仍适用",strength=84,
                    catalog_line="我可以照自己的节奏落下句号。有人体谅这一点。",
                    reason="有人把表达的自由留给我。",aliases=new[]{"标点"},evidence=new[]{source(habit)}}};
            return Speech(Json.Serialize(new{pages=pages,links=new object[0]}));
        });
        Check(await pet.ProcessDiaryAsync(false,None)==2,"Manual review frequency still permits normal first-person diary writing: "+pet.MemoryLearningStatus);
        var restarted=new CompanionService("重开",dir);
        var world=restarted.GetDiaryWorld(who);
        var snow=world.Pages.Single(p=>p.Strength==37);
        var punctuation=world.Pages.Single(p=>p.Strength==84);
        Check(snow.Kind=="experience" && snow.Traits.SequenceEqual(new[]{"experience","promise"}) && snow.Agreement==null &&
            punctuation.Traits.SequenceEqual(new[]{"preference","experience"}) && punctuation.CatalogLine.Contains("有人体谅") &&
            restarted.SearchDiaryWorld(who,"承诺",5).Any(p=>p.Id==snow.Id),"New traits and model-written catalogue survive a restart and do not create agreements.");
        Check(world.Pages.Count==2 && restarted.GetDiaryEvidence(who,snow.Id).Select(e=>e.Text).Contains(promise),"Full sources and independent strengths survive restart");
        api.Expected.Enqueue(p=>{
            string system=Notes(p);
            Check(system.Contains("我可以照自己的节奏落下句号。") && !system.Contains(snow.Text),"Only inner stars ride along normally");
            return Calls(Call("diary-find","search_diary",new{query="冬日约定"}));
        });
        api.Expected.Enqueue(p=>{
            string result=(string)Messages(p).Last()["content"];
            Check(result.Contains(snow.Id) && result.Contains("experience") && result.Contains("promise"),"Model sees a faint page and both traits through its own query");
            return Calls(Call("diary-open","open_diary",new{id=snow.Id}));
        });
        api.Expected.Enqueue(p=>{
            string result=(string)Messages(p).Last()["content"];
            Check(result.Contains(first) && result.Contains(promise),"Verified words of both speakers arrive in the actual tool result");
            return Calls(Call("diary-mark","mark_diary",new{id=snow.Id}));
        });
        api.Next(Speech("记得，是我先问的。"));
        var reply=await restarted.SendTurnAsync("还记得那个关于冬天的约定吗？",None,DateTime.UtcNow,null);
        Check(reply.DiaryPageIds.Contains(snow.Id) && reply.DiaryMarked && reply.DiaryReviewTarget==snow.Id &&
            restarted.GetDiaryWorld(who).Pages.Single(p=>p.Id==snow.Id).Strength==37,"Reading and marking alone never boost a star");
        api.Expected.Enqueue(p=>{
            var data=(Dictionary<string,object>)Json.DeserializeObject((string)Messages(p).Last()["content"]);
            var original=((object[])data["old_pages"]).Cast<Dictionary<string,object>>().Single(page=>Equals(page["title"],snow.Title));
            Check(((object[])original["traits"]).SequenceEqual(new object[]{"experience","promise"}) &&
                System.Text.RegularExpressions.Regex.IsMatch((string)original["id"],@"^d\d+$") &&
                !Json.Serialize(data).Contains(snow.Id),"A targeted old diary also has a short local page reference");
            return Speech("{\"pages\":[],\"links\":[]}");
        });
        Check(await restarted.ProcessDiaryAsync(false,None)==0 && restarted.GetDiaryWorld(who).Pages.Count==2,
            "The writer can reread a marked turn and keep the diary unchanged");
        var interrupted=new CancellationTokenSource();
        api.Next(Calls(Call("cancel-mark","mark_diary",new {})));
        api.Expected.Enqueue(p=>{interrupted.Cancel(); return Speech("那就改天。");});
        int turns=restarted.History.Count;
        try { await restarted.SendTurnAsync("下次和你讲另一个故事。",interrupted.Token,DateTime.UtcNow,null); throw new Exception("Cancelled mark was saved"); }
        catch (OperationCanceledException) {}
        Check(restarted.History.Count==turns,"A failed send cannot leave an orphan mark");
        interrupted.Dispose();
        // No new words and no user review: a year passing is not a decision to change these strengths.
        Check(restarted.GetDiaryWorld(who).Pages.Select(x=>x.Strength).OrderBy(x=>x).SequenceEqual(new[]{37,84}),
            "The original importance is intact after recall and silence");
        api.Next(Calls(Call("retry-find","search_diary",new{query="冬日约定"})));
        api.Next(Calls(Call("retry-history","search_chat_history",new{query="到时候我再说",role="user"})));
        api.Next(Calls(Call("retry-open","open_diary",new{id=snow.Id})));
        api.Next(Message(new{role="assistant",content="",reasoning_content="INTERNAL-EMPTY-FINAL"}));
        api.Expected.Enqueue(p=>{
            string wire=Json.Serialize(p);
            var messages=Messages(p);
            Check(!p.ContainsKey("tools") && !p.ContainsKey("response_format") &&
                messages.All(m=>!Equals(m["role"],"tool") && !m.ContainsKey("tool_calls")) &&
                ((string)messages.Last()["content"]).Contains(promise) && !wire.Contains("INTERNAL-EMPTY-FINAL") &&
                !wire.Contains("找到相关聊天原话，已返回摘录"),"The recovery asks once for normal speech with actual material and no protocol receipts");
            return Speech("你说的是：「"+promise+"」");
        });
        var recovered=await restarted.SendTurnAsync("我当时的那句话完整怎么说的？",None,DateTime.UtcNow,null);
        Check(recovered.Content=="你说的是：「"+promise+"」" && recovered.DiaryPageIds.Contains(snow.Id) &&
            restarted.History.Last().Content==recovered.Content,"The real answer and its read permissions survive the blank native final");
        int before=restarted.History.Count;
        api.Next(Calls(Call("fail-read","search_chat_history",new{query="到时候我再说"})));
        api.Next(Speech(""));
        api.Next(Speech(""));
        try { await restarted.SendTurnAsync("还有刚才那段的原话吗？",None,DateTime.UtcNow,null);
            throw new Exception("An empty second chance must not become a conversation"); }
        catch (InvalidDataException) {}
        Check(restarted.History.Count==before,"Failure of the final no-tools request does not turn a machine receipt into a saved answer");
    }

    private static async Task GradedNotebookFromChat(string dir,ChatApi api)
    {
        var pet=new CompanionService("我爱在窗边读书。",dir);
        pet.SaveProfile(null,"回环","http://127.0.0.1:8133","diary-test","",true);
        new DesktopPreferences{ModelBond=false,ModelProfile=false,AllowPublicBrowsing=false,
            SearchGrade=UsageGrade.Off,ImageGrade=UsageGrade.Off}.Save(dir);
        var path=Path.Combine(dir,"companion.json");
        var state=CompanionService.ReadState(path);
        var owner=state.Character(pet.ActivePersona.Id);
        var clock=DateTime.UtcNow;
        foreach (int score in new[]{49,50,70,71,75,80,85,99}) {
            owner.Memories.Add(new MemoryNode{Id="old"+score,Kind=MemoryKind.Shared,Source="旧手记",
                Text="旧星正文"+score,UpdatedUtc=clock,NotebookScore=score,NotebookScoreReason="这件事对我有特别的意思。"});
        }
        var low=owner.Memories.First(n=>n.NotebookScore==49);
        low.NotebookTitle="褪色的梧桐邮票"; low.Evidence=new[]{"那时候我还留着褪色的邮票。"};
        owner.Memories.Remove(low); owner.NotebookArchive=new List<MemoryNode>{low};
        var chosen=pet.BringCloseDiaryPages(owner);
        owner.CompletedRounds++;
        var next=pet.BringCloseDiaryPages(owner);
        Check(chosen.Count==5 && next.Count==5 &&
            chosen.Concat(next).Select(p=>p.Strength).Distinct().OrderBy(s=>s).SequenceEqual(new[]{71,75,80,85,99}),
            "All five inner notebook cues fit in the short directory");
        owner.CompletedRounds--;
        File.WriteAllText(path,Json.Serialize(state));
        api.Expected.Enqueue(p=>{
            var system=Notes(p);
            Check(chosen.All(n=>system.Contains(n.Text)) && new[]{49,50,70}.All(s=>!system.Contains("旧星正文"+s)),
                "Captured normal send carries every affordable inner note.");
            return Calls(Call("bright-open","open_diary",new{id=chosen[0].Id}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains(chosen[0].Text),"An id in the actual prompt can be opened directly.");
            return Calls(Call("inner-page","list_inner_diary",new{page=1}));
        });
        api.Expected.Enqueue(p=>{
            string result=(string)Messages(p).Last()["content"];
            Check(chosen.All(n=>result.Contains(n.Id)) && !result.Contains(low.Id),"Paged inner directory uses the same threshold as the actual prompt.");
            return Calls(Call("old-find","search_diary",new{query="褪色的梧桐邮票"}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains("note:old49"),"Dark archived notebook can be found by the model.");
            return Calls(Call("old-open","open_diary",new{id="note:old49"}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains(low.Evidence[0]),"An old note opens its genuine saved excerpt.");
            return Speech("我想起了那张邮票。");
        });
        var answer=await pet.SendTurnAsync("还记得那张邮票吗？",None,DateTime.UtcNow,null);
        Check(answer.MemoryIds.Contains(low.Id) && chosen.All(p=>answer.MemoryIds.Contains(p.NotebookSource.Id)) &&
            (answer.DiaryPageIds==null || answer.DiaryPageIds.Count==0) && pet.GetDiaryLibrary(owner.Id).Pages.Single(p=>p.Id=="note:old49").Strength==49,
            "Read receipts refer to notebook records, persist on the actual answer and do not promote the dark star.");
        DesktopPreferences.Load(dir).SaveChoice(dir,p=>{ p.IncludeChatMemoryStars=false; p.IncludeChatWeather=false; });
        api.Expected.Enqueue(p=>{
            string context=Json.Serialize(Messages(p));
            string tools=Json.Serialize(p["tools"]);
            Check(!context.Contains("【我平时容易想起的几页日记】") && chosen.All(n=>!context.Contains(n.Text)) &&
                !context.Contains("【本次天气页】") && tools.Contains("list_inner_diary") && tools.Contains("read_local_weather"),
                "Disabled automatic sources omit fresh data and preserve on-demand tools");
            return Calls(Call("choose-stars","list_inner_diary",new{page=1}));
        });
        api.Expected.Enqueue(p=>{
            Check(((string)Messages(p).Last()["content"]).Contains(chosen[0].Id),"Opening the inner directory still works on demand");
            return Speech("我翻到那一页了。");
        });
        await pet.SendTurnAsync("想翻翻你的旧日记吗？",None,DateTime.UtcNow,null);
    }

    private static async Task DiaryRecoversMissingFeeling(string dir,ChatApi api)
    {
        var pet=new CompanionService("在朋友身边。",dir);
        pet.SaveProfile(null,"回环","http://127.0.0.1:8132","diary-test","",true);
        new DesktopPreferences{DiaryReviewFrequency="manual"}.Save(dir);
        string who=pet.ActivePersona.Id;
        const string words="我有一张印好的画了，前后改了三个晚上。";
        api.Next(Speech("想看。"));
        await pet.SendTurnAsync(words,None,DateTime.UtcNow,null);
        Check(pet.History.Last().MoodReview=="unconfirmed","The model sent a reply without a valid live mood receipt");
        string id=pet.History[0].DiaryMessageId;
        api.Expected.Enqueue(p=>{
            var content=(string)Messages(p).Last()["content"];
            var data=(Dictionary<string,object>)Json.DeserializeObject(content);
            var key=((object[])data["missing_feeling_sources"]).Single();
            Check(!content.Contains(id) && Equals(((object[])data["sources"]).Cast<Dictionary<string,object>>().Single()["id"],key),
                "The same diary call identifies a missing receipt through the original utterance's short ID");
            return Speech(Json.Serialize(new{pages=new object[0],links=new object[0],
                feeling=new{source=key,quote="前后改了三个晚上",first="心疼",strength="轻"}}));
        });
        Check(await pet.ProcessDiaryAsync(false,None)==0 && pet.History.Last().MoodReview=="recorded" &&
            CompanionService.ReadState(Path.Combine(dir,"companion.json")).Character(who).Feeling.First=="心疼",
            "A grounded later reaction commits once alongside the diary, including when the writer leaves every page unchanged: "+pet.MemoryLearningStatus);
        Check(ModelUsageLedger.Read(dir,BeijingTime.Today,null).Any(r=>r.Activity=="写新日记" && r.Step=="首次整理"),
            "Diary writing has its own entry even when the model saved no new star");
    }

    private static async Task LocalObservation(string dir,ChatApi api)
    {
        var pet=new CompanionService("同桌",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"WEATHER-FIXTURE",true);
        new DesktopPreferences{MuteWeatherLetters=true}.Save(dir);
        DateTime now=DateTime.UtcNow;
        var reading=new WeatherReading {Place=WeatherLocation.Approximate("西湖区","manual",30.2,120.1),SavedUtc=now.ToString("o"),
            Observation=new WeatherResponse {timezone="Asia/Shanghai",current=new WeatherNow {
                time=BeijingTime.FromUtc(now).ToString("yyyy-MM-dd'T'HH:mm"),temperature_2m=11.5,weather_code=61}}};
        LocalWeather.Store(dir,reading);
        api.Expected.Enqueue(p=>{
            var system=Notes(p);
            Check(system.Contains("西湖区") && system.Contains("11.5℃") && system.Contains("小雨") && !system.Contains("120.1"),
                "Normal chat sees the current place, dated observation and no coordinates with proactive weather off");
            return Calls(Call("weather","read_local_weather",new{}));
        });
        api.Expected.Enqueue(p=>{
            string receipt=(string)Messages(p).Last()["content"];
            Check(receipt.Contains("西湖区") && receipt.Contains("小雨") && receipt.Contains("北京时间"),"The actual tool result is returned to the conversation");
            return Speech("西湖区这会儿在下小雨。");
        });
        var answer=await pet.SendTurnAsync("我这里天气怎么样？",None,now,null);
        Check(answer.Content.Contains("小雨") && api.Expected.Count==0,"Weather tool round trip completed");
        var permission=new DevicePermissions(dir);
        permission.Set(DeviceFeature.Location,true);
        reading.Place=WeatherLocation.Approximate("核验城市","ip",30.2,120.1);
        LocalWeather.Store(dir,reading);
        int saved=pet.History.Count;
        api.Expected.Enqueue(p=>{
            Check(Notes(p).Contains("核验城市"),"Authorized network city was offered to the chat model");
            permission.Set(DeviceFeature.Location,false);
            return Speech("核验城市在下雨。");
        });
        bool cancelled=false;
        try { await pet.SendTurnAsync("纸伞要带吗？",None,now.AddMinutes(1),null); }
        catch (OperationCanceledException) { cancelled=true; }
        Check(cancelled && pet.History.Count==saved,"Revoking device location while the model thinks cancels the response before it is stored");

        string letterDir=Path.Combine(dir,"proactive");
        var pen=new CompanionService("同桌",letterDir);
        pen.StopMemoryLearning();
        pen.SaveProfile(null,"本机","http://127.0.0.1:8450","fixture","",true);
        var prefs=new DesktopPreferences {MuteWeatherLetters=true,ModelProfile=false,ModelBond=false};
        prefs.Save(letterDir);
        var letterPermission=new DevicePermissions(letterDir);
        letterPermission.Set(DeviceFeature.Location,true);
        LocalWeather.Store(letterDir,reading);
        using (var reader=new ZhihuReadingService(pen)) {
            api.Expected.Enqueue(p=>{
                Check(!Json.Serialize(p["tools"]).Contains("read_local_weather") && !Json.Serialize(Messages(p)).Contains("核验城市"),
                    "Muting weather excludes both the actual weather and tool from a spontaneous opportunity");
                return Speech(Json.Serialize(new {choice="continue",text="有一点想和你说话。"}));
            });
            var muted=await reader.PrepareOpportunityAsync(LetterOpening.Either,null,None,r=>{});
            Check(muted!=null,"A muted source still allows an unrelated letter");
        }
        letterDir=Path.Combine(dir,"proactive-allowed");
        pen=new CompanionService("同桌",letterDir);
        pen.StopMemoryLearning();
        pen.SaveProfile(null,"本机","http://127.0.0.1:8450","fixture","",true);
        prefs.MuteWeatherLetters=false; prefs.Save(letterDir);
        letterPermission=new DevicePermissions(letterDir);
        letterPermission.Set(DeviceFeature.Location,true);
        LocalWeather.Store(letterDir,reading);
        using (var reader=new ZhihuReadingService(pen)) {
            api.Expected.Enqueue(p=>{
                Check(Json.Serialize(p["tools"]).Contains("read_local_weather") && Json.Serialize(Messages(p)).Contains("核验城市"),
                    "An enabled letter receives the authorized cache and the weather tool");
                return Speech(Json.Serialize(new {choice="continue",text="窗边似乎听得清雨声。"}));
            });
            var draft=await reader.PrepareOpportunityAsync(LetterOpening.Either,null,None,r=>{});
            Check(draft!=null,"Expected a weather-informed draft");
            letterPermission.Set(DeviceFeature.Location,false);
            Check(!reader.MarkShown(draft) && pen.CountUnreadLetters(false)==0,"Revocation after a letter was drafted prevents its delivery");
        }
    }

    public static void Main()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Deskpet-chat-tools-"+Guid.NewGuid().ToString("N"));
        var field=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
        var original=field.GetValue(null);
        try { using(var api=new ChatApi()) using(var http=new HttpClient(api)) using(var index=new PublicIndex()) using(var web=new HttpClient(index)) {
            field.SetValue(null,http); Run(dir,api,index,web).GetAwaiter().GetResult();
            Browse(Path.Combine(dir,"public-browser"),api).GetAwaiter().GetResult();
            SearchOriginals(Path.Combine(dir,"originals"),api).GetAwaiter().GetResult();
            ReadCompactedTopic(Path.Combine(dir,"topic-originals"),api).GetAwaiter().GetResult();
            ReadOldPost(Path.Combine(dir,"read-archive"),api).GetAwaiter().GetResult();
            LetterFromReadPost(Path.Combine(dir,"letter-aside"),api,false).GetAwaiter().GetResult();
            LetterFromReadPost(Path.Combine(dir,"letter-link"),api,true).GetAwaiter().GetResult();
            LetterFromReadPost(Path.Combine(dir,"letter-correct"),api,false,true).GetAwaiter().GetResult();
            foreach (var basis in new[]{"unanswered","dialogue","foreign","declared_unanswered"})
                WaitingAfterReading(Path.Combine(dir,"wait-"+basis),api,basis).GetAwaiter().GetResult();
            LetterFromBrowser(Path.Combine(dir,"letter-photo"),api,null).GetAwaiter().GetResult();
            LetterFromBrowser(Path.Combine(dir,"letter-revoked"),api,"permission").GetAwaiter().GetResult();
            LetterFromBrowser(Path.Combine(dir,"letter-interrupted"),api,"chat").GetAwaiter().GetResult();
            FitToolResults(Path.Combine(dir,"tool-window"),api).GetAwaiter().GetResult();
            DiaryFromChat(Path.Combine(dir,"diary"),api).GetAwaiter().GetResult();
            GradedNotebookFromChat(Path.Combine(dir,"graded-notebook"),api).GetAwaiter().GetResult();
            DiaryRecoversMissingFeeling(Path.Combine(dir,"diary-feeling"),api).GetAwaiter().GetResult();
            LocalObservation(Path.Combine(dir,"local-weather"),api).GetAwaiter().GetResult();
            Console.WriteLine("Normal chat tool protocol, source/receipt persistence, scope revocation, retries, fallback and quick mode passed.");
        }} catch (Exception ex) {
            Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            Environment.ExitCode=1;
        } finally { field.SetValue(null,original); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
