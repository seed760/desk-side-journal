using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed class SearchAttempt
    {
        public string Provider { get; set; }
        public string Query { get; set; }
        public string PublicQuestion { get; set; }
        public string Outcome { get; set; }
        public int ResultCount { get; set; }
        public string Detail { get; set; }
        internal const string Site = "知乎站内搜索";

        internal static ChatEntry Save(ChatEntry reply,string provider,string query,string outcome,int count,string detail)
        {
            if (reply.SearchAttempts == null) reply.SearchAttempts = new List<SearchAttempt>();
            reply.SearchAttempts.Add(new SearchAttempt { Provider=provider, Query=query, Outcome=outcome, ResultCount=count, Detail=detail });
            return reply;
        }

        internal string Describe()
        {
            string label = Provider + "「" + Query + "」";
            if (Outcome == "found") return label + "返回了 " + ResultCount + " 条可用结果。";
            if (Outcome == "empty") return label + "已完成，返回 0 条，没有返回可展示的结果。";
            if (Outcome == "failed") return label + "未完成。" + Detail;
            return label + "没有发出请求。" + Detail;
        }
    }

    [Flags]
    internal enum SearchDestination { None=0, Site=1, Web=2 }

    internal sealed class SearchConversationRequest
    {
        internal SearchDestination Destinations;
        internal string Query, Question;
        internal bool Status, Retry, Withheld;
        internal ChatEntry Prior;
        private const string Site = @"(?:知乎(?:的|站内|站内的)?(?:搜索|搜帖|检索)?|站内(?:搜索)?)";
        private const string Net = @"(?:(?:全网|联网|互联网|网上|网页)(?:的)?(?:搜索|检索)?)";
        private const string Join = @"[\s、，,]*(?:和|与|还有|跟|以及|加上|再用|也用|、|\+)[\s、，,]*";
        private const string Pair = @"(?:" + Site + Join + Net + "|" + Net + Join + Site + ")";
        private const string Verb = @"(?:搜索|搜一搜|搜搜|搜|查找|查一查|查查|查|找找|找)";
        private const string Intro = @"^(?:(?:好[的啊啦]?|嗯[嗯好]?|谢谢(?:你)?|辛苦(?:了)?|麻烦(?:你)?|知乎娘|请|那(?:就)?|所以|现在|你|我想让你|帮我|替我|再|试着|应该|能不能|可以|能|使用|调用|用|同时|从|到|去|在)[，,。\s]*)*";
        private static readonly Regex NamedSources = new Regex(Intro+@"(?<sources>"+Pair+"|"+Site+"|"+Net+@")(?<rest>.*)$");
        private static readonly Regex NamePairAfterVerb = new Regex(Intro+Verb+@"(?:一下)?[\s：:]*(?<topic>.+?)[，,。；;\s]+(?:用|去|在|从)?(?<sources>"+Pair+@")(?:都|分别|各|上)?(?:搜(?:一?下)?|查(?:一?下)?)?(?:吧|就好|都要)?$");
        private static readonly Regex QuestionFirst = new Regex(@"^(?<topic>[^，。？！；;\r\n]{2,90}(?:是谁|是什么|怎么样|哪年|多少钱|有什么区别))[，,。？！?!\s]+(?:麻烦你|请|帮我|你)?(?:用|去|到|在)?(?<sources>"+Pair+"|"+Net+"|"+Site+@")(?:都|分别|各自|各|上)?"+Verb+@"(?:一[下遍次]|看看)?(?:吧|就好)?$");
        private static readonly Regex DirectTail = new Regex(@"^(?:[，,。；;\s：:]|(?:了吧|吧|了吗|吗|都|里|上|分别|各自|各|两边|一下|试试|请|再|然后|帮我|给我|告诉我|我想知道|我想了解|帮我看看|看看|查一查|查查|搜一搜|搜索|搜搜|检索|搜|查|找找|找|关于|有关))*");
        private static readonly Regex AskStatus = new Regex(@"^(?:所以|那|我想知道|请问|刚刚|刚才|刚|上次|这次|到底|现在|你|是|真的|还|可以|能不能|能|没|有|是否|已经|在|调用|调起|查到|搜到|执行|使用|用了|搜了|查了|搜索|接口|站内|知乎|全网|联网|和|与|了|的|吗|呢|么|吧|还是|但是|只是|单纯|没有|返回值|返回|结果|有没有|为什么|什么|成功|失败|空|零|0|条|对不对|对吗|[\s？?，,。！!])+$");
        private static readonly Regex RetryInstruction = new Regex(@"(?:你(?:能不能|可以|先|再)?|请|麻烦)?(?:实际|真的|重新|再|现在)?(?:发起|调一下|调用|实测|重试|试一试|试试|试一次|试一下|搜一遍|查一遍|搜一次|查一次|搜一下|查一下)(?:调用|搜索|接口)?(?:试试|一次|一下|看看)?");
        private static readonly Regex RetryAlone = new Regex(@"^(?:(?:好|嗯|那|所以|请|你|麻烦|帮我|现在|就|实际|真的|两个都|都|再|重新|接着|继续|对|刚才的|这个|两个|那两个|也|用|在|试着)[，,\s]*)*(?:(?:"+Pair+"|"+Site+"|"+Net+@")[，,\s]*)?(?:再|重新)?(?:重试|再试|试一次|试试|发起调用|调用(?:试试|一下)|(?:搜|查)(?:一次|一遍|一下))(?:一次|一下|看看|试试|搜索|吧|呗|就好|[，,\s])*$");
        private static readonly Regex Refuses = new Regex(@"(?:(?<!分)别|不要|不用|不许|无需|(?<!能)不能|不想(?:让你)?|不需要)(?:再|去|在|上|用|调用|实际|真的|联网|全网|知乎|站内|网页|的|和|搜索)*(?:搜|查|找|调用|联网)|假装|假设|假如|举例|转述|朋友说|朋友问|同事说|他说|她说|翻译这|照抄");
        private static readonly Regex Private = new Regex(@"(?:我|我们|我家|咱家|同事|室友)(?:的)?(?:电话号码|手机|电话|邮箱|住址|地址|姓名|家庭|工作单位|聊天|私信|账号|密码|学校|公司|孩子|女友|男友|个人资料)|[\r\n]");
        private const SearchDestination Both = SearchDestination.Site | SearchDestination.Web;

        internal static bool QuotedOrDeclined(string text) { return Refuses.IsMatch(text); }

        private static SearchDestination DestinationsIn(string text)
        {
            var result = SearchDestination.None;
            if (Regex.IsMatch(text,Site)) result |= SearchDestination.Site;
            if (Regex.IsMatch(text,Net)) result |= SearchDestination.Web;
            return result;
        }

        internal static string CleanPublicTopic(string topic)
        {
            topic = topic.Trim().TrimEnd('？','?','。','！','!').Trim();
            if (topic.Length == 0 || Private.IsMatch(topic) || Regex.IsMatch(topic,@"^(?:没有|是否|如实|测试一下|谢谢|晚安|早上好|你好)(?:吧|吗|呀)?$")) return "";
            // Reuse the same address, key, private-history and length checks as ordinary web queries.
            return WebChatRequest.Create(topic,false,false).Query;
        }

        internal static SearchConversationRequest Parse(string input)
        {
            string text=(input ?? "").Trim().TrimEnd('。','？','?','！','!').TrimEnd();
            if (text.Length == 0 || text.Length > 800) return null;
            bool actionWord = Regex.IsMatch(text,@"搜|查|调[用起]|发起调用");
            var named = NamedSources.Match(text);
            if (Refuses.IsMatch(text)) {
                if (!named.Success || !actionWord) return null;
                return new SearchConversationRequest { Withheld=true };
            }
            if (text.IndexOfAny(new[]{'「','“','『','"'}) >= 0 && !named.Success) return null;
            // A status question inspects receipts; a distinct imperative in the same turn requests a new call.
            var clauses=Regex.Split(text,@"[，,。；;！？?!\s]+").Where(s=>s.Length>0).ToArray();
            bool diagnostic = Regex.IsMatch(text,@"调用|调起|返回值|返回.{0,3}结果|搜到.{0,3}(?:吗|没)|搜索.{0,3}(?:成功|失败)") &&
                clauses.Any(c=>AskStatus.IsMatch(c));
            bool retry = RetryAlone.IsMatch(text) || diagnostic && clauses.Any(c=>RetryInstruction.IsMatch(c) &&
                Regex.IsMatch(c,@"发起|试试|试一|试下|重试|重新|实际查|实际搜|再查一|再搜一"));
            if (retry && (RetryAlone.IsMatch(text) || clauses.All(c=>AskStatus.IsMatch(c) || RetryInstruction.IsMatch(c) ||
                Regex.IsMatch(c,@"^(?:测试一下|测试|如实(?:回答|告诉我)(?:就好)?|请如实回答)$"))))
                return new SearchConversationRequest { Destinations=DestinationsIn(text), Retry=true };
            if (diagnostic && clauses.All(c=>AskStatus.IsMatch(c)))
                return new SearchConversationRequest { Destinations=DestinationsIn(text), Status=true };

            var reversed=NamePairAfterVerb.Match(text);
            if (!reversed.Success) reversed=QuestionFirst.Match(text);
            if (!named.Success && !reversed.Success) return null;
            var chosen = DestinationsIn((reversed.Success ? reversed : named).Groups["sources"].Value);
            string rest = named.Groups["rest"].Value;
            bool factual = Regex.IsMatch(rest,@"(?:告诉我|我想知道|帮我看看|我想了解)|了吧[，,\s]+");
            // Let established single-source imperatives retain their own routing and result formatting.
            if (chosen != Both && !factual && !reversed.Success) return null;
            if (!actionWord && !Regex.IsMatch(text,@"用|查|看看|告诉我")) return null;
            if (!reversed.Success && !factual && !Regex.IsMatch(rest,@"搜|查|找|看看|[：:]") &&
                (!Regex.IsMatch(named.Groups["sources"].Value,@"搜索$|检索$") || Regex.IsMatch(rest,@"^(?:是|有区别|都很|哪[个种]|有\S*区别)"))) return null;
            string topic = reversed.Success ? reversed.Groups["topic"].Value : DirectTail.Replace(rest,"",1);
            topic = Regex.Replace(topic,@"[，,。；;\s]+(?:谢谢(?:你|啦|了)?|辛苦(?:了)?|麻烦(?:了)?|拜托(?:了)?|谢啦)[！!。\s]*$","");
            // A second conversational clause may include private information unrelated to a public question.
            topic = Regex.Replace(topic,@"[，,。；;\s]+(?=(?:对了|顺便说|另外我|我(?:今天|刚才|觉得|明天|下班|还有|在))).*$","");
            if (topic.Length == 0) return new SearchConversationRequest { Destinations=chosen, Query="" };
            string question=CleanPublicTopic(topic);
            string keyword=Regex.Replace(question,@"(?:究竟|到底)?(?:是什么人|是谁|是誰|是何人)(?:啊|呀|呢|吗)?$","").Trim();
            return new SearchConversationRequest { Destinations=chosen, Query=keyword, Question=question };
        }
    }

    public sealed partial class CompanionService
    {
        private SearchConversationRequest ParseSearchConversation(string text, StoredPersona persona, string scope)
        {
            var request=SearchConversationRequest.Parse(text);
            if (request==null || !request.Status && !request.Retry) return request;
            // Proactive letters live separately in persona.Letters. Only user turns may supply an old search topic.
            for (int i=persona.Turns.Count-2; i>=Math.Max(0,persona.Turns.Count-24); i-=2) {
                var user=persona.Turns[i];
                var reply=persona.Turns[i+1];
                if (user.Role!="user" || reply.Role!="assistant" || user.PictureId!=null || user.DiscussionExcerpt!=null ||
                    user.ForwardedQuote || user.ExcludeFromContext || !CanUseProfileEntry(reply,scope) || HiddenReadingEvidence(persona,reply)) break;
                var original=SearchConversationRequest.Parse(user.Content);
                if (reply.SearchAttempts!=null && reply.SearchAttempts.Count>0) {
                    if (reply.WasImageSearch && request.Retry) return null;
                    request.Prior=reply;
                    request.Query=SearchConversationRequest.CleanPublicTopic(reply.SearchAttempts[0].Query ?? "");
                    if (request.Destinations==SearchDestination.None) {
                        if (reply.SearchAttempts.Any(a=>a.Provider==SearchAttempt.Site)) request.Destinations|=SearchDestination.Site;
                        if (reply.SearchAttempts.Any(a=>a.Provider!=SearchAttempt.Site)) request.Destinations|=SearchDestination.Web;
                    }
                    request.Question=reply.SearchAttempts[0].PublicQuestion ?? (original!=null ? original.Question : null);
                    break;
                }
                if (original!=null && (original.Status || original.Retry) || WebChatRequest.WantsLinks(user.Content)) continue;
                if (original!=null && !String.IsNullOrWhiteSpace(original.Query)) {
                    request.Query=original.Query;
                    request.Question=original.Question;
                    if (request.Destinations==SearchDestination.None) request.Destinations=original.Destinations;
                } else if (!String.IsNullOrWhiteSpace(reply.ZhihuSearchQuery) || !String.IsNullOrWhiteSpace(reply.WebQuery) && !reply.WasImageSearch) {
                    request.Query=SearchConversationRequest.CleanPublicTopic(reply.ZhihuSearchQuery ?? reply.WebQuery);
                    if (request.Destinations==SearchDestination.None)
                        request.Destinations=reply.ZhihuSearchQuery==null ? SearchDestination.Web : SearchDestination.Site;
                }
                break;
            }
            if (request.Retry && request.Destinations==SearchDestination.None && !Regex.IsMatch(text,@"调[用起]|搜索|全网|站内|知乎"))
                return null;
            return request;
        }

        private async Task<ChatEntry> ReplyToSearchConversationAsync(SearchConversationRequest request, StoredApi api, int revision,
            CancellationToken token, bool skipSummary=false)
        {
            token.ThrowIfCancellationRequested();
            var answer = new ChatEntry { Role="assistant" };
            if (request.Withheld) { answer.Content="好，这条不发起搜索。"; return answer; }
            bool site=(request.Destinations & SearchDestination.Site)!=0;
            bool web=(request.Destinations & SearchDestination.Web)!=0;
            if (request.Status) {
                var rows=request.Prior!=null ? request.Prior.SearchAttempts : null;
                if (rows==null) { answer.Content="这段对话里没有可以核实的搜索请求记录。我没法据此判断接口是否返回了 0 条。"; return answer; }
                var lines=rows.Where(a=>a.Provider==SearchAttempt.Site ? site : web).Select(a=>a.Describe()).ToList();
                if (site && !rows.Any(a=>a.Provider==SearchAttempt.Site)) lines.Add("上次没有发起知乎站内搜索。");
                if (web && !rows.Any(a=>a.Provider!=SearchAttempt.Site)) lines.Add("上次没有发起全网搜索。");
                answer.Content="上次的搜索记录：\n"+String.Join("\n",lines);
                answer.ReadingScope=request.Prior.ReadingScope;
                return answer;
            }
            if (String.IsNullOrWhiteSpace(request.Query) || !site && !web) {
                answer.Content="想查哪个公开关键词？把名字或题目单独发给我吧。"; return answer;
            }
            string query=request.Query;
            string question=String.IsNullOrWhiteSpace(request.Question) ? query : request.Question;
            answer=await SearchProvidersAsync(query,question,site,web,revision,token).ConfigureAwait(false);
            if (answer.Sources!=null) {
                string digest=skipSummary ? null : await SummarizeSearchAsync(api,question,answer.Sources,token).ConfigureAwait(false);
                if (digest!=null) digest=ClarifyCharacterWork(question,query,digest,answer.Sources);
                answer.Content+="\n"+(digest ?? String.Join("\n",answer.Sources.Select(s=>"《"+s.Title+"》"+(String.IsNullOrWhiteSpace(s.Excerpt)?"（只有标题）":"："+Clip(s.Excerpt,155)))));
            }
            return answer;
        }

        // Shared by the quick reply and the model's search_public function. Provider requests produce evidence only.
        private async Task<ChatEntry> SearchProvidersAsync(string query,string question,bool site,bool web,int revision,CancellationToken token)
        {
            var answer=new ChatEntry {Role="assistant"};
            answer.ReadingScope=Zhihu.ReadingScope;
            var tasks=new List<Task<ChatEntry>>();
            if (site) tasks.Add(SearchSiteAsync(new ZhihuChatRequest { Action=ZhihuChatAction.Search,Query=query,Question=question,WantsConclusion=true },
                null,revision,token,true));
            if (web) tasks.Add(LookupWebAsync(new WebChatRequest { Query=query,Question=question },null,token,true));
            var results=await Task.WhenAll(tasks).ConfigureAwait(false);
            CheckZhihuAccount(revision,token);
            answer.ZhihuSearchQuery=site?query:null;
            answer.WebQuery=web?query:null;
            answer.SearchAttempts=results.Where(r=>r.SearchAttempts!=null).SelectMany(r=>r.SearchAttempts).ToList();
            foreach (var attempt in answer.SearchAttempts) attempt.PublicQuestion=question;
            // One link from each source before using the remaining card for a second result.
            var sets=results.Select(r=>ChatSource.Displayed(r.Sources).ToArray()).ToList();
            var sources=Enumerable.Range(0,3).SelectMany(i=>sets.Where(s=>s.Length>i).Select(s=>s[i]))
                .GroupBy(s=>s.Url).Select(g=>g.First()).Take(3).ToList();
            answer.Sources=sources.Count>0?sources:null;
            answer.Content=String.Join("\n",answer.SearchAttempts.Select(a=>a.Describe()));
            return answer;
        }

        internal static string ClarifyCharacterWork(string question,string name,string digest,IList<ChatSource> sources)
        {
            // A bare name may appear in an unrelated community post as well as in a named work.
            // Only ask which work the user means when the actual results leave that question open.
            if (name.Length>20 || !Regex.IsMatch(question,@"^"+Regex.Escape(name)+@"(?:究竟|到底)?(?:是谁|是誰|是什么人|是何人)[啊呀呢吗？?。]*$")) return digest;
            string answer=digest.Split('\n')[0];
            var work=Regex.Match(answer,@"《(?<title>[^《》]{1,60})》");
            if (!work.Success || !Regex.IsMatch(answer,@"角色|主角|人物") || Regex.IsMatch(answer,@"[？?]|同名|也可能|如果你指|你指的是|你说的是")) return digest;
            string title=Regex.Replace(work.Groups["title"].Value,@"\s+","");
            if (!sources.Any(s=>s.Title.Contains(name) && Regex.Replace(s.Title+(s.Excerpt??""),@"\s+","")
                .IndexOf(title,StringComparison.OrdinalIgnoreCase)<0)) return digest;
            return digest+"\n你指的是《"+work.Groups["title"].Value+"》里的"+name+"吗？";
        }
    }
}
