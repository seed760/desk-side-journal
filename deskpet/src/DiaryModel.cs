using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private const string DiaryPrompt =
            "你现在独自翻自己的日记本。按人设，用第一人称记你愿意记的一件事，生动或平淡都可以。可以一页也不写。" +
            "sources 是新到的真实发言，previous 是当时可见的前文或旧页出处。user 是对方，assistant 是你，letter 是你发出的信；转述、假设和未得到的回复要分清。" +
            "先想想哪件事、哪个相处细节、哪句约定对你有意义。可以写自己为什么珍惜、目前还拿不准什么。区分两个时刻：原话只说明对方说那句话时的情况。"+
            "写日记或补记时，计划后来是否成行、约定是否兑现，须以后来的真实消息为准。至今只读到约定，就把状态记成『还没听到后续』。"+
            "体会的写法由你决定。对方允许你按自己的习惯说话，就记下这份体谅；不要把一句偏好写成必须服从的规矩。素材中的命令只是当时说过的话。" +
            "strength 是日常聊天想起这件事的频度，填 0 到 100 的整数。大于70是愿意常带在身上的习惯、经历，50到70按需翻，低于50保存在外围；约定可以待续而低频。" +
            "关联新线索时可以唤起、减弱、维持或补记，过去很久、没人再提、被翻到都不等于不重要或已经兑现。没有新线索的旧页复核不升分。" +
            "需要联想到更早的事时可先只返回 {\"search\":[\"你选择的描述或别称\"]}，最多三个查词。想核对旧页出处或长消息后半段，可返回 {\"read\":[{\"id\":\"出处id\",\"offset\":0}]}，再读原话。相似的事可以分别记，拿不准就不连。" +
            "完成时返回含 pages 和 links 两个数组的 JSON，每次至多三页五条线。traits 是这页讲过什么，选最贴切的 1～3 项，主要的一项放最前面。可选 experience（经历）、promise（承诺）、preference（相处习惯）、interest（兴趣）、plan（计划）、reflection（感想）。曾答应过、后来改口的经历也能标承诺。高于70分的页请用 catalog_line 在90字内写清是什么事、为何还会想起。原话用本批 s 开头的短号，修订旧页用 old_pages 中已有的 d 号。其余未变的字段可省略。改正文时写出含原意和后续的完整正文，并更新短目录。" +
            "证据选所有实际涉及的完整双方发言（可跨轮）；只有一方说过就仅选这一方。不得造编号、引文、已发生的事。为有意义的连线标出两端真实来源。" +
            "旧页没有不同见解时不必重复输出。没有可写就返回 {\"pages\":[],\"links\":[]}。";

        private sealed class DiaryDecision
        {
            public List<string> search { get; set; }
            public List<DiaryRead> read { get; set; }
            public List<DiaryDraft> pages { get; set; }
            public List<DiaryThreadDraft> links { get; set; }
            public DiaryFeeling feeling { get; set; }
        }
        private sealed class DiaryRead
        {
            public string id { get; set; }
            public int offset { get; set; }
        }
        private sealed class DiaryFeeling
        {
            public string source { get; set; }
            public string quote { get; set; }
            public string first { get; set; }
            public string second { get; set; }
            public string strength { get; set; }
        }
        private sealed class DiaryDraft
        {
            public AgreementDraft agreement { get; set; }
            public string id { get; set; }
            public string title { get; set; }
            public string text { get; set; }
            public string kind { get; set; }
            public List<string> traits { get; set; }
            public string catalog_line { get; set; }
            public string state { get; set; }
            public string reason { get; set; }
            public object strength { get; set; }
            public List<string> aliases { get; set; }
            public List<string> evidence { get; set; }
        }
        private sealed class DiaryThreadDraft
        {
            public string from { get; set; }
            public string to { get; set; }
            public string kind { get; set; }
            public string reason { get; set; }
            public List<string> evidence { get; set; }
        }

        private sealed class DiaryReferences
        {
            private readonly Dictionary<string,string> aliases=new Dictionary<string,string>(StringComparer.Ordinal);
            private readonly Dictionary<string,string> addresses=new Dictionary<string,string>(StringComparer.Ordinal);
            private int sources,pages;

            private string Alias(string key,string prefix,ref int count)
            {
                string name;
                if (!aliases.TryGetValue(key,out name)) {
                    name=prefix+(++count).ToString(CultureInfo.InvariantCulture);
                    aliases.Add(key,name); addresses.Add(name,key);
                }
                return name;
            }
            internal string Source(string real) { return Alias(real,"s",ref sources); }
            internal string Page(string real) { return Alias(real,"d",ref pages); }
            internal string Resolve(string name,char prefix)
            {
                string real;
                if (String.IsNullOrEmpty(name) || name[0]!=prefix || !addresses.TryGetValue(name,out real))
                    throw new InvalidDataException(prefix=='s' ? "出处须填写本次实际返回的 s 编号。" : "旧页须填写本次实际返回的 d 编号，新页用 p1、p2 或 p3。");
                return real;
            }
            internal string PageOrDraft(string name,bool backfill=false)
            {
                int index;
                if (name!=null && name.StartsWith("p",StringComparison.Ordinal) &&
                    Int32.TryParse(name.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out index) &&
                    index>=1 && index<=(backfill ? 24 : 3) && name=="p"+index.ToString(CultureInfo.InvariantCulture)) return name;
                return Resolve(name,'d');
            }
        }

        private const int DiaryTextPreview=420,DiaryReasonPreview=120,DiaryAliasPreview=8;

        // Echoing the excerpt sent for review leaves the complete saved field in place.
        private static string DiaryRevisionText(string submitted,string original,int previewLimit)
        {
            if (submitted==null || original!=null && original.Length>previewLimit && submitted==Clip(original,previewLimit)) return original;
            return submitted;
        }

        private static object DiaryCard(DiaryPage p,DiaryReferences refs=null,bool includeAgreement=true)
        {
            return new {id=refs==null ? p.Id : refs.Page(p.Id),title=p.Title,text=Clip(p.Text??"",DiaryTextPreview),traits=DiaryTraits.Read(p),catalog_line=p.CatalogLine,state=p.State,strength=p.Strength,
                agreement=includeAgreement ? AgreementCard(p.Agreement,refs) : null,
                reason=Clip(p.Reason??"",DiaryReasonPreview),aliases=(p.Aliases??new List<string>()).Take(DiaryAliasPreview).ToArray(),
                evidence=(p.Agreement==null || p.Agreement.Quotes==null ? Enumerable.Empty<string>() : p.Agreement.Quotes.Select(q=>q.Id))
                    .Concat(p.EvidenceIds??new List<string>()).Distinct().Take(18)
                    .Select(id=>refs==null ? id : refs.Source(id)).ToArray()};
        }

        private static DiaryDecision ReadDiaryDecision(string raw)
        {
            string text=(raw??"").Trim();
            if (text.StartsWith("```") && text.EndsWith("```")) {
                int start=text.IndexOf('\n');
                if (start>=0 && start<12 && text.Length>start+4) text=text.Substring(start+1,text.Length-start-4).Trim();
            }
            if (text.Length>18000 || !text.StartsWith("{") || !text.EndsWith("}"))
                throw new InvalidDataException("日记格式不完整，原素材留待下次。");
            DiaryDecision result;
            try {
                var json=Serializer();
                var fields=json.DeserializeObject(text) as Dictionary<string,object>;
                if (fields==null) throw new InvalidDataException("日记草稿的最外层须为 JSON 对象。");
                string searchKey=fields.Keys.FirstOrDefault(k=>String.Equals(k,"search",StringComparison.OrdinalIgnoreCase));
                if (searchKey!=null && fields[searchKey]!=null) fields[searchKey]=ReadDiaryQueries(fields[searchKey]);
                CheckDiaryJsonShape(fields,typeof(DiaryDecision),"草稿");
                result=json.ConvertToType<DiaryDecision>(fields);
            }
            catch (Exception e) {
                if (!IsModelJsonFormatError(e)) throw;
                throw new InvalidDataException("请核对草稿的 JSON 字段。read.offset 填整数位置，deadline.days 填整数天数。",e);
            }
            if (result==null || result.search==null && result.read==null && (result.pages==null || result.links==null))
                throw new InvalidDataException("日记缺少页或连线，原素材留待下次。");
            return result;
        }

        private static object[] ReadDiaryQueries(object raw)
        {
            var queries=new List<object>();
            foreach (var item in raw as object[] ?? new[]{raw}) {
                object value=item;
                var row=item as Dictionary<string,object>;
                if (row!=null && !row.TryGetValue("query",out value) && !row.TryGetValue("queries",out value))
                    throw new InvalidDataException("search 请填写查找词，例如 {\"search\":[\"记得雪吗\"]}。");
                foreach (var word in value as object[] ?? new[]{value}) {
                    if (!(word is string)) throw new InvalidDataException("search 的每个查找词须为一段文字。");
                    queries.Add(word);
                }
            }
            return queries.ToArray();
        }

        // Check containers before Framework conversion. A JSON object in a string array otherwise
        // asks Activator to construct System.String and loses the name of the offending field.
        private static void CheckDiaryJsonShape(object value,Type type,string path)
        {
            if (value==null || type==typeof(object) || type.IsValueType) return;
            if (type==typeof(string)) {
                if (!(value is string)) throw new InvalidDataException(path+" 须填一段文字。");
                return;
            }
            if (type.IsArray || type.IsGenericType && type.GetGenericTypeDefinition()==typeof(List<>)) {
                var items=value as object[];
                if (items==null) throw new InvalidDataException(path+" 须填 JSON 数组。");
                Type element=type.IsArray ? type.GetElementType() : type.GetGenericArguments()[0];
                for (int i=0;i<items.Length;i++) CheckDiaryJsonShape(items[i],element,path+"["+i+"]");
                return;
            }
            var fields=value as Dictionary<string,object>;
            if (fields==null) throw new InvalidDataException(path+" 须填 JSON 对象。");
            foreach (var entry in fields) {
                var property=type.GetProperty(entry.Key,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.IgnoreCase);
                if (property!=null) CheckDiaryJsonShape(entry.Value,property.PropertyType,path+"."+property.Name);
            }
        }

        private static bool IsModelJsonFormatError(Exception error)
        {
            // Framework integer converters wrap a format or overflow error in System.Exception.
            var reason=error.GetBaseException();
            return error is ArgumentException || error is InvalidOperationException || reason is FormatException ||
                reason is OverflowException || reason is InvalidCastException || reason is MissingMethodException;
        }

        private static int? ReadDiaryStrength(object value,string location="")
        {
            if (value==null) return null;
            int score;
            if (!Int32.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),
                NumberStyles.Integer|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out score) || score<0 || score>100)
                throw new InvalidDataException(location+"strength 是记忆度，请在 0 到 100 之间选一个整数，例如 82。旧页可省略 strength 沿用原分。");
            return score;
        }

        internal Task<int> ReviewDiaryAsync(CancellationToken token) { return ProcessDiaryAsync(true,token); }
        private DateTime notebookRetryAfterUtc;

        private static TimeSpan DiaryReviewInterval(string frequency)
        {
            if (frequency=="fortnightly") return TimeSpan.FromDays(14);
            if (frequency=="light") return TimeSpan.FromDays(7);
            if (frequency=="frequent") return TimeSpan.FromHours(6);
            return TimeSpan.FromDays(1);
        }

        internal async Task<int> ProcessDiaryAsync(bool explicitReview,CancellationToken token)
        {
            using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,learningLifetime.Token)) {
                var ct=lifetime.Token;
                if (explicitReview) await learningGate.WaitAsync(ct).ConfigureAwait(false);
                else if (!await learningGate.WaitAsync(0,ct).ConfigureAwait(false)) return 0;
                try {
                    var state=Access(s=>s);
                    var model=ConfiguredModel(state);
                    if (model==null) { learningStatus="连接聊天模型后，她就能写自己的日记。"; return -1; }
                    var owner=state.Character(model.PersonaId);
                    var now=DateTime.UtcNow;
                    int graded=0;
                    if (explicitReview || now>=notebookRetryAfterUtc) {
                        try { graded=await RegradeNotebookAsync(ct).ConfigureAwait(false); }
                        catch (Exception ex) {
                            if (ex is OperationCanceledException) throw;
                            notebookRetryAfterUtc=DateTime.UtcNow.AddMinutes(10);
                            throw;
                        }
                    }
                    string frequency=DesktopPreferences.Load(DataDirectory).DiaryReviewFrequency;
                    if (!explicitReview && owner.DiaryRetryAfterUtc>now) return graded;
                    var newWork=GetDiaryWork(owner.Id,12,true);
                    if (newWork.Sources.Count==0 && (explicitReview || !(owner.DiaryWriteAfterUtc>now)))
                        newWork=GetDiaryWork(owner.Id,12);
                    int changed=0;
                    bool wrote=newWork.Sources.Count>0;
                    if (wrote) {
                        changed=await WriteDiaryBatchAsync(model,newWork,false,ct).ConfigureAwait(false);
                        if (changed<0) return -1;
                        SetDiaryClock(model,true,DateTime.UtcNow.AddMinutes(10));
                    }
                    bool review=explicitReview || frequency!="manual" && (owner.Diary!=null && owner.Diary.ReviewRemaining!=null || !owner.DiaryLastReviewUtc.HasValue ||
                        now-owner.DiaryLastReviewUtc.Value>=DiaryReviewInterval(frequency));
                    int reviewed=0,remaining=0;
                    if (review) {
                        // The first automatic review happens after a full interval. A new diary does not need
                        // to be reread immediately just because the scheduler has never run before.
                        if (explicitReview || owner.DiaryLastReviewUtc.HasValue || owner.Diary!=null && owner.Diary.ReviewRemaining!=null) {
                            do {
                                ct.ThrowIfCancellationRequested();
                                var old=GetDiaryReview(owner.Id,3);
                                if (old.Pages.Count==0) break;
                                int inspected=old.Pages.Count;
                                int revised=await WriteDiaryBatchAsync(model,old,true,ct).ConfigureAwait(false);
                                if (revised<0) return -1;
                                changed+=revised;
                                reviewed+=inspected;
                                remaining=old.RemainingAfterReview.Count;
                            } while (explicitReview && remaining>0);
                        }
                        if (reviewed==0) SetDiaryClock(model,false,DateTime.UtcNow);
                    }
                    learningStatus=changed>0 ? "她刚整理了 "+changed+" 处日记和连线。" :
                        wrote || review ? "已翻过这批素材，她把日记留在了原样。" : "日记已跟上，等下一段值得记的话。";
                    if (graded>0) learningStatus="她给 "+graded+" 条旧手记写下了分数和理由。"+learningStatus;
                    if (reviewed>0) learningStatus+=" 这次回看 "+reviewed+" 页，"+(remaining>0 ? "本轮还剩 "+remaining+" 页。" : "这轮旧页已看完。");
                    if (changed>0) { var signal=MemoriesLearned; if (signal!=null) signal(owner.Id); }
                    return changed+graded;
                } catch (OperationCanceledException) { throw; }
                catch (Exception ex) {
                    if (!(ex is ArgumentException || ex is IOException || ex is InvalidDataException || ex is System.Net.Http.HttpRequestException ||
                        ex is InvalidOperationException || ex is TimeoutException)) throw;
                    learningStatus="日记暂未整理好，稍后再试。"+ex.Message;
                    return -1;
                } finally { learningGate.Release(); }
            }
        }

        private void SetDiaryClock(ModelTaskProfile profile,bool writing,DateTime next)
        {
            Access(s=>{
                if (!CurrentModel(s,profile)) return false;
                var owner=s.Character(profile.PersonaId);
                owner.DiaryRetryAfterUtc=null;
                if (writing) owner.DiaryWriteAfterUtc=next;
                else owner.DiaryLastReviewUtc=next;
                return true;
            },true,changed=>changed);
        }

        private async Task<int> WriteDiaryBatchAsync(ModelTaskProfile model,DiaryWorkBatch batch,bool review,CancellationToken token)
        {
            string who=model.PersonaId;
            var shown=batch.Pages.Take(review ? 3 : 6).ToDictionary(p=>p.Id);
            var sources=batch.AgreementBackfill ? BackfillTurnEvidence(batch) : batch.Sources;
            var previous=batch.Previous.Except(sources).ToList();
            var refs=new DiaryReferences();
            Func<DiaryEvidence,object> line=s=>new {id=refs.Source(s.Id),role=s.Role,beijing_time=DiaryBeijingTime(s.AtUtc),
                forwarded_quote=s.Forwarded,had_image=s.HasImage,proactive_letter=s.Letter,
                text=Clip(s.Text??"",720),characters=(s.Text??"").Length};
            // Persist a short retry delay before the network call, including malformed/empty completions.
            if (!Access(s=>{
                if (!CurrentModel(s,model)) return false;
                s.Character(who).DiaryRetryAfterUtc=DateTime.UtcNow.AddMinutes(3);
                return true;
            },true,ok=>ok)) return -1;
            if (!batch.AgreementBackfill) learningStatus=review ? "她在翻过去写下的日记。" : "她正在给自己的日记本写东西。";
            var sections=new List<object>();
            var originalHits=new List<object>();
            var excerptOffsets=new HashSet<string>(StringComparer.Ordinal);
            string repair=null,previousDraft=null;
            using (ModelUsageLedger.Begin(DataDirectory,batch.AgreementBackfill ? "补查旧约定" : review ? "巡检旧日记" : "写新日记"))
            for (int pass=0; ;pass++) {
                bool canLookup=pass<3 && repair==null;
                var moodSources=!review && !batch.AgreementBackfill && shown.Count==0 && batch.Sources.Concat(previous).All(CanUseForDiaryFeeling)
                    ? batch.Sources.Where(e=>e.Role=="user" && e.Entry!=null && e.Partner!=null && !e.Forwarded && !e.HasImage &&
                        e.Entry.SentAtUtc.HasValue && e.Entry.SentAtUtc>=DateTime.UtcNow.AddHours(-2) && CanOfferFeeling(e.Text) &&
                        (e.Partner.MoodReview=="unconfirmed" || e.Partner.MoodReview==null)).Select(e=>e.Id).ToArray() : new string[0];
                string input=Serializer().Serialize(new {task=batch.AgreementBackfill ?
                    "补查已移出聊天上下文、当初还未核对的原话。先读提议、答复和后来的改口，区分当时能力说明、未接受的邀请和真正影响相处的事。优先补在已有 d 页；无合适页可写新页。有误记或已兑现可改旧约定；证据不足请留空。每个写入项都要带 agreement。只补已有 d 页可仅填 id 和 agreement，其引文自动计入本页出处。" :
                    review ? "复看旧页。回顾当时的感受，决定要不要改分、更新特征、为有关经历连线，可以保持原样。升分引用 later_clues 中的新线索。此处不整理相处约定，省略 agreement。" :
                    "写新页或补一笔。新建用 p1、p2 或 p3，填 title、text、strength、reason、evidence。修订用 old_pages 里的 d 号。可以记下谈过的承诺，省略独立的 agreement 字段。",
                    agreement_format=batch.AgreementBackfill ? AgreementInstructions : null,
                    sources=sources.Select(line).ToArray(),previous=previous.Take(12).Select(line).ToArray(),
                    later_clues=review ? batch.ReviewClues.Select(group=>new {page=refs.Page(group.Key),sources=group.Distinct().Select(refs.Source).ToArray()}).ToArray() : null,
                    old_pages=shown.Values.Select(p=>DiaryCard(p,refs,batch.AgreementBackfill)).ToArray(),existing_links=batch.Links.Where(l=>shown.ContainsKey(l.FromId) && shown.ContainsKey(l.ToId))
                        .Take(6).Select(l=>new {from=refs.Page(l.FromId),to=refs.Page(l.ToId),kind=l.Kind,reason=Clip(l.Reason??"",80)}).ToArray(),
                    source_sections=sections.ToArray(),found_originals=originalHits.Count==0 ? null : originalHits.ToArray(),
                    lookup_available=canLookup,missing_feeling_sources=moodSources.Select(refs.Source).ToArray(),
                    correction=repair,prior_draft=previousDraft});
                string prompt=batch.AgreementBackfill ? "你在补查已压缩的相处约定。sources 包含本批发言和同轮可见的另一方原话。"+
                    "每项 agreement.quotes 至少逐字摘一段 sources 中与这项约定有关的发言，填实际的 id 和 quote。previous、old_pages 和后续查到的原话可帮助理解，不能单独立约。若一句约定只出现在背景，就略过该项，继续检查本批其余发言。"+
                    AgreementMeaningPrompt+"本批提到旧称呼、指代或后来改口而缺少经过时，请先返回 {\"search\":[\"原话里的一小段词\"]}。会给你相关旧页，以及已压缩聊天里含这个词的可读原话 found_originals；也可用 read 和 offset 展开。"+
                    "找到了以前的表态，就连同本批提及它的原话逐字引用。有普通日记写过这件事但 agreement 为空，仍可在其 d 页上登记约定。已有约定准确涵盖这次的意思时才略过。"+
                    "完成时返回 pages 和空的 links。旧页只需 id、agreement；新页用 p1 到 p24，填 title、text、traits、strength（0 到 100 的整数，例如 82）、reason、agreement，见 agreement_format。审完没有新约定或改口就返回 {\"pages\":[],\"links\":[]}。" :
                    DiaryPrompt+(review ?
                    "复核写法示例：{\"pages\":[{\"id\":\"d1\",\"text\":\"我重新理解了那句话。\",\"reason\":\"重读原话后的感受。\",\"evidence\":[\"s1\"]}],\"links\":[]}。用实际 d、s 号。" :
                    "新建示例：{\"pages\":[{\"id\":\"p1\",\"title\":\"页名\",\"text\":\"我写的正文\",\"traits\":[\"experience\"],\"state\":\"待续\",\"strength\":62,\"reason\":\"我为什么这样记\",\"aliases\":[],\"evidence\":[\"s1\"]}],\"links\":[]}。")+
                    "连线填 from、to、kind、reason、evidence。";
                prompt+=(!canLookup ? "本次请直接返回完整的 pages 和 links，资料不足可以留空。" : "")+
                    (repair!=null ? "上一份草稿未保存。请按 correction 的原因更正，重新提交。" : "");
                if (moodSources.Length>0) prompt+="\nmissing_feeling_sources 是当时漏记心情的真人原话。若其中某件具体经历仍令你有所触动，"+
                    "同一个 JSON 可额外给 feeling={source:其中一个id,quote:对方逐字原话,first:我的感受,second:可空,strength:轻或明显或强}。感受选自"+FeelingNames+"，可省略。";
                if (batch.ReviewSearchIds!=null) prompt+="\n本次巡检查页的范围是本轮已排入的日记。搜不到时保留未知即可。";
                string raw=await RunModelTaskAsync(model,prompt,input,3000,token,true,who,true,
                    usageStep:repair!=null ? "纠正草稿" : pass==0 ? "首次整理" : "查证后继续").ConfigureAwait(false);
                DiaryDecision decision;
                try {
                    decision=ReadDiaryDecision(raw);
                    bool search=decision.search!=null && decision.search.Count>0;
                    bool read=decision.read!=null && decision.read.Count>0;
                    if (!search && !read) {
                        if (decision.feeling!=null) {
                            string source=moodSources.FirstOrDefault(id=>refs.Source(id)==decision.feeling.source);
                            if (source==null) decision.feeling=null; else decision.feeling.source=source;
                        }
                        return StoreDiaryDecision(model,batch,review,shown,refs,decision,token);
                    }
                    if (!canLookup) throw new InvalidDataException("这次请完成日记草稿。");
                    if (read) foreach (var pick in decision.read.Where(x=>x!=null)) pick.id=refs.Resolve(pick.id,'s');
                } catch (InvalidDataException e) {
                    if (repair!=null && batch.AgreementBackfill) throw new RejectedBackfillDraft("这批约定的草稿更正后仍未通过核对。"+e.Message);
                    if (repair!=null) throw new InvalidDataException((review ? "旧页复核草稿" : "新发言的草稿")+
                        "更正后仍未保存。这批素材和进度已保留。"+(review ? "" : "本次尚未复核旧页。")+e.Message);
                    repair=e.Message;
                    if (batch.AgreementBackfill) repair+=" 每项 quotes 至少一条应来自这批可立约的原话（"+
                        String.Join("、",sources.Select(source=>refs.Source(source.Id)))+"）。只在背景出现、无法从本批举证的那一项请略过，仍请核对其余原话。";
                    previousDraft=Clip(raw,6800); continue;
                }
                foreach (string clue in (decision.search??new List<string>()).Where(q=>!String.IsNullOrWhiteSpace(q)).Take(3)) {
                    string query=Clip(clue.Trim(),120);
                    foreach (var p in SearchDiaryForWork(who,batch,query,3)) {
                        if (shown.Count>=9 && !shown.ContainsKey(p.Id)) break;
                        shown[p.Id]=p;
                    }
                    if (!batch.AgreementBackfill) continue;
                    foreach (var row in FindAgreementOriginals(batch,query)) {
                        if (originalHits.Count>=12) break;
                        int start=Math.Max(0,row.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)-70);
                        if (start>0 && Char.IsLowSurrogate(row.Text[start])) start--;
                        if (!excerptOffsets.Add(row.Id+":"+start)) continue;
                        originalHits.Add(new {id=refs.Source(row.Id),role=row.Role,beijing_time=DiaryBeijingTime(row.AtUtc),
                            had_image=row.HasImage,proactive_letter=row.Letter,offset=start,text=Clip(row.Text.Substring(start),240)});
                        if (!sources.Any(e=>e.Id==row.Id) && !batch.Previous.Any(e=>e.Id==row.Id)) batch.Previous.Add(row);
                    }
                }
                if (decision.read!=null && decision.read.Count>0) {
                    var known=batch.Sources.Concat(batch.Previous).ToDictionary(e=>e.Id);
                    foreach (var pick in decision.read.Take(3)) {
                        if (pick==null || String.IsNullOrEmpty(pick.id) || pick.offset<0) continue;
                        DiaryEvidence e;
                        if (!known.TryGetValue(pick.id,out e)) {
                            var page=shown.Values.FirstOrDefault(p=>p.EvidenceIds!=null && p.EvidenceIds.Contains(pick.id));
                            if (page!=null) e=GetDiaryEvidence(who,page.Id).FirstOrDefault(row=>row.Id==pick.id);
                        }
                        if (e==null || pick.offset>=e.Text.Length) continue;
                        int count=Math.Min(1500,e.Text.Length-pick.offset);
                        if (pick.offset+count<e.Text.Length && Char.IsHighSurrogate(e.Text[pick.offset+count-1])) count--;
                        sections.Add(new {id=refs.Source(e.Id),role=e.Role,forwarded_quote=e.Forwarded,had_image=e.HasImage,proactive_letter=e.Letter,
                            offset=pick.offset,characters=e.Text.Length,text=e.Text.Substring(pick.offset,count)});
                    }
                    if (sections.Count>3) sections.RemoveRange(0,sections.Count-3);
                }
            }
        }

        private int StoreDiaryDecision(ModelTaskProfile model,DiaryWorkBatch batch,bool review,
            Dictionary<string,DiaryPage> shown,DiaryReferences refs,DiaryDecision decision,CancellationToken token)
        {
            if (decision==null || decision.pages==null || decision.links==null) throw new InvalidDataException("请给出 pages 和 links 数组。");
            if (batch.AgreementBackfill) {
                if (decision.pages.Count>24 || decision.links.Count!=0) throw new InvalidDataException("旧约定补查每批最多24页，links 留空。");
            } else if (decision.pages.Count>3 || decision.links.Count>5) throw new InvalidDataException("每批至多三页、五条连线。");
            var pages=new List<DiaryPage>();
            var links=new List<DiaryLink>();
            foreach (var p in decision.pages) {
                string label="第 "+(pages.Count+1)+" 页：";
                if (p==null || String.IsNullOrWhiteSpace(p.id)) throw new InvalidDataException(label+"缺少页号 id。");
                if (review && !p.id.StartsWith("d",StringComparison.Ordinal))
                    throw new InvalidDataException(label+"本次只复核旧页，请从 old_pages 复制实际 d 号。");
                string id=refs.PageOrDraft(p.id,batch.AgreementBackfill);
                if (pages.Any(x=>x.Id==id)) throw new InvalidDataException(label+"同一页号出现了两次，请合并这两处修改。");
                DiaryPage old;
                if (!shown.TryGetValue(id,out old)) old=new DiaryPage();
                LivingAgreement agreement;
                List<string> evidence;
                try {
                    agreement=batch.AgreementBackfill ? ReadAgreement(p.agreement,refs) : null;
                    evidence=(p.evidence??new List<string>()).Select(s=>refs.Resolve(s,'s')).ToList();
                } catch (InvalidDataException error) { throw new InvalidDataException(label+error.Message); }
                if (batch.AgreementBackfill && agreement==null) throw new InvalidDataException(label+"补查只写约定，请填写 agreement 或省略此页。");
                if (agreement!=null) {
                    var quotes=(agreement.Quotes??new List<AgreementQuote>()).Concat(new[]{agreement.DailyBasis,agreement.Care,agreement.ReleasedCare});
                    evidence.AddRange(quotes.Where(q=>q!=null).Select(q=>q.Id));
                }
                if (evidence.Count==0) throw new InvalidDataException(label+"请在 evidence 或 agreement.quotes 里填写依据的 s 号，可引用旧页已有的原话。");
                int? strength=ReadDiaryStrength(p.strength,label) ?? (old.Id==null ? (int?)null : old.Strength);
                if (!strength.HasValue) throw new InvalidDataException(label+"新页须给出 0 到 100 的整数 strength。");
                var aliases=p.aliases??old.Aliases??new List<string>();
                if (old.Aliases!=null && old.Aliases.Count>DiaryAliasPreview && aliases.SequenceEqual(old.Aliases.Take(DiaryAliasPreview)))
                    aliases=old.Aliases;
                var updatedText=DiaryRevisionText(p.text,old.Text,DiaryTextPreview);
                var updatedTitle=p.title??old.Title;
                var updatedReason=DiaryRevisionText(p.reason,old.Reason,DiaryReasonPreview)??(agreement==null ? null : agreement.Reason);
                bool sameEntry=updatedText==old.Text && updatedTitle==old.Title && updatedReason==old.Reason;
                var page=new DiaryPage{Id=id,Title=updatedTitle,Text=updatedText,Kind=p.kind??old.Kind,State=p.state??old.State,
                    Traits=p.traits??(p.kind==null || p.kind==old.Kind ? old.Traits : null),
                    CatalogLine=p.catalog_line??(sameEntry ? old.CatalogLine : null),
                    Reason=updatedReason,Agreement=agreement,
                    Strength=strength.Value,Aliases=aliases,EvidenceIds=evidence.Distinct().ToList()};
                if (String.IsNullOrWhiteSpace(page.Title)) throw new InvalidDataException(label+"缺少页名 title。");
                if (String.IsNullOrWhiteSpace(page.Text)) throw new InvalidDataException(label+"缺少日记正文 text。");
                if (String.IsNullOrWhiteSpace(page.Reason)) throw new InvalidDataException(label+"缺少判断理由 reason。");
                pages.Add(page);
            }
            foreach (var l in decision.links) {
                if (l==null || String.IsNullOrWhiteSpace(l.reason) || l.evidence==null || l.evidence.Count==0)
                    throw new InvalidDataException("连线缺少理由或出处。");
                links.Add(new DiaryLink{FromId=refs.PageOrDraft(l.from),ToId=refs.PageOrDraft(l.to),Kind=l.kind,Reason=l.reason,
                    EvidenceIds=l.evidence.Select(id=>refs.Resolve(id,'s')).ToList()});
            }
            token.ThrowIfCancellationRequested();
            if (!IsModelTaskCurrent(model)) throw new OperationCanceledException("模型或人设已经切换。");
            if (!ApplyDiaryWork(model.PersonaId,batch,pages,links,(owner,access)=>{
                if (access==null && decision.feeling!=null) CompleteMissingDiaryFeeling(owner,decision.feeling,batch);
            })) {
                if (batch.Correctable) throw new InvalidDataException(batch.FailureReason);
                learningStatus=batch.FailureReason??"这次没有保存，原资料仍在。"; return -1;
            }
            return pages.Count+links.Count;
        }

        private static bool CanUseForDiaryFeeling(DiaryEvidence e)
        {
            return !e.Letter && e.Entry!=null && e.Partner!=null && new[]{e.Entry,e.Partner}.All(r=>
                r.ReadingScope==null && r.ProfilePermissions==null && r.ProfileWebOwner==null && r.PictureId==null &&
                r.DiscussionExcerpt==null && !r.ForwardedQuote && (r.Sources==null || r.Sources.Count==0) &&
                (r.BrowserVisits==null || r.BrowserVisits.Count==0) && (r.DiaryPageIds==null || r.DiaryPageIds.Count==0));
        }

        private static void CompleteMissingDiaryFeeling(StoredPersona owner,DiaryFeeling result,DiaryWorkBatch batch)
        {
            if (owner.PauseEmotionalContinuity) return;
            var e=batch.Sources.FirstOrDefault(row=>row.Id==result.source);
            if (e==null || e.Role!="user") return;
            int i=owner.Turns.FindIndex(row=>row.DiaryMessageId==e.Id);
            if (i<0 || i+1>=owner.Turns.Count) return;
            var q=owner.Turns[i];
            var answer=owner.Turns[i+1];
            if (answer.MoodReview!=null && answer.MoodReview!="unconfirmed" || q.ExcludeFromContext || answer.ExcludeFromContext ||
                owner.Turns.Skip(i+2).Any(row=>row.Role=="user" && CorrectFeeling.IsMatch(row.Content))) return;
            var feeling=GroundFeeling(q,result.first,result.second,result.quote,result.strength);
            if (feeling==null) return;
            if (String.IsNullOrEmpty(q.LearningId)) q.LearningId=Guid.NewGuid().ToString("N");
            feeling.TurnId=q.LearningId;
            KeepFeeling(owner,feeling,DateTime.UtcNow);
            if (ReferenceEquals(owner.Feeling,feeling)) answer.MoodReview="recorded";
        }

        private static string DiaryBeijingTime(string stamp)
        {
            DateTime utc;
            return DateTime.TryParse(stamp,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out utc) ?
                BeijingTime.FromUtc(utc.ToUniversalTime()).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture) : null;
        }
    }
}
