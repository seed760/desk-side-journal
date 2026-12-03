using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed partial class ZhihuChatRequest
    {
        internal const string Overview = "*";
        private static readonly KeyValuePair<string,string>[] ProfileTerms = {
            Term("followedCollections","关注的?收藏夹"), Term("followedColumns","关注的?专栏"),
            Term("followedTopics","(?:关注|订阅)的?话题"), Term("subscriptions","(?:关注|订阅)的?问题|问题订阅|订阅"),
            Term("followees","关注的?(?:人|用户|作者)|关注列表|关注"),
            Term("votes","(?:赞同|赞过|点(?:过|了)(?:的)?赞|点赞)(?:过|了)?"), Term("activities","(?:最近)?动态"),
            Term("answer","回答"), Term("question","提问|提出的问题"), Term("article","文章"),
            Term("zvideo","视频"), Term("columns","专栏"), Term("pin","想法"), Term("highlights","划线|划过的线"),
            Term("favorites","(?:公开)?收藏夹?")
        };
        private static KeyValuePair<string,string> Term(string key,string pattern)
        { return new KeyValuePair<string,string>(key,pattern); }

        private static ZhihuChatRequest ParseProfile(string input, List<ChatEntry> history, string scope, string webOwner)
        {
            var explicitKey = ProfileSubject(input, false);
            if (explicitKey != null) return Create(ZhihuChatAction.Profile, explicitKey);
            var section = ProfileSubject(input, true);
            if (section == null && !ProfileRetry(input)) return null;
            var prior = PreviousProfileSubject(history, scope, webOwner);
            return prior == null ? null : Create(ZhihuChatAction.Profile, section ?? prior);
        }

        private static string PreviousProfileSubject(List<ChatEntry> history, string scope, string webOwner)
        {
            // Legacy model answers have no tool marker. Walk back through consecutive user retries
            // and section changes to a real user request. Assistant prose cannot authorize a read.
            string section = null;
            for (int i = history == null ? -1 : history.Count - 2; i >= 0; i -= 2) {
                var question = history[i];
                var reply = history[i + 1];
                if (question.Role != "user" || reply.Role != "assistant" || question.PictureId != null ||
                    question.DiscussionExcerpt != null || question.ExcludeFromContext || reply.Silent ||
                    reply.ReadingScope != null && reply.ReadingScope != scope ||
                    reply.ProfileWebOwner != null && reply.ProfileWebOwner != webOwner) break;
                var key = reply.ProfileRequestKey ?? ProfileSubject(question.Content, false);
                if (key != null) return section ?? (key=="website" ? ChooseProfileSection : key);
                if (ProfileRetry(question.Content)) continue;
                var fragment = ProfileSubject(question.Content, true);
                if (fragment == null) break;
                if (section == null) section = fragment;
            }
            return null;
        }

        private static bool ProfileRetry(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 80) return false;
            var text = ProfileText(input);
            text = Regex.Replace(text, @"^(?:我(?:刚刚?|现在|已经)?(?:重新)?(?:登(?:录|上)(?:知乎)?|开(?:了|好)?(?:查看)?权限|打开(?:了)?权限|授权)|(?:查看)?权限(?:我)?(?:刚刚?|已经|现在)?(?:开启|开好|打开|开|授权))(?:好了|好|了)?", "");
            // Repeated spoken nudges such as “现在呢，现在呢？” still request one fresh read.
            text = Regex.Replace(text, @"(?<nudge>现在呢|这次呢|现在可以了吗|能看到了吗|再看看)\k<nudge>+", "${nudge}");
            return RetryQuestion.IsMatch(text);
        }

        private static readonly Regex RetryQuestion = new Regex(
            @"^(?:那(?:么)?|嗯)?" +
            @"(?:(?:现在|这次|这回|刚才)(?:呢|了)?(?:你)?(?:还是|已经)?(?:能不能|可以|能|还)?(?:看得到|看不到|看到|看见|读到|打开|进去)?(?:了吗|了没|了|吗|么|呢|呀|啊)?|" +
            @"(?:你)?(?:还是|现在)?(?:能不能|可不可以|可以|能|还)?(?:看得到|看不到|看到|看见|读到|进去)(?:了吗|了没|了|吗|么|呢|呀|啊)?|" +
            @"(?:你)?(?:重新|再)?(?:帮我)?(?:看看|看下|看一下|试试|试一下|刷新一下)(?:呢|吧|呀)?|(?:好了|可以了|行了)吗)$");

        private static string ProfileText(string input)
        {
            return Regex.Replace(input.Trim(), @"[\s？?，,。！!~～]", "").Replace("看的到","看得到");
        }

        // Isolate the actual subject before classifying it. Conversational lead-ins, ability
        // questions and final particles can vary independently on either side of the subject.
        // Only consume an anchored sequence of known words; a quotation, denial or third party
        // must not become permission to read the owner's data just because it contains “我的主页”.
        private const string OpeningWord = @"(?:怎么样|结果呢|请问|麻烦|为什么|为啥|怎么就|怎么|那么|那|所以|现在|目前|这次|这回|嗯嗯|嗯|好的|好吧|好|请)";
        private const string AccessModifier = @"(?:你(?:们|这边|那边)?|刚才|现在|目前|这次|这回|还是|仍然|依然|已经|还|终于|到底|就|都|可不可以|能不能|是不是|能否|可以|没法|无法|不能|能|直接|主动|重新|再|试着|帮我|给我)";
        private const string AccessVerb = @"(?:看不看得到|看得到|看得见|看不到|看不见|看见|看到|看一下|看一眼|看看|查看|读取|读不到|读到|打开|访问|浏览|列出|看)";
        private const string EndParticle = @"(?:了没(?:有)?|了)?(?:吗|呢|(?<!什)么|嘛|吧|呀|啊)?";
        private static readonly Regex ProfileOpening = new Regex(@"^(?>" + OpeningWord + ")+");
        private static readonly Regex AccessBeforeSubject = new Regex(@"^(?>" + AccessModifier + ")*" + AccessVerb + @"(?:一下)?");
        private static readonly Regex AccessAfterSubject = new Regex(@"(?:呢|吗|嘛|么|吧|呀|啊)?(?>" + AccessModifier + ")*" +
            AccessVerb + @"(?:了没(?:有)?|没(?:有)?|了)?(?:吗|呢|么|嘛|吧|呀|啊)?$");
        private static readonly Regex FinalParticles = new Regex(EndParticle + "$");

        private static string ProfileSubject(string input, bool continuing)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 160) return null;
            string text = ProfileText(input);
            text = Regex.Replace(text, @"^(?:现在)?(?:还是|仍然)?看不到(?:了)?吗(?:那么|那)", "");
            text = ProfileOpening.Replace(text, "");
            var leadingAccess = AccessBeforeSubject.Match(text);
            if (leadingAccess.Success) {
                text = text.Substring(leadingAccess.Length);
                if (leadingAccess.Value.Contains("帮我"))
                    text = Regex.Replace(text, @"^自己(?:的)?知乎主页", "我的知乎主页");
            }
            text = AccessAfterSubject.Replace(text, "");
            text = FinalParticles.Replace(text, "");
            if (Regex.IsMatch(text, @"^我(?:最近|之前|以前)?关注(?:了|过)?(?:谁|哪些(?:人|用户|作者))(?:呢|了|呀|啊)?$")) return "followees";
            bool owner = Regex.IsMatch(text, @"^我(?:的)?(?:在)?(?:知乎|(?:个人)?主页)") ||
                Regex.IsMatch(text, @"^我(?:的)?主业(?:上|里|的)?(?:其他|其它|内容|栏目)") ||
                Regex.IsMatch(text, @"^我(?:的)?(?:最近|以前|之前)?(?:赞同|点赞|赞过|点过赞)(?:过|了)?的(?:[那这](?:篇|些))?(?:帖子|回答|文章|内容)") ||
                Regex.IsMatch(text, @"^知乎(?:上)?我的");
            if (!owner && (!continuing || Regex.IsMatch(text, @"^(?:他|她|别人|你的|不要|先别|别)"))) return null;
            text = Regex.Replace(text, @"^(?:知乎(?:上)?我的|我(?:的)?(?:在)?(?:知乎)?(?:里|上)?(?:的)?(?:(?:个人)?(?:主页|主业))?(?:上|中|里)?(?:的)?)", "");
            if (Regex.IsMatch(text, @"^(?:最近|之前|以前)?(?:关注(?:了|过)?(?:谁|哪些(?:人|用户|作者)))(?:呢|了|呀|啊)?$")) return "followees";
            if (Regex.IsMatch(text, @"^(?:最近|之前|以前)?(?:点(?:过|了)?(?:哪些|什么)赞|(?:赞同|点赞|赞)(?:过|了)?(?:什么|哪些)(?:帖子|回答|文章|内容)?)(?:呢|呀|啊)?$")) return "votes";
            if (Regex.IsMatch(text, @"^(?:(?:还|都|能|可以|看|看到|查看|其他|其它|什么|哪些|有|的|里面|全部|所有)*(?:信息|栏目|板块|部分|内容|东西)?(?:呢|吗|么|嘛|吧)?)$"))
                return owner && (input.Contains("主页") || input.Contains("主业") || text.Length > 0) ? Overview : null;
            foreach (var term in ProfileTerms)
            {
                if (!Regex.IsMatch(text, @"^(?:最近|以前|之前|已经)?(?:发表过?的?|发布过?的?|发过的?|写过的?|写的|的)?(?:" + term.Value +
                    @")(?:过|了)?(?:里|里面|中)?(?:的)?(?:[那这](?:篇|些))?(?:帖子|回答|文章|内容|记录|东西|列表|用户)?(?:都)?(?:有什么|有哪些|有谁)?(?:呢|吗|么|嘛|吧)?$")) continue;
                // Existing collection commands also understand keyword searches and explicit synchronization.
                if (term.Key == "favorites" && !input.Contains("主页") && !input.Contains("主业") && input.Contains("我")) return null;
                return term.Key;
            }
            return null;
        }
    }

    public sealed partial class CompanionService
    {
        internal bool CanUseProfileEntry(ChatEntry entry, string scope)
        {
            return (entry.ReadingScope == null || entry.ReadingScope == scope) &&
                (!ZhihuAccountService.UsesWebProfile(entry.ProfilePermissions) ||
                    entry.ProfileWebOwner != null && entry.ProfileWebOwner == Zhihu.ProfileWebOwner) &&
                (entry.ProfilePermissions == null || entry.ProfilePermissions.All(key=>Zhihu.ProfileAccess(key) &&
                    (ZhihuAccountService.IsWebsitePermission(key) || scope != null && entry.ReadingScope==scope)));
        }

        // Limit private source material to questions that continue the discussion. Otherwise each
        // ordinary reply would inherit its predecessor's permissions indefinitely.
        private static bool ContinuesProfileDiscussion(string input, HashSet<string> terms, ChatEntry answer, bool recent)
        {
            if (recent && (NumberedSourceQuestion.IsMatch(input) || EmptyFollowup.IsMatch(input) ||
                Regex.IsMatch(input, @"刚才|上面|其中|这[几篇条个些]|那[几篇条个些]|(?:你|怎么看|你怎么)觉得|继续|接着(?:说|聊|讲)|详细|具体|总结|说说|讲讲|为什么|然后呢|还有呢"))) return true;
            return terms.Intersect(Terms(answer.Content), StringComparer.OrdinalIgnoreCase).Take(2).Count() == 2;
        }

        private async Task<ChatEntry> LookupProfileAsync(string key, int revision, CancellationToken token)
        {
            ChatEntry answer;
            if (!Zhihu.IsConnected) answer = ZhihuAnswer("还没有连接你的知乎账号。先去「设置 → 知乎」填入 Access Secret，再选允许我看的主页栏目。");
            else if (Zhihu.ReadingScope == null) answer = ZhihuAnswer("知乎的授权已失效。请在「设置 → 知乎」重新连接本人账号后再试。");
            else if (key == ZhihuChatRequest.Overview)
            {
                var enabled = ZhihuAccountService.ProfileSources.Where(s => Zhihu.ProfileAccess(s.Key)).ToList();
                if (enabled.Count == 0) answer = ZhihuAnswer("知乎账号已连接。主页栏目目前都关着，可以在「设置 → 知乎」选想给我看的那几项。");
                else
                {
                    string permissions = "你允许我看" + String.Join("、", enabled.Select(s => s.Label)) + "。";
                    // Try at most two sections. Official creator lists are fast and do not need a separate web login.
                    var sample = enabled.OrderBy(s => s.Key == "answer" ? 0 : s.Key == "followees" ? 1 :
                        s.Key == "favorites" ? 4 : s.Web ? 3 : 2).Take(2);
                    var checkedSections = new List<string>();
                    answer = null;
                    foreach (var section in sample)
                    {
                        answer = await ReadChatSection(section, revision, token).ConfigureAwait(false);
                        if (answer.Sources != null && answer.Sources.Count > 0) break;
                        checkedSections.Add(answer.Content);
                    }
                    answer.Content = permissions + "\n" + String.Join("\n",checkedSections.Concat(
                        answer.Sources == null ? Enumerable.Empty<string>() : new[] { answer.Content })) +
                        "\n想看哪一栏，可以直接告诉我。";
                }
            }
            else
            {
                var section = ZhihuAccountService.ProfileSources.First(s => s.Key == key);
                answer = Zhihu.ProfileAccess(key) ? await ReadChatSection(section, revision, token).ConfigureAwait(false) :
                    ZhihuAnswer("「" + section.Label + "」的查看权限关着。可以在「设置 → 知乎」允许查看后，跟我说「现在呢」。");
            }
            CheckZhihuAccount(revision, token);
            answer.ProfileRequestKey = key;
            return answer;
        }

        private async Task<ChatEntry> ReadChatSection(ZhihuProfileSource section, int revision, CancellationToken token)
        {
            List<ZhihuPost> posts;
            try { posts = await Zhihu.ReadProfileSourceAsync(section.Key, token, revision).ConfigureAwait(false); }
            catch (Exception ex) {
                if (!(ex is InvalidOperationException || ex is TimeoutException || ex is IOException || ex is InvalidDataException)) throw;
                CheckZhihuAccount(revision, token);
                return ZhihuAnswer("这次没读到「" + section.Label + "」。" + ex.Message);
            }
            CheckZhihuAccount(revision, token);
            var rows = posts.Where(p => p != null && !String.IsNullOrWhiteSpace(p.Title) && ZhihuOfficialClient.IsChatSourceUrl(p.Url))
                .Take(section.Key == "votes" ? 2 : 3).ToList();
            if (rows.Count == 0) return ZhihuAnswer("这次查看的「" + section.Label + "」页面里没有读到可显示的条目。");
            string text = "我在你的「" + section.Label + "」里" + (section.Key == "votes" ? "抽看" : "读到") + "了这些：\n" +
                String.Join("\n", rows.Select((p,i) => (i+1) + ". " + Clip(p.Title,100) +
                    (String.IsNullOrWhiteSpace(p.Summary) ? "" : "\n   " + Clip(p.Summary,72))));
            var answer = ZhihuAnswer(text,rows);
            answer.ProfilePermissions = new[] { section.Key }.Concat(section.Key == "activities" ?
                rows.Select(p => p.ActivitySource) : Enumerable.Empty<string>()).Distinct().ToArray();
            return answer;
        }
    }
}
