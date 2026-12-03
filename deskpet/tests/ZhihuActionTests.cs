using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet {
    internal static class ZhihuActionTests {
        private const string Owner="https://www.zhihu.com/people/fixture", Other="https://www.zhihu.com/people/other";
        private const string Post="https://www.zhihu.com/question/100/answer/123";
        private static IEnumerable<Button> Buttons(DependencyObject parent) {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
                var child=VisualTreeHelper.GetChild(parent,i);
                if(child is Button) yield return (Button)child;
                foreach(var nested in Buttons(child)) yield return nested;
            }
        }
        private static void Check(bool ok,string reason) { if(!ok) throw new Exception(reason); }
        private static async Task Cases(string dir) {
            Check(ZhihuActionReview.Destination("follow","https://www.zhihu.com.evil.invalid/people/other","","")==null &&
                ZhihuActionReview.Destination("upvote",Owner,"","")==null &&
                ZhihuActionReview.Destination("collect","https://www.zhihu.com/question/100","","")==null &&
                ZhihuActionReview.Destination("publish","","title","")==null &&
                ZhihuActionReview.Destination("publish","","title",new string('字',7000))==ZhihuActionReview.Editor &&
                ZhihuActionReview.Destination("publish","","title",new string('字',8001))==null &&
                ZhihuActionReview.Destination("publish","https://example.org/","title","body")==ZhihuActionReview.Editor,
                "Require an exact action target and full publication draft");
            foreach(string action in new[]{"cancel","upvote","already-voted","collect","follow","publish","existing-draft","changed","other-owner"}) {
                string op=action=="cancel" || action=="changed" || action=="other-owner" || action=="already-voted" ? "upvote" : action;
                if(action=="existing-draft") op="publish";
                string target=op=="follow"?Other:op=="publish"?ZhihuActionReview.Editor:Post;
                var review=new ZhihuActionReview(op,target,"title","body",Owner,dir,()=>action!="changed"){ShowActivated=false,ShowInTaskbar=false};
                CoreWebView2 web=null; int requests=0;
                review.BrowserReady+=core=>{
                    web=core; core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested+=(sender,e)=>{
                        requests++;
                        var uri=new Uri(e.Request.Uri);
                        if(uri.AbsolutePath=="/people/me") {
                            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(),302,"Redirect","Location: "+Owner); return;
                        }
                        string html="<!doctype html><meta charset=utf-8><script>window.calls=0</script>"+
                            "<div class='AppHeader-profile'><a href='"+(action=="other-owner" && uri.AbsolutePath.Contains("answer")?Other:Owner)+"'>我的主页</a></div>"+
                            "<textarea placeholder='请输入标题'>"+(action=="existing-draft"?"已写的标题":"")+"</textarea><div contenteditable=true></div>"+
                            "<section class='ProfileHeader'>"+(uri.AbsoluteUri==Owner?"<a href='/people/fixture/edit'>编辑个人资料</a>":"")+
                            "<button onclick=\"calls++;this.innerText='已关注'\">关注他</button></section>"+
                            "<section class='AnswerItem' data-id='1123'><button class='VoteButton--up' onclick='calls+=99'>赞同</button></section>"+
                            "<section class='AnswerItem' data-id='123'><button class='VoteButton--up' aria-pressed='"+(action=="already-voted"?"true":"false")+"' onclick=\"calls++;this.setAttribute('aria-pressed','true')\">赞同</button>"+
                            "<button onclick='calls++'>收藏</button></section><button onclick='calls+=100'>发布</button>";
                        e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK","Content-Type: text/html; charset=utf-8");
                    };
                };
                review.Show(); review.UpdateLayout();
                Check(requests==0 && web==null,"No website changes before a human decision");
                if(action=="cancel") {review.Close(); Check((await review.Outcome).Contains("取消") && requests==0,"Cancel leaves no effects"); continue;}
                Buttons(review).Single(b=>Equals(b.Content,"同意这一次")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(action=="changed") {try {await review.Outcome; throw new Exception("Revoked during approval");} catch(OperationCanceledException) {} continue;}
                try {
                    string receipt=await review.Outcome;
                    string clicks=await web.ExecuteScriptAsync("window.calls");
                    if(op=="publish") {
                        bool existing=action=="existing-draft";
                        string title=await web.ExecuteScriptAsync("document.querySelector('textarea').value");
                        Check(receipt.Contains("尚未确认发表") && clicks=="0" &&
                            (existing ? title.Contains("已写的标题") : title.Contains("title") && receipt.Contains("填入")),
                            "User has final publication control and existing drafts are preserved: "+receipt);
                    }
                    else if(action=="already-voted") Check(receipt.Contains("无需重复操作") && clicks=="0","Never toggle off an existing vote");
                    else if(action=="other-owner") Check(receipt.Contains("没有自动点击") && clicks=="0","A switched browser account is never acted on");
                    else Check(clicks=="1" && receipt.Contains(op=="collect"?"收藏选单":"成功状态"),"One exact "+op+" action after approval: "+receipt);
                } finally {review.Close();}
            }
        }
        [STAThread] internal static int Main() {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            string dir=Path.Combine(Path.GetTempPath(),"DeskpetAction-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try {
                var task=app.Dispatcher.InvokeAsync(()=>Cases(dir)).Task.Unwrap();
                var timer=Stopwatch.StartNew();
                while(!task.IsCompleted && timer.Elapsed.TotalSeconds<100) {
                    app.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{})); Thread.Sleep(12);
                }
                Check(task.IsCompleted,"Confirmation window timed out"); task.GetAwaiter().GetResult();
                Console.WriteLine("Zhihu actions passed: exact target, cancellation, same-account consent, real WebView buttons, article review and revoked access."); return 0;
            } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally {app.Shutdown(); try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
}
