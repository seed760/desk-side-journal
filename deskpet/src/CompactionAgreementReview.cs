using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private const string ReviewAgreementPrompt =
            "【约定复核】只返回 JSON 对象。聊天即将压缩。读 conversation 里双方按时间排好的原话，逐一考虑 catalog 里的每项。retained=true 的话将继续留在聊天里，和移出的原话一样可以作证。" +
            "问今后还要遵守什么。旧目录可能把一次尝试写成长期习惯，回到原话看有无约好下次照做。事情已完成或当事人请你放下，物件还在、后来又谈起，都不妨碍结束约定并留下经历。没再提起本身不能判为结束。旧短记仅供理解。" +
            "如果对方仍在意某件事，同时明确把选择权给你，把当初的感受和现在的自由两层都记入 line 或 care，新许可可以在原页继续生效。若只是撤回或已经兑现，就按实际情况结束。" +
            "需要具体来历时先返回 {\"open\":[\"d1\"]}，一次打开本组一页，分段从 quote_offset=0 开始。后一次打开会替换上一次展示的引句。资料不足、无变化直接返回 {\"agreements\":[]}。" +
            "修改请返回 {\"agreements\":[{\"page\":\"d1\",\"agreement\":{...}}]}，只选当前目录已有页。必须引一条本批 conversation 的 r 编号，当事人较晚的放宽或撤回优先。" +
            "revise_story=true 是这次刚写的新日记。如果后文纠正了原判断，可以在 page 旁同时写 title、text、catalog_line（90字以内），用你的话记最终理解。" +
            "结束已有约定的 agreement 只需 status=ended、reason、quotes:[{id,quote}]，保留原承诺人，引用后来撤回或兑现的人说的话。其余变更填 status(active/ended)、scope(daily/scene)、duration(ongoing/once)、kind(boundary/promise/habit/permission)、speaker(user/assistant/both)、line(140字内)、reason(200字内)、quotes。" +
            "active 的 daily 要用 daily_basis:{id,quote} 证明平日适用；scene 须填 scene。保留适用期限 until（北京 yyyy-MM-dd HH:mm），相对时间可用 deadline:{source,days,clock}。保留以前的感受可给 care:{id,quote}，明确撤回它用 release_care。引用本批 r 或实际打开的 e，quote 逐字摘取。" +
            "若 can_discard 为真，且前期草稿误立或误改了约定，可额外返回 discard:[{page,source,quote,reason}]，引用当前 r 原话。只撤本次草稿，压缩前已存在的约定恢复原样。曾经成立后来取消的约定应标 ended，保留经历。" +
            "分段时按眼前证据修订，有后续还会再核对。若 phase 显示待撤草稿，后续有新依据可重新提交 agreement。道听途说和工具输出不能作证。";

        private sealed class ReviewSpeech
        {
            internal string Source;
            public string id { get; set; }
            public string speaker { get; set; }
            public string at { get; set; }
            public string words { get; set; }
            public bool retained { get; set; }
            public bool forwarded { get; set; }
        }

        private sealed class DiscardAgreementDraft
        {
            public string page { get; set; }
            public string source { get; set; }
            public string quote { get; set; }
            public string reason { get; set; }
        }

        private sealed class ReviewAgreementPage
        {
            internal string Alias;
            internal DiaryPage Original, Current;
            internal bool Draft, Discard;
            internal bool CanDiscard { get { return Draft; } }
            internal object Card()
            {
                var a=Current.Agreement;
                return new {page=Alias,title=Current.Title,line=a.Line,scene=a.Scene,speaker=a.Speaker,kind=a.Kind,duration=a.Duration,
                    scope=a.Scope,until=a.Until,status=a.Status,phase=Discard ? "待撤草稿" : Draft ? "本次草稿" : "先前约定",
                    can_discard=CanDiscard,revise_story=Original==null,prior=Draft && Original!=null && Original.Agreement!=null ?
                        new {line=Original.Agreement.Line,status=Original.Agreement.Status} : null};
            }
        }

        private static int WireEstimate(object item)
        { return ContextWindowBudget.Estimate(Serializer().Serialize(item))+2; }

        private static IEnumerable<List<T>> PackReviewItems<T>(IEnumerable<T> items,Func<T,int> cost,int capacity,int preferred)
        {
            var group=new List<T>();
            int size=0;
            foreach (T item in items) {
                int next=cost(item);
                if (next>capacity) throw new InvalidOperationException("单项约定复核材料超过当前模型窗口，请扩大窗口后再整理。");
                if (group.Count>0 && size+next>preferred) {
                    yield return group;
                    group=new List<T>(); size=0;
                }
                group.Add(item); size+=next;
            }
            if (group.Count>0) yield return group;
        }

        private void CheckReviewSnapshot(ConversationContinuity checkpoint,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Zhihu.Revision!=checkpoint.AgreementReviewPermissionRevision)
                throw new InvalidOperationException("复核时取材权限已变化，请重新整理。");
        }

        private async Task ReviewCompactionAgreementsAsync(StoredPersona owner,DiaryArchive archive,ConversationContinuity checkpoint,
            StoredApi api,IEnumerable<ConversationHistoryLine> reviewLines,
            Func<List<Dictionary<string,string>>,CancellationToken,Task<string>> summarize,CancellationToken token)
        {
            CheckReviewSnapshot(checkpoint,token);
            var proposals=checkpoint.AgreementEdits.ToDictionary(p=>p.Id,StringComparer.Ordinal);
            var now=DateTime.UtcNow;
            var pages=new List<ReviewAgreementPage>();
            foreach (var current in OverlayAgreementPages(archive.World.Pages,checkpoint)) {
                if (current.UserEdited || current.Agreement==null) continue;
                bool draft=proposals.ContainsKey(current.Id);
                if (!draft && !current.Agreement.InForce(now)) continue;
                DiaryPage original;
                archive.Pages.TryGetValue(current.Id,out original);
                pages.Add(new ReviewAgreementPage {Alias="d"+(pages.Count+1),Current=current,Original=original,Draft=draft});
            }
            if (pages.Count==0) return;

            int budget=ContextWindowBudget.InputLimit(api)-SummaryTokenLimit(api);
            // Leave space for the model to open original evidence and for one specific format correction.
            int room=budget-ContextWindowBudget.Estimate(ReviewAgreementPrompt)-150;
            int baseRoom=room-Math.Min(3900,room/3);
            if (baseRoom<360) throw new InvalidOperationException("当前模型窗口放不下约定复核所需的原话和目录。");
            var portable=PortableSources(owner);
            var lines=reviewLines.ToList();
            // Half is a batching preference only. A single larger card may take the
            // available space, reserving room for the envelope and part of a real message.
            int maxCard=baseRoom-128;
            int speechCost=0;
            foreach (var row in ReviewSpeechFor(archive,lines,portable,checkpoint.CoveredTurns,maxCard)) {
                speechCost+=WireEstimate(row);
                if (speechCost>=baseRoom/2) break;
            }
            int preferredCard=Math.Min(maxCard,Math.Max(baseRoom/2,baseRoom-speechCost));
            // A private source on one page cannot influence another page's portable text.
            var local=new List<ReviewAgreementPage>();
            var groups=new List<List<ReviewAgreementPage>>();
            foreach (var page in pages) {
                var p=page.Current;
                if (p.ContextAccess!=null || p.RestrictedSourceIds!=null && p.RestrictedSourceIds.Count>0 ||
                    !p.EvidenceIds.All(portable.Contains)) groups.Add(new List<ReviewAgreementPage>{page});
                else local.Add(page);
            }
            groups.InsertRange(0,PackReviewItems(local,p=>WireEstimate(p.Card()),maxCard,preferredCard));
            var summaries=VisibleTopics(owner,owner.Continuity);
            foreach (var group in groups) {
                int cardRoom=group.Sum(p=>WireEstimate(p.Card()));
                int speechRoom=baseRoom-cardRoom;
                if (speechRoom<128) throw new InvalidOperationException("当前窗口无法同时容纳这项约定和聊天原话，请扩大窗口后再整理。");
                var conversation=ReviewSpeechFor(archive,lines,portable,checkpoint.CoveredTurns,speechRoom);
                var parts=PackReviewItems(conversation,r=>WireEstimate(r),speechRoom,speechRoom).ToList();
                if (parts.Count==0) parts.Add(new List<ReviewSpeech>());
                for (int part=0;part<parts.Count;part++) {
                    CheckReviewSnapshot(checkpoint,token);
                    await ReviewAgreementPart(archive,group,parts[part],summaries,part,parts.Count,budget,checkpoint,summarize,token).ConfigureAwait(false);
                }
            }
            CheckReviewSnapshot(checkpoint,token);
            foreach (var page in pages.Where(p=>p.Draft || p.Current!=p.Original)) {
                checkpoint.AgreementEdits.RemoveAll(p=>p.Id==page.Current.Id);
                if (!page.Discard && page.Current!=page.Original) {
                    // Intermediate drafts have never appeared in the user's diary.
                    var final=page.Current.CopyForAgreement();
                    final.Revisions=new List<DiaryRevision>(page.Original==null || page.Original.Revisions==null
                        ? Enumerable.Empty<DiaryRevision>() : page.Original.Revisions);
                    if (page.Original!=null) final.Revisions.Add(PreviousVersion(page.Original));
                    checkpoint.AgreementEdits.Add(final);
                }
            }
            checkpoint.ReviewedAgreementPages=pages.Count;
        }

        private static IEnumerable<ReviewSpeech> ReviewSpeechFor(DiaryArchive archive,IEnumerable<ConversationHistoryLine> lines,
            HashSet<string> portable,int covered,int capacity)
        {
            int serial=0;
            foreach (var line in lines) {
                DiaryEvidence row;
                if (line.EvidenceId==null || !portable.Contains(line.EvidenceId) || !archive.Evidence.TryGetValue(line.EvidenceId,out row)) continue;
                // Use the actual visible portion of this message. The archive can retain more
                // than the chat was shown, particularly when a bubble had only just appeared.
                string text=line.Message["content"];
                int offset=0;
                while (offset<text.Length) {
                    int length=Math.Min(text.Length-offset,capacity*2);
                    var item=new ReviewSpeech {id="r"+(++serial),Source=row.Id,speaker=row.Role,at=row.AtUtc,
                        retained=line.EndIndex>covered,forwarded=row.Forwarded};
                    while (length>0) {
                        if (offset+length<text.Length && Char.IsHighSurrogate(text[offset+length-1])) length--;
                        item.words=text.Substring(offset,length);
                        if (WireEstimate(item)<=capacity) break;
                        length/=2;
                    }
                    if (length<1) throw new InvalidOperationException("窗口不足，无法完整覆盖待复核的聊天原话。");
                    yield return item;
                    offset+=length;
                }
            }
        }

        private async Task ReviewAgreementPart(DiaryArchive archive,List<ReviewAgreementPage> group,List<ReviewSpeech> conversation,
            List<ConversationTopic> summaries,int part,int parts,int budget,ConversationContinuity checkpoint,
            Func<List<Dictionary<string,string>>,CancellationToken,Task<string>> summarize,CancellationToken token)
        {
            var offered=group.ToDictionary(p=>p.Alias,StringComparer.Ordinal);
            var index=conversation.ToDictionary(r=>r.id,r=>r.Source,StringComparer.Ordinal);
            var shown=conversation.ToDictionary(r=>r.id,r=>r.words,StringComparer.Ordinal);
            var catalog=group.Select(p=>p.Card()).ToArray();
            // Topic summaries provide context only. They have no citable source alias.
            var old=RelatedTopics(summaries,String.Join(" ",conversation.Select(r=>r.words)),4)
                .Select(t=>new {title=t.Title,summary=t.Text}).ToList();
            var opened=new List<object>();
            var evidenceAliases=new Dictionary<string,string>(StringComparer.Ordinal);
            var seenOpen=new HashSet<string>(StringComparer.Ordinal);
            string correction=null;
            while (true) {
                CheckReviewSnapshot(checkpoint,token);
                var messages=new List<Dictionary<string,string>>{Message("system",ReviewAgreementPrompt)};
                while (true) {
                    string input=Serializer().Serialize(new {catalog=catalog,conversation=conversation,earlier_topics=old,
                        segment=part+1,segments=parts,opened=opened,correction=correction});
                    if (ContextWindowBudget.MeasureMessages(messages)+ContextWindowBudget.Estimate(input)+6<=budget) {
                        messages.Add(Message("user",input)); break;
                    }
                    if (old.Count==0) throw new InvalidOperationException("复核原话和星页超过窗口，已保留压缩前的状态。");
                    old.RemoveAt(old.Count-1);
                }
                string raw=await RequestCompactionDraft(summarize,messages,token).ConfigureAwait(false);
                CheckReviewSnapshot(checkpoint,token);
                try {
                    if (String.IsNullOrWhiteSpace(raw)) throw new TopicFormatException("缺少可用的 JSON 草稿，请把复核结果直接写成 JSON 对象。");
                    var root=Serializer().DeserializeObject((raw??"").Trim()) as Dictionary<string,object>;
                    if (root==null) throw new TopicFormatException("复核请返回完整的 JSON 对象。");
                    var requests=root.ContainsKey("open") ? ReadTopicArray<string>(root,"open") : new string[0];
                    if (requests.Length>0) {
                        if (requests.Length!=1 || requests[0]==null || !offered.ContainsKey(requests[0])) throw new TopicFormatException("每次 open 填一个本批目录实际展示的页号。");
                        object number;
                        int offset=0;
                        if (root.TryGetValue("quote_offset",out number) && (!(number is int) || (offset=(int)number)<0))
                            throw new TopicFormatException("quote_offset 应为非负整数。");
                        string key=requests[0]+":"+offset;
                        if (seenOpen.Contains(key)) throw new TopicFormatException("这一段来历已经展示过，请完成复核，或选择不同页号和下一段。");
                        var target=offered[requests[0]];
                        var quotes=(target.Current.Agreement.Quotes??new List<AgreementQuote>())
                            .Concat(new[]{target.Current.Agreement.DailyBasis,target.Current.Agreement.Care})
                            .Where(q=>q!=null).GroupBy(q=>q.Id+"\n"+q.Quote).Select(g=>g.First()).ToList();
                        if (offset>=quotes.Count && (offset!=0 || quotes.Count!=0)) throw new TopicFormatException("quote_offset 超出这页的引文范围。");
                        foreach (string id in index.Keys.Where(s=>s.StartsWith("e",StringComparison.Ordinal)).ToList()) { index.Remove(id); shown.Remove(id); }
                        var detail=new List<object>();
                        int used=0;
                        int allowance=Math.Max(280,(budget-ContextWindowBudget.MeasureMessages(messages)+WireEstimate(opened))/2);
                        for (int i=offset;i<quotes.Count;i++) {
                            var q=quotes[i];
                            string quoteKey=target.Alias+":"+i, id;
                            if (!evidenceAliases.TryGetValue(quoteKey,out id)) evidenceAliases[quoteKey]=id="e"+(evidenceAliases.Count+1);
                            var item=new {id=id,speaker=q.Role,words=q.Quote};
                            int cost=WireEstimate(item);
                            if (detail.Count>0 && used+cost>allowance) break;
                            detail.Add(item); index.Add(id,q.Id); shown.Add(id,q.Quote); used+=cost;
                        }
                        opened.Clear();
                        opened.Add(new {page=target.Alias,title=target.Current.Title,reason=target.Current.Agreement.Reason,
                            quotes=detail,next_quote_offset=offset+detail.Count<quotes.Count ? (int?)(offset+detail.Count) : null});
                        seenOpen.Add(key); continue;
                    }
                    var drafts=ReadTopicArray<CompactAgreementDraft>(root,"agreements");
                    if (drafts.Any(d=>d==null || d.page==null || !offered.ContainsKey(d.page)))
                        throw new TopicFormatException("这里只能更正本批目录列出的页。");
                    var edits=ReadCompactAgreements(drafts,archive,group.ToDictionary(p=>p.Alias,p=>p.Current),index,shown);
                    for (int i=0;i<drafts.Length;i++) {
                        var target=offered[drafts[i].page];
                        bool currentEvidence=drafts[i].agreement.quotes.Any(q=>q.Id.StartsWith("r",StringComparison.Ordinal) &&
                            IndependentAgreementQuote(new AgreementQuote {Id=index[q.Id],Quote=q.Quote},target.Current,archive));
                        if (!currentEvidence) throw new TopicFormatException("请引用当前对话里独立的当事人原话；仅转述这页旧日记不能更改约定。");
                        if (target.Original==null) UpdateReviewedStory(edits[i],drafts[i]);
                    }
                    var discarded=root.ContainsKey("discard") ? ReadTopicArray<DiscardAgreementDraft>(root,"discard") : new DiscardAgreementDraft[0];
                    var touched=new HashSet<string>(drafts.Select(d=>d.page),StringComparer.Ordinal);
                    foreach (var d in discarded) {
                        ReviewAgreementPage p;
                        var basis=d==null ? null : conversation.FirstOrDefault(r=>r.id==d.source);
                        if (d==null || d.page==null || !offered.TryGetValue(d.page,out p) || !p.CanDiscard || !touched.Add(d.page) ||
                            basis==null || !DiaryField(d.quote,180) || !basis.words.Contains(d.quote) || !archive.Evidence[basis.Source].Text.Contains(d.quote) ||
                            !IndependentAgreementQuote(new AgreementQuote{Id=basis.Source,Quote=d.quote},p.Current,archive) || !DiaryField(d.reason,200))
                            throw new TopicFormatException("discard 仅可撤下这次未提交的草稿，需要独立的本批 r 原话、逐字引句和理由。");
                    }
                    for (int i=0;i<drafts.Length;i++) {
                        var page=offered[drafts[i].page];
                        if (page.Original==null || Serializer().Serialize(AgreementCard(edits[i].Agreement,null))!=Serializer().Serialize(AgreementCard(page.Current.Agreement,null)))
                            page.Current=edits[i];
                        page.Discard=false;
                    }
                    foreach (var d in discarded) {
                        var page=offered[d.page];
                        page.Discard=true;
                        if (page.Original!=null && page.Original.Agreement!=null) page.Current=page.Original;
                    }
                    return;
                } catch (Exception ex) {
                    if (!(ex is TopicFormatException) && !IsModelJsonFormatError(ex)) throw;
                    if (correction!=null) throw new TopicFormatException("压缩前约定复核草稿再次未通过，压缩尚未保存。"+ex.Message);
                    correction="上次的答复未被采纳。请重新提交完整 JSON。"+Clip(ex.Message,240);
                }
            }
        }

        private static void UpdateReviewedStory(DiaryPage page,CompactAgreementDraft draft)
        {
            if (draft.title!=null && !DiaryField(draft.title,120) || draft.text!=null && !DiaryField(draft.text,1600) ||
                draft.catalog_line!=null && !DiaryField(draft.catalog_line,90))
                throw new TopicFormatException("新日记的 title 须在120字内，text 在1600字内，catalog_line 在90字内。");
            var a=page.Agreement;
            string line=(a.Status=="ended" ? "已结束：" : "")+a.Line;
            page.Title=draft.title??Clip(line,60);
            page.Text=draft.text??(line+"\n"+a.Reason);
            page.CatalogLine=draft.catalog_line??Clip(line,90);
            page.Reason=a.Reason;
        }
    }
}
