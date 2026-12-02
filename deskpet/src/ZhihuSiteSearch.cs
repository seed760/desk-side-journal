using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed partial class ZhihuChatRequest
    {
        internal string Question;
        private const string Site = @"知乎(?:站内|上面|里边|里面|里|上)?";
        private const string Again = @"(?:继续|接着|重新|再一次|再|试着|试试)?";
        private const string Verb = @"(?:搜索|搜寻|搜搜|搜|查找|查查|查|找找|找)(?:一下|一搜|一查|一找|一遍|一回|一次|下|看)?";
        private const string ObjectStart = @"[\s:：，,]*(?:有关|关于|关键词(?:是|为)?|关键字(?:是|为)?)?[\s:：]*";
        private static readonly Regex SiteFirst = new Regex(@"^(?:" + Again + @"(?:去|在|从|到)?" + Site +
            @"(?:帮我|给我)?(?:再|继续|重新)?" + Verb + "|" + Again + Verb + @"\s*(?:一下)?\s*" + Site + @"(?:的)?)" + ObjectStart + @"(?<q>.*)$");
        private static readonly Regex SiteLast = new Regex(@"^" + Again + Verb + ObjectStart + @"(?<q>.+?)(?:在" + Site +
            @"(?:的|上的)?|的知乎)(?:相关)?(?:帖子|讨论|回答|文章|评价|内容|原帖)(?<tail>.*)$");
        private static readonly Regex CallSite = new Regex(@"^(?:用(?:一下)?|调(?:用|起)(?:一下)?)" + Site +
            @"(?:的)?(?:搜索|站内搜)(?:接口|功能|工具)?(?:来)?[\s，,：:]*(?:" + Verb + ")?" + ObjectStart + @"(?<q>.*)$");
        private static readonly Regex ContinueSite = new Regex(@"^" + Again + Verb + ObjectStart + @"(?<q>.*)$");
        private static readonly Regex RetryOnly = new Regex(@"^(?:再试一次|再试试看|再试一遍|重试|重新试一下|继续搜(?:索)?|(?:你)?再搜(?:索)?(?:一次|一下|一遍|一回)?)(?:吧|吗|呢)?$");
        private static readonly Regex SearchProbe = new Regex(@"^(?:是测试|测试一下|我在测试|我想测试|想试试|试试)?[\s，,]*(?:看(?:看)?你)?(?:能不能|能否|可以|能)?(?:调用|调起|使用|用)知乎(?:的)?搜索(?:接口|功能|工具)?(?:$|[\s，,。?？]+(?:看|能|如实|实际|请|试))");
        private static readonly Regex TailInstruction = new Regex(
            @"(?:[\s，,。；;、]+|(?=然后|顺便))(?=(?:看看?|试试)(?:有无|是否|能否|能不能|有没有|会不会|能搜|返回|结果|搜不搜)|" +
            @"(?:能否|能不能|是否)(?:调起|调用|搜到|找到|返回|读出)|(?:有无|有没有)返回值|(?:然后|顺便)(?:再|帮我)?(?:说|总结|概括|归纳|告诉|看看)|" +
            @"(?:帮我|请|再)?(?:总结|概括|归纳|整理|给我结论|告诉我结论|给个结论|说说|读出结论|发我链接|附上链接)|根据(?:搜索)?结果|如实(?:回答|说))");
        private static readonly Regex WantsAnswer = new Regex(@"结论|总结|概括|归纳|整理|说说|(?:回答|告诉我).{0,14}(?:为什么|是谁|什么|怎么样|如何)|对比");

        private static string SearchTopic(Match match)
        {
            string text = (match.Groups["q"].Value + match.Groups["tail"].Value).Trim();
            // Leave instructions inside a quoted title alone; a later qualifying clause may be trimmed.
            int afterTitle = text.StartsWith("「") ? text.IndexOf('」') + 1 : text.StartsWith("“") ? text.IndexOf('”') + 1 :
                text.StartsWith("『") ? text.IndexOf('』') + 1 : text.StartsWith("\"") ? text.IndexOf('"',1) + 1 : 0;
            var tail = TailInstruction.Match(text,afterTitle);
            if (tail.Success) text = text.Substring(0, tail.Index);
            text = Regex.Replace(text, @"[。！？?!，,\s]*(?:好吗|行吗|可以吗|吧)[。！？?!\s]*$", "").Trim();
            text = Regex.Replace(text, @"(?:相关的|的相关|的)(?:知乎)?(?:帖子|讨论|文章|回答)$", "");
            return text.Trim(' ', '\t', '\r', '\n', '：', ':', '，', ',', '。', '「', '」', '“', '”', '"', '『', '』');
        }

        private static ZhihuChatRequest ParseSiteSearch(string text, List<ChatEntry> history, string scope)
        {
            var explicitSearch = SiteFirst.Match(text);
            if (!explicitSearch.Success) explicitSearch = SiteLast.Match(text);
            if (!explicitSearch.Success) explicitSearch = CallSite.Match(text);
            var request = Create(ZhihuChatAction.Search, "");
            request.Question = text;
            request.WantsConclusion = WantsAnswer.IsMatch(text);
            if (explicitSearch.Success) {
                request.Query = SearchTopic(explicitSearch);
                if (request.Query == "她" || request.Query == "它" || request.Query == "这个" || request.Query == "刚才那个" ||
                    (request.Query.Length == 0 && Regex.IsMatch(text,@"继续|再|重新"))) {
                    bool pendingConclusion;
                    request.Query = PreviousSiteQuery(history,scope,out pendingConclusion) ?? "";
                }
                return request;
            }
            // A named destination or a request for a picture takes precedence over the previous site.
            var alternative = WebChatRequest.Parse(text,null);
            if (alternative != null && (alternative.Images || alternative.LinksOnly ||
                Regex.IsMatch(text,@"全网|联网|互联网上|网上|网页"))) return null;
            var follow = ContinueSite.Match(text);
            bool diagnostic = SearchProbe.IsMatch(text);
            if (!follow.Success && !diagnostic && !RetryOnly.IsMatch(text)) return null;
            bool waitingForConclusion;
            string previous = PreviousSiteQuery(history,scope,out waitingForConclusion);
            if (previous == null && !diagnostic) return null;
            request.Query = diagnostic || RetryOnly.IsMatch(text) ? previous ?? "" : SearchTopic(follow);
            if (request.Query.Length == 0 || request.Query == "她" || request.Query == "这个" || request.Query == "刚才那个")
                request.Query = previous ?? "";
            if (waitingForConclusion && request.Query.Length != 0 && !diagnostic && !request.WantsConclusion) {
                request.WantsConclusion = true;
                request.Question = "请根据知乎返回的摘录，总结「" + request.Query + "」。";
            }
            return request;
        }

        private static string PreviousSiteQuery(List<ChatEntry> history, string scope, out bool waitingForConclusion)
        {
            waitingForConclusion = false;
            if (history == null) return null;
            bool sawSite = false;
            for (int i = history.Count - 2; i >= Math.Max(0, history.Count - 6); i -= 2) {
                var user = history[i];
                var reply = history[i+1];
                if (user.Role != "user" || reply.Role != "assistant" || user.PictureId != null || user.ForwardedQuote ||
                    user.DiscussionExcerpt != null || user.ExcludeFromContext || reply.ReadingScope != null && reply.ReadingScope != scope)
                    break;
                if (reply.WebQuery != null) break;
                // Old versions sometimes answered in ordinary chat. Only the user's own explicit
                // site/topic can restore that intent; invented results in an assistant reply cannot.
                string prior = Regex.Replace((user.Content ?? "").Trim(), @"^(?:你|去帮我|帮我|请|可以|能不能)+", "");
                bool probe = SearchProbe.IsMatch(prior);
                // Carry only the requested operation across the adjacent keyword clarification.
                // Older releases have no receipt marker, so accept a user's own explicit probe there too.
                if (i == history.Count - 2 && probe && String.IsNullOrEmpty(reply.ZhihuSearchQuery))
                    waitingForConclusion = WantsAnswer.IsMatch(prior);
                if (reply.ZhihuSearchQuery != null) return reply.ZhihuSearchQuery;
                var direct = SiteFirst.Match(prior);
                if (!direct.Success) direct = SiteLast.Match(prior);
                if (!direct.Success) direct = CallSite.Match(prior);
                if (direct.Success) return SearchTopic(direct);
                if (probe) { sawSite = true; continue; }
                break;
            }
            return sawSite ? "" : null;
        }
    }
}
