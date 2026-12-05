using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class WebChatTests
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private const string Snippet = "光谱中可见独特的跃迁线。";
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }

    private static void Requests()
    {
        Func<string,WebChatRequest> parse = t => WebChatRequest.Parse(t,null);
        Check(parse("联网查 詹姆斯·韦布，看看有无返回值").Query=="詹姆斯·韦布","Separate diagnostic suffix");
        var comparison = parse("你能上网帮我查一下光谱，并告诉我红移和蓝移有什么区别？");
        Check(comparison.Query=="光谱" && comparison.Question.Contains("红移和蓝移"),"Keep the question about the evidence separate from the public query");
        Check(parse("继续搜久留美 看看有无返回值 能否调起搜索").Query=="久留美","New topic for a generic follow-up");
        Check(parse("发我一个有关光谱的链接可以吗").Query=="光谱" && parse("给我韦布的官网").Query=="韦布 官网","A requested new source");
        Check(parse("给我发一张关于大熊猫的照片").Images && parse("给我发一张关于大熊猫的照片").Query=="大熊猫","Image topic");
        var last=new List<ChatEntry>{new ChatEntry{Role="assistant",ZhihuSearchQuery="大熊猫"}};
        Check(WebChatRequest.Parse("有图吗？",last).Query=="大熊猫" && parse("发张它的照片").Query=="","An explicit image follow-up uses only the last known search term");
        Check(WebChatRequest.LinkSelection("能把刚才的来源链接发给我吗")==0 && WebChatRequest.LinkSelection("刚才第二条的链接呢")==2,"A specific link or all links");
        Check(parse("我刚点了那张图")==null && parse("网上有人跟我打了招呼")==null && parse("我朋友说，去搜索春分")==null &&
            parse("请不要再去联网搜春分")==null && parse("刚读完关于海洋的最新消息，挺有意思")==null,"No search on narration or refusal");
        Check(parse("联网搜我的待办").Query=="" && parse("查一下我的待办")==null && parse("帮我查一下明天的天气")==null && parse("请搜 sk-private-placeholder").Query=="" &&
            parse("我的项目有什么最新进展")==null,"Sensitive text is not sent");
        foreach (var t in new[]{"她是谁","这道题是什么","你觉得我叫什么","刚才说的那个人是谁",
            "照抄「月食如何形成」","查查我们刚才聊的话","我的心情是什么","https://example.org/a 是什么"})
            Check(!WebChatRequest.CanOfferLookup(t),"Do not offer to export personal/reported question: "+t);
        Check(WebChatRequest.RequestedByModel("[[web_search]]","光谱如何形成？").Query=="光谱如何形成？" &&
            WebChatRequest.RequestedByModel("[[web_search]]","你知道久留美是谁吗？").Query=="久留美是谁吗？" &&
            WebChatRequest.RequestedByModel("[[web_search]]","我想问你我的室友是谁？")==null &&
            WebChatRequest.RequestedByModel("[[image_search]]","大熊猫长什么样？").Query=="大熊猫" &&
            WebChatRequest.RequestedByModel("[[image_search]]","她长什么样？")==null &&
            WebChatRequest.RequestedByModel("[[web_search]]机密","光谱如何形成？")==null,"Model can select only a permitted operation");
    }

    private static void Evidence()
    {
        var rows = new List<ChatSource> {new ChatSource {Title="光谱资料",Excerpt=Snippet}};
        Func<int,string,string,string> reply = (i,q,a) => Json.Serialize(new { source=i, quote=q, answer=a });
        Check(CompanionService.CheckSearchSummary(reply(1,"跃迁线。","可以看谱线。"),rows).Contains("“跃迁线。”"),"Quoted evidence retained");
        var several=new List<ChatSource>{new ChatSource{Title="第一条",Excerpt="一段其他资料。"},rows[0]};
        string multi=Json.Serialize(new{source=new[]{1,2},answer="有谱线。",quote="独特的跃迁线"});
        Check(CompanionService.CheckSearchSummary(multi,several).Contains("《光谱资料》") &&
            CompanionService.CheckSearchSummary(multi.Replace("[1,2]","[2,9]"),several)==null,"Match the quoted row when a provider cites two numbers; invalid citations still fall back");
        foreach (string raw in new[]{null,"not JSON","{}",reply(0,"跃迁线。","越界"),reply(2,"跃迁线。","越界"),
            reply(1,"摘录里没有这句话。","编出的依据"),reply(1,"跃迁线。","我看了 https://example.org"),reply(1,"跃迁线。","")})
            Check(CompanionService.CheckSearchSummary(raw,rows)==null,"Malformed or unsupported summary should fall back");
    }

    private sealed class PublicIndex : HttpMessageHandler
    {
        internal readonly List<string> Queries = new List<string>();
        internal HttpStatusCode Status = HttpStatusCode.OK;
        internal string Body = Json.Serialize(new[] {
            new {URL="https://example.org/spectrum",Title="光谱一",Snippet=Snippet},
            new {URL="https://example.com/spectrum",Title="光谱二",Snippet="不同元素对应不同谱线。"}});
        internal bool Wait;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Check(request.RequestUri.Host=="wiby.me" && !request.Headers.Contains("Authorization"),"No credential is sent to the public index");
            Queries.Add(Uri.UnescapeDataString(request.RequestUri.Query.Substring(3)));
            if (Wait) await Task.Delay(Timeout.Infinite,token);
            return new HttpResponseMessage(Status) {Content=new StringContent(Body,Encoding.UTF8,"application/json")};
        }
    }

    private static async Task FromChat(string directory)
    {
        var pet = new CompanionService("独立测试人设",directory);
        var index = new PublicIndex();
        using (var http = new HttpClient(index)) {
            pet.WebSearch = new WebSearchClient(null,http);
            Func<string,Task<ChatEntry>> send = text => pet.SendTurnAsync(text,CancellationToken.None,DateTime.UtcNow,null);
            Check(!pet.CanSearchWithoutModel("联网查光谱"),"Autonomous search with no key cannot enter a quick lookup from the journal");
            try { await send("联网查光谱"); throw new Exception("Expected missing key"); }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("API Key") && index.Queries.Count==0 && pet.History.Count==0,
                "No credential means no autonomous request, local substitute or partial transcript"); }
            new DesktopPreferences { QuickChatLookup=true,ImageGrade=UsageGrade.Quick,AllowPublicBrowsing=false }.Save(directory);
            Check(pet.CanSearchWithoutModel("联网查光谱"),"Search works from UI with no model key");
            var hit = await send("联网查光谱，看看有无返回值");
            Check(index.Queries.Single()=="光谱" && hit.Sources.Count==2 && hit.Content.Contains(Snippet),"Normal Send uses actual data");
            var link = await send("刚才第二条的链接呢");
            Check(index.Queries.Count==1 && link.Sources.Single().Url=="https://example.com/spectrum","Follow-up link makes no network request");
            var retry = await send("再搜一次");
            Check(index.Queries.SequenceEqual(new[]{"光谱","光谱"}) && retry.Sources.Count==2,"Retry repeats only the public topic");
            var reopened = new CompanionService("独立测试人设",directory);
            Check(reopened.History.Last().Sources[1].Excerpt=="不同元素对应不同谱线。" && reopened.History.Last().WebQuery=="光谱","Search metadata survives restart");
            Check((await send("给我发一张你的照片")).Artwork!=null && index.Queries.Count==2,"Existing artwork can be sent offline");
            Check((await send("联网搜我的待办")).Sources==null && index.Queries.Count==2,"Local private keyword handling");
            index.Body="[]";
            Check((await send("联网查虚构光谱")).Content.Contains("没有找到"),"Empty result is displayed");
            index.Status=HttpStatusCode.ServiceUnavailable;
            var failure=await send("再搜一次");
            Check(failure.Sources==null && failure.Content.Contains("503") && !failure.Content.Contains("没有找到"),"Service failure is distinct from zero results");
            int count=pet.History.Count;
            index.Wait=true;
            using (var cancel=new CancellationTokenSource()) {
                var pending=pet.SendTurnAsync("联网搜光谱",cancel.Token,DateTime.UtcNow,null);
                cancel.Cancel();
                try { await pending; throw new Exception("Cancellation ignored"); } catch(OperationCanceledException) { }
                Check(pet.History.Count==count,"Cancelled requests do not create a half-turn");
            }
        }
    }

    // Read the local model's request and answer the same socket with one chat completion.
    private static string Completion(TcpListener server,string answer)
    {
        using (var peer = server.AcceptTcpClient())
        using (var stream = peer.GetStream()) {
            peer.ReceiveTimeout=5000;
            var headers=new StringBuilder();
            while (headers.Length<16000) {
                int b=stream.ReadByte();
                if (b<0) throw new EndOfStreamException();
                headers.Append((char)b);
                if (b=='\n' && headers.Length>=4 && headers.ToString(headers.Length-4,4)=="\r\n\r\n") break;
            }
            string head=headers.ToString();
            if (head.IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0) {
                var go=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(go,0,go.Length);
            }
            string size=head.Split('\n').First(s=>s.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
            var data=new byte[Int32.Parse(size.Substring(size.IndexOf(':')+1),CultureInfo.InvariantCulture)];
            for(int offset=0;offset<data.Length;) {
                int n=stream.Read(data,offset,data.Length-offset);
                if (n==0) throw new EndOfStreamException();
                offset+=n;
            }
            var body=Encoding.UTF8.GetBytes(Json.Serialize(new { choices=new[]{new{message=new{content=answer}}} }));
            var status=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+body.Length+"\r\n\r\n");
            stream.Write(status,0,status.Length); stream.Write(body,0,body.Length);
            return Encoding.UTF8.GetString(data);
        }
    }

    private static async Task LocalOnlySearch(string directory)
    {
        const string persona="不能随搜索词发送的虚构人设";
        var server=new TcpListener(IPAddress.Loopback,0); server.Start();
        try {
            var pet=new CompanionService(persona,directory);
            pet.SaveProfile(null,"local","http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port,"local","",true);
            new DesktopPreferences {ModelSearch=false,ModelProfile=false,ModelImages=false,AllowPublicBrowsing=false}.Save(directory);
            string path=Path.Combine(directory,"companion.json");
            var state=CompanionService.ReadState(path);
            state.Character(state.PersonaId).PauseEmotionalContinuity=true;
            state.LearningDay=BeijingTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); state.LearningAttempts=6;
            File.WriteAllText(path,Json.Serialize(state),Encoding.UTF8);
            var index=new PublicIndex();
            using(var http=new HttpClient(index)) {
                pet.WebSearch=new WebSearchClient(null,http);
                var model=Task.Run(()=>Completion(server,"不同元素的谱线不同。"));
                using (var timer=new CancellationTokenSource(TimeSpan.FromSeconds(12))) {
                    var result=await pet.SendTurnAsync("光谱如何形成？",timer.Token,DateTime.UtcNow,null);
                    Check(result.Sources==null && result.Content.Contains("谱线"),"Normal conversation still works with external lookups off");
                }
                string first=await model;
                var payload=(Dictionary<string,object>)Json.DeserializeObject(first);
                var names=((object[])payload["tools"]).Cast<Dictionary<string,object>>()
                    .Select(tool=>(string)((Dictionary<string,object>)tool["function"])["name"]).OrderBy(name=>name);
                Check(names.SequenceEqual(new[]{"mark_diary","open_diary","read_chat_context","read_local_weather","search_chat_history","search_diary"}) &&
                    !first.Contains("[[web_search]]") && index.Queries.Count==0,
                    "Disabling external lookup offers only local chat history and never executes the retired text protocol");
            }
        } finally { server.Stop(); }
    }

    [STAThread]
    public static void Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"ZhihuPet-WebChat-"+Guid.NewGuid().ToString("N"));
        try {
            Requests(); Evidence();
            FromChat(Path.Combine(root,"chat")).GetAwaiter().GetResult();
            LocalOnlySearch(Path.Combine(root,"model")).GetAwaiter().GetResult();
            Console.WriteLine("Web chat request routing, evidence, retry, source sharing, privacy, cancellation and local-only lookup passed.");
        } finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
