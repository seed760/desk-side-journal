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
                    string receipt=(string)((Dictionary<string,object>)messages[messages.Count-2])["content"];
                    Check(receipt.Contains("主页网址最后一段）：fixture") && receipt.Contains("本人页面显示昵称：本人昵称") && !receipt.Contains("实际可见原帖"),
                        "The avatar tool pairs pixels with this owner's nickname and public URL identifier, without unrelated feed items");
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
                    Check(handler.Calls==2 && answer.ZhihuRead==ZhihuReadOutcome.AvatarAccepted && answer.Content.Contains("红色") && answer.PictureId==null && answer.ProfilePermissions.Contains(svc.Zhihu.WebsitePermission),
                        "Chat reads the verified avatar and keeps only the private text result in the transcript");
                    Check(!File.ReadAllText(Path.Combine(dir,"companion.json")).Contains("data:image/"),"Tool screenshot is never serialized into ordinary history");
                    await svc.Zhihu.SetWebsiteBrowsingAsync(false,CancellationToken.None);
                    Check(!svc.Transcript.Any(m=>m.Content.Contains("红色")),"Captured result disappears after revocation");
                } finally { field.SetValue(null,original); }
            }
            svc.Zhihu.StopFavoritesSync();
        }

        // This handler controls what the model requests. The desktop app must supply the right
        // permission, text and pixels, and derive the UI receipt independently of its reply.
        private sealed class ProfileTurn : HttpMessageHandler
        {
            internal string Question, Section;
            internal ZhihuReadOutcome Outcome;
            internal int Calls;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                var json=new JavaScriptSerializer();
                var payload=json.Deserialize<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
                var messages=((System.Collections.IList)payload["messages"]).Cast<Dictionary<string,object>>().ToList();
                var tools=json.Serialize(payload["tools"]);
                object answer;
                bool closed=Outcome==ZhihuReadOutcome.WebsiteOff;
                if (++Calls==1) {
                    Check(messages.Last()["content"].ToString().Contains(Question),"The user's exact question reaches the model");
                    Check(tools.Contains("read_zhihu_profile") && tools.Contains("\"avatar\"") && tools.Contains("\"identity\"") &&
                        tools.Contains("browse_zhihu_site")==(!closed),"The model sees the profile sections and only granted website functions");
                    answer=new{role="assistant",content=(string)null,tool_calls=new[]{new{id="profile",type="function",
                        function=new{name="read_zhihu_profile",arguments=json.Serialize(new{section=Section})}}}};
                } else {
                    string receipt=(string)messages.Single(m=>Equals(m["role"],"tool"))["content"];
                    bool pixels=messages.Any(m=>Equals(m["role"],"user") && !(m["content"] is string) &&
                        json.Serialize(m["content"]).Contains("data:image/"));
                    if (closed) {
                        Check(!pixels && receipt.Contains("完整浏览已登录的知乎网站") && !receipt.Contains("本人页面显示昵称："),"Closed grant: exact setting and no private data");
                    } else if (Outcome==ZhihuReadOutcome.Columns) {
                        Check(!pixels && receipt.Contains("栏目概览没有读取"),"Overview describes exactly what it did");
                    } else if (Outcome==ZhihuReadOutcome.SelfUnavailable) {
                        Check(!pixels && receipt.Contains("网页读取失败"),"Unverified account returns neither identity nor pixels");
                    } else {
                        Check(receipt.Contains("本人页面显示昵称：本人昵称") && receipt.Contains("主页网址最后一段）：fixture"),"Owner identity is preserved through this whole tool exchange");
                        if (Outcome==ZhihuReadOutcome.AvatarRefused && Calls==2) {
                            Check(pixels,"The rejected HTTP call actually contained avatar pixels");
                            return new HttpResponseMessage(HttpStatusCode.UnsupportedMediaType){Content=new StringContent("unsupported image input")};
                        }
                        Check(pixels==(Outcome==ZhihuReadOutcome.AvatarAccepted),"Only a successful visual answer receives pixels");
                        if (Outcome==ZhihuReadOutcome.AvatarRefused)
                            Check(Calls==3 && messages.Last()["content"].ToString().Contains("不要猜画面"),"Text-only retry discloses visual refusal");
                        if (Outcome==ZhihuReadOutcome.AvatarMissing)
                            Check(receipt.Contains("未显示可读取的本人头像"),"Missing crop reaches the model explicitly");
                    }
                    string reply=closed ? "先打开知乎设置。" : Outcome==ZhihuReadOutcome.AvatarRefused ?
                        "这次接口没有接收图片。\n[[next]]\n昵称是本人昵称，主页 ID 是 fixture。" : "这条翻完了。\n[[next]]\n这是第二条。";
                    answer=new{role="assistant",content=reply};
                }
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json.Serialize(new{choices=new[]{new{message=answer}}}),Encoding.UTF8,"application/json")};
            }
        }

        private static async Task TestProfileTurns(string dir,WebsitePage page)
        {
            var svc=new CompanionService("虚构人设",dir);
            var token=CancellationToken.None;
            svc.SaveProfile(null,"头像路径夹具","http://127.0.0.1:37022","model","",true);
            svc.SetEmotionalContinuity(svc.ActivePersona.Id,false);svc.StopMemoryLearning();
            var clientField=typeof(CompanionService).GetField("Client",BindingFlags.NonPublic|BindingFlags.Static);
            object original=clientField.GetValue(null);
            const string shortQuestion="我的头像呢 能看到吗", both="我知乎主页的头像和id看的到吗";
            var cases=new[]{
                new ProfileTurn{Question=shortQuestion,Section="avatar",Outcome=ZhihuReadOutcome.WebsiteOff},
                new ProfileTurn{Question=both,Section="avatar",Outcome=ZhihuReadOutcome.WebsiteOff},
                new ProfileTurn{Question=shortQuestion,Section="avatar",Outcome=ZhihuReadOutcome.AvatarAccepted},
                new ProfileTurn{Question=both,Section="avatar",Outcome=ZhihuReadOutcome.AvatarRefused},
                new ProfileTurn{Question="再查一次我的知乎主页 ID",Section="identity",Outcome=ZhihuReadOutcome.Identity},
                new ProfileTurn{Question="我的知乎主页概览呢",Section="overview",Outcome=ZhihuReadOutcome.Columns},
                new ProfileTurn{Question=both,Section="avatar",Outcome=ZhihuReadOutcome.AvatarMissing},
                new ProfileTurn{Question=shortQuestion,Section="avatar",Outcome=ZhihuReadOutcome.SelfUnavailable}
            };
            try {
                foreach (var current in cases) {
                    var outcome=current.Outcome;
                    bool closed=outcome==ZhihuReadOutcome.WebsiteOff;
                    var requests=new List<string>();
                    svc.Zhihu.WebsiteRead=(d,o,u,p,a,t)=>{
                        requests.Add(u+(a?":avatar":""));
                        if (u=="identity") return Task.FromResult(new WebsitePage{Owner=Self});
                        if (outcome==ZhihuReadOutcome.SelfUnavailable) throw new InvalidOperationException("网页读取失败。");
                        return Task.FromResult(new WebsitePage{Owner=Self,Url=Self,Title=page.Title,Text=page.Text,ProfileName=page.ProfileName,
                            WantedAvatar=a,Avatar=a && outcome!=ZhihuReadOutcome.AvatarMissing ? page.Avatar : null});
                    };
                    if (!closed && !svc.Zhihu.WebsiteBrowsingEnabled) await svc.Zhihu.SetWebsiteBrowsingAsync(true,token);
                    requests.Clear();
                    using(var client=new HttpClient(current)) {
                        clientField.SetValue(null,client);
                        var reply=await svc.SendTurnAsync(current.Question,token,DateTime.UtcNow,null);
                        Check(current.Calls==(outcome==ZhihuReadOutcome.AvatarRefused ? 3 : 2) && reply.ZhihuRead==outcome,
                            "Chat reports the observed stage: "+outcome);
                        if (closed) Check(requests.Count==0,"Both closed-permission questions perform zero website reads");
                        else if (outcome==ZhihuReadOutcome.Columns) Check(requests.All(u=>u=="identity"),"Overview never cropped an avatar");
                        else Check(requests.Where(u=>u!="identity").SequenceEqual(new[]{current.Section=="identity"?"self":"self:avatar"}),
                            "The profile alias opens the verified self page exactly once, even on an image HTTP rejection");
                        if (outcome==ZhihuReadOutcome.AvatarRefused || outcome==ZhihuReadOutcome.AvatarAccepted) {
                            var bubbles=svc.Transcript.Where(m=>m.Role=="assistant").Reverse().Take(2).ToList();
                            Check(bubbles.Count==2 && bubbles[0].ZhihuRead==outcome && !bubbles[1].ZhihuRead.HasValue,
                                "Only the final bubble shows the avatar delivery result");
                            if (outcome==ZhihuReadOutcome.AvatarRefused) Check(bubbles[0].Content.Contains("本人昵称") && bubbles[0].Content.Contains("fixture"),
                                "Verified nickname and public ID can still reach the user after the provider rejected pixels");
                        }
                        if (outcome==ZhihuReadOutcome.AvatarAccepted) {
                            var prefs=DesktopPreferences.Load(dir);
                            prefs.ModelProfile=false;prefs.Save(dir);
                            requests.Clear();
                            var quick=await svc.SendTurnAsync("现在呢",token,DateTime.UtcNow,null);
                            Check(quick.ProfileRequestKey==ZhihuChatRequest.ChooseProfileSection && quick.ZhihuRead==ZhihuReadOutcome.Columns &&
                                quick.Content.Contains("快速查询只读栏目") && current.Calls==2 && !requests.Contains("self:avatar"),
                                "Switching to quick profile mode after a website turn can answer a follow-up without treating website as a column");
                            prefs.ModelProfile=true;prefs.Save(dir);
                        }
                    }
                }
                await svc.Zhihu.SetWebsiteBrowsingAsync(false,token);
                Check(!svc.Transcript.Any(m=>m.ZhihuRead==ZhihuReadOutcome.AvatarAccepted || m.ZhihuRead==ZhihuReadOutcome.AvatarRefused ||
                    m.ZhihuRead==ZhihuReadOutcome.Identity || m.ZhihuRead==ZhihuReadOutcome.AvatarMissing || m.Content.Contains("本人昵称")),
                    "Revocation hides the verified details, every split private bubble and its receipt");
            } finally {clientField.SetValue(null,original);svc.Zhihu.StopFavoritesSync();}
        }
        private static void Check(bool ok,string why) {if (!ok) throw new Exception(why);}
        private static async Task TestAccount(string dir)
        {
            var token=CancellationToken.None;
            var svc=new CompanionService("虚构人设",dir);
            var account=svc.Zhihu;
            var modelArgs=new Dictionary<string,object>{{"action","read"},{"url","self"}};
            int count=0; string who=Self, lastTarget=null; bool lastAvatar=false;
            account.WebsiteRead=(d,o,u,p,a,t)=>{count++;lastTarget=u;lastAvatar=a;return Task.FromResult(
                new WebsitePage{Owner=who,Url=Self,Title="本人的主页",ProfileName="夹具昵称",Text="一个可查证的句子"});};
            Check(!account.IsConnected && !account.WebsiteBrowsingEnabled,"Website mode defaults off without a developer account");
            var blocked=await svc.RunWebsiteToolAsync(modelArgs,account.Revision,token);
            var overviewArgs=new Dictionary<string,object>{{"section","overview"}};
            var overview=await svc.RunProfileToolAsync(overviewArgs,account.Revision,token);
            Check(count==0 && blocked.Receipt.Content.Contains("完整浏览已登录的知乎网站") && overview.Content.Contains("完整浏览已登录的知乎网站"),
                "Disabled mode gives the actual website setting without accessing the site");
            await account.SetWebsiteBrowsingAsync(true,token);
            overview=await svc.RunProfileToolAsync(overviewArgs,account.Revision,token);
            Check(count==1 && overview.Content.Contains("browse_zhihu_site"),"A profile overview directs avatar questions to the granted site without implying it read pixels");
            var result=await svc.RunWebsiteToolAsync(modelArgs,account.Revision,token);
            string grant=account.WebsitePermission;
            Check(result.Receipt.Content.Contains("一个可查证的句子") && result.Receipt.ProfilePermissions.Single()==grant &&
                svc.CanUseProfileEntry(result.Receipt,null) && account.WebsiteOwner==Self,"Browser-only grant authorizes a real read without an Access Secret");
            var identity=await svc.RunWebsiteToolAsync(new Dictionary<string,object>{{"action","identity"},{"url",Post}},account.Revision,token);
            Check(lastTarget=="self" && !lastAvatar && identity.Image==null && identity.Receipt.ProfilePermissions.Single()==grant &&
                identity.Receipt.Content.Contains("主页网址最后一段）：fixture") && identity.Receipt.Content.Contains("本人页面显示昵称：夹具昵称") &&
                !identity.Receipt.Content.Contains("一个可查证的句子"),"Identity action reads only own public ID and nickname, regardless of supplied url");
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
            bool showName=true,showAvatar=true;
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
                    if(addr.TrimEnd('/')==owner || addr==owner+"?from=home") html+="<div class=ProfileHeader><a href='"+owner+"/edit'>编辑个人资料</a><span class='ProfileHeader-name' "+(showName ? "" : "hidden")+">本人昵称</span><div class='UserAvatarEditor ProfileHeader-avatar'>"+
                        "<img class='Avatar Avatar--large UserAvatar-inner' "+(showAvatar ? "" : "hidden")+" width=64 height=64 src=\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='64' height='64'%3E%3Crect width='64' height='64' fill='red'/%3E%3C/svg%3E\"></div></div>"+
                        "<a href='"+Post+"'>实际可见原帖</a><a href='https://example.org'>外站内容</a><div hidden>看不见的内容</div>";
                    else html+="<div class=ProfileHeader><span class=ProfileHeader-name>别人昵称</span></div><article><h1>墨痕</h1><p>这页的原文。</p><p>"+
                        new string('甲',3300)+"第二段里真实文字</p></article><aside>相关推荐文案</aside>";
                    e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html+"</main></html>")),200,"OK","Content-Type: text/html; charset=utf-8");
                };
            };
            var page=await ZhihuWebsite.ReadOnDesktop(dir,Self,"self",1,true,CancellationToken.None,ready);
            Check(page.Owner==Self && page.Avatar!=null && page.Text.Contains("本人昵称") && !page.Text.Contains("看不见的内容") &&
                page.Links.Any(l=>l.Url==Post) && !page.Links.Any(l=>l.Url=="https://example.org/"),"Actual own avatar, rendered profile and same-site links");
            Check(page.Describe(1).Contains("主页网址最后一段）：fixture") && page.Describe(1).Contains("本人页面显示昵称：本人昵称") &&
                !page.Describe(1).Contains("实际可见原帖"),"Avatar answer separates the owner's identity from articles and followees");
            using(var stream=new MemoryStream(page.Avatar.Bytes)){
                var bmp=new PngBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                var normalized=new FormatConvertedBitmap(bmp,PixelFormats.Bgra32,null,0);
                byte[] pixel=new byte[4];
                normalized.CopyPixels(new Int32Rect(bmp.PixelWidth/2,bmp.PixelHeight/2,1,1),pixel,4,0);
                Check(bmp.PixelWidth==64 && pixel[2]>230 && pixel[1]<32 && pixel[0]<32,"Preview pixels belong to the red avatar itself");
            }
            await TestChat(Path.Combine(dir,"vision"),page);
            await TestProfileTurns(Path.Combine(dir,"profile-turns"),page);
            showName=false;
            var unnamed=await ZhihuWebsite.ReadOnDesktop(dir,Self,Self+"?from=home",1,true,CancellationToken.None,ready);
            Check(unnamed.Avatar!=null && unnamed.Describe(1).Contains("本人页面显示昵称：本次未读到") && !unnamed.Describe(1).Contains("：本人昵称"),
                "A missing visible nickname is not inferred; own page with query parameters still supports the actual avatar");
            showName=true;showAvatar=false;
            var missingAvatar=await ZhihuWebsite.ReadOnDesktop(dir,Self,"self",1,true,CancellationToken.None,ready);
            Check(missingAvatar.Avatar==null && missingAvatar.Describe(1).Contains("未显示可读取的本人头像") &&
                missingAvatar.Describe(1).Contains("本人页面显示昵称：本人昵称"),"Avatar extraction failure still returns the verified identity without claiming to see pixels");
            var next=await ZhihuWebsite.ReadOnDesktop(dir,Self,Post,2,false,CancellationToken.None,ready);
            Check(next.Url==Post && next.Text.Contains("第二段里真实文字") && next.ProfileName==null && !next.Describe(2).Contains("本人主页公开 ID"),
                "Other pages can be paginated without reporting their names as the owner's identity");
            Check(next.Post!=null && next.Post.Url==Post && next.Post.Title=="墨痕" && next.Post.Summary.StartsWith("这页的原文。") &&
                !next.Post.Summary.Contains("相关推荐") && page.Post==null,
                "The same rendered page exposes a verified article excerpt to autonomous reading, keeping profiles and sidebars apart");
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
