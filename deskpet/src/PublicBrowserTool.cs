using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
            private readonly Dictionary<ChatEntry, object> publicObservations = new Dictionary<ChatEntry, object>();
            private readonly HashSet<string> observedWebLinks = new HashSet<string>(StringComparer.Ordinal);
            private bool searchedPublicly, usedImages;

            private static object PublicBrowserDefinition()
            {
                return new { type = "function", function = new { name = "browse_public_web",
                    description = "用独立访客浏览器打开公开网页，返回实际地址、正文、可跟随的链接和可选图片。可以打开用户给的或你知道的公开网址，按实际链接继续打开下一页，也可以对同一网址读取下一段。本站需要登录时请说明。本人知乎身份和专属内容用已授权的知乎工具。",
                    parameters = new { type = "object", properties = new {
                        url = new { type = "string", description = "要读的绝对 HTTP 或 HTTPS 网址。勿将手记、账户、密钥、对话中的私有内容拼进地址。" },
                        part = new { type = "integer", minimum = 1, description = "从 1 开始的正文分段；仅在上次返回 more 为 true 时读取下一段。" }
                    }, required = new[] { "url" }, additionalProperties = false }
                }};
            }

            internal void CheckUsage(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (publicBrowser == null && !usedImages && !searchedPublicly) return;
                var current = DesktopPreferences.Read(service.DataDirectory);
                if (current == null || publicBrowser != null && !current.AllowPublicBrowsing ||
                    usedImages && current.ImageGrade != UsageGrade.Autonomous ||
                    searchedPublicly && current.SearchGrade != UsageGrade.Autonomous)
                    throw new OperationCanceledException("用量设置已变化，本次工具操作已停止。");
            }

            private bool CanOpenPublicUrl(Uri address)
            {
                // A genuine link can include private-looking identifiers. Only compare model-composed
                // addresses against private context; an ordinary public article needs no prior search.
                if (userText.IndexOf(address.AbsoluteUri, StringComparison.Ordinal) >= 0 ||
                    userText.IndexOf(address.OriginalString, StringComparison.Ordinal) >= 0 ||
                    observedWebLinks.Contains(address.AbsoluteUri) ||
                    receipts.Where(r => r.ReadingScope == null && r.ProfilePermissions == null)
                        .SelectMany(r => ChatSource.Displayed(r.Sources)).Any(s => s.Url == address.AbsoluteUri))
                    return true;
                var parts = Regex.Split(Uri.UnescapeDataString(address.IdnHost + address.PathAndQuery), @"[/?.&#=+]+")
                    .Where(s => s.Length >= 4).ToArray();
                var privateText = PersonalMaterials();
                return !parts.Any(value => privateText.Any(s => s != null && s.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            private async Task<ChatEntry> BrowsePublicAsync(Dictionary<string,object> args, CancellationToken token)
            {
                object raw;
                string url = args.TryGetValue("url", out raw) ? raw as string : null;
                if (!PublicWebsiteSession.AllowedAddress(url)) return Note("未打开。请提供公开网页的完整 HTTP 或 HTTPS 地址。");
                if (!CanOpenPublicUrl(new Uri(url))) return Note("未打开。这个拼出的地址包含来自私有资料的内容，请改用原有公开链接。");
                int part = 1;
                if (args.TryGetValue("part", out raw) && (!(raw is int) || (part = (int)raw) < 1))
                    return Note("未打开。part 须为从 1 开始的整数。");
                if (publicBrowser == null) publicBrowser = service.OpenPublicBrowser(service.DataDirectory);
                CheckUsage(token);
                PublicWebsitePage page;
                try { page = await publicBrowser.ReadAsync(url, part, token).ConfigureAwait(false); }
                catch (Exception e) {
                    token.ThrowIfCancellationRequested();
                    if (!(e is InvalidOperationException || e is TimeoutException || e is IOException)) throw;
                    return Note("公开网页未能读取。" + Clip(e.Message, 240));
                }
                var currentPage = new ChatSource { Kind = "browser", Title = String.IsNullOrWhiteSpace(page.Title) ?
                    new Uri(page.Url).DnsSafeHost : Clip(page.Title, 180), Url = page.Url, Excerpt = Clip(page.Text ?? "", 360) };
                var receipt = Note("已打开《" + currentPage.Title + "》的第 " + part + " 段。");
                receipt.Sources = new List<ChatSource> { currentPage };
                var links = (page.Links ?? new List<ChatSource>()).Where(s => s != null && PublicWebsiteSession.AllowedAddress(s.Url)).ToArray();
                observedWebLinks.Add(page.Url);
                foreach (var link in links) observedWebLinks.Add(link.Url);
                var pictures = new List<object>();
                if (usage.ImageGrade == UsageGrade.Autonomous) {
                    foreach (var candidate in page.Images ?? new List<ChatSource>()) {
                        if (candidate == null || !PublicWebsiteSession.AllowedAddress(candidate.ThumbnailUrl)) continue;
                        var id = "pageimg" + (candidates.Count + 1);
                        candidates.Add(id, candidate);
                        pictures.Add(new { id = id, title = candidate.Title });
                    }
                }
                publicObservations[receipt] = new { url = page.Url, title = currentPage.Title, text = page.Text, part = part,
                    more = page.More, links = links.Select(s => new { title = s.Title, url = s.Url }).ToArray(), images = pictures };
                return receipt;
            }

            public void Dispose()
            {
                if (publicBrowser != null) publicBrowser.Dispose();
            }
        }
    }
}
