using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal static class ZhihuWebsiteTests
    {
        private const string Self="https://www.zhihu.com/people/fixture";
        private const string Post="https://zhuanlan.zhihu.com/p/42";
        private sealed class AvatarModel : HttpMessageHandler
        {
            internal int Calls;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                var json=new JavaScriptSerializer();
                var raw=await request.Content.ReadAsStringAsync();
                var payload=json.Deserialize<Dictionary<string,object>>(raw);
                Check(json.Serialize(payload["tools"]).Contains("browse_zhihu_site"),"The authorized website function reached the model");
                object message;
                if (++Calls==1) {
                    Check(raw.Contains("知道我知乎的头像是谁吗"),"Original avatar question reaches model");
                    message=new {role="assistant",content=(string)null,tool_calls=new[]{new{id="avatar-test",type="function",
                        function=new{name="browse_zhihu_site",arguments="{\"action\":\"avatar\"}"}}}};
                } else {
                    var messages=(System.Collections.IList)payload["messages"];
                    Check(((Dictionary<string,object>)messages[messages.Count-2])["role"].Equals("tool") &&
                        raw.Contains("data:image/") && raw.Contains("本人知乎页面返回的头像"),"Actual avatar pixels accompany the tool receipt for model vision");
                    message=new{role="assistant",content="这张头像是红色的。"};
                }
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json.Serialize(new{choices=new[]{new{message=message}}}),Encoding.UTF8,"application/json")};
            }
        }

        private static async Task TestChat(string dir,WebsitePage page)
        {
            var svc=new CompanionService("虚构人设",dir);
            svc.Zhihu.WebsiteRead=(d,o,u,p,a,t)=>Task.FromResult(u=="identity"?new WebsitePage{Owner=Self}:page);
            await svc.Zhihu.SetWebsiteBrowsingAsync(true,CancellationToken.None);
            svc.SaveProfile(null,"网页头像夹具","http://127.0.0.1:37022","model","",true);
            svc.SetEmotionalContinuity(svc.ActivePersona.Id,false);svc.StopMemoryLearning();
            var field=typeof(CompanionService).GetField("Client",BindingFlags.NonPublic|BindingFlags.Static);
            object original=field.GetValue(null);
            using(var handler=new AvatarModel())using(var client=new HttpClient(handler)){
                field.SetValue(null,client);
                try {
                    var answer=await svc.SendTurnAsync("现在你能直接看我主页内容吗 比如 你知道我知乎的头像是谁吗",CancellationToken.None,DateTime.UtcNow,null);
                    Check(handler.Calls==2 && answer.Content.Contains("红色") && answer.PictureId==null && answer.ProfilePermissions.Contains(svc.Zhihu.WebsitePermission),
                        "Chat reads the verified avatar and keeps only the private text result in the transcript");
                    Check(!File.ReadAllText(Path.Combine(dir,"companion.json")).Contains("data:image/"),"Tool screenshot is never serialized into ordinary history");
                    await svc.Zhihu.SetWebsiteBrowsingAsync(false,CancellationToken.None);
                    Check(!svc.Transcript.Any(m=>m.Content.Contains("红色")),"Captured result disappears after revocation");
                } finally { field.SetValue(null,original); }
            }
            svc.Zhihu.StopFavoritesSync();
        }
        private static void Check(bool ok,string why) {if (!ok) throw new Exception(why);}
        private static async Task TestAccount(string dir)
        {
            var token=CancellationToken.None;
            var svc=new CompanionService("虚构人设",dir);
            var account=svc.Zhihu;
            var modelArgs=new Dictionary<string,object>{{"action","read"},{"url","self"}};
            int count=0; string who=Self;
            account.WebsiteRead=(d,o,u,p,a,t)=>{count++;return Task.FromResult(new WebsitePage{Owner=who,Url=Self,Title="本人的主页",Text="一个可查证的句子"});};
            Check(!account.IsConnected && !account.WebsiteBrowsingEnabled,"Website mode defaults off without a developer account");
            await svc.RunWebsiteToolAsync(modelArgs,account.Revision,token);
            Check(count==0,"Disabled mode does not access the site");
            await account.SetWebsiteBrowsingAsync(true,token);
            var result=await svc.RunWebsiteToolAsync(modelArgs,account.Revision,token);
            string grant=account.WebsitePermission;
            Check(result.Receipt.Content.Contains("一个可查证的句子") && result.Receipt.ProfilePermissions.Single()==grant &&
                svc.CanUseProfileEntry(result.Receipt,null) && account.WebsiteOwner==Self,"Browser-only grant authorizes a real read without an Access Secret");
            var reloaded=new CompanionService("虚构",dir);
            reloaded.Zhihu.WebsiteRead=account.WebsiteRead;
            Check(reloaded.Zhihu.WebsiteOwner==Self && reloaded.Zhihu.WebsiteBrowsingEnabled && !reloaded.CanUseProfileEntry(result.Receipt,null),
                "After restart saved browser identity is verified before using private history");
            await reloaded.Zhihu.VerifyWebsiteOwnerAsync(reloaded.Zhihu.Revision,token);
            Check(reloaded.CanUseProfileEntry(result.Receipt,null),"Same verified owner regains history");
            reloaded.Zhihu.ObserveWebsiteNavigation("https://www.zhihu.com/logout");
            Check(!reloaded.CanUseProfileEntry(result.Receipt,null),"Visible logout immediately suspends the grant");
            who="https://www.zhihu.com/people/different";
            var wrong=await svc.RunWebsiteToolAsync(modelArgs,account.Revision,token);
            Check(!wrong.Receipt.Content.Contains("一个可查证的句子") && !svc.CanUseProfileEntry(result.Receipt,null),"Account switch does not disclose the page or old history");
            var started=new TaskCompletionSource<bool>();
            var delayed=new TaskCompletionSource<WebsitePage>();
            account.WebsiteRead=(d,o,u,p,a,t)=>{started.SetResult(true);return delayed.Task;};
            var pending=svc.RunWebsiteToolAsync(modelArgs,account.Revision,token);
            await started.Task;
            await account.SetWebsiteBrowsingAsync(false,token);
            delayed.SetResult(new WebsitePage{Owner=Self,Url=Self,Text="stale"});
            try {await pending;throw new Exception("Old website request survived revocation");} catch(OperationCanceledException){}
            Check(!account.WebsiteBrowsingEnabled && !svc.CanUseProfileEntry(result.Receipt,null),"Revoked history remains hidden");
            account.StopFavoritesSync();reloaded.Zhihu.StopFavoritesSync();
        }

        private static async Task TestBrowser(string dir)
        {
            string owner=Self;
            var visits=new List<string>();
            Action<CoreWebView2> ready=core=>{
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(s,e)=>{
                    string addr=e.Request.Uri;
                    if(e.ResourceContext==CoreWebView2WebResourceContext.Document)visits.Add(addr);
                    if(addr=="https://www.zhihu.com/people/me") {
                        e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(),302,"Found","Location: "+owner);return;
                    }
                    string html="<!doctype html><html><meta charset=utf-8><title>知乎夹具</title><main>";
                    if(addr==owner) html+="<div class=ProfileHeader><a href='"+owner+"/edit'>编辑个人资料</a><span>本人昵称</span><div class='UserAvatarEditor ProfileHeader-avatar'>"+
                        "<img class='Avatar Avatar--large UserAvatar-inner' width=64 height=64 src=\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='64' height='64'%3E%3Crect width='64' height='64' fill='red'/%3E%3C/svg%3E\"></div></div>"+
                        "<a href='"+Post+"'>实际可见原帖</a><a href='https://example.org'>外站内容</a><div hidden>看不见的内容</div>";
                    else html+="<article>"+new string('甲',3300)+"第二段里真实文字</article>";
                    e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html+"</main></html>")),200,"OK","Content-Type: text/html; charset=utf-8");
                };
            };
            var page=await ZhihuWebsite.ReadOnDesktop(dir,Self,"self",1,true,CancellationToken.None,ready);
            Check(page.Owner==Self && page.Avatar!=null && page.Text.Contains("本人昵称") && !page.Text.Contains("看不见的内容") &&
                page.Links.Any(l=>l.Url==Post) && !page.Links.Any(l=>l.Url=="https://example.org/"),"Actual own avatar, rendered profile and same-site links");
            using(var stream=new MemoryStream(page.Avatar.Bytes)){
                var bmp=new PngBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                var normalized=new FormatConvertedBitmap(bmp,PixelFormats.Bgra32,null,0);
                byte[] pixel=new byte[4];
                normalized.CopyPixels(new Int32Rect(bmp.PixelWidth/2,bmp.PixelHeight/2,1,1),pixel,4,0);
                Check(bmp.PixelWidth==64 && pixel[2]>230 && pixel[1]<32 && pixel[0]<32,"Preview pixels belong to the red avatar itself");
            }
            await TestChat(Path.Combine(dir,"vision"),page);
            var next=await ZhihuWebsite.ReadOnDesktop(dir,Self,Post,2,false,CancellationToken.None,ready);
            Check(next.Url==Post && next.Text.Contains("第二段里真实文字"),"Read returned station link and page text continuation");
            int prior=visits.Count;
            owner="https://www.zhihu.com/people/switched";
            try { await ZhihuWebsite.ReadOnDesktop(dir,Self,Post,1,false,CancellationToken.None,ready); throw new Exception("Switched owner read page"); }
            catch(InvalidOperationException){}
            Check(!visits.Skip(prior).Contains(Post),"Browser detects wrong account before opening the requested page");
            Check(!ZhihuWebsite.AllowedPage("https://www.zhihu.com/api/v4/me") && !ZhihuWebsite.AllowedPage("https://www.zhihu.com/logout") &&
                !ZhihuWebsite.AllowedPage("https://not-zhihu.com/topic") && ZhihuWebsite.AllowedPage("https://www.zhihu.com/roundtable/example"),
                "General site browsing includes visible pages outside fixed profile sections");
        }

        [STAThread]
        internal static int Main()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            string dir=Path.Combine(Path.GetTempPath(),"ZhihuWebsiteFixture-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try{
                Task.Run(()=>TestAccount(dir)).GetAwaiter().GetResult();
                var task=app.Dispatcher.InvokeAsync(()=>TestBrowser(dir)).Task.Unwrap();
                var timer=Stopwatch.StartNew();
                while(!task.IsCompleted && timer.Elapsed.TotalSeconds<70) {
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));Thread.Sleep(10);
                }
                Check(task.IsCompleted,"Website WebView2 test timed out");task.GetAwaiter().GetResult();
                Console.WriteLine("Website browser passed: browser-only opt-in, real avatar pixels, bound account, source navigation, pagination, logout and revocation.");return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{app.Shutdown();for(int i=0;i<6;i++){try{Directory.Delete(dir,true);break;}catch(IOException){Thread.Sleep(130);}catch(UnauthorizedAccessException){Thread.Sleep(130);}}}
        }
    }
}
