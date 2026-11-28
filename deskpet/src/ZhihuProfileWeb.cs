using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    // Use the profile of the visible reading window. The site resolves /people/me and renders its
    // own pages, including any sign-in or challenge. No credential or cookie leaves WebView2.
    internal static class ZhihuProfileWeb
    {
        internal static bool IsPerson(string url)
        {
            return url != null && Regex.IsMatch(url, @"\Ahttps://www\.zhihu\.com/(?:people|org)/[A-Za-z0-9_%.-]{1,160}/?\z") &&
                !url.TrimEnd('/').EndsWith("/me", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class Snapshot
        {
            public string Owner { get; set; }
            public bool List { get; set; }
            public string Next { get; set; }
            public string Empty { get; set; }
            public List<ZhihuPost> Items { get; set; }
        }
        private static readonly Dictionary<string,string> Paths = new Dictionary<string,string> {
            {"votes","activities"}, {"activities","activities"}, {"columns","columns"}, {"highlights","highlights"},
            {"subscriptions","following/questions"}, {"followedTopics","following/topics"},
            {"followedColumns","following/columns"}, {"followedCollections","following/collections"}
        };
        internal static Task<ProfileWebPage> ReadAsync(string directory,string key,string cursor,string allowed,string owner,int sample,CancellationToken token)
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted) throw new InvalidOperationException("当前没有可用的内置知乎窗口。");
            return app.Dispatcher.InvokeAsync(() => ReadOnDesktop(directory,key,cursor,allowed,owner,sample,token,null)).Task.Unwrap();
        }

        internal static async Task<ProfileWebPage> ReadOnDesktop(string directory,string key,string cursor,string allowed,string owner,int sample,
            CancellationToken token, Action<CoreWebView2> browserReady)
        {
            token.ThrowIfCancellationRequested();
            string section;
            if (!Paths.TryGetValue(key,out section)) throw new ArgumentException("未知的网页栏目。");
            var parameters = new HwndSourceParameters("知乎主页读取") { WindowStyle = unchecked((int)0x80000000), Width = 980, Height = 740 };
            using (var window = new HwndSource(parameters))
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(22));
                CoreWebView2Controller controller = null;
                try
                {
                    var env = await CoreWebView2Environment.CreateAsync(null,Path.Combine(directory,"zhihu-web"),null);
                    limit.Token.ThrowIfCancellationRequested();
                    controller = await env.CreateCoreWebView2ControllerAsync(window.Handle);
                    limit.Token.ThrowIfCancellationRequested();
                    controller.Bounds = new System.Drawing.Rectangle(0,0,980,740);
                    controller.IsVisible = false;
                    var core = controller.CoreWebView2;
                    core.Settings.AreHostObjectsAllowed = false; core.Settings.IsWebMessageEnabled = false;
                    core.Settings.AreDefaultScriptDialogsEnabled = false;
                    core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
                    core.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs e) { e.State = CoreWebView2PermissionState.Deny; };
                    core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) {
                        if (!ZhihuBrowserWindow.Allowed(e.Uri)) e.Cancel = true;
                    };
                    if (browserReady != null) browserReady(core);
                    await Navigate(core,"https://www.zhihu.com/people/me",limit.Token);
                    string self = null;
                    for (int i=0; i<5 && self==null; i++) {
                        limit.Token.ThrowIfCancellationRequested();
                        if (!IsProfilePage(core.Source)) throw new InvalidOperationException("请在「一起看知乎」登录本人账号，并完成知乎页面上的验证。");
                        string raw = await core.ExecuteScriptAsync(IdentityScript);
                        string candidate = new JavaScriptSerializer().Deserialize<string>(raw);
                        if (IsPerson(candidate)) self = candidate;
                        if (self==null) await Task.Delay(400,limit.Token);
                    }
                    if (self == null) throw new InvalidOperationException("请在「一起看知乎」登录，确认能看到本人主页后重试。");
                    if (owner!=null && owner!=self) throw new InvalidOperationException("网页登录账号已变化。请切回原账号，或关闭全部网页栏目后重新授权。");
                    var serializer = new JavaScriptSerializer();
                    string tab = serializer.Deserialize<string>(await core.ExecuteScriptAsync(TabScript(key,self)));
                    string listUrl = OwnTab(tab,self) ? tab.TrimEnd('/') : self + "/" + section;
                    string destination = SameList(cursor,listUrl) ? cursor : listUrl;
                    if (core.Source.TrimEnd('/') != destination) await Navigate(core,destination,limit.Token);
                    for (int i=0;i<8;i++)
                    {
                        limit.Token.ThrowIfCancellationRequested();
                        if (!SameList(core.Source,listUrl)) throw new InvalidOperationException("知乎未开放该主页栏目，或当前会话需要验证。");
                        string raw = await core.ExecuteScriptAsync(ExtractionScript(key,allowed,self,sample));
                        var snap = new JavaScriptSerializer().Deserialize<Snapshot>(raw);
                        if (snap != null && snap.Owner == self && snap.List &&
                            ((snap.Items != null && snap.Items.Count > 0) || snap.Empty == "yes" || i==7))
                            return new ProfileWebPage { Owner = self,
                                Items = (snap.Items ?? new List<ZhihuPost>()).Where(x => x!=null && !String.IsNullOrWhiteSpace(x.Title) &&
                                    ZhihuBrowserWindow.Allowed(x.Url)).GroupBy(x=>x.Url).Select(g=>g.First()).Take(40).ToList(),
                                Next = SameList(snap.Next,listUrl) ? snap.Next : null };
                        await Task.Delay(450,limit.Token);
                    }
                    throw new InvalidOperationException("当前网页没有展示可识别的该栏目列表，可在「一起看知乎」确认页面是否可见。");
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); throw new TimeoutException("知乎主页加载超时，请稍后再试。"); }
                catch (COMException) { throw new InvalidOperationException("内置知乎页面读取失败，请检查 WebView2 和网页登录状态。"); }
                finally { if (controller!=null) controller.Close(); }
            }
        }

        private static bool IsProfilePage(string url)
        { return url != null && Regex.IsMatch(url,@"\Ahttps://www\.zhihu\.com/(?:people|org)/[^/?#]+(?:/|\?|$)"); }
        private static bool OwnTab(string url,string owner)
        {
            return url == owner || url != null && url.StartsWith(owner + "/",StringComparison.Ordinal) &&
                Regex.IsMatch(url.Substring(owner.Length), @"^/[a-zA-Z0-9_/-]+$");
        }
        private static bool SameList(string address,string expected)
        {
            if (!IsProfilePage(address)) return false;
            var uri = new Uri(address);
            return (uri.GetLeftPart(UriPartial.Path).TrimEnd('/') == expected.TrimEnd('/') ||
                expected.EndsWith("/activities") && uri.GetLeftPart(UriPartial.Path).TrimEnd('/') == expected.Substring(0,expected.Length-11))
                && (uri.Query.Length == 0 || Regex.IsMatch(uri.Query,@"^\?page=[1-9]\d{0,3}$"));
        }

        private static async Task Navigate(CoreWebView2 core,string url,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<CoreWebView2NavigationCompletedEventArgs> completed = (s,e) => done.TrySetResult(e.IsSuccess && e.HttpStatusCode != 401 && e.HttpStatusCode != 403);
            core.NavigationCompleted += completed;
            try {
                using (token.Register(() => done.TrySetCanceled())) {
                    core.Navigate(url);
                    if (!await done.Task) throw new InvalidOperationException("当前知乎网页未允许读取，请在「一起看知乎」查看登录或验证提示。");
                }
            } finally { core.NavigationCompleted -= completed; }
        }

        private const string Identify = @"
            const norm = value => { try {const u=new URL(value,location.href);
                return u.origin==='https://www.zhihu.com' && /^\/(people|org)\/[\w.%-]+\/?$/.test(u.pathname) &&
                    !/\/me\/?$/.test(u.pathname) ? u.origin+u.pathname.replace(/\/$/,'') : null;}catch(_){return null;} };
            const own=norm(location.origin+location.pathname.split('/').slice(0,3).join('/'));
            const edit=document.querySelector('.ProfileHeader a[href$=""/edit""],.ProfileHeader-editButton,.ProfileHeader-buttons a[href=""/settings/profile""]');
            let me=edit && own;
            if(!me) { const links=document.querySelectorAll('.AppHeader-profile a[href],a.AppHeader-profileEntry[href],.AppHeader-menu a[href]');
                for(const a of links){if(norm(a.href)===own){me=own;break;}} }
            if(!me) {const el=document.getElementById('js-initialData');
                if(el){try{ const obj=JSON.parse(el.textContent), st=obj.initialState||{}, id=st.currentUser;
                    const row=id && st.entities && st.entities.users && st.entities.users[id];
                    if(row && row.urlToken && norm('/people/'+row.urlToken)===own)me=own;
                }catch(_){}} }";
        private const string IdentityScript = "(()=>{" + Identify + "return me||null;})()";

        private static string TabScript(string key,string owner)
        {
            string label = key == "votes" || key == "activities" ? "动态" : key == "columns" ? "专栏" : key == "highlights" ? "划线" :
                key == "subscriptions" ? "关注的问题" : key == "followedCollections" ? "关注的收藏夹" :
                key == "followedTopics" ? "关注的话题" : "关注的专栏";
            var js = new JavaScriptSerializer();
            return "(()=>{const label=" + js.Serialize(label) + ",owner=" + js.Serialize(owner) + @";
                for(const a of document.querySelectorAll('.ProfileMain-tabs a[href],.ProfileMain-menu a[href],.Tabs a[href],.Profile-lightList a[href],.Profile-sideColumn a[href]')){
                    const name=(a.innerText||'').replace(/[\s\d,，]/g,'');
                    if((name===label||name==='我'+label) && a.origin==='https://www.zhihu.com' &&
                      (a.origin+a.pathname===owner || (a.origin+a.pathname).startsWith(owner+'/')))return a.origin+a.pathname; }return null;})()";
        }

        internal static string ExtractionScript(string key,string allowed,string owner,int sample)
        {
            var js = new JavaScriptSerializer();
            return "(()=>{const kind="+js.Serialize(key)+", allow="+js.Serialize(allowed.Split(','))+", expected="+js.Serialize(owner)+", sample="+js.Serialize(sample)+";" + Identify + @"
            const items=[],seen=new Set(), region=document.querySelector('.Profile-mainColumn,.ProfileMain,main .Profile-main');
            const list=region && region.querySelector('.List,.Profile-list,.ProfileActivities,section[aria-label],.EmptyState');
            if(!me || me!==expected || !list)return {Owner:me,List:false};
            const allowed=k=>allow.includes(k);
            const typeFor=label=>/赞同了|赞同过/.test(label)?'votes':/收藏了/.test(label)?'favorites':
                /关注了问题/.test(label)?'subscriptions':/关注了话题/.test(label)?'followedTopics':
                /关注了专栏/.test(label)?'followedColumns':/关注了收藏夹/.test(label)?'followedCollections':
                /关注了/.test(label)?'followees':/回答了|发布了回答/.test(label)?'answer':/文章/.test(label)?'article':
                /视频/.test(label)?'zvideo':/提出了|发布了问题/.test(label)?'question':/想法/.test(label)?'pin':
                /划线/.test(label)?'highlights':/专栏/.test(label)?'columns':'';
            let boxes=[...list.querySelectorAll('.List-item,.ActivityItem,.ContentItem,article')].filter(box=>!box.closest('.List-item')||box.closest('.List-item')===box);
            if(kind==='votes'){
                boxes=boxes.filter(box=>typeFor((box.querySelector('.ActivityItem-meta,.ActivityItem-action,.List-itemMeta,.ActivityItem-metaTitle')||{}).innerText||'')==='votes');
                const start=boxes.length ? sample % boxes.length : 0; boxes=boxes.slice(start).concat(boxes.slice(0,start)).slice(0,2);
            }
            for(const box of boxes){
                let tag=(box.querySelector('.ActivityItem-meta,.ActivityItem-action,.List-itemMeta,.ActivityItem-metaTitle')||{}).innerText||'';
                let targetType=kind;
                if(kind==='activities'||kind==='votes'){
                    const type=typeFor(tag);
                    if(kind==='votes'? type!=='votes' : (!type||type==='votes'||!allowed(type)))continue;
                    targetType=type;
                }
                const allowedLink=a=>{if(!a || !a.href)return false;
                    const u=new URL(a.href); if(!['www.zhihu.com','zhuanlan.zhihu.com'].includes(u.hostname)||u.protocol!=='https:')return false;
                    if(targetType==='columns'||targetType==='followedColumns')return (u.hostname==='zhuanlan.zhihu.com' && /^\/[\w-]+\/?$/.test(u.pathname))||/^\/column\//.test(u.pathname);
                    if(targetType==='followedCollections')return /^\/(collection|favlist)\//.test(u.pathname);
                    if(targetType==='followedTopics')return /^\/topic\//.test(u.pathname);
                    if(targetType==='followees')return /^\/(people|org)\//.test(u.pathname);
                    return /\/(question|answer|p|pin|zvideo)\/\d+/.test(u.pathname);};
                const anchors=[...box.querySelectorAll('.ContentItem-title a[href],h2 a[href],h3 a[href],a[href]')];
                let link=anchors.find(a=>allowedLink(a) && a.innerText.trim())||anchors.find(allowedLink);
                if(!link){const m=box.querySelector('meta[itemprop=""url""]');if(m){const a=document.createElement('a');a.href=m.content;if(allowedLink(a))link=a;}}
                if(!link) continue;
                const href=link.origin+link.pathname, body=box.querySelector('.RichText,.RichContent-inner,.ContentItem-status,.ContentItem-meta .RichText,.ContentItem-excerpt,.HighlightItem-content');
                let summary=((body&&body.innerText)||'').trim();
                const title=((box.querySelector('h2,h3,.ContentItem-title')||link).innerText||summary||'').trim();
                if(!title || seen.has(href))continue;
                seen.add(href);items.push({Title:title.slice(0,150),Summary:summary.slice(0,1000),Author:'',Url:href,
                    ActivitySource:kind==='activities'?targetType:null});
                if(items.length===40)break;
            }
            const next=[...region.querySelectorAll('.Pagination a[href],a[rel=next]')].find(a=>a.rel==='next'||/下一页/.test(a.innerText));
            let nextUrl=next&&next.href;
            if(!nextUrl && [...region.querySelectorAll('.Pagination button:not([disabled])')].some(b=>/下一页/.test(b.innerText))){
                const u=new URL(location.href);u.search='?page='+(+(u.searchParams.get('page')||'1')+1);nextUrl=u.href;}
            return {Owner:me,List:true,Items:items,Empty:(region.querySelector('.EmptyState')||/还没有|暂时没有/.test(region.innerText))?'yes':'',Next:nextUrl||null};})()";
        }
    }
}
