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
                    description="按你的判断检索知乎、全网或两个来源。搜索站只收到 query；结合上下文提炼公开主题，勿外发密钥或私人记录。重试须重新调用。",
                    parameters=new { type="object", properties=new {
                        query=new {type="string",description="你拟定的查词。可组合角色与作品、使用译名或别名、加引号或站点限定，并按返回结果换词。"},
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

        private static readonly Regex SearchCredential = new Regex(
            @"\b(?:sk-|ghp_)[a-z0-9_-]{16,}|\bBearer\s+[a-z0-9._~+/=-]{16,}|(?:api[ _-]?key|access[ _-]?secret|password|密码|密钥)\s*[:=：]\s*\S+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string SearchArgumentError(string query,int maxLength)
        {
            if (String.IsNullOrWhiteSpace(query) || query.Length>maxLength || query.Any(Char.IsControl))
                return "query 须为 1 至 "+maxLength+" 字的单行搜索词。";
            if (SearchCredential.IsMatch(query)) return "搜索词含有凭据，请去掉凭据后重试。";
            return null;
        }

        internal async Task<ChatEntry> RunSearchToolAsync(string name,Dictionary<string,object> args,StoredPersona owner,
            int revision,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CheckZhihuAccount(revision,token);
            object value;
            string input=args!=null && args.TryGetValue("query",out value) ? value as string : null;
            if (name=="search_history") return SearchHistoryResult(owner,(input??"").Trim());
            string source=args!=null && args.TryGetValue("source",out value) ? value as string : null;
            if (name!="search_public" || (source!="zhihu" && source!="web" && source!="both"))
                return new ChatEntry {Role="assistant",Content="未发出搜索。source 必须选择 zhihu、web 或 both。"};
            string query=(input??"").Trim();
            bool site=source!="web", web=source!="zhihu";
            string reason=SearchArgumentError(query,web ? 180 : 500);
            if (reason!=null) {
                var rejected=new ChatEntry {Role="assistant",Content="未发出搜索。"+reason};
                if (site) SearchAttempt.Save(rejected,SearchAttempt.Site,"（未发送）","unsent",0,reason);
                if (web) SearchAttempt.Save(rejected,WebSearch.ProviderName(false),"（未发送）","unsent",0,reason);
                return rejected;
            }
            return await SearchProvidersAsync(query,query,site,web,revision,token).ConfigureAwait(false);
        }
    }
}
