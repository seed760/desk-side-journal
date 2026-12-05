using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed partial class PublicWebsiteSession
    {
        private const string PageScript = @"(() => {
            const part = PART_NUMBER - 1, viewport = VIEWPORT_ONLY, body = document.body;
            if (!body) return null;
            if (part > 0) window.scrollTo(0, Math.min(body.scrollHeight, part * Math.max(600, innerHeight)));
            const articles = document.querySelectorAll('article');
            const article = document.querySelector('main, [role=main]') || (articles.length === 1 ? articles[0] : null);
            const root = article && article.getClientRects().length ? article : body;
            const intersects = r => r.width > 0 && r.height > 0 && r.top < innerHeight && r.bottom > 0 &&
                r.left < innerWidth && r.right > 0;
            const visible = el => el.getClientRects().length && getComputedStyle(el).visibility === 'visible' &&
                (!viewport || intersects(el.getBoundingClientRect()));
            let text = '';
            if (viewport) {
                const walker = document.createTreeWalker(body,NodeFilter.SHOW_TEXT), range = document.createRange();
                while (walker.nextNode() && text.length < 3500) {
                    const node = walker.currentNode, parent = node.parentElement;
                    if (!parent || !node.textContent.trim() || !visible(parent)) continue;
                    range.selectNodeContents(node);
                    if (intersects(range.getBoundingClientRect())) text += node.textContent.trim() + '\n';
                }
            } else text = (root.innerText || '').trim();
            const publicUrl = value => { try {
                const u = new URL(value, location.href);
                return /^https?:$/.test(u.protocol) && !u.username && !u.password && u.href.length <= 2048 ? u.href : '';
            } catch (_) { return ''; } };
            const label = value => (value || '').replace(/\s+/g, ' ').trim().slice(0, 140);
            CONTROLS_SCRIPT
            const links = [], linked = new Set(), images = [], pictured = new Set();
            const anchors = Array.from(body.querySelectorAll('a[href]'));
            const pagination = anchors.filter(a => a.relList?.contains('next') || a.relList?.contains('prev') ||
                a.closest('li.next,li.prev,li.previous') || /^(下一页|后一页|上一页|上页|下页|next(?: page)?|prev(?:ious)?(?: page)?)[\s›»<＞>‹«→←]*$/i
                    .test(label(a.innerText || a.getAttribute('aria-label') || a.title)));
            for (const a of pagination.concat(anchors)) {
                if (!visible(a)) continue;
                const url = publicUrl(a.href);
                const title = label(a.innerText) || label(a.getAttribute('aria-label') || a.title || a.querySelector('img[alt]')?.alt);
                if (!url || !title || linked.has(url)) continue;
                linked.add(url); links.push({Kind:'web', Title:title, Url:url});
                if (links.length > (part + 1) * 20) break;
            }
            for (const img of body.querySelectorAll('img')) {
                const url = img.currentSrc || img.src;
                if (!visible(img) || !url || !publicUrl(url) || pictured.has(url)) continue;
                const box = img.getBoundingClientRect();
                if (box.width < 12 || box.height < 12) continue;
                const figure = img.closest('figure');
                const title = label(img.alt || img.title || figure?.querySelector('figcaption')?.innerText) || '网页图片';
                pictured.add(url); images.push({Title:title, ThumbnailUrl:url});
                if (images.length > (part + 1) * 8) break;
            }
            return {Post: ['www.zhihu.com','zhihu.com','zhuanlan.zhihu.com'].includes(location.hostname) ?
                    " + ZhihuBrowserWindow.DiscussionScript + @" : null,
                Url: location.href, Title: label(document.title) || location.hostname,
                Text: text.slice(part * 3000, (part + 1) * 3000),
                More: text.length > (part + 1) * 3000 || links.length > (part + 1) * 20 || images.length > (part + 1) * 8 || moreControls,
                Controls: controls, Links: links.slice(part * 20, (part + 1) * 20), Images: images.slice(part * 8, (part + 1) * 8)};
        })()";

        // Isolate the observed image in the top layer before capturing it. This works for cross-origin
        // images and WebP/AVIF without treating alt text as pixels or capturing surrounding page text.
        private async Task<ChatImageAttachment> CaptureImage(ChatSource source, CancellationToken token)
        {
            var core = browser;
            string id = "deskpet-" + Guid.NewGuid().ToString("N");
            string args = json.Serialize(new { url = source.ThumbnailUrl, page = source.Url, id = id });
            string inspect = @"(a => {
                if (location.href !== a.page) return null;
                const original = Array.from(document.images).find(el => (el.currentSrc || el.src) === a.url && el.getClientRects().length);
                if (!original) return null;
                let dialog = document.getElementById(a.id);
                if (!dialog) {
                    original.scrollIntoView({block:'center',behavior:'instant'});
                    if (!original.complete || !original.naturalWidth) return null;
                    dialog = document.createElement('dialog'); dialog.id = a.id;
                    Object.assign(dialog.style, {padding:'0', border:'0', margin:'auto', background:'white', maxWidth:'100vw', maxHeight:'100vh'});
                    const image = document.createElement('img');
                    const scale = Math.min(1, (innerWidth-32)/original.naturalWidth, (innerHeight-32)/original.naturalHeight);
                    Object.assign(image.style, {display:'block', width:Math.max(1,Math.round(original.naturalWidth*scale))+'px',
                        height:Math.max(1,Math.round(original.naturalHeight*scale))+'px', maxWidth:'none', maxHeight:'none', border:'0', margin:'0', padding:'0'});
                    if (original.referrerPolicy) image.referrerPolicy = original.referrerPolicy;
                    image.src = a.url; dialog.appendChild(image); document.body.appendChild(dialog); dialog.showModal();
                }
                const img = dialog.firstElementChild;
                if (!img || img.src !== a.url || !img.complete || !img.naturalWidth) return null;
                const r = img.getBoundingClientRect();
                if (r.width < 1 || r.height < 1 || r.left < 0 || r.top < 0 || r.right > innerWidth ||
                    r.bottom > innerHeight || document.elementFromPoint(r.left+r.width/2,r.top+r.height/2) !== img) return null;
                return {x:r.left+scrollX,y:r.top+scrollY,width:r.width,height:r.height,scale:1};
            })(" + args + ")";
            try {
                string rect = null;
                for (int i = 0; i < 15; i++) {
                    rect = await UntilCanceled(core.ExecuteScriptAsync(inspect), token);
                    if (!String.IsNullOrWhiteSpace(rect) && rect != "null") break;
                    if (i == 14) throw new InvalidOperationException("原页没有显示这张图片的可读画面，可以换一张。");
                    await Task.Delay(180, token);
                }
                var capture = await UntilCanceled(core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",
                    "{\"format\":\"png\",\"captureBeyondViewport\":false,\"clip\":" + rect + "}"), token);
                // A full viewport of high-entropy PNG pixels can exceed the serializer's default 2 MB.
                var fields = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 6 * 1024 * 1024 }
                    .Deserialize<Dictionary<string,string>>(capture);
                string data;
                if (fields == null || !fields.TryGetValue("data", out data) || String.IsNullOrEmpty(data))
                    throw new InvalidOperationException("浏览器没有返回这张图片的像素。");
                ChatImageAttachment image;
                using (var stream = new MemoryStream(Convert.FromBase64String(data)))
                    image = ChatImageAttachment.Load(stream, "网页图片.png", 1024 * 768);
                if (browser == core)
                    await UntilCanceled(core.ExecuteScriptAsync("document.getElementById(" + json.Serialize(id) + ")?.remove()"), token);
                return image;
            } catch {
                // Discard a potentially half-rendered overlay on the next navigation, including after cancellation.
                lastRequest = lastDocument = null;
                throw;
            }
        }
    }
}
