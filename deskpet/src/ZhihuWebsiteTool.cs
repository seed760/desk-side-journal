using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class WebsiteToolResult
    {
        internal ChatEntry Receipt;
        internal ChatImageAttachment Image;
    }

    internal sealed partial class ZhihuAccountService
    {
        // A new grant can never unlock material from a previous browser identity, even when no API key was configured.
        private const string WebsitePrefix="website:";
        private bool websiteVerified;
        internal string WebsitePermission { get { lock(gate) return account.SiteGrant; } }
        internal string WebsiteOwner { get { lock(gate) return account.SiteOwner; } }
        internal bool WebsiteBrowsingEnabled { get { lock(gate) return !syncStopped && IsWebsitePermission(account.SiteGrant); } }
        internal static bool IsWebsitePermission(string key) { return key!=null && key.StartsWith(WebsitePrefix,StringComparison.Ordinal); }
        internal Func<string,string,string,int,bool,CancellationToken,Task<WebsitePage>> WebsiteRead=ZhihuWebsite.ReadAsync;

        internal void ObserveWebsiteNavigation(string url)
        {
            // The visible browser may sign out or switch accounts while a model reply is pending.
            Uri address;
            if (!Uri.TryCreate(url,UriKind.Absolute,out address) || !ZhihuBrowserWindow.Allowed(url) ||
                !System.Text.RegularExpressions.Regex.IsMatch(address.AbsolutePath,@"/(?:signin|signup|logout|signout|switchaccount)(?:/|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return;
            lock(gate) {
                if (!WebsiteBrowsingEnabled) return;
                websiteVerified=false; ++revision;
                lifetime.Cancel(); lifetime.Dispose(); lifetime=new CancellationTokenSource();
            }
            NotifyAccessRevoked();
        }

        internal async Task SetWebsiteBrowsingAsync(bool enabled,CancellationToken token)
        {
            int start=Revision;
            WebsitePage self=null;
            if (enabled) {
                self=await WebsiteRead(BrowserDataDirectory,null,"identity",1,false,token).ConfigureAwait(false);
                if (self==null || !ZhihuProfileWeb.IsPerson(self.Owner)) throw new InvalidOperationException("请在「一起看知乎」登录本人账号，再开启整站浏览。");
            }
            lock(gate) {
                token.ThrowIfCancellationRequested(); CheckRunning();
                if (start!=revision) throw new OperationCanceledException();
                if (!enabled && account.SiteGrant==null) return;
                var updated=account.Copy();
                updated.SiteOwner=enabled ? self.Owner : null;
                updated.SiteGrant=enabled ? WebsitePrefix+Guid.NewGuid().ToString("N") : null;
                Save(updated); ResetTo(updated); ++connectionAttempt;
                websiteVerified=enabled;
            }
            NotifyChange();
        }

        internal async Task VerifyWebsiteOwnerAsync(int expected,CancellationToken token)
        { await ReadWebsiteAsync("identity",1,false,expected,token).ConfigureAwait(false); }

        internal async Task<WebsitePage> ReadWebsiteAsync(string target,int part,bool avatar,int expected,CancellationToken token)
        {
            string owner; CancellationTokenSource linked;
            lock(gate) {
                CheckRunning(); token.ThrowIfCancellationRequested();
                if (expected!=revision) throw new OperationCanceledException();
                if (!WebsiteBrowsingEnabled) throw new InvalidOperationException("当前未开启已登录网站的整站浏览。");
                owner=WebsiteOwner;
                linked=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);
            }
            using(linked) {
                try {
                    var page=await WebsiteRead(BrowserDataDirectory,owner,target,part,avatar,linked.Token).ConfigureAwait(false);
                    lock(gate) {
                        linked.Token.ThrowIfCancellationRequested();
                        if (revision!=expected) throw new OperationCanceledException();
                        if (page==null || !ZhihuProfileWeb.IsPerson(owner) || page.Owner!=owner)
                            throw new InvalidOperationException("网页登录账号已变化。请切换回授权账号，或在设置中关闭后重新开启整站浏览。");
                        websiteVerified=true;
                    }
                    return page;
                } catch (Exception ex) {
                    if (ex is OperationCanceledException) throw;
                    bool changed;
                    lock(gate) {
                        if (revision!=expected) throw new OperationCanceledException();
                        changed=websiteVerified; websiteVerified=false;
                    }
                    if (changed) NotifyAccessRevoked();
                    throw;
                }
            }
        }
    }

    public partial class CompanionService
    {
        internal const string WebsitePermissionHelp="在「设置 → 知乎 → 聊天时的知乎网页权限」选择「完整浏览已登录的知乎网站」。";
        internal static object[] WebsiteToolDefinitions()
        {
            return new object[]{new {type="function",function=new {name="browse_zhihu_site",
                description="浏览主人授权的已登录知乎网页。问本人头像（包括能不能看到、长什么样、头像连同ID或昵称）时，选 avatar，一次获取当前头像图片、昵称和公开主页 ID。只问昵称或公开主页 ID，选 identity。read 可读帖子、打开返回的站内链接或读下一段。赞同、收藏、关注和发帖需要主人在界面确认。",
                parameters=new {type="object",properties=new {
                    action=new {type="string",@enum=new[]{"read","avatar","identity","upvote","collect","follow","publish"}},
                    url=new {type="string",description="read 可填 self（本人主页）、home（首页）、hot（热榜）或完整知乎站内网页地址。avatar 和 identity 固定本人主页。写操作给出对应页面。"},
                    part=new {type="integer",minimum=1,maximum=30,description="同一页面中请求的正文段，从 1 起。"},
                    title=new {type="string",description="写操作的准确对象或要发表的标题。"},
                    body=new {type="string",description="发表前给用户核对的完整正文。"}
                },required=new[]{"action"},additionalProperties=false}}}};
        }

        internal async Task RecheckWebsiteHistoryAsync(StoredPersona persona,int revision,CancellationToken token)
        {
            string grant=Zhihu.WebsitePermission;
            if (grant==null || !persona.Turns.Any(t=>t.ProfilePermissions!=null && t.ProfilePermissions.Contains(grant))) return;
            try { await Zhihu.VerifyWebsiteOwnerAsync(revision,token).ConfigureAwait(false); }
            catch (InvalidOperationException) { } catch (IOException) { } catch (TimeoutException) { }
            // An unverified grant is invisible to CanUseProfileEntry; unrelated chat can continue after a sign-out.
        }

        internal bool JournalNeedsWebsiteIdentity()
        {
            string grant=Zhihu.WebsitePermission;
            if (!Zhihu.WebsiteBrowsingEnabled || Zhihu.ProfileAccess(grant)) return false;
            return Access(s => {
                var owner=s.Character(s.PersonaId);
                if (owner.Turns.Any(t=>t.ProfilePermissions!=null && t.ProfilePermissions.Contains(grant))) return true;
                Func<ReadingAccess,bool> requiresGrant=a=>a!=null && a.Sources!=null && a.Sources.Contains(grant);
                if (owner.Letters!=null && owner.Letters.Any(l=>l.Body!=null && requiresGrant(l.ReadAccess))) return true;
                var linked=new HashSet<string>(owner.Turns.Where(t=>t.MemoryIds!=null).SelectMany(t=>t.MemoryIds));
                return linked.Count!=0 && NotebookNotes(owner).Any(n=>linked.Contains(n.Id) && requiresGrant(n.ReadAccess));
            });
        }

        internal async Task<WebsiteToolResult> RunWebsiteToolAsync(Dictionary<string,object> args,int revision,CancellationToken token)
        {
            object raw;
            Func<string,string> get=k=>args.TryGetValue(k,out raw) ? raw as string ?? "" : "";
            string action=get("action"),url=get("url").Trim();
            int part=1;
            var result=new WebsiteToolResult();
            try {
                CheckZhihuAccount(revision,token);
                if (!Zhihu.WebsiteBrowsingEnabled) throw new InvalidOperationException("整站浏览权限已关闭。"+WebsitePermissionHelp);
                if (action=="upvote" || action=="collect" || action=="follow" || action=="publish") {
                    await Zhihu.VerifyWebsiteOwnerAsync(revision,token).ConfigureAwait(false);
                    result.Receipt=await ConfirmZhihuActionAsync(action,url,get("title"),get("body"),revision,token).ConfigureAwait(false);
                } else {
                    bool selfDetails=action=="avatar" || action=="identity";
                    if (action!="read" && !selfDetails) throw new InvalidOperationException("未知的网页操作。");
                    if (args.TryGetValue("part",out raw) && (!Int32.TryParse(Convert.ToString(raw,CultureInfo.InvariantCulture),
                        NumberStyles.None,CultureInfo.InvariantCulture,out part) || part<1 || part>30)) throw new InvalidOperationException("正文段应为 1 至 30。");
                    if (selfDetails) part=1;
                    string target=selfDetails || url=="" ? "self" : url;
                    if (target!="self" && target!="hot" && target!="home" && !ZhihuWebsite.AllowedPage(target))
                        throw new InvalidOperationException("请使用知乎站内可浏览的页面或工具返回的链接。");
                    var page=await Zhihu.ReadWebsiteAsync(target,part,action=="avatar",revision,token).ConfigureAwait(false);
                    if (selfDetails && !page.IsOwnerProfile) throw new InvalidOperationException("未能打开已授权账号本人的主页，未读取个人资料。");
                    result.Receipt=ZhihuAnswer(page.Describe(part,action=="identity"));
                    result.Receipt.Sources=new List<ChatSource>{new ChatSource{Kind="web",Title=page.Title,Url=page.Url}};
                    result.Image=page.Avatar;
                }
                CheckZhihuAccount(revision,token);
                result.Receipt.ProfilePermissions=new[]{Zhihu.WebsitePermission};
                result.Receipt.ReadingScope=Zhihu.ReadingScope;
                result.Receipt.ProfileRequestKey="website";
            } catch (Exception ex) {
                if (!(ex is InvalidOperationException || ex is TimeoutException || ex is IOException)) throw;
                if (ex is OperationCanceledException) throw;
                CheckZhihuAccount(revision,token);
                result.Receipt=ZhihuAnswer("知乎网页这次未能完成操作。"+ex.Message);
                result.Image=null;
            }
            return result;
        }
    }
}
