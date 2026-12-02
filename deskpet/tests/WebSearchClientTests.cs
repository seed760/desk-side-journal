using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class WebSearchClientTests
{
    private static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private sealed class Service : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = new List<Uri>();
        internal HttpStatusCode Code = HttpStatusCode.OK;
        internal string Body;
        internal bool Blocked;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.Method == HttpMethod.Get && request.Content == null &&
                !request.Headers.Contains("Authorization") && !request.Headers.Contains("Cookie"), "Public index receives no account credentials");
            Requests.Add(request.RequestUri);
            if (Blocked) await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(Code){Content=new StringContent(Body ?? "",Encoding.UTF8,"application/json")};
        }
    }
    private static async Task Expect<T>(Func<Task> action,string reason) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new Exception(reason);
    }
    private static object Picture(string title,string source,string image,string mime)
    {
        return new { title=title,index=1,imageinfo=new[]{new {descriptionurl=source,thumburl=image,mime=mime,
            extmetadata=new {Artist=new {value="<a>NASA</a>"},LicenseShortName=new {value="Public domain"}}}}};
    }
    private static async Task Run(string root)
    {
        var token = CancellationToken.None;
        var mock = new Service();
        using (var http = new HttpClient(mock)) {
            var search = new WebSearchClient(null,http);
            const string source = "https://www.esa.int/Space/Exploration";
            mock.Body = Json.Serialize(new[] {
                new {URL=source,Title="Webb &amp; ESA",Snippet="<em>Actual</em> source", Description="unused"},
                new {URL=source,Title="重复",Snippet="重复",Description=""},
                new {URL="file:///C:/x",Title="wrong",Snippet="",Description=""}
            });
            var links = await search.SearchAsync("天文 & NASA",false,token);
            Check(links.Count==1 && links[0].Url==source && links[0].Title=="Webb & ESA" && links[0].Snippet=="Actual source","Use and deduplicate provided public links/snippets only");
            Check(mock.Requests.Single().Host=="wiby.me" && mock.Requests[0].Query=="?q="+Uri.EscapeDataString("天文 & NASA"), "Only one short, encoded Wiby query");
            await Expect<ArgumentException>(()=>search.SearchAsync(new string('a',181),false,token),"Reject long queries before transport");
            await Expect<ArgumentException>(()=>search.SearchAsync("天气\n你说过",false,token),"Reject multiline transcripts");
            mock.Body="[]";
            Check((await search.SearchAsync("不曾记录",false,token)).Count==0, "Valid empty result");
            mock.Body="<html>challenge</html>";
            await Expect<InvalidDataException>(()=>search.SearchAsync("天文",false,token),"HTML from an unavailable service is not an empty response");
            mock.Body=new string('a',1024*1024+1);
            await Expect<InvalidDataException>(()=>search.SearchAsync("天文",false,token),"Enforce payload bound");
            mock.Code=(HttpStatusCode)429;
            await Expect<IOException>(()=>search.SearchAsync("天文",false,token),"Quota is a failed request");
            mock.Code=HttpStatusCode.OK;
            const string file = "https://commons.wikimedia.org/wiki/File:Webb.jpg";
            const string preview = "https://thumb.wikimedia.org/wikipedia/commons/thumb/4/47/Webb.jpg/420px-Webb.jpg";
            mock.Body=Json.Serialize(new {query=new {pages=new[] {
                Picture("File:Fake.jpg",file,"https://other.org/track.jpg","image/jpeg"),
                Picture("File:Webb.jpg",file,preview,"image/jpeg"),
                Picture("File:Video.webm",file,preview,"video/webm"),
                Picture("File:Fake.jpg","https://other.org/File:fake.jpg",preview,"image/jpeg")
            }}});
            var images=await search.SearchAsync("James Webb",true,token);
            Check(images.Count==1 && images[0].Title=="Webb.jpg" && images[0].Url==file && images[0].ImageUrl==preview &&
                images[0].ImageCredit=="NASA · Public domain" && mock.Requests.Last().Host=="commons.wikimedia.org",
                "Carry authentic Wikimedia photo, source, author and license; skip other hosts and media types");
            mock.Body="{\"batchcomplete\":true}";
            Check((await search.SearchAsync("空",true,token)).Count==0,"Commons omits query when nothing matched");
            mock.Body="{\"error\":{\"code\":\"ratelimited\"}}";
            await Expect<IOException>(()=>search.SearchAsync("空",true,token),"Commons API error is not no-match");
            mock.Blocked=true;
            using (var cancel=new CancellationTokenSource()) {
                var pending=search.SearchAsync("天文",true,cancel.Token); cancel.Cancel();
                await Expect<OperationCanceledException>(()=>pending,"Cancellation propagates through the public index");
            }
            mock.Blocked=false;
            Uri target=null; string officialReply="{\"Code\":0,\"Data\":{\"Items\":[]}}";
            var client=new ZhihuOfficialClient((uri,secret,cancel)=>{
                Check(secret=="fake-test-secret" && uri.Host=="developer.zhihu.com","Authorization stays with the official host");
                target=uri; return Task.FromResult(officialReply);
            });
            var account=new ZhihuAccountService(root,client);
            await account.ConnectAsync("fake-test-secret",token);
            var linked=new WebSearchClient(account,http);
            const string query="JWST & images";
            int publicRequests=mock.Requests.Count;
            officialReply=Json.Serialize(new {Code=0,Data=new {Items=new[]{
                new {Title="ESA",Url=source,ContentText="A real <em>planet</em> observation"},
                new {Title="invalid",Url="http://127.0.0.1/test",ContentText="no"}
            }}});
            var global=await linked.SearchAsync(query,false,token);
            Check(target.PathAndQuery=="/api/v1/content/global_search?Query="+Uri.EscapeDataString(query)+"&Count=6" &&
                global.Count==1 && global[0].Url==source && global[0].Snippet=="A real planet observation","Use documented API and accept external sites");
            officialReply="{\"Code\":30002}";
            await Expect<ZhihuQuotaException>(()=>linked.SearchAsync(query,false,token),"Surface quota errors");
            officialReply="{\"Code\":403}";
            await Expect<ZhihuAuthorizationException>(()=>linked.SearchAsync(query,false,token),"Surface entitlement failure");
            Check(mock.Requests.Count==publicRequests && account.IsConnected,"A failed global query does not switch providers or disconnect a usable account");
        }
    }
    internal static int Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"deskpet-public-search-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { Run(root).GetAwaiter().GetResult(); Console.WriteLine("Public search passed: authenticated global search, Wiby, Wikimedia, source provenance, errors and cancellation."); return 0; }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { Directory.Delete(root,true); }
    }
}
