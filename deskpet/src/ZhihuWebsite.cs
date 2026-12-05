using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal sealed class WebsitePage
    {
        public string Owner { get; set; }
        public string Url { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public string ProfileName { get; set; }
        public bool More { get; set; }
        public List<ChatSource> Links { get; set; }
        public ZhihuPost Post { get; set; }
        internal bool WantedAvatar;
        internal ChatImageAttachment Avatar;
        internal bool IsOwnerProfile
        {
            get {
                Uri actual;
                return ZhihuProfileWeb.IsPerson(Owner) && Uri.TryCreate(Url,UriKind.Absolute,out actual) &&
                    actual.GetLeftPart(UriPartial.Path).TrimEnd('/')==Owner.TrimEnd('/');
            }
        }
        internal string Describe(int part,bool identityOnly=false)
        {
            string identity="";
            if (IsOwnerProfile) {
                var address=new Uri(Owner.TrimEnd('/'));
                identity="\n已核实本人主页："+Owner+"\n本人主页公开 ID（主页网址最后一段）："+
                    Uri.UnescapeDataString(address.Segments.Last())+"\n本人页面显示昵称："+(String.IsNullOrWhiteSpace(ProfileName) ? "本次未读到" : ProfileName);
            }
            if (WantedAvatar) return identity.TrimStart() + "\n" + (Avatar==null ? "网页未显示可读取的本人头像，无法根据图片判断。" :
                "桌宠已从本人主页取到头像图像。");
            if (identityOnly) return identity.TrimStart();
            string links=Links==null || Links.Count==0 ? "" :
                "\n本页可继续打开的站内链接：\n"+String.Join("\n",Links.Select(s=>s.Title+" "+s.Url));
            return Title+" "+Url+identity+"\n页面第"+part+"段：\n"+Text+
                (More ? "\n本页还有内容，可读取第"+(part+1)+"段。" : "")+links;
        }
    }

    internal static class ZhihuWebsite
    {
        internal static bool AllowedPage(string address)
        {
            Uri u;
            if (String.IsNullOrWhiteSpace(address) || address.Length>1500 || address.Contains("\\") ||
                !Uri.TryCreate(address,UriKind.Absolute,out u) || u.Scheme!="https" || !u.IsDefaultPort || u.UserInfo.Length!=0 ||
                !(u.Host=="www.zhihu.com" || u.Host=="zhihu.com" || u.Host=="zhuanlan.zhihu.com")) return false;
            string path=Uri.UnescapeDataString(u.AbsolutePath);
            if (Regex.IsMatch(path,@"/(?:api(?:[0-9]+)?|oauth\w*|signout|logout|signin|login|delete|remove|unbind|account\/security)(?:/|$)",RegexOptions.IgnoreCase)) return false;
            return !Regex.IsMatch(Uri.UnescapeDataString(u.Query),@"[?&](?:access_token|code|token|password|secret|authorization|redirect(?:_uri)?|return_to)=",RegexOptions.IgnoreCase);
        }

        internal static Task<WebsitePage> ReadAsync(string directory,string expected,string target,int part,bool avatar,CancellationToken token)
        {
            var app=Application.Current;
            if (app==null || app.Dispatcher.HasShutdownStarted) throw new InvalidOperationException("内置知乎网页不可用。");
            return app.Dispatcher.InvokeAsync(()=>ReadOnDesktop(directory,expected,target,part,avatar,token,null)).Task.Unwrap();
        }

        internal static Task<WebsitePage> ReadOnDesktop(string directory,string expected,string target,int part,bool avatar,
            CancellationToken token,Action<CoreWebView2> ready)
        {
            return ZhihuProfileWeb.WithSession(directory,token,ready,async (core,cancel)=>{
                var json=new JavaScriptSerializer();
                Func<Task<string>> verify=async ()=>{
                    await ZhihuProfileWeb.Navigate(core,"https://www.zhihu.com/people/me",cancel);
                    string id=await ZhihuProfileWeb.ResolveSelf(core,cancel);
                    if (expected!=null && id!=expected) throw new InvalidOperationException("内置知乎登录账号与授权账号不一致，请重新选择网页权限。");
                    return id;
                };
                string owner=await verify();
                if (target=="identity") return new WebsitePage{Owner=owner};
                string url=target=="self" ? owner : target=="home" ? ZhihuBrowserWindow.HomeUrl :
                    target=="hot" ? ZhihuBrowserWindow.HotUrl : target;
                if (!AllowedPage(url)) throw new InvalidOperationException("无法打开这个知乎页面。");
                if (core.Source.TrimEnd('/')!=url.TrimEnd('/')) await ZhihuProfileWeb.Navigate(core,url,cancel);
                if (!AllowedPage(core.Source)) throw new InvalidOperationException("网页跳转到登录或验证，请先在「一起看知乎」处理。");
                WebsitePage page=null;
                for (int i=0;i<8;i++) {
                    cancel.ThrowIfCancellationRequested();
                    string raw=await core.ExecuteScriptAsync(PageScript.Replace("PART_NUMBER",part.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    page=json.Deserialize<WebsitePage>(raw);
                    if (page!=null) {
                        page.Owner=owner;
                        if (!String.IsNullOrWhiteSpace(page.Text) && (!page.IsOwnerProfile || !String.IsNullOrEmpty(page.ProfileName))) break;
                    }
                    if (i==7) break;
                    await Task.Delay(280,cancel);
                }
                if (page==null || !AllowedPage(page.Url) || String.IsNullOrWhiteSpace(page.Text))
                    throw new InvalidOperationException("本段未显示可读正文。可以在「一起看知乎」查看该页是否加载完成。");
                if (!page.IsOwnerProfile) page.ProfileName=null;
                page.Links=(page.Links??new List<ChatSource>()).Where(s=>s!=null && AllowedPage(s.Url) && !String.IsNullOrWhiteSpace(s.Title)).ToList();
                page.WantedAvatar=avatar;
                if (avatar) {
                    if (!page.IsOwnerProfile) throw new InvalidOperationException("未能打开已授权账号本人的主页，未读取头像。");
                    for (int n=0;n<6 && page.Avatar==null;n++) {
                        cancel.ThrowIfCancellationRequested();
                        page.Avatar=await CaptureAvatar(core,json,owner,cancel);
                        if (page.Avatar==null && n<5) await Task.Delay(200,cancel);
                    }
                }
                if (await verify()!=owner) throw new InvalidOperationException("浏览途中知乎登录账号发生了变化，请重新授权。");
                return page;
            },AllowedPage);
        }

        // Use the rendered avatar itself. A foreign author's thumbnail, image URL, or alt text is not its pixels.
        private static async Task<ChatImageAttachment> CaptureAvatar(CoreWebView2 core,JavaScriptSerializer json,string owner,CancellationToken token)
        {
            string rect=await core.ExecuteScriptAsync(@"(()=>{if((location.origin+location.pathname).replace(/\/$/,'')!=="+json.Serialize(owner.TrimEnd('/'))+@")return null;
                const el=document.querySelector('.ProfileHeader-avatar img.UserAvatar-inner,.ProfileHeader .UserAvatar img,.ProfileHeader img.UserAvatar-inner,.ProfileHeader-avatar img,img.ProfileHeader-avatar')||document.querySelector('.ProfileHeader img.Avatar');
                if(!(el instanceof HTMLImageElement)||!el.complete||el.naturalWidth<8)return null;
                el.scrollIntoView({block:'center',behavior:'instant'});
                const b=el.getBoundingClientRect(), top=document.elementFromPoint(b.x+b.width/2,b.y+b.height/2);
                if(!top || top!==el && !el.contains(top) || b.width<8||b.height<8||b.width>512||b.height>512||b.left<0||b.top<0||b.right>innerWidth||b.bottom>innerHeight)return null;
                return {x:b.left+scrollX,y:b.top+scrollY,width:b.width,height:b.height,scale:1};})()");
            if (rect=="null" || String.IsNullOrWhiteSpace(rect)) return null;
            token.ThrowIfCancellationRequested();
            var capture=await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",
                "{\"format\":\"png\",\"captureBeyondViewport\":false,\"clip\":"+rect+"}");
            token.ThrowIfCancellationRequested();
            object raw;
            var fields=json.Deserialize<Dictionary<string,object>>(capture);
            if (fields==null || !fields.TryGetValue("data",out raw)) return null;
            string encoded=raw as string;
            if (String.IsNullOrWhiteSpace(encoded) || encoded.Length>1800000) return null;
            using (var image=new MemoryStream(Convert.FromBase64String(encoded)))
                return ChatImageAttachment.Load(image,"知乎本人头像.png",512*512);
        }

        private const string PageScript=@"(()=>{const part=PART_NUMBER,chunk=3000;
            if(part>1)window.scrollTo(0,Math.min(document.body.scrollHeight,Math.max(0,(part-1)*900)));
            const root=document.querySelector('main')||document.querySelector('[role=main]')||document.body;
            if(!root||document.querySelector('.SignFlow,.Captcha,.Unhuman'))return null;
            const profile=document.querySelector('.ProfileHeader');
            const name=profile && profile.querySelector('.ProfileHeader-name');
            const visibleName=name && name.getClientRects().length && getComputedStyle(name).visibility==='visible' ? (name.innerText||'').trim().slice(0,128) : '';
            const head=profile && !root.contains(profile)?profile.innerText+'\n':'';
            const text=(head+(root.innerText||'')).trim();
            if(!text)return null;
            const links=[],seen=new Set();
            for(const a of root.querySelectorAll('a[href]')){
                const u=a.href,title=(a.innerText||a.getAttribute('aria-label')||'').trim();
                if(!title||!a.getClientRects().length||seen.has(u)||!/^https:\/\/(?:www\.|zhuanlan\.)?zhihu\.com\//i.test(u))continue;
                links.push({Title:title.slice(0,80),Url:u});seen.add(u);
            }
            const start=(part-1)*chunk, linkStart=(part-1)*16;
            return {Post:" + ZhihuBrowserWindow.DiscussionScript + @",Url:location.href,Title:(document.title||location.pathname).slice(0,130),ProfileName:visibleName,Text:text.slice(start,start+chunk)||
                (linkStart<links.length?'可继续阅读本页链接。':''),More:text.length>start+chunk||links.length>linkStart+16,Links:links.slice(linkStart,linkStart+16)};})()";
    }
}
