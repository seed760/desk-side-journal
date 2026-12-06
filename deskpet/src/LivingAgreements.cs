using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ZhihuPet
{
    internal sealed class AgreementQuote
    {
        public string Id { get; set; }
        public string Quote { get; set; }
        public string Role { get; set; }
    }

    internal sealed class LivingAgreement
    {
        public string Status { get; set; }
        public string Scope { get; set; }
        public string Duration { get; set; }
        public AgreementQuote DailyBasis { get; set; }
        public string Kind { get; set; }
        public string Speaker { get; set; }
        public string Line { get; set; }
        public string Scene { get; set; }
        public string Until { get; set; }
        public string Reason { get; set; }
        public List<string> Signals { get; set; }
        public List<AgreementQuote> Quotes { get; set; }
        public AgreementQuote Care { get; set; }
        internal AgreementQuote ReleasedCare;
        internal string DeadlineSource, DeadlineClock;
        internal int? DeadlineDays;

        internal bool InForce(DateTime utc)
        {
            DateTime end;
            return Status=="active" && (String.IsNullOrEmpty(Until) || Deadline(Until,out end) && BeijingTime.FromUtc(utc)<end);
        }
        internal static bool Deadline(string value,out DateTime end)
        { return DateTime.TryParseExact(value,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out end); }

        internal string Label()
        { return Status=="ended" ? "已结束" : !InForce(DateTime.UtcNow) ? "已到期" : Scope=="daily" ? "平日相处" : "在这个场合"; }
        internal string Cue()
        {
            string who=Speaker=="user" ? "用户" : Speaker=="assistant" ? "我（知乎娘）" : Speaker=="both" ? "双方" : null;
            return (who==null ? "" : (Kind=="promise" ? "承诺人" : "表达者")+"："+who+" · ")+
                (String.IsNullOrEmpty(Scene) ? "" : Scene+" · ")+Line+(Care==null || Line.Contains(Care.Quote) ? "" :
            (Care.Role=="assistant" ? "（我说过「" : "（对方说过「")+Care.Quote+"」）"); }
    }

    internal sealed class AgreementSelection
    {
        internal readonly List<DiaryPage> Pages=new List<DiaryPage>();
        internal readonly Dictionary<string,string> Decisions=new Dictionary<string,string>();
        internal string Text="";
        internal List<DiaryPage> InnerPages=new List<DiaryPage>();
        internal string InnerText;
        internal readonly List<DiaryPage> ToolPages=new List<DiaryPage>();
        internal readonly List<DiaryPage> ActiveToolAgreements=new List<DiaryPage>();
        internal ChatEntry Access;
        internal int PermissionRevision;
        internal int Cost { get { return ContextWindowBudget.Estimate(Text); } }
        internal bool Current(StoredPersona owner,DateTime now)
        {
            foreach (var p in InnerPages.Concat(ToolPages)) {
                if (p.NotebookSource==null) {
                    if (owner.Diary==null || !owner.Diary.Pages.Any(v=>v.Id==p.Id && v.UpdatedAtUtc==p.UpdatedAtUtc)) return false;
                } else if (!owner.Memories.Concat(owner.NotebookArchive??new List<MemoryNode>())
                    .Any(n=>n.Id==p.NotebookSource.Id && !n.DiarySuperseded && n.UpdatedUtc==p.NotebookSource.UpdatedUtc &&
                        n.Text==p.Text && n.NotebookScore==p.NotebookSource.NotebookScore)) return false;
            }
            if (ActiveToolAgreements.Any(p=>!p.Agreement.InForce(now))) return false;
            if (Pages.Count==0) return true;
            if (owner.Diary==null) return false;
            var latest=owner.Diary.Pages.ToDictionary(p=>p.Id,StringComparer.Ordinal);
            return Pages.All(p=>latest.ContainsKey(p.Id) && latest[p.Id].UpdatedAtUtc==p.UpdatedAtUtc &&
                latest[p.Id].Agreement!=null && latest[p.Id].Agreement.InForce(now));
        }
    }

    public sealed partial class CompanionService
    {
        private const string AgreementInstructions=
            "可在某页附 agreement，省略就保留旧理解。问自己：对方只说『晚安』时也需要知道吗？边界/称呼可由一方提出；未答的提议、玩笑、举例、引文不要变成承诺。"+
            "注明谁实际说过，保留偏好与许可的分寸，特别是改口、适用对象、一次性例外、由谁主动和结束条件。相同事情续原页；合并时把被替代页标 ended，同时保留前因。"+
            "先辨清当时是在说明工具能力、发出邀请、自己的感受，还是真的承担了以后要做的事。只有后者能作为承诺。"+
            "复看时问：今天还适用在哪？哪句话或事情支持修改？有歧义时等什么机会确认？仅因没人再提不能判定失效。结束旧约定只需 status=ended、reason、quotes，引用当事人后来撤回或兑现的原话。"+
            "下面是写进某一页的 agreement 对象的完整示例；英文键和枚举值请照用，s1 和引文都换成本次实际材料。"+
            "{\"status\":\"active\",\"scope\":\"daily\",\"duration\":\"ongoing\",\"kind\":\"habit\",\"speaker\":\"user\","+
            "\"line\":\"我现在对这件事的理解\",\"scene\":\"\",\"until\":null,\"reason\":\"我为什么这样记\","+
            "\"quotes\":[{\"id\":\"s1\",\"quote\":\"当事人实际说过的连续片段\"}],"+
            "\"daily_basis\":{\"id\":\"s1\",\"quote\":\"实际说明这个偏好平常也适用的原话\"},\"care\":null,\"release_care\":null,\"signals\":[]}。"+
            "必填 status(active/ended)、scope(daily/scene)、kind(boundary/promise/habit/permission)、speaker(user 对方/assistant 你/both 双方)、"+
            "line(1至140字)、reason(1至200字)、quotes(1至6段，每段1至180字)。共同答应要分别引双方；一方的边界、偏好或承诺可单独成立。"+
            "生效的 agreement 还必须有 duration。平日都适用：scope=daily、duration=ongoing、daily_basis={id,quote}，摘取能说明持续适用的当事人原话（最多90字），scene 可空。"+
            "在特定场合才适用：scope=scene、scene 填1至90字的场合和结束条件，duration 按事实选 once（只这一次）或 ongoing（每逢该场合），daily_basis 可省略。"+
            "一次交接、留座或邀请不能因没有截止日期而升为日常习惯。明确绝对日期用 until（北京时间 yyyy-MM-dd HH:mm）。相对于原话的期限要填 deadline={source:已引用的消息id,days:从消息当天到截止的日数,clock:截止的HH:mm}。例如「今天别再提」填 days=1、clock=00:00。即使几天后才整理也照原话当天算。按事件兑现的写在 scene，不猜日期；到达日本、看到雪、把初雪讲给对方是不同进展。"+
            "可选 signals 是对方亲自说过的暗号，至多四个。可选 care={id,quote} 引不超过72字的原话，留下曾经介意的缘由。"+
            "后来给你的自由可以和当初的感受都写进 line。旧 care 默认留下；确实改口时用 release_care={id,quote} 引同一方更晚的原话。";

        private const string AgreementMeaningPrompt =
            "检查以后会影响相处的默契：两人给普通小事起的名字、约好的暗号、表达过的习惯和交给对方的选择权。"+
            "一次明确给出的许可也可以成立。对方先讲偏好，后来让你自己选，可以同时记下他的感受和你仍有的自由。"+
            "回顾外号可以找回当时的约定；给已做完的事起名、解释用意、追问为何还在清单，本身没有要求以后照做。要重新生效，需有新的承诺、许可、要求或默契。";

        private sealed class AgreementDraft
        {
            public string status { get; set; }
            public string scope { get; set; }
            public string duration { get; set; }
            public AgreementQuote daily_basis { get; set; }
            public string kind { get; set; }
            public string speaker { get; set; }
            public string line { get; set; }
            public string scene { get; set; }
            public string until { get; set; }
            public RelativeDeadline deadline { get; set; }
            public string reason { get; set; }
            public List<AgreementQuote> quotes { get; set; }
            public List<string> signals { get; set; }
            public AgreementQuote care { get; set; }
            public AgreementQuote release_care { get; set; }
        }
        private sealed class RelativeDeadline
        {
            public string source { get; set; }
            public int? days { get; set; }
            public string clock { get; set; }
        }
        private static LivingAgreement ReadAgreement(AgreementDraft a,DiaryReferences refs)
        { return ReadAgreement(a,id=>refs.Resolve(id,'s')); }

        private static LivingAgreement ReadAgreement(AgreementDraft a,Func<string,string> sourceId)
        {
            if (a==null) return null;
            Func<AgreementQuote,AgreementQuote> quote=q=>q==null ? null : new AgreementQuote {Id=sourceId(q.Id),Quote=q.Quote};
            return new LivingAgreement {Status=a.status,Scope=a.scope,Duration=a.duration,DailyBasis=quote(a.daily_basis),Kind=a.kind,Speaker=a.speaker,
                Line=a.line,Scene=a.scene,Until=a.until,Reason=a.reason,Signals=a.signals,Quotes=a.quotes==null ? null : a.quotes.Select(quote).ToList(),
                Care=quote(a.care),ReleasedCare=quote(a.release_care),
                DeadlineSource=a.deadline==null ? null : sourceId(a.deadline.source),
                DeadlineDays=a.deadline==null ? null : a.deadline.days,DeadlineClock=a.deadline==null ? null : a.deadline.clock??""};
        }
        private static object AgreementCard(LivingAgreement a,DiaryReferences refs)
        {
            if (a==null) return null;
            Func<AgreementQuote,object> source=q=>q==null ? null : (object)new {id=refs==null ? q.Id : refs.Source(q.Id),role=q.Role,quote=q.Quote};
            return new {status=a.Status,scope=a.Scope,duration=a.Duration,daily_basis=source(a.DailyBasis),kind=a.Kind,speaker=a.Speaker,line=a.Line,scene=a.Scene,until=a.Until,reason=a.Reason,
                signals=a.Signals,care=source(a.Care),quotes=(a.Quotes??new List<AgreementQuote>()).Select(source).ToArray()};
        }

        private static bool IndependentAgreementQuote(AgreementQuote quote,DiaryPage old,DiaryArchive archive)
        {
            var row=archive.Evidence[quote.Id];
            if (IndependentDiaryClue(row,old)) return true;
            if (row.Role!="assistant" || row.Forwarded || row.Entry==null || !row.Entry.DiaryBackdropOnly) return false;
            // A background page can accompany a fresh promise. Quoting that page back cannot prove it.
            foreach (var id in row.Entry.DiaryPageIds) {
                DiaryPage page;
                if (!archive.Pages.TryGetValue(id,out page) || page.UserEdited || page.ContextAccess!=null ||
                    page.RestrictedSourceIds!=null && page.RestrictedSourceIds.Count>0 ||
                    new[]{page.Title,page.Text,page.CatalogLine,page.Reason,page.Agreement==null ? null : page.Agreement.Cue()}
                        .Any(value=>value!=null && value.Contains(quote.Quote)) ||
                    page.EvidenceIds.Any(source=>archive.Evidence[source].Order>=row.Order || archive.Evidence[source].Text.Contains(quote.Quote))) return false;
            }
            return true;
        }

        private static string CheckAgreement(LivingAgreement a,DiaryPage old,HashSet<string> sources,DiaryArchive archive)
        {
            // Closing an existing agreement changes its status, not who originally made it.
            // The speaker reporting its fulfilment or withdrawing their request can be different.
            var previous=old==null ? null : old.Agreement;
            bool closing=previous!=null && a.Status=="ended";
            if (closing) {
                a.Kind=a.Kind??previous.Kind;
                a.Scope=a.Scope??previous.Scope;
                a.Duration=a.Duration??previous.Duration;
                a.Scene=a.Scene??previous.Scene;
                a.Speaker=previous.Speaker??a.Speaker;
                a.Line=a.Line??previous.Line;
            }
            DateTime end;
            var errors=new List<string>();
            if (a.DeadlineClock!=null) {
                DiaryEvidence anchor;
                DateTimeOffset stamp;
                DateTime clock;
                if (a.DeadlineSource==null || !sources.Contains(a.DeadlineSource) || !archive.Evidence.TryGetValue(a.DeadlineSource,out anchor) ||
                    a.Quotes==null || !a.Quotes.Any(q=>q!=null && q.Id==a.DeadlineSource) || !a.DeadlineDays.HasValue ||
                    a.DeadlineDays<0 || a.DeadlineDays>36600 || !DateTimeOffset.TryParse(anchor.AtUtc,CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp) ||
                    !DateTime.TryParseExact(a.DeadlineClock,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out clock))
                    errors.Add("deadline 需要带日期的已引用消息、0~36600的 days 和 HH:mm 的 clock");
                else {
                    var day=BeijingTime.FromUtc(stamp.UtcDateTime).Date;
                    if (DateTime.MaxValue.Date.Subtract(day).TotalDays<a.DeadlineDays.Value) errors.Add("deadline 超过可保存日期");
                    else a.Until=day.AddDays(a.DeadlineDays.Value).Add(clock.TimeOfDay).ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);
                }
            }
            if (a.Status!="active" && a.Status!="ended") errors.Add("status 填 active 或 ended");
            if (a.Scope!="daily" && a.Scope!="scene") errors.Add("scope 填 daily 或 scene");
            if (!new[]{"boundary","promise","habit","permission"}.Contains(a.Kind)) errors.Add("kind 填 boundary、promise、habit 或 permission");
            if (!new[]{"user","assistant","both"}.Contains(a.Speaker)) errors.Add("speaker 填 user、assistant 或 both");
            if (!DiaryField(a.Line,140)) errors.Add("line 填1至140字的当前理解");
            if (!DiaryField(a.Scene,90,a.Scope=="daily")) errors.Add("scene 适用场合至多90字，scope=scene 时必须填");
            if (!DiaryField(a.Reason,200)) errors.Add("reason 填1至200字的理由");
            if (!String.IsNullOrEmpty(a.Until) && !LivingAgreement.Deadline(a.Until,out end)) errors.Add("until 用明确的北京时间 yyyy-MM-dd HH:mm，未明确则省略");
            if (a.Status=="active" && a.Scope=="daily") {
                if (a.Duration!="ongoing") errors.Add("平日适用的 duration 须填 ongoing，仅办这一次用 once 和 scope=scene");
                if (a.DailyBasis==null) errors.Add("daily_basis 缺少支持平日适用的当事人原话 {id,quote}");
            } else if (a.Status=="active" && a.Duration!="once" && a.Duration!="ongoing") errors.Add("duration 填 once 或 ongoing");
            if (a.Quotes==null || a.Quotes.Count==0 || a.Quotes.Count>6) errors.Add("quotes 要有1至6段当事人原话");
            if (errors.Count>0) return String.Join("。",errors)+"。";
            if (a.Quotes.Any(q=>q==null || q.Id==null || !sources.Contains(q.Id) || !DiaryField(q.Quote,180) ||
                    archive.Evidence[q.Id].Forwarded || !archive.Evidence[q.Id].Text.Contains(q.Quote)))
                return "quotes 的每段 quote 要摘对应 id 里当事人真正说出的连续原话，每段1至180字。";
            if (a.DailyBasis!=null) {
                var q=a.DailyBasis;
                if (q.Id==null || !sources.Contains(q.Id) || !DiaryField(q.Quote,90) || archive.Evidence[q.Id].Forwarded ||
                    !archive.Evidence[q.Id].Text.Contains(q.Quote)) return "daily_basis 请从当事人同页 evidence 中逐字摘取适用范围的依据。";
                q.Role=archive.Evidence[q.Id].Role;
            }
            foreach (var q in a.Quotes) q.Role=archive.Evidence[q.Id].Role;
            var oldCare=old==null || old.Agreement==null ? null : old.Agreement.Care;
            foreach (var q in new[]{a.Care,a.ReleasedCare}.Where(q=>q!=null)) {
                if (q.Id==null || !sources.Contains(q.Id) || !DiaryField(q.Quote,72) || archive.Evidence[q.Id].Forwarded ||
                    !archive.Evidence[q.Id].Text.Contains(q.Quote)) return "保留或撤回缘由都要引用同页 evidence 的真实原句，至多72字。";
                q.Role=archive.Evidence[q.Id].Role;
            }
            if (a.ReleasedCare!=null && (oldCare==null || oldCare.Role!=a.ReleasedCare.Role ||
                archive.Evidence[a.ReleasedCare.Id].Order<=archive.Evidence[oldCare.Id].Order))
                return "撤回以前的感受，需要当事人自己后来明确改口的原话。";
            if (oldCare!=null && a.Care==null && a.ReleasedCare==null) a.Care=oldCare;
            var who=new HashSet<string>(a.Quotes.Select(q=>archive.Evidence[q.Id].Role));
            if (a.Signals!=null && (a.Signals.Count>4 || a.Signals.Any(signal=>!DiaryField(signal,60) ||
                !a.Quotes.Any(q=>archive.Evidence[q.Id].Text.Contains(signal)))))
                return "暗号要来自所引当事人的原句，可留空，也可填最多四个。";
            bool sameAttribution=closing && a.Speaker==previous.Speaker;
            if (!sameAttribution && (a.Speaker=="both" ? who.Count!=2 : !who.Contains(a.Speaker)))
                return "约定说话人需要对应的原话；只有一方说过，不能填双方已答应。";
            var direct=a.Quotes.Where(q=>IndependentAgreementQuote(q,old,archive)).Select(q=>archive.Evidence[q.Id]).ToList();
            if (direct.Count==0 || !sameAttribution && a.Speaker=="both" && !direct.Any(e=>e.Role=="user"))
                return "只重复自己从旧日记读来的话，不能形成新的相处约定。";
            if (old!=null && old.Agreement!=null && old.Agreement.Quotes!=null) {
                int last=old.Agreement.Quotes.Select(q=>archive.Evidence[q.Id].Order).DefaultIfEmpty(-1).Max();
                if (a.Quotes.All(q=>archive.Evidence[q.Id].Order<last)) return "旧原话不能盖过后来那次更正，请核对后一方真正说过的话。";
                if (!old.Agreement.InForce(DateTime.UtcNow) && a.InForce(DateTime.UtcNow) &&
                    !direct.Any(e=>e.Order>last && !old.Agreement.Quotes.Any(q=>q.Id==e.Id)))
                    return "已经结束或到期的约定需要后来的真实新话，才能重新生效。";
            }
            return null;
        }

        private static Dictionary<string,string> VisibleDiaryWords(IEnumerable<ConversationHistoryLine> history)
        {
            var visible=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var row in history) {
                string id=row.Entry==null ? row.EvidenceId : row.Entry.DiaryMessageId;
                if (id!=null) visible[id]=row.Message["content"];
            }
            return visible;
        }

        private static bool OriginalAgreementInView(LivingAgreement a,IDictionary<string,string> visible)
        {
            if (visible==null || a.Quotes==null || a.Quotes.Count==0 || a.Quotes.Any(q=>q==null)) return false;
            foreach (var q in a.Quotes.Concat(new[]{a.DailyBasis,a.Care}).Where(q=>q!=null)) {
                string words;
                if (q.Id==null || String.IsNullOrEmpty(q.Quote) || !visible.TryGetValue(q.Id,out words) ||
                    words==null || !words.Contains(q.Quote)) return false;
            }
            return true;
        }

        internal static AgreementSelection PickAgreements(DiaryWorldSnapshot world,string query,DateTime now,int budget,
            IDictionary<string,string> visible=null,Dictionary<string,long> lastSent=null,bool tools=true)
        {
            var result=new AgreementSelection();
            var available=world.Pages.Where(p=>p.Agreement!=null).ToList();
            if (available.Count==0) return result;
            var sceneIds=new HashSet<string>(available.Where(p=>p.Agreement.Scope=="scene" && p.Agreement.InForce(now)).Select(p=>p.Id));
            var links=world.Links.Where(l=>sceneIds.Contains(l.FromId) || sceneIds.Contains(l.ToId)).ToList();
            var lookupIds=new HashSet<string>(sceneIds.Concat(links.Select(l=>l.FromId)).Concat(links.Select(l=>l.ToId)));
            var nearby=new DiaryWorldSnapshot{Pages=world.Pages.Where(p=>lookupIds.Contains(p.Id)).ToList(),Links=links};
            var ranked=RankDiaryPages(nearby,query??"",sceneOnly:true).Select((p,i)=>new {p.Id,rank=i}).ToDictionary(x=>x.Id,x=>x.rank);
            foreach (var p in available.Where(p=>p.Agreement.Signals!=null && p.Agreement.Signals.Contains((query??"").Trim())))
                ranked[p.Id]=-1;
            var eligible=new List<DiaryPage>();
            foreach (var p in available) {
                if (!p.Agreement.InForce(now)) result.Decisions[p.Id]="已结束或到期";
                else if (OriginalAgreementInView(p.Agreement,visible)) result.Decisions[p.Id]="完整依据已在这轮原话中";
                else eligible.Add(p);
            }
            var overflow=new List<string>();
            var content=new List<string>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in eligible.OrderBy(p=>p.Agreement.Kind=="boundary" && (p.Agreement.Scope=="daily" || ranked.ContainsKey(p.Id)) ? 0 :
                    ranked.ContainsKey(p.Id) ? 1 : 2)
                .ThenBy(p=>lastSent!=null && lastSent.ContainsKey(p.Id) ? lastSent[p.Id] : -1)
                .ThenBy(p=>ranked.ContainsKey(p.Id) ? ranked[p.Id] : Int32.MaxValue).ThenBy(p=>p.Id,StringComparer.Ordinal)) {
                string cue=(p.Agreement.Scope=="daily" ? "平日 · " : "限场景 · ")+p.Agreement.Cue();
                if (seen.Contains(cue)) { result.Decisions[p.Id]="同义同范围的短句已带入"; continue; }
                string row="["+p.Id+"] "+cue;
                int cost=ContextWindowBudget.Estimate(row+"\n");
                if (cost>budget) { result.Decisions[p.Id]="本轮篇幅已满，仍可翻目录"; overflow.Add(p.Agreement.Kind); continue; }
                budget-=cost; seen.Add(cue); content.Add(row); result.Pages.Add(p);
                result.Decisions[p.Id]=p.Agreement.Scope=="daily" ? "作为平日默契带入" : "列出场景，由她按眼前情况决定";
            }
            if (content.Count>0 || overflow.Count>0) result.Text="\n【我如今对相处的理解】你在压缩或补查时另读材料修订约定；聊天时可以查阅。清单只显示现状，无法据此断定上次是否有意保留。后来放宽、改口或撤回，以较晚的原话为准。限场景的只在适用时采用。"+
                (tools ? "可用 open_diary 按页号翻原话。" : "")+"\n"+
                String.Join("\n",content)+(overflow.Count==0 ? "" : "\n本轮未列 "+String.Join("、",overflow.GroupBy(k=>k)
                    .Select(g=>(g.Key=="boundary" ? "边界" : g.Key=="habit" ? "习惯" : g.Key=="permission" ? "许可" : "承诺")+g.Count()))+
                    (tools ? "。可翻完整目录 list_agreements。" : "。"));
            return result;
        }

        private AgreementSelection AgreementsFor(StoredPersona p,string scene,DateTime now,int budget,
            IEnumerable<ConversationHistoryLine> history,DiaryWorldSnapshot world=null,bool tools=true)
        {
            if (world==null && (p.Diary==null || !p.Diary.Pages.Any(page=>page.Agreement!=null))) return new AgreementSelection();
            return PickAgreements(world??BuildDiaryWorld(p),scene,now,budget,VisibleDiaryWords(history),p.AgreementLastShown,tools);
        }

        private static void RememberCatalogUse(StoredPersona owner,AgreementSelection selection)
        {
            if (selection==null || selection.Pages.Count+selection.InnerPages.Count==0) return;
            if (owner.AgreementLastShown==null) owner.AgreementLastShown=new Dictionary<string,long>();
            long now=DateTime.UtcNow.Ticks;
            foreach (var page in selection.Pages) owner.AgreementLastShown[page.Id]=now;
            foreach (var page in selection.InnerPages) owner.AgreementLastShown["inner:"+page.Id]=now;
        }

        private static string AgreementScene(string words,string activity,ConversationHistoryLines history)
        {
            string query=(words+" "+activity).Trim();
            if (history==null || query.Length==0) return query;
            bool continuing=new[]{"刚才","接着","继续","然后呢","后来呢","那件事","这个呢","你觉得呢"}.Any(query.Contains);
            var wordsHere=Terms(query);
            var recent=history.AsEnumerable().Reverse().Where(l=>l.Entry!=null && l.Message!=null)
                .Take(2).Select(l=>Clip(l.Message["content"],200)).ToList();
            if (history.PreviousSummary!=null) recent.Add(Clip(history.PreviousSummary["content"],600));
            var overlap=recent.Where(line=>continuing || Terms(line).Overlaps(wordsHere));
            return String.Join(" ",new[]{query}.Concat(overlap));
        }

        private bool HasAgreements(StoredPersona p)
        { return p.Diary!=null && p.Diary.Pages.Any(page=>page.Agreement!=null) &&
            BuildDiaryWorld(p).Pages.Any(page=>page.Agreement!=null && page.Agreement.InForce(DateTime.UtcNow)); }

        private AgreementSelection LetterAgreements(StoredPersona p,string scene,DateTime now,bool localOnly=false,IDictionary<string,string> visible=null)
        {
            var archive=new DiaryArchive(this,p);
            var world=archive.World;
            if (localOnly) world=new DiaryWorldSnapshot {Links=world.Links,Pages=world.Pages.Where(page=>{
                if (page.Agreement==null) return false;
                var origin=MakeDiaryReceipt(p,archive,new[]{page.Id});
                return origin.ReadingScope==null && origin.ProfilePermissions==null && origin.ProfileWebOwner==null;
            }).ToList()};
            var selection=PickAgreements(world,scene,now,DesktopPreferences.Load(DataDirectory).AgreementBudgetTokens,visible,p.AgreementLastShown,false);
            if (!localOnly) {
                var inner=BringCloseDiaryPages(p,selection,world);
                selection.InnerPages=inner;
                if (inner.Count>0) selection.InnerText=Serializer().Serialize(inner.Select(CloseDiaryThought));
            }
            selection.PermissionRevision=Zhihu.Revision;
            selection.Access=MakeDiaryReceipt(p,archive,selection.Pages.Concat(selection.InnerPages).Select(page=>page.Id));
            return selection;
        }

        internal bool CurrentAgreements(StoredPersona p,AgreementSelection selection,DateTime now)
        {
            if (selection==null || selection.Pages.Count==0 && selection.InnerPages.Count==0 &&
                selection.ToolPages.Count==0 && selection.ActiveToolAgreements.Count==0) return true;
            return selection.PermissionRevision==Zhihu.Revision && selection.Current(p,now);
        }

        private static void CarryLetterAgreements(AgreementSelection selection,HashSet<string> evidence,ref string binding,ref ReadingAccess read)
        {
            if (selection==null || selection.Access==null) return;
            var origin=selection.Access;
            evidence.UnionWith(selection.Pages.Select(page=>page.Id));
            evidence.UnionWith(selection.InnerPages.Where(p=>p.NotebookSource==null).Select(p=>p.Id));
            if (origin.MemoryIds!=null) evidence.UnionWith(origin.MemoryIds);
            if (origin.ReadingScope==null && origin.ProfilePermissions==null) return;
            binding=origin.ReadingScope??binding;
            var scopes=(read==null ? new string[0] : read.Sources??new string[0]).Concat(origin.ProfilePermissions??new string[0]).Distinct().ToArray();
            read=new ReadingAccess {Sources=scopes,PublicReading=scopes.Length==0,WebOwner=origin.ProfileWebOwner??(read==null ? null : read.WebOwner)};
        }

        internal string LastAgreementChoice(string persona,string page)
        {
            return Access(s=>{
                var owner=s.Character(persona);
                string reason;
                return owner.LastAgreementChoices!=null && owner.LastAgreementChoices.TryGetValue(page,out reason) ?
                    "上次聊天 · "+reason+"。该轮约定约 "+owner.LastAgreementEstimatedTokens+"、内圈目录约 "+owner.LastInnerEstimatedTokens+" 个输入 token。" : null;
            });
        }
        internal string LastCatalogUsage()
        {
            return Access(s=>{
                var owner=s.Character(s.PersonaId);
                return owner.LastAgreementChoices==null ? null : "上次聊天的约定目录约 "+owner.LastAgreementEstimatedTokens+
                    " 个输入 token，内圈目录约 "+owner.LastInnerEstimatedTokens+" 个，包含目录说明。";
            });
        }
    }
}
