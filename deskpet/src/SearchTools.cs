using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        internal static object[] SearchToolDefinitions()
        {
            return new object[] {
                new { type="function", function=new { name="search_public",
                    description="实际发起一次公开检索。对方请你搜、查、试用搜索时就调用，闲聊前缀不影响。按问题选择知乎站内、全网或两者。只查公开主题，不把手记、私人主页、密钥或整段对话当作查词。重试须重新调用。",
                    parameters=new { type="object", properties=new {
                        query=new {type="string",description="用对方说过的公开关键词，可用空格组合重点。对方指向刚才的话题时可以沿用上一轮亲口提到的名字；也可重查以前真正查过的词。"},
                        source=new {type="string",@enum=new[]{"zhihu","web","both"},description="zhihu 为站内，web 为全网，both 为分别查询两个来源。"}
                    },required=new[]{"query","source"},additionalProperties=false }}},
                new { type="function", function=new { name="search_history",
                    description="查看这份手记中最新可见的真实搜索记录。对方问刚才能不能调用、失败还是空结果时用这个工具；只读记录，不重新搜索。没有记录时如实说明。",
                    parameters=new {type="object",properties=new {query=new {type="string",description="可选。指定想核对的旧查词；不指定则查最近一次。"}},
                        additionalProperties=false }}}
            };
        }

        private IEnumerable<ChatEntry> VisibleSearchReplies(StoredPersona owner)
        {
            string scope=Zhihu.ReadingScope;
            return owner.Turns.AsEnumerable().Reverse().Where(r=>r.Role=="assistant" && !r.ExcludeFromContext &&
                r.SearchAttempts!=null && r.SearchAttempts.Any(a=>a!=null) && CanUseProfileEntry(r,scope) && !HiddenReadingEvidence(owner,r));
        }

        private ChatEntry SearchHistoryResult(StoredPersona owner,string query)
        {
            var result=new ChatEntry {Role="assistant"};
            foreach (var reply in VisibleSearchReplies(owner)) {
                var rows=reply.SearchAttempts.Where(a=>a!=null && (String.IsNullOrWhiteSpace(query) ||
                    (a.Query??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
                if (rows.Count==0) continue;
                var stamp=reply.SentAtUtc;
                result.Content="这是一轮已保存的搜索记录，查询记录本身没有重发搜索。"+
                    (stamp.HasValue ? "回执时间（北京）"+BeijingTime.FromUtc(stamp.Value).ToString("yyyy-MM-dd HH:mm")+"。" : "")+
                    "\n"+String.Join("\n",rows.Select(a=>a.Describe()));
                result.ReadingScope=reply.ReadingScope;
                result.ProfilePermissions=reply.ProfilePermissions;
                result.ProfileWebOwner=reply.ProfileWebOwner;
                result.MemoryIds=reply.MemoryIds;
                // Mixed profile/search results can include sources unrelated to the filtered search.
                if (reply.ProfilePermissions==null && reply.ProfileRequestKey==null && rows.Count==reply.SearchAttempts.Count)
                    result.Sources=ChatSource.Displayed(reply.Sources).ToList();
                return result;
            }
            result.Content="这份手记中没有可核实的对应搜索记录，无法据此判定那次接口有没有返回结果。";
            return result;
        }

        private static string SearchTopicText(string text)
        {
            return Regex.Replace((text??"").Normalize(),"[\\s《》「」『』“”]+","").ToLowerInvariant();
        }

        private static string PreviousPublicWords(StoredPersona owner,string current)
        {
            if (owner.Turns.Count<2 || !Regex.IsMatch(current??"", @"刚才|刚刚|方才|刚(?:说|聊|提)|上(?:一)?(?:句|条|轮)|前面|先前|那个|哪一(?:个|部)|那部|那本|这个|这部|这本"))
                return null;
            var user=owner.Turns[owner.Turns.Count-2];
            var reply=owner.Turns[owner.Turns.Count-1];
            if (user.Role!="user" || reply.Role!="assistant" || user.ExcludeFromContext || reply.ExcludeFromContext ||
                user.ForwardedQuote || user.PictureId!=null || user.DiscussionExcerpt!=null ||
                reply.ReadingScope!=null || reply.ProfilePermissions!=null || reply.Sources!=null) return null;
            string words=user.Content??"";
            // Only the last direct user message may supply a new name. A private/quoted turn is excluded as a whole,
            // including clauses after a comma. Neither answers nor names found in memory enter this list.
            if (words.Length>180 || PrivateDetails.IsMatch(words) || SearchConversationRequest.QuotedOrDeclined(words) ||
                Regex.IsMatch(words, @"[「」“”""【】]|我(?:叫|姓|住在)|同事|同学|室友|邻居|朋友叫|内部|私密|秘密|保密|待办|手记|收藏夹|私信|病历|通讯录")) return null;
            return SearchConversationRequest.CleanPublicTopic(words).Length>0 ? SearchTopicText(words) : null;
        }

        private bool IsPublicSearchTopic(string query,string userText,StoredPersona owner)
        {
            // The model can split/reorder the user's words. Account pages, agenda and memories in the
            // chat context are not outbound queries. Later turns may reuse already-public search terms.
            var allowed=Regex.Split(userText??"", "[，,。！？?!；;\\r\\n]+")
                .Where(s=>!String.IsNullOrEmpty(SearchConversationRequest.CleanPublicTopic(s)))
                .Select(SearchTopicText).ToList();
            string previous=PreviousPublicWords(owner,userText);
            if (previous!=null) allowed.Add(previous);
            foreach (var reply in VisibleSearchReplies(owner)) {
                allowed.AddRange(reply.SearchAttempts.Where(a=>a!=null && a.Outcome!="unsent").Select(a=>SearchTopicText(a.Query)));
                if (reply.ProfilePermissions==null && reply.ProfileRequestKey==null)
                    allowed.AddRange(ChatSource.Displayed(reply.Sources).Select(s=>SearchTopicText(s.Title)));
            }
            return query.Split((char[])null,StringSplitOptions.RemoveEmptyEntries)
                .Select(SearchTopicText).All(term=>term.Length>0 && allowed.Any(s=>s.Contains(term)));
        }

        internal async Task<ChatEntry> RunSearchToolAsync(string name,Dictionary<string,object> args,StoredPersona owner,
            string userText,int revision,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CheckZhihuAccount(revision,token);
            object value;
            string input=args!=null && args.TryGetValue("query",out value) ? value as string : null;
            if (name=="search_history") return SearchHistoryResult(owner,(input??"").Trim());
            string source=args!=null && args.TryGetValue("source",out value) ? value as string : null;
            if (name!="search_public" || (source!="zhihu" && source!="web" && source!="both"))
                return new ChatEntry {Role="assistant",Content="未发出搜索。source 必须选择 zhihu、web 或 both。"};
            string query=SearchConversationRequest.CleanPublicTopic(input??"");
            bool site=source!="web", web=source!="zhihu";
            if (query.Length==0 || !IsPublicSearchTopic(query,userText,owner)) {
                const string reason="请沿用对方亲口提到的公开名字或已有公开查词重试，不要擅自扩写；资料不明确时先问对方。";
                var rejected=new ChatEntry {Role="assistant",Content="未发出搜索。"+reason};
                if (site) SearchAttempt.Save(rejected,SearchAttempt.Site,"（未发送）","unsent",0,reason);
                if (web) SearchAttempt.Save(rejected,WebSearch.ProviderName(false),"（未发送）","unsent",0,reason);
                return rejected;
            }
            return await SearchProvidersAsync(query,query,site,web,revision,token).ConfigureAwait(false);
        }
    }
}
