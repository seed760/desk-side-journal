using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal interface IPublicWebsiteSession : IDisposable
    {
        Task<PublicWebsitePage> ReadAsync(string url, int part, CancellationToken token);
        Task<ChatImageAttachment> FetchImageAsync(ChatSource candidate, CancellationToken token);
    }

    public sealed partial class CompanionService
    {
        internal Func<string, IPublicWebsiteSession> OpenPublicBrowser = dir => new PublicWebsiteSession(dir);

        private sealed partial class ChatToolConversation : IDisposable
        {
            private IPublicWebsiteSession publicBrowser;
            private readonly List<ChatSource> visits = new List<ChatSource>();
            private readonly Dictionary<string,string> pageImages = new Dictionary<string,string>(StringComparer.Ordinal);
            private readonly Dictionary<ChatEntry, object> publicObservations = new Dictionary<ChatEntry, object>();
            private bool searchedPublicly, usedImages, usedPublicHistoryOrBrowser;

            private static object PublicBrowserDefinition()
            {
                return new { type = "function", function = new { name = "browse_public_web",
                    description = "操作你的公开网页浏览器。open 打开网址；observe 重看当前页；click 点控件；fill 填搜索框；submit 在搜索框按回车；scroll 上下滚动；back 后退。history 可找回以前打开的网页和用户贴过的网址，可按站名、域名或标题查。每一步按最新页面决定接下来怎么做。",
                    parameters = new { type = "object", properties = new {
                        action = new { type = "string", @enum = new[] { "open","observe","click","fill","submit","scroll","back","history" } },
                        url = new { type = "string", description = "open 的完整 HTTP 或 HTTPS 网址。" },
                        target = new { type = "string", description = "click、fill、submit 使用最新 controls 中的 id。scroll 填 up 或 down。" },
                        text = new { type = "string", description = "fill 输入的文字；history 可填写要找的站名或域名片段，留空列出最近记录。" },
                        part = new { type = "integer", minimum = 1, description = "open 的正文段或 history 的页码，从 1 开始。" }
                    }, additionalProperties = false }
                }};
            }

            internal void CheckUsage(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (!usedPublicHistoryOrBrowser && !usedImages && !searchedPublicly) return;
                var current = DesktopPreferences.Read(service.DataDirectory);
                if (current == null || usedPublicHistoryOrBrowser && !current.AllowPublicBrowsing ||
                    usedImages && current.ImageGrade != UsageGrade.Autonomous ||
                    searchedPublicly && current.SearchGrade != UsageGrade.Autonomous)
                    throw new OperationCanceledException("用量设置已变化，本次工具操作已停止。");
            }

            private async Task<ChatEntry> BrowsePublicAsync(Dictionary<string,object> args, CancellationToken token)
            {
                object raw;
                string url = args.TryGetValue("url", out raw) ? raw as string : null;
                string action = args.TryGetValue("action", out raw) ? raw as string : "open";
                string target = args.TryGetValue("target", out raw) ? raw as string : null;
                string text = args.TryGetValue("text", out raw) ? raw as string : null;
                int part = 1;
                if (args.TryGetValue("part", out raw) && (!(raw is int) || (part = (int)raw) < 1))
                    return Note("未打开。part 须为从 1 开始的整数。");
                usedPublicHistoryOrBrowser = true;
                CheckUsage(token);
                if (action == "history") return BrowserHistory(text,part);
                if (action == "open") {
                    if (!PublicWebsiteSession.AllowedAddress(url)) return Note("未打开。请提供公开网页的完整 HTTP 或 HTTPS 地址。");
                    if (publicBrowser == null) publicBrowser = service.OpenPublicBrowser(service.DataDirectory);
                } else if (publicBrowser == null) return Note("当前还没有打开网页。可以先用 history 找回网址，再用 open 打开。");
                PublicWebsitePage page;
                try {
                    if (action == "open") page = await publicBrowser.ReadAsync(url, part, token).ConfigureAwait(false);
                    else {
                        var controls = publicBrowser as IPublicWebsiteControls;
                        if (controls == null) return Note("当前浏览器没有提供页面操作。");
                        page = await controls.InteractAsync(action,target,text,token).ConfigureAwait(false);
                    }
                }
                catch (Exception e) {
                    token.ThrowIfCancellationRequested();
                    if (!(e is InvalidOperationException || e is TimeoutException || e is IOException)) throw;
                    return Note("公开网页未能读取。" + Clip(e.Message, 240));
                }
                var currentPage = new ChatSource { Kind = "browser", Title = String.IsNullOrWhiteSpace(page.Title) ?
                    new Uri(page.Url).DnsSafeHost : Clip(page.Title, 180), Url = page.Url, Excerpt = Clip(page.Text ?? "", 360) };
                var receipt = Note("当前页面《" + currentPage.Title + "》");
                visits.RemoveAll(s => s.Url == page.Url);
                visits.Add(new ChatSource {Title=currentPage.Title, Url=page.Url, Kind="browser"});
                receipt.Sources = new List<ChatSource> { currentPage };
                var links = (page.Links ?? new List<ChatSource>()).Where(s => s != null && PublicWebsiteSession.AllowedAddress(s.Url)).ToArray();
                var pictures = new List<object>();
                if (usage.ImageGrade == UsageGrade.Autonomous) {
                    foreach (var candidate in page.Images ?? new List<ChatSource>()) {
                        if (candidate == null || !PublicWebsiteSession.AllowedAddress(candidate.ThumbnailUrl)) continue;
                        string id, key = page.Url + "\n" + candidate.ThumbnailUrl;
                        if (!pageImages.TryGetValue(key, out id)) {
                            id = "pageimg" + (candidates.Count + 1);
                            candidates.Add(id, candidate);
                            pageImages.Add(key,id);
                        }
                        pictures.Add(new { id = id, title = candidate.Title });
                    }
                }
                var controlsOnPage = page.Controls ?? new List<PublicWebsiteControl>();
                publicObservations[receipt] = new { url = page.Url, title = currentPage.Title, text = page.Text, part = part,
                    more = page.More, links = links.Select(s => new { title = s.Title, url = s.Url }).ToArray(), images = pictures,
                    controls = controlsOnPage.Select(c => new {id=c.Id, role=c.Role, name=c.Name}).ToArray() };
                return receipt;
            }

            public void Dispose()
            {
                if (publicBrowser != null) publicBrowser.Dispose();
            }
        }
    }
}
