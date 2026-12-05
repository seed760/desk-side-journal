using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed partial class ZhihuBrowserWindow
    {
        internal event Func<ZhihuPost, Task> DiscussionRequested;
        internal Func<string> DiscussionBinding;
        private bool discussing;

        internal static bool IsDiscussionPost(string address) { return ZhihuOfficialClient.IsPostUrl(address); }

        // Read only the visible text of this post. A question with several answers is
        // distinct from a permalink to one answer; never include the next answer or comments.
        internal const string DiscussionScript = @"(() => {
            const path = location.pathname.replace(/\/$/,'');
            const visible = n => n && n.getClientRects().length && getComputedStyle(n).visibility !== 'hidden';
            const find = (root, selectors) => {
                for (const selector of selectors) {
                    const hit = Array.from(root.querySelectorAll(selector)).find(visible);
                    if (hit) return hit;
                }
                return null;
            };
            const text = n => n && (n.innerText || '').trim();
            const answer = path.match(/\/answer\/(\d+)$/);
            const question = /^\/question\/\d+$/.test(path);
            let url = location.origin + path, body, title;
            const qTitle = text(find(document,['h1.QuestionHeader-title','h1']));
            if (answer) {
                const boxes = Array.from(document.querySelectorAll('.AnswerItem')).filter(visible);
                const id = answer[1];
                const matches = n => n.dataset.zop && (()=>{try{return String(JSON.parse(n.dataset.zop).itemId)===id;}catch(e){return false;}})() ||
                    n.dataset.answerId === id || Array.from(n.querySelectorAll('meta[itemprop=url],.ContentItem-time a[href]'))
                    .some(a => new RegExp('/answer/'+ id +'/?$').test(new URL(a.content || a.href, location.href).pathname));
                const box = boxes.find(matches) || (boxes.length === 1 && !boxes[0].querySelector('meta[itemprop=url],.ContentItem-time a[href]') &&
                    !boxes[0].dataset.zop && !boxes[0].dataset.answerId ? boxes[0] : null);
                if (!box) return null;
                title = qTitle || document.title;
                body = text(find(box,['.RichContent-inner','.RichText','[itemprop=text]']));
            } else if (question) {
                title = text(find(document,['h1.QuestionHeader-title','.QuestionHeader-main h1','.QuestionPage h1']));
                body = text(find(document,['.QuestionHeader-detail .RichText','.QuestionRichText','.QuestionHeader-detail']));
                if (!body && title) body = '这个问题的标题是：' + title;
            } else if (/^\/p\/\d+$/.test(path)) {
                title = text(find(document,['.Post-Title','article h1','main h1','h1'])) || document.title;
                body = text(find(document,['.Post-RichTextContainer','.Post-RichText','article .RichText','article [itemprop=articleBody]']));
                if (!body) {
                    const paragraphs = Array.from(document.querySelectorAll('article p')).filter(n => visible(n) &&
                        !n.closest('aside,footer,nav,[class*=Comment],article article'));
                    body = paragraphs.map(text).join('\n');
                }
            } else if (/^\/pin\/\d+$/.test(path)) {
                const box = find(document,['main .PinItem','.PinItem','.PinDetail','main article']);
                body = box && text(find(box,['.RichContent-inner','.RichText','.PinItem-content','[itemprop=text]']));
                title = box && text(find(box,['h1','h2'])) || (body && body.slice(0,36));
            } else if (/^\/zvideo\/\d+$/.test(path)) {
                title = text(find(document,['.ZVideo-title','main h1','h1'])) || document.title;
                body = text(find(document,['.ZVideo-description','.ZVideo-intro','main [itemprop=description]']));
            }
            if (!title || !body || !body.trim()) return null;
            return {Title:title.replace(/\s*[-–]\s*知乎\s*$/, '').trim().slice(0,160),
                Summary:body.trim().slice(0,2400), Url:url};
        })()";

        private async Task DiscussCurrentPostAsync()
        {
            var handler = DiscussionRequested;
            if (closed || discussing || view.CoreWebView2 == null || handler == null) return;
            string address = view.CoreWebView2.Source;
            if (!IsDiscussionPost(address)) { status.Text = "先打开一篇回答、文章或想法，再和她聊。"; return; }
            int atClick = generation;
            var binding = DiscussionBinding == null ? null : DiscussionBinding();
            discussing = true;
            try
            {
                var json = await view.ExecuteScriptAsync(DiscussionScript);
                var post = new JavaScriptSerializer().Deserialize<ZhihuPost>(json);
                // A WebView2 script can complete outside WPF's synchronization context.
                // Check the current page and stage the draft on the owning window's dispatcher.
                await Dispatcher.InvokeAsync(async delegate {
                    if (closed || generation != atClick || view.CoreWebView2.Source != address) return;
                    if (DiscussionBinding != null && binding != DiscussionBinding())
                    { status.Text = "连接或人设已变更，请重新选择这篇帖子。"; return; }
                    if (post == null || !IsDiscussionPost(post.Url) || ZhihuOfficialClient.PostKey(post.Url) != ZhihuOfficialClient.PostKey(address) ||
                        String.IsNullOrWhiteSpace(post.Title) || String.IsNullOrWhiteSpace(post.Summary))
                    {
                        status.Text = "还没读到这篇帖子的文字。可以展开正文，或打开具体回答再试。"; return;
                    }
                    await handler(post);
                }).Task.Unwrap();
            }
            catch (Exception e)
            {
                if (!(e is COMException || e is IOException || e is UnauthorizedAccessException ||
                    e is InvalidOperationException || e is ArgumentException || e is OperationCanceledException)) throw;
                Dispatcher.Invoke(delegate {
                    if (!closed && generation == atClick) status.Text = "这次没能开始共读，可以稍后再试。";
                });
            }
            finally { Dispatcher.Invoke(delegate { discussing = false; }); }
        }
    }
}
