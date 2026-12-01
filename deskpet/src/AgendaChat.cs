using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // Answer from the same on-disk agenda the journal edits. Only the visible row IDs
    // are kept as follow-up references; an edit or deletion is seen on the next read.
    internal sealed class AgendaChat
    {
        private const string Noun = @"待办(?:事项|清单|列表|手帐|任务)?|待做(?:事项)?|任务(?:清单|列表|安排)|日程(?:安排|表)?";
        private static readonly Regex Subject = new Regex(Noun);
        private static readonly Regex PersonalPlan = new Regex(@"^(?:那|你看|帮我看看|我)?(?:(?:现在|今天|今日|明天|后天|本周|这周|下周|接下来|我(?:还|最近))\s*(?:我|有)?(?:还|都|一共)?(?:有(?:啥|什么|哪些|多少|几[项个件])(?:事(?:情)?|任务|工作|安排|要做的)|(?:要|得|该|需要)(?:做|干|完成|处理|办|交)(?:哪些|什么|啥|几[项个件])(?:事(?:情)?|任务|工作)?|(?:要做|要办|没做完)的事)|我(?:还|最近)?有(?:哪些|什么|啥|几项)(?:任务|安排|事(?:情)?要做))(?:要做|要办|没做完|要处理|呢|吗|呀|啊|来着)*[？?。！! ]*$");
        private static readonly Regex ReadWords = new Regex(@"看|查|读|列|显示|展示|告诉我|翻一?下|盘点|还有|是不是有|有(?:哪些|什么|几|多少|啥)|没|吗|呢|[？?]|什么时候|几点|哪些|什么|多少|谁|哪里|在哪|怎么安排");
        private static readonly Regex Detail = new Regex(@"详情|详细|备注|说明|负责人|参与|和谁|找谁|交给谁|地点|位置|在哪|哪里|哪儿|截止|到期|几点|几时|什么时候|第\s*[一二三四五六七八九十\d]+\s*[个项条件]");
        private static readonly Regex StateWords = new Regex(@"未完成|没(?:有)?(?:做|完成)|已(?:经)?完成|完成了的|做完(?:了)?的|到期|逾期|过期|未定|待定|没有截止|没(?:有)?(?:设|定|写)(?:截止)?时间|不限时间|全部|所有");
        private static readonly Regex QuotedTitle = new Regex("[「“‘《\"']([^」”’》\"']{1,120})[」”’》\"']");
        private static readonly Regex Ignore = new Regex(@"(?:不要|别|不用|不需要|不许|不让你|没(?:有)?让你|不希望你|不想让你)(?:再|去|帮我)?(?:看|读|查|列|展示|显示|翻)|禁止|没有权限|(?:他|她|朋友|同事|老师|领导|同学|作者|室友|老板)(?:刚才|之前)?(?:说|问|发来|提到)|举例|翻译|仿写|转述|写(?:个|一个|段)?(?:程序|代码|应用)|做一个|开发|实现|假[设如]|什么是待办|待办是什么意思|(?:待办|日程).{0,4}(?:怎么用|是什么功能)|帮我写(?:一个|一份|个)|知乎(?:上|里|的帖子|搜索)|搜(?:一?下)?知乎|如果");
        private static readonly Regex Write = new Regex(@"(?:新建|创建|添加|新增|加一(?:条|个|项)|记一(?:条|个|项)|删(?:除|掉)|移除|清空|划(?:掉|去)|勾选(?!的)|标(?:记|为)|改(?:成|为|到|一下)|改期|推迟|提前到|取消提醒)");
        private static readonly Regex Ordinal = new Regex(@"第\s*([一二三四五六七八九十\d]+)\s*[个项条件]");
        private static readonly Regex ShortFollowup = new Regex(@"^(?:那么?|还有|再看看|再看|说说|换成|只看|查下|看看|看下)?(?:今天|今日|明天|明日|后天|昨天|这周|本周|下周|(?:下|本|这)?(?:星期|周)[一二三四五六日天]|已完成|逾期|过期|未完成|没做完|截止未定|没定时间|没有截止时间|全部|所有)(?:的|有|呢|有哪些|有几项|还有吗|吗|怎么样)*[？?。！!]*$");
        private const string ReadVerb = @"(?:看|读|查)(?:[得不]?[见到着]|得了)|(?:查[看阅]|读取|访问|打开)(?:得到|不到|到)?";
        private static readonly Regex AccessQuestion = new Regex(@"(?:" + ReadVerb + @")|(?:可不可以|能不能|能否|可以|能)\s*(?:帮我|直接)?\s*(?:看|查|读|列)|有(?:没有)?权限(?:看|查|读|访问)");
        private static readonly Regex QuestionPreamble = new Regex(@"^(?:(?:不[是对](?:啦|啊|呀|的)?|我(?:的意思是|想(?:问问?|知道|确认(?:一下)?)|是(?:想)?问)|请问(?:一下)?|问(?:你)?一下)[，,、。！!\s]*)+");
        // An overview has only conversational framing around the notebook, its contents
        // and the requested date. Unknown task or folder words fail this whole-sentence
        // check and stay available to the ordinary name lookup.
        private static readonly Regex Overview = new Regex(@"^(?:(?>" + Noun + "|" + ReadVerb +
            @"|这边|那边|这里|那儿|哪些|哪几项|什么|多少|啥|几项|几条|几件|一下|一些|事项|事情|东西|内容|条目|任务|记录|清单|列表|手记|手帐|那些|这些|所有|全部|里面|里头|有没有|是不是|有无|目前|当前|现在|直接|已经|可不可以|能不能|能否|可以|权限|保存|帮忙|帮我|我的|自己|[你我那里中的在都还也了些事着得写记放列能是否有见读查看吗呀啊呢么嘛吧]|[\p{P}\s]))+$");
        private static readonly Regex Denied = new Regex(@"(?:不是(?:想|要|让)|不想(?:让|要)?|别再|不必|不(?:需要|用))(?:让|你|再|去|帮我|直接|重新)*[看查读访列]");
        private static readonly Regex Prioritize = new Regex(@"(?:[，,；;]\s*|\s+|然后)(?:再|顺便|并|帮我|把它们|给我)*(?:按(?:照)?(?:重要性|轻重缓急|优先级)(?:排(?:个|一下)?序|排(?:一)?下|排列|列出)|(?:分|整理)成.{0,6}优先级|排(?:一下|个)?优先级)[吧呢吗。！!？?\s]*$");
        // Only an immediately preceding local agenda answer supplies the subject of these short retries.
        private static readonly Regex Retry = new Regex(@"^(?:(?:那么?|你|现在|这次|这回|刚才|还(?:是)?|到底|已经|再|帮我|请|重新|试试|能不能|能否|可以|能|呢)[，,、？?\s]*)*(?:(?:" + ReadVerb + @"|[看查]看|[看查]一下|试一?下)(?:了|没|了吗|没有|到了)?[呢吗呀啊吧]?[？?。！!\s]*|[？?。！!\s]*)$");
        private static readonly Regex BareDetail = new Regex(@"^(?:那|具体|大概)?(?:(?:哪天|几时|几点|什么时候)(?:交|到期|截止)|截止(?:时间|日期)?(?:是|在)?(?:哪天|几点|几号|什么时候)|(?:在哪里|在哪儿|找谁|和谁)(?:交|做|碰头)?|备注(?:写了什么)?)(?:呢|啊|呀|吗)?[？?。！!]*$");
        private static readonly Regex NearestDue = new Regex(@"(?:最近|最快|最早|先|最先)(?:要)?(?:截止|到期)|(?:最急|最紧急)的");
        private static readonly Regex RefersToRows = new Regex(@"(?:这|那)(?:些|项|个|条|件)|它|前面列的|刚才列的|第\s*[一二三四五六七八九十\d]+\s*[个项条件]|(?:具体|详细|展开)(?:说说|说|一点|点)?[？?。!！]*$");

        private static readonly Regex QueryDates = new Regex(@"(?:(?:\d{4})[-/.年])?\d{1,2}[-/.月]\d{1,2}(?:日|号)?|(?:下下|下个|下|这|本)?(?:周|星期|礼拜)[一二三四五六日天]|大后天|后天|昨天|今天|今晚|今早|今日|明天|明早|明晚|明晨|明日|本周|这周|下周");

        private readonly string text;
        private readonly string[] previous;
        private readonly bool usePrevious;
        private readonly bool namedLookup;
        private AgendaChat(string text, string[] previous, bool usePrevious, bool namedLookup)
        { this.text = text; this.previous = previous; this.usePrevious = usePrevious; this.namedLookup = namedLookup; }

        internal static AgendaChat Parse(string input, List<ChatEntry> history)
        {
            string text = (input ?? "").Trim();
            if (text.Length == 0 || text.Length > 220) return null;
            string own = QuotedTitle.Replace(text, "");
            if (Ignore.IsMatch(own) || Denied.IsMatch(own)) return null;
            var last = history.Count == 0 ? null : history.Last();
            var previous = last == null ? null : last.AgendaItemIds;
            if (previous != null && IsRetry(text)) {
                // Re-run the actual question, preserving dates, names and ordinal references.
                // Skipping consecutive retries also handles zero previously visible rows.
                for (int i = history.Count-1; i>0 && history[i].AgendaItemIds!=null; i-=2) {
                    var question = history[i-1];
                    if (question.Role != "user") return null;
                    if (!IsRetry(question.Content)) return Parse(question.Content,history.GetRange(0,i-1));
                }
                return null;
            }
            bool direct = Subject.IsMatch(own) && (ReadWords.IsMatch(own) || AccessQuestion.IsMatch(own) || Write.IsMatch(own) || StateWords.IsMatch(own) ||
                Regex.IsMatch(own, @"^(?:(?:今日|今天|我的|明天|全部|所有|目前|这个|本周|这周|下周|当前)的?)*(?:" + Noun + @")[。！!]*$"));
            if (direct || PersonalPlan.IsMatch(own))
                return new AgendaChat(text,previous,previous != null && RefersToRows.IsMatch(own), false);
            // "这件事什么时候发生的" points to an event in conversation, not a task's deadline.
            // Quoted task titles have already been removed from own.
            if (Regex.IsMatch(own,@"(?:什么时候|几点|几时|哪天).{0,8}(?:发生|拍摄|上映|播出)|(?:发生|拍摄|上映|播出).{0,8}(?:什么时候|几点|几时|哪天)") &&
                !Regex.IsMatch(own,@"截止|到期|交付")) return null;
            if (previous == null) {
                if (Regex.IsMatch(own,@"什么时候(?:交|截止|到期)|几点(?:交|截止|到期)|截止(?:时间|日期).*(?:几点|哪天|多少|什么时候)") &&
                    (QuotedTitle.IsMatch(text) || SearchWords(text).Length > 0)) return new AgendaChat(text,null,false,true);
                return null;
            }
            if (ShortFollowup.IsMatch(own)) return new AgendaChat(text,previous,false,false);
            if (NearestDue.IsMatch(own)) return new AgendaChat(text,previous,false,false);
            if (BareDetail.IsMatch(own)) return new AgendaChat(text,previous,true,false);
            if (RefersToRows.IsMatch(own) && (Detail.IsMatch(own) || Write.IsMatch(own) || StateWords.IsMatch(own) ||
                Regex.IsMatch(own, @"具体|详细|展开"))) return new AgendaChat(text,previous,true,false);
            // A named follow-up, e.g. “周报几点截止？”, may refer only to rows actually shown.
            // Guard this case again against the live titles before deciding that it is an agenda query.
            if (Detail.IsMatch(own)) return new AgendaChat(text,previous,true,true);
            return null;
        }

        internal bool AvailableWithoutModel(string directory)
        {
            // Name-only questions can also be ordinary conversation. Only pass the no-key UI
            // gate when a real row matches, just as the sending path will check again.
            return !namedLookup || Answer(directory,DateTime.UtcNow) != null;
        }

        private static string Flat(string text)
        { return Regex.Replace(text ?? "",@"\s+"," ").Trim(); }

        private static bool IsRetry(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || !Regex.IsMatch(text,@"现在|这次|这回|再|重新|看|读|查|试")) return false;
            return Retry.IsMatch(text.Trim());
        }

        private static string[] SearchWords(string text)
        {
            var name = QuotedTitle.Match(text);
            if (name.Success) return new[]{name.Groups[1].Value};
            // Match a meaningful fragment of the requested title or its folder, never the
            // contents of notes. A question about the weather must not select a whole list.
            text = Ordinal.Replace(text," ");
            const string statuses = @"已(?:经)?完成|未完成|没(?:有)?做完|已做完|做完|截止未定|没(?:有)?(?:定|设)(?:截止)?时间|没(?:有)?截止(?:时间|日期)?|没(?:有)?到期|自动划去|手动完成|逾期|过期|未定|待定";
            const string requests = @"关于|帮忙|帮我|帮|看(?:看|一下|下)?|查(?:查|一下|下|询)?|读(?:取|一下|下)?|说说|展示|显示|列(?:出|一下|下)?|告诉|稍微|能不能|不能|能否|可以|能|一下|请问|请";
            const string fields = @"负责人?|交给|几点|几时|什么时候|到期|截止|日期|时间|期限|地点|位置|在哪[里儿]?|哪里|详情|详细|具体|备注|说明|和谁|找谁|有谁|参与|人员|是谁|谁|目录|分类|类别";
            const string days = @"今天|今日|明天|明日|后天|昨天|这周|本周|下周|最近|接下来|以[后前]|目前|现在";
            const string fillers = @"我(?:的|想问)?|这[个项条件]|那[个项条件]|那|里面|里|怎么安排|哪些|有哪|还有|多少|几[项件个条]|什么|全部|所有|没有|没定|任务|事项|清单|列表|处理|需要|做的|安排|要做|[该要得](?:做|干|办|交)|最早|最先|最快|最急|最紧急|哪一条|那条|你|的|有|以及|还有|呢|吗|了|[\p{P}\s]+";
            string words = Regex.Replace(QueryDates.Replace(text," "),String.Join("|",new[]{Noun,statuses,requests,fields,days,fillers})," ");
            return words.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length>=2).ToArray();
        }

        internal ChatEntry Answer(string directory, DateTime sentUtc)
        {
            if (Write.IsMatch(QuotedTitle.Replace(text,"")))
                return new ChatEntry { Content="我可以帮你查手记里的待办。要增删、改时间或勾选，得在手记的「待办」页操作。" };
            List<AgendaItem> items;
            try { items = new AgendaStore(directory).Read(); }
            catch (Exception e) {
                if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is FormatException ||
                      e is InvalidOperationException || e is ArgumentException)) throw;
                return new ChatEntry { Content="这次没能读到待办手记。你可以稍后再问，或打开手记的「待办」页查看。", AgendaItemIds=new string[0] };
            }
            var now = BeijingTime.At(new DateTimeOffset(sentUtc));
            var priority = Prioritize.Match(text);
            if (priority.Success && Subject.IsMatch(text.Substring(0,priority.Index))) {
                var listing = new AgendaChat(text.Substring(0,priority.Index),previous,usePrevious,namedLookup).AnswerRows(items,now);
                if (listing != null && listing.AgendaItemIds != null && listing.AgendaItemIds.Length>0)
                    listing.Content += "\n手记里没有记录优先级。我先按截止时间列，截止未定的放在最后。";
                return listing;
            }
            return AnswerRows(items,now);
        }

        private ChatEntry AnswerRows(List<AgendaItem> items, DateTimeOffset now)
        {
            var rows = items.AsEnumerable();
            var selected = Ordinal.Match(text);
            if (usePrevious && previous != null)
            {
                var ids = previous;
                if (selected.Success) {
                    string n = selected.Groups[1].Value; int index;
                    if (!Int32.TryParse(n,out index)) index = "一二三四五六七八九十".IndexOf(n,StringComparison.Ordinal)+1;
                    ids = index > 0 && index <= ids.Length ? new[]{ids[index-1]} : new string[0];
                }
                rows = rows.Where(i => ids.Contains(i.Id));
            }
            string own = QuestionPreamble.Replace(QuotedTitle.Replace(text,""),"");
            bool access = Subject.IsMatch(own) && AccessQuestion.IsMatch(own);
            bool overview = Subject.IsMatch(own) && !QuotedTitle.IsMatch(text) && Overview.IsMatch(QueryDates.Replace(own," "));
            var words = overview ? new string[0] : SearchWords(access && !QuotedTitle.IsMatch(text) ? Regex.Replace(own,ReadVerb," ") : text);
            var named = rows.Where(i => words.Length > 0 && (text.IndexOf(i.Title,StringComparison.OrdinalIgnoreCase) >= 0 ||
                words.Any(w => new[]{i.Title,i.Project,i.Category,i.People}.Any(value => !String.IsNullOrEmpty(value) &&
                    (value.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0 || w==value+"类"))))).ToList();
            if (namedLookup && named.Count == 0) return null;
            bool nearest = NearestDue.IsMatch(text);
            bool specific = QuotedTitle.IsMatch(text) || named.Count > 0 || words.Length > 0 && !usePrevious && !nearest && !PersonalPlan.IsMatch(text);
            if (BareDetail.IsMatch(text) && previous != null && previous.Length > 1)
                return new ChatEntry { Content="你想问清单里的哪一项？发我它的名字或序号就好。", AgendaItemIds=previous };
            if (specific) rows = named;
            bool overdue = Regex.IsMatch(text,@"逾期|过期|已(?:经)?到期|超时");
            bool pending = Regex.IsMatch(text,@"未完成|没(?:有)?完成|没做完");
            bool done = !pending && Regex.IsMatch(text,@"已(?:经)?完成|(?:已)?做完(?:了)?的|完成了的|完成的|勾选的");
            bool undated = Regex.IsMatch(text,@"未定|待定|没(?:有)?(?:设|定|写)(?:截止)?时间|没(?:有)?截止(?:时间|日期)?");
            bool all = access || overview && !QueryDates.IsMatch(own) || Regex.IsMatch(text,"全部|所有");
            if (overdue) rows = rows.Where(i => i.DueUtc != null && (!i.Done || i.AutoClosed) && AgendaStore.Parse(i.DueUtc) <= now);
            else if (done) rows = rows.Where(i => i.Done && !i.AutoClosed);
            else if (pending) rows = rows.Where(i => !i.Done);
            else if (!all && !specific && !usePrevious) rows = rows.Where(i => !i.Done || i.AutoClosed);
            if (undated) rows = rows.Where(i => i.DueUtc == null);

            bool useCompletedTime = done && !Regex.IsMatch(text,"截止|到期");
            string dateQuery = QuotedTitle.Replace(text,"");
            var selectedDays = new HashSet<DateTime>();
            var dayNames = new List<string>();
            foreach (Match mention in QueryDates.Matches(dateQuery)) {
                DateTime day = now.Date; int length = 1;
                if (mention.Value=="昨天") day = day.AddDays(-1);
                else if (mention.Value=="本周" || mention.Value=="这周" || mention.Value=="下周") {
                    day = day.AddDays(-(((int)day.DayOfWeek + 6) % 7) + (mention.Value=="下周" ? 7 : 0)); length = 7;
                } else {
                    var parsed = AgendaDates.Read(mention.Value,now);
                    if (!parsed.HasValue) return new ChatEntry { Content="这个日期我没找到。可以按「12月3日有哪些待办」再问一次。" };
                    day = parsed.Value.Date;
                }
                for (int d=0; d<length; d++) selectedDays.Add(day.AddDays(d));
                string period = day.ToString("M月d日",CultureInfo.InvariantCulture);
                if (length>1) period += "至"+day.AddDays(length-1).ToString("M月d日",CultureInfo.InvariantCulture);
                if (!dayNames.Contains(period)) dayNames.Add(period);
            }
            if (selectedDays.Count > 0) {
                if (dayNames.Count>1 && Regex.IsMatch(dateQuery,@"(?:天|日|号|周|星期[一二三四五六日天]|周[一二三四五六日天]|[0-9])\s*(?:到|至)"))
                    return new ChatEntry { Content="你想查一段连续的日期。可以按某一天或整周问，也可以指定几天，例如“今天和后天的待办”。", AgendaItemIds=new string[0] };
                rows = rows.Where(i => {
                    string stamp = useCompletedTime ? i.CompletedUtc : i.DueUtc;
                    return stamp != null && selectedDays.Contains(BeijingTime.At(AgendaStore.Parse(stamp)).Date);
                });
            }
            if (nearest) rows = rows.Where(i => !i.Done && i.DueUtc != null && AgendaStore.Parse(i.DueUtc)>=now);
            var result = rows.OrderBy(i => i.DueUtc == null).ThenBy(i => i.DueUtc,StringComparer.Ordinal).ThenBy(i => i.Title).ToList();
            if (nearest && result.Count > 0) result = result.TakeWhile(i => i.DueUtc==result[0].DueUtc).ToList();
            const int limit = 10;
            var shown = result.Take(limit).ToList();
            var answer = new ChatEntry { AgendaItemIds=shown.Select(i => i.Id).ToArray() };
            string scope = dayNames.Count==0 ? "" : String.Join("、",dayNames)+"，";
            string label = overdue ? "逾期" : done ? "手动完成" : pending ? "未完成" : undated ? "截止未定" : "符合条件";
            if (shown.Count == 0) {
                answer.Content = items.Count == 0 ? (access ? "能读到你的待办手记，里面目前是空的。" : "你的待办手记目前是空的。") :
                    (access ? "能读到你的待办手记。" : "")+scope+"手记里没有找到"+label+"的待办。";
                return answer;
            }
            var lines = new List<string> { (access ? "能看到。" : "")+scope+"手记里有 "+result.Count+" 项"+(label=="符合条件" ? "" : label)+"待办（北京时间）。" };
            bool details = specific || usePrevious || shown.Count == 1 || Regex.IsMatch(text,"详情|详细|备注|说明|负责人|地点");
            for (int i=0; i<shown.Count; i++) {
                var item = shown[i];
                string when = item.DueUtc == null ? "截止未定" : BeijingTime.At(AgendaStore.Parse(item.DueUtc)).ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)+" 截止";
                bool past = item.DueUtc != null && AgendaStore.Parse(item.DueUtc) <= now;
                string status = item.AutoClosed ? " · 已到期，自动划去" : item.Done ? " · 已完成" : past ? " · 已到期" : "";
                lines.Add((i+1)+"、"+ Flat(item.Title)+" · "+when+status);
                if (details) {
                    var fields = new List<string>();
                    if (!String.IsNullOrEmpty(item.Category) || !String.IsNullOrEmpty(item.Project))
                        fields.Add(String.Join(" / ",new[]{item.Category,item.Project}.Where(x => !String.IsNullOrWhiteSpace(x)).Select(Flat)));
                    if (!String.IsNullOrWhiteSpace(item.People)) fields.Add("人物 "+Flat(item.People));
                    if (!String.IsNullOrWhiteSpace(item.Location)) fields.Add("地点 "+Flat(item.Location));
                    if (!String.IsNullOrWhiteSpace(item.Notes)) {
                        string note = Flat(item.Notes); fields.Add("备注 "+(note.Length<=200 ? note : note.Substring(0,200)+"…"));
                    }
                    if (fields.Count > 0) lines.Add("　"+String.Join(" · ",fields));
                }
            }
            if (result.Count > limit) lines.Add("先列前 "+limit+" 项，其余可以按日期、名称再查。");
            answer.Content = String.Join("\n",lines);
            return answer;
        }
    }

}
