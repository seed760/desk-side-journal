using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZhihuPet
{
    internal sealed class ZhihuActionReview : Window
    {
        internal const string Editor="https://zhuanlan.zhihu.com/write";
        private readonly TaskCompletionSource<string> result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly WebView2 browser=new WebView2();
        private readonly DockPanel shell=new DockPanel();
        private readonly TextBlock note=Paper.Text("",13,Paper.Ink);
        private readonly Button approve;
        private readonly string action, address, heading, body, owner, data;
        private readonly Func<bool> current;
        private readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        private readonly CancellationToken token;
        private bool allowed,closed;
        internal event Action<CoreWebView2> BrowserReady;
        internal Task<string> Outcome { get { return result.Task; } }

        internal static string Destination(string action,string url,string title,string body)
        {
            if (action=="publish") return !String.IsNullOrWhiteSpace(title) && title.Length<=120 &&
                !String.IsNullOrWhiteSpace(body) && body.Length<=8000 ? Editor : null;
            if (String.IsNullOrWhiteSpace(url) || url.Length>2048 || !ZhihuBrowserWindow.Allowed(url)) return null;
            string target=new Uri(url).GetLeftPart(UriPartial.Path).TrimEnd('/');
            if(action=="follow") return ZhihuProfileWeb.IsPerson(target) ? target : null;
            if(action=="collect" || action=="upvote")
                return Regex.IsMatch(target,@"\Ahttps://(?:www\.zhihu\.com/(?:question/[1-9]\d{0,23}/answer/|answer/|pin/)|zhuanlan\.zhihu\.com/p/)[1-9]\d{0,23}\z") ? target : null;
            return null;
        }

        internal ZhihuActionReview(string action,string target,string title,string body,string owner,string data,Func<bool> current)
        {
            this.action=action; address=target; heading=title??""; this.body=body??""; this.owner=owner; this.data=data; this.current=current;
            token=lifetime.Token;
            string label=action=="upvote"?"赞同":action=="collect"?"收藏":action=="follow"?"关注":"发表文章";
            Title="知乎账号操作 · "+label;
            Width=560; Height=action=="publish"?485:330; MinWidth=390; MinHeight=290;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            var top=new StackPanel{Margin=new Thickness(16,12,16,9)};
            top.Children.Add(Paper.Text("知乎娘想"+label,20,Paper.Ink,true));
            top.Children.Add(Paper.Text("账号："+owner,12,Paper.Soft));
            if (heading.Length>0) top.Children.Add(Paper.Text(heading,15,Paper.Ink,true));
            top.Children.Add(Paper.Text(target,12,Paper.Blue));
            top.Children.Add(note);
            note.Text=action=="publish"?"同意后打开知乎写作页。可复制下方文稿，最后由你在知乎发布。":
                action=="collect"?"同意后打开收藏选单，由你选择收藏夹。":"同意后，在核对账号和目标后尝试执行一次。";
            var controls=new WrapPanel{Margin=new Thickness(0,8,0,0)};
            var cancel=Paper.Button("取消",Close); cancel.IsCancel=true; controls.Children.Add(cancel);
            approve=Paper.Button("同意这一次",async delegate { await OpenApproved(); },true);
            controls.Children.Add(approve); top.Children.Add(controls);
            if(action=="publish") {
                controls.Children.Add(Paper.Button("复制标题",()=>Copy(heading)));
                controls.Children.Add(Paper.Button("复制正文",()=>Copy(this.body)));
            }
            DockPanel.SetDock(top,Dock.Top); shell.Children.Add(top);
            if(action=="publish") shell.Children.Add(new TextBox{Text=this.body,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(16,0,16,12)});
            Content=shell;
            Closed+=delegate {
                closed=true; lifetime.Cancel(); browser.Dispose(); lifetime.Dispose();
                result.TrySetResult(allowed?"确认窗口已关闭；没有可核实的操作成功回执。":"用户取消了这次操作，未执行。");
            };
        }

        private void Copy(string text)
        {
            try { Clipboard.SetText(text); } catch(COMException) { note.Text="剪贴板忙，请再试一次。"; }
        }
        internal void Withdraw() { if(!closed) { result.TrySetCanceled(); Close(); } }
        private void CheckCurrent()
        {
            token.ThrowIfCancellationRequested();
            if(!current()) throw new OperationCanceledException("知乎授权或账号已经改变。");
        }

        private async Task OpenApproved()
        {
            if(allowed || closed) return;
            allowed=true; approve.IsEnabled=false;
            try {
                CheckCurrent();
                note.Text="正在核对这次授权的知乎账号…";
                Width=Math.Min(960,SystemParameters.WorkArea.Width); Height=Math.Min(720,SystemParameters.WorkArea.Height);
                if(shell.Children.Count>1) shell.Children.RemoveAt(1);
                browser.IsEnabled=false; shell.Children.Add(browser);
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(data,"zhihu-web"),null);
                CheckCurrent(); await browser.EnsureCoreWebView2Async(env); CheckCurrent();
                var core=browser.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false; core.Settings.IsWebMessageEnabled=false;
                core.NewWindowRequested+=(s,e)=>{ e.Handled=true; };
                core.NavigationStarting+=(s,e)=>{ if(!ZhihuBrowserWindow.Allowed(e.Uri)) e.Cancel=true; };
                if(BrowserReady!=null) BrowserReady(core);
                await ZhihuProfileWeb.Navigate(core,"https://www.zhihu.com/people/me",token);
                if(await ZhihuProfileWeb.ResolveSelf(core,token)!=owner) throw new InvalidOperationException("当前网页登录账号与授权时不同。");
                CheckCurrent();
                await ZhihuProfileWeb.Navigate(core,address,token); CheckCurrent();
                string outcome;
                if(action=="publish") {
                    var uri=new Uri(core.Source);
                    if(uri.Host!="zhuanlan.zhihu.com" || !(uri.AbsolutePath.TrimEnd('/')=="/write" ||
                        Regex.IsMatch(uri.AbsolutePath,@"^/p/[1-9]\d*/edit/?$"))) throw new InvalidOperationException("知乎没有打开文章编辑器。");
                    var filled=await core.ExecuteScriptAsync(DraftScript(owner,heading,body));
                    outcome=(filled=="true" ? "已把核对过的标题和正文填入空白编辑器。" :
                        "已打开知乎写作页。请按需复制上方标题和正文。")+"请审核后在知乎点发布；目前尚未确认发表。";
                } else {
                    if(new Uri(core.Source).GetLeftPart(UriPartial.Path).TrimEnd('/')!=address)
                        throw new InvalidOperationException("知乎跳转到了不同的操作对象，请重新核对链接。");
                    var json=new JavaScriptSerializer();
                    string script=ControlScript(action,address,owner);
                    string state=json.Deserialize<string>(await core.ExecuteScriptAsync(script));
                    CheckCurrent();
                    if(state=="clicked") {
                        // Read-only verification. Never toggle a vote or follow twice after a slow response.
                        for(int i=0;i<8;i++) {
                            await Task.Delay(220,token); CheckCurrent();
                            state=json.Deserialize<string>(await core.ExecuteScriptAsync(script.Replace("const perform=true;","const perform=false;")));
                            if(state=="active") break;
                        }
                        outcome=state=="active"?"已执行，知乎页面已显示成功状态。":"已点一次，网页尚未显示成功状态，请核对当前页面。";
                    } else if(state=="active") outcome="知乎页面已是这个状态，无需重复操作。";
                    else if(state=="folder") outcome="已打开收藏选单。请选择收藏夹并在知乎确认；目前尚未确认已收藏。";
                    else outcome="没有自动点击。请核对下方知乎页面，使用页面上的按钮确认。";
                }
                CheckCurrent(); browser.IsEnabled=true; note.Text=outcome; result.TrySetResult(outcome);
            } catch(OperationCanceledException) { Withdraw(); }
            catch(Exception ex) {
                if(!(ex is COMException || ex is InvalidOperationException || ex is IOException || ex is ArgumentException || ex is TimeoutException)) throw;
                if(!closed) { note.Text="这次操作没有得到成功回执。"+ex.Message; result.TrySetResult(note.Text); }
            }
        }

        private static string DraftScript(string owner,string title,string body)
        {
            var json=new JavaScriptSerializer();
            // Treat the model's draft as plain text. Existing drafts and the final Publish control belong to the user.
            return "(()=>{const owner="+json.Serialize(owner)+",title="+json.Serialize(title)+",body="+json.Serialize(body)+";"+
                ZhihuProfileWeb.AccountEvidence+@"
                if(location.origin!=='https://zhuanlan.zhihu.com' || !/^\/(?:write|p\/\d+\/edit)\/?$/.test(location.pathname) || selfLink()!==owner)return false;
                const fields=[...document.querySelectorAll('textarea[placeholder*=标题],input[placeholder*=标题]')].filter(n=>n.getClientRects().length);
                const editors=[...document.querySelectorAll('[contenteditable=true]')].filter(n=>n.getClientRects().length);
                if(fields.length!==1 || editors.length!==1 || fields[0].value.trim() || editors[0].textContent.trim() || editors[0].querySelector('img,video,iframe'))return false;
                const field=fields[0],editor=editors[0];
                const proto=field.tagName==='INPUT'?HTMLInputElement.prototype:HTMLTextAreaElement.prototype;
                Object.getOwnPropertyDescriptor(proto,'value').set.call(field,title);
                field.dispatchEvent(new Event('input',{bubbles:true}));editor.focus();
                return document.execCommand('insertText',false,body) && field.value===title && editor.innerText.trim()===body.trim();})()";
        }

        internal static string ControlScript(string action,string address,string owner)
        {
            var json=new JavaScriptSerializer();
            return "(()=>{const perform=true;const op="+json.Serialize(action)+",target="+json.Serialize(address)+",owner="+json.Serialize(owner)+";"+
                ZhihuProfileWeb.AccountEvidence+@"
                if(location.origin+location.pathname.replace(/\/$/,'')!==target || selfLink()!==owner)return 'unverified';
                const on=b=>!!b && b.getClientRects().length>0 && !b.disabled;
                let scope=document;
                const answer=target.match(/\/(?:answer)\/(\d+)$/);
                if(answer){scope=[...document.querySelectorAll('.AnswerItem')].find(e=>
                    e.getAttribute('data-id')===answer[1] || [...e.querySelectorAll('meta[itemprop=url]')].some(m=>m.content===target));}
                else if(op==='follow') scope=document.querySelector('.ProfileHeader');
                else scope=document.querySelector('.Post-Main,.Post-content,.PinItem');
                if(!scope)return 'manual';
                const options=[...scope.querySelectorAll(op==='upvote'?'button.VoteButton--up':'button')].filter(on);
                const matches=options.filter(b=>{const t=(b.getAttribute('aria-label')||b.innerText||'').trim();
                    return op==='upvote' || (op==='collect'? /^(收藏|已收藏)$/.test(t) : /^(关注|关注他|关注她|已关注|互相关注)$/.test(t));});
                if(matches.length!==1)return 'manual';const button=matches[0];
                const label=(button.getAttribute('aria-label')||button.innerText||'').trim();
                if(button.classList.contains('is-active') || button.getAttribute('aria-pressed')==='true' || /^(已关注|已收藏|互相关注|取消赞同)/.test(label))return 'active';
                if(!perform)return 'pending';
                button.click();return op==='collect'?'folder':'clicked';})()";
        }
    }

    public sealed partial class CompanionService
    {
        internal async Task<ChatEntry> ConfirmZhihuActionAsync(string action,string url,string title,string body,int revision,CancellationToken token)
        {
            CheckZhihuAccount(revision,token);
            string target=ZhihuActionReview.Destination(action,url,title,body);
            if(target==null) return ZhihuAnswer("没有可核对的操作对象。赞同、收藏需要具体帖子；关注需要个人主页；发表文章需要完整标题和正文。");
            string grant=Zhihu.WebsitePermission, owner=Zhihu.WebsiteOwner;
            Func<bool> current=()=>Zhihu.WebsiteBrowsingEnabled && Zhihu.Revision==revision && Zhihu.WebsitePermission==grant && Zhihu.WebsiteOwner==owner;
            if(!current() || !ZhihuProfileWeb.IsPerson(owner)) return ZhihuAnswer("请先授权当前登录的知乎账号。");
            var app=Application.Current;
            if(app==null || app.Dispatcher.HasShutdownStarted) return ZhihuAnswer("当前无法打开账号操作确认窗。");
            string outcome=await app.Dispatcher.InvokeAsync(async ()=>{
                token.ThrowIfCancellationRequested();
                var window=new ZhihuActionReview(action,target,title,body,owner,Zhihu.BrowserDataDirectory,current);
                Action stop=()=>window.Dispatcher.BeginInvoke(new Action(window.Withdraw));
                Action changed=()=>{if(!current()) stop();};
                Zhihu.Changed+=changed;
                window.Closed+=delegate { Zhihu.Changed-=changed; };
                using(token.Register(stop)) {
                    window.Show(); window.Activate();
                    if(!current()) window.Withdraw();
                    return await window.Outcome;
                }
            }).Task.Unwrap().ConfigureAwait(false);
            CheckZhihuAccount(revision,token);
            return ZhihuAnswer(outcome);
        }
    }
}
