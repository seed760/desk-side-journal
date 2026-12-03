using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace ZhihuPet
{
    internal interface IPublicWebsiteControls
    {
        Task<PublicWebsitePage> InteractAsync(string action, string target, string text, CancellationToken token);
    }

    internal sealed class PublicWebsiteControl
    {
        public string Id { get; set; }
        public string Role { get; set; }
        public string Name { get; set; }
    }

    internal sealed partial class PublicWebsiteSession
    {
        // The handle refers to the observed DOM node, not a selector or a list index that could
        // silently resolve to a different button when a site reorders its search results.
        private const string DescribeControls = @"
            const controls = [], refs = new Map(), pageSize = 32;
            const start = part * pageSize, end = start + pageSize;
            let count = 0, moreControls = false;
            window[CONTROL_MAP]?.watcher?.disconnect();
            window[CONTROL_MAP] = {refs, url:location.href};
            const nameOf = el => label(el.getAttribute('aria-label') ||
                (el.getAttribute('aria-labelledby') || '').split(/\s+/).map(id => el.getRootNode().getElementById(id)?.textContent || '').join(' ').trim() ||
                (el.labels ? Array.from(el.labels, x => x.innerText).join(' ') : '') ||
                el.placeholder || el.title || el.innerText || el.alt || el.querySelector('img[alt]')?.alt ||
                (el.matches('input[type=button],input[type=submit]') ? el.value : '') || el.name);
            const add = (el, role, name, owner) => {
                if (count++ < start) return;
                if (count > end) { moreControls = true; return; }
                const id = OBSERVATION_ID + count;
                refs.set(id,{el,role,owner,name,nameOf});
                controls.push({Id:id,Role:role,Name:name || role});
            };
            const selectors = 'button,input,textarea,select,summary,a,[role],[tabindex],[onclick],[contenteditable]';
            const interactive = /^(button|link|tab|menuitem|menuitemcheckbox|menuitemradio|checkbox|radio|switch|combobox|option|textbox|searchbox|treeitem)$/;
            const walk = function*(parent) {
                const walker = document.createTreeWalker(parent, NodeFilter.SHOW_ELEMENT);
                while (walker.nextNode()) {
                    const el = walker.currentNode;
                    yield el;
                    if (el.shadowRoot) yield* walk(el.shadowRoot);
                }
            };
            for (const el of walk(body)) {
                if (moreControls) break;
                if (el.closest('[inert],[aria-hidden=true]') || el.matches(':disabled,[aria-disabled=true]')) continue;
                const tag = el.localName, marked = el.matches(selectors);
                if (!marked && (getComputedStyle(el).cursor !== 'pointer' ||
                    (el.parentElement && getComputedStyle(el.parentElement).cursor === 'pointer'))) continue;
                if (!visible(el)) continue;
                let role = el.getAttribute('role');
                if (tag === 'input') {
                    const type = el.type;
                    if (['text','search','url','tel','email','number'].includes(type)) role = type === 'search' ? 'searchbox' : 'textbox';
                    else if (['button','submit','reset','image'].includes(type)) role = 'button';
                    else if (type === 'checkbox' || type === 'radio') role = type;
                    else continue;
                } else if (tag === 'textarea' || el.isContentEditable) role = 'textbox';
                else if (tag === 'select') role = 'combobox';
                else if (tag === 'a' && el.hasAttribute('href')) {
                    if (!publicUrl(el.href)) continue;
                    role = role || 'link';
                } else if (!interactive.test(role || '')) {
                    if (marked && !el.matches('button,summary,a,[tabindex],[onclick]') && getComputedStyle(el).cursor !== 'pointer') continue;
                    role = 'button';
                }
                add(el,role,nameOf(el),null);
                if (tag === 'select') for (const opt of el.options) {
                    if (moreControls) break;
                    if (!opt.disabled && !opt.hidden && !opt.closest('optgroup[disabled]')) add(opt,'option',nameOf(opt),el);
                }
            }";

        private const string LocateControl = @"(args => {
            const state = window[args.key], row = state?.refs.get(args.id), el = row?.el;
            if (!row || state.url !== location.href || !el.isConnected || row.nameOf(el) !== row.name)
                return {error:'这个控件已变更。请重新观察当前页面并使用新的控件编号。'};
            const owner = row.owner || el;
            if (!owner.getClientRects().length || getComputedStyle(owner).visibility !== 'visible' ||
                owner.closest('[inert],[aria-hidden=true]') || owner.matches(':disabled,[aria-disabled=true]'))
                return {error:'该控件当前不可操作，请重新观察页面。'};
            owner.scrollIntoView({block:'center',inline:'nearest',behavior:'instant'});
            if (args.action === 'fill' || args.action === 'submit') {
                if (!['textbox','searchbox'].includes(row.role) ||
                    !(el.matches('input:not([type]),input[type=text i],input[type=search i],input[type=email i],input[type=tel i],input[type=url i],input[type=number i],textarea') || el.isContentEditable) ||
                    el.readOnly) return {error:'请选择页面上的可编辑文本框。'};
                el.focus({preventScroll:true});
                if (el.getRootNode().activeElement !== el) return {error:'输入框暂时无法获取焦点。'};
                if (args.action === 'fill') {
                    if (el.isContentEditable) {
                        const selection = getSelection(), range = document.createRange();
                        range.selectNodeContents(el); selection.removeAllRanges(); selection.addRange(range);
                    } else el.select();
                }
                return {};
            }
            if (row.owner) {
                if (el.disabled || el.hidden || el.closest('optgroup[disabled]') || el.closest('select') !== row.owner) return {error:'选项已变更。'};
                el.selected = true;
                for (const event of ['input','change']) row.owner.dispatchEvent(new Event(event,{bubbles:true}));
                return {selected:true};
            }
            const r = el.getBoundingClientRect(), x = (Math.max(0,r.left)+Math.min(innerWidth,r.right))/2,
                y = (Math.max(0,r.top)+Math.min(innerHeight,r.bottom))/2;
            const hit = el.getRootNode().elementFromPoint(x,y);
            if (!hit || !el.contains(hit)) return {error:'控件被其他内容盖住了，请重新观察。'};
            return {x,y};
        })";

        private sealed class ControlPosition
        {
            public string error { get; set; }
            public double x { get; set; }
            public double y { get; set; }
            public bool selected { get; set; }
        }

        private ulong navigationId;
        private TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs> navigationResult;

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (navigationResult == null || args.NavigationId != navigationId) {
                if (navigationResult != null) navigationResult.TrySetResult(null);
                navigationId = args.NavigationId;
                navigationResult = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
                lastDocument = lastRequest = null;
            }
            if (!AllowedAddress(args.Uri)) args.Cancel = true;
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (navigationResult != null && args.NavigationId == navigationId) navigationResult.TrySetResult(args);
        }

        private async Task WaitForNavigation(CancellationToken token)
        {
            while (navigationResult != null) {
                var pending = navigationResult;
                var result = await UntilCanceled(pending.Task, token);
                if (pending != navigationResult) continue;
                if (result == null || !result.IsSuccess || result.HttpStatusCode >= 400 || !AllowedAddress(browser.Source))
                    throw new InvalidOperationException("未能读取当前网页，请重新打开一个公开网址。");
                return;
            }
            throw new InvalidOperationException("访客标签页还没有打开网页。");
        }

        private const string ObserveChanges = @"(key => {
            const state = window[key];
            if (!state) return;
            if (state.watcher) state.watcher.disconnect();
            state.changedAt = performance.now();
            state.watcher = new MutationObserver(() => state.changedAt = performance.now());
            state.watcher.observe(document.documentElement,{childList:true,subtree:true,characterData:true,attributes:true});
        })";

        private const string ScrollViewport = @"(direction => {
            // Follow the content under the cursor area, including sites that scroll a main panel
            // and keep the window and toolbar fixed.
            let box = document.elementFromPoint(innerWidth / 2, innerHeight / 2);
            while (box && box !== document.body &&
                !(box.scrollHeight > box.clientHeight + 2 && /auto|scroll|overlay/.test(getComputedStyle(box).overflowY)))
                box = box.parentElement || box.getRootNode().host;
            if (!box || box === document.body) box = document.scrollingElement;
            if (box) box.scrollBy({top:direction * Math.max(1,Math.round(box.clientHeight * 0.85)),behavior:'instant'});
        })";

        private async Task SettlePage(CancellationToken token)
        {
            var wait = Stopwatch.StartNew();
            do {
                await Task.Delay(150, token);
                await WaitForNavigation(token);
                if (wait.ElapsedMilliseconds < 650) continue;
                var quiet = await UntilCanceled(browser.ExecuteScriptAsync("(s=>!s || performance.now()-s.changedAt>220)(window[" +
                    json.Serialize(controlsKey) + "])"), token);
                if (quiet == "true") break;
            } while (wait.ElapsedMilliseconds < 2200);
        }

        public Task<PublicWebsitePage> InteractAsync(string action, string target, string text, CancellationToken token)
        {
            return Run(async cancel => {
                await WaitForNavigation(cancel);
                if (action == "observe") return await ObservePage(1, cancel);
                await UntilCanceled(browser.ExecuteScriptAsync(ObserveChanges + "(" + json.Serialize(controlsKey) + ")"), cancel);
                viewportObservation = action == "scroll";
                if (action == "scroll") {
                    if (!String.IsNullOrEmpty(target) && target != "up" && target != "down")
                        throw new InvalidOperationException("滚动方向请使用 up 或 down。");
                    await UntilCanceled(browser.ExecuteScriptAsync(ScrollViewport + "(" + (target == "up" ? "-1" : "1") + ")"), cancel);
                } else if (action == "back") {
                    if (!browser.CanGoBack) throw new InvalidOperationException("访客标签页没有上一页。");
                    browser.GoBack();
                } else {
                    if (action != "click" && action != "fill" && action != "submit")
                        throw new InvalidOperationException("未识别的浏览器动作。");
                    if (String.IsNullOrWhiteSpace(target) || target.Length > 80 || (text != null && text.Length > 4000))
                        throw new InvalidOperationException("请提供本页控件编号，输入文字最多 4000 字。");
                    var args = json.Serialize(new { key = controlsKey, id = target, action });
                    string raw = await UntilCanceled(browser.ExecuteScriptAsync(LocateControl + "(" + args + ")"), cancel);
                    var point = json.Deserialize<ControlPosition>(raw);
                    if (point == null || !String.IsNullOrEmpty(point.error))
                        throw new InvalidOperationException(point == null ? "页面已经变化，请重新观察。" : point.error);
                    if (action == "fill" && !String.IsNullOrEmpty(text))
                        await UntilCanceled(browser.CallDevToolsProtocolMethodAsync("Input.insertText", json.Serialize(new { text })), cancel);
                    else if (action == "submit" || action == "fill") {
                        bool enter = action == "submit";
                        string key = enter ? "Enter" : "Backspace";
                        foreach (string phase in new[] {"keyDown", "keyUp"}) {
                            string data = json.Serialize(new { type = phase, key, code = key, windowsVirtualKeyCode = enter ? 13 : 8,
                                text = enter && phase == "keyDown" ? "\r" : "" });
                            await UntilCanceled(browser.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", data), cancel);
                        }
                    } else if (!point.selected) {
                        foreach (string phase in new[] {"mousePressed","mouseReleased"}) {
                            string data = json.Serialize(new {type = phase, point.x, point.y, button = "left", clickCount = 1});
                            await UntilCanceled(browser.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", data), cancel);
                        }
                    }
                }
                await SettlePage(cancel);
                return await ObservePage(1, cancel);
            }, token);
        }
    }
}
