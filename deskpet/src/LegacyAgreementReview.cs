using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        // Only IDs cross the ordinary summary's permission boundary. The diary reader rechecks each
        // message against the live account before providing any words to its separate model request.
        internal static List<string> DeferredAtCompaction(StoredPersona owner,ConversationContinuity previous,int end,IEnumerable<string> examined)
        {
            int start=ContinuityStart(owner);
            var ids=new HashSet<string>(previous==null || previous.DeferredAgreementSources==null ?
                Enumerable.Empty<string>() : previous.DeferredAgreementSources,StringComparer.Ordinal);
            foreach (var row in owner.Turns.Skip(start).Take(end-start)) {
                if (!row.ExcludeFromContext && !row.DiarySuperseded && !row.Silent && row.DiaryMessageId!=null) ids.Add(row.DiaryMessageId);
            }
            long first=Math.Max(owner.CompletedRounds,owner.Turns.Count/2)-owner.Turns.Count/2;
            foreach (var letter in owner.Letters??new List<ChatLetter>())
                if (letter.AfterRound>=first+start/2 && letter.AfterRound<first+end/2 && !letter.DiaryForgotten &&
                    letter.DiaryMessageId!=null) ids.Add(letter.DiaryMessageId);
            ids.ExceptWith(examined.Where(id=>id!=null));
            if (owner.Diary!=null && owner.Diary.LegacyAgreementSources!=null) ids.ExceptWith(owner.Diary.LegacyAgreementSources);
            return ids.Count==0 ? null : ids.OrderBy(id=>id,StringComparer.Ordinal).ToList();
        }

        private static HashSet<string> LegacyAgreementEvidence(StoredPersona owner,DiaryArchive archive)
        {
            int covered=ContinuityStart(owner);
            var pending=new HashSet<string>(StringComparer.Ordinal);
            if (covered==0) return pending;
            int end=Math.Min(covered,owner.Continuity.LegacyAgreementEnd??covered);
            if (owner.Continuity.DeferredAgreementSources!=null) pending.UnionWith(owner.Continuity.DeferredAgreementSources);
            // Earlier versions showed independent user messages to the summarizer, but could not
            // verify their quotes when the same exchange's reply was inaccessible to the diary.
            int legacyEnd=Math.Min(covered,owner.Continuity.LegacyStandaloneAgreementEnd??covered);
            if (legacyEnd>0 && pending.Count>0) {
                var cited=new HashSet<string>(archive.Pages.Values.Where(p=>p.Agreement!=null && p.Agreement.Quotes!=null)
                    .SelectMany(p=>p.Agreement.Quotes).Where(q=>q!=null).Select(q=>q.Id),StringComparer.Ordinal);
                for (int i=0;i+1<legacyEnd;i+=2) {
                    var question=owner.Turns[i]; var reply=owner.Turns[i+1];
                    DiaryEvidence source;
                    if (pending.Contains(reply.DiaryMessageId) && !archive.Evidence.ContainsKey(reply.DiaryMessageId) &&
                        question.DiaryMessageId!=null && archive.Evidence.TryGetValue(question.DiaryMessageId,out source) &&
                        source.StandaloneInput && !cited.Contains(source.Id)) pending.Add(source.Id);
                }
            }
            foreach (var row in owner.Turns.Take(end)) if (row.DiaryMessageId!=null) pending.Add(row.DiaryMessageId);
            long endRound=Math.Max(owner.CompletedRounds,owner.Turns.Count/2)-(owner.Turns.Count-end)/2;
            foreach (var letter in owner.Letters??new List<ChatLetter>())
                if (letter.AfterRound<endRound && letter.DiaryMessageId!=null) pending.Add(letter.DiaryMessageId);
            pending.IntersectWith(archive.Evidence.Keys);
            if (owner.Diary!=null && owner.Diary.LegacyAgreementSources!=null) pending.ExceptWith(owner.Diary.LegacyAgreementSources);
            return pending;
        }

        // A reply and the user's question can have different permissions. Compression may
        // have reviewed just one half. Both visible halves can prove what happened in the turn.
        private static List<DiaryEvidence> BackfillTurnEvidence(DiaryWorkBatch batch)
        {
            var partners=new HashSet<string>(batch.Sources.Where(e=>e.Partner!=null).Select(e=>e.Partner.DiaryMessageId));
            return batch.Sources.Concat(batch.Previous.Where(e=>partners.Contains(e.Id))).OrderBy(e=>e.Order).ToList();
        }

        // A backfill can rediscover the original promise after its own page has been retired.
        // Its active revision still carries the original exact quotes even when the current one
        // cites only the later withdrawal. Opening a new page must not bypass that history.
        private static bool RepeatsRetiredAgreement(LivingAgreement proposed,DiaryPage target,DiaryArchive archive)
        {
            if (!proposed.InForce(DateTime.UtcNow)) return false;
            var quotes=proposed.Quotes;
            return archive.Pages.Values.Where(p=>p!=target && p.Agreement!=null && !p.Agreement.InForce(DateTime.UtcNow))
                .Any(p=>(p.Revisions??new List<DiaryRevision>()).Where(r=>r!=null).Select(r=>r.Agreement).Concat(new[]{p.Agreement})
                    .Any(a=>a!=null && a.Kind==proposed.Kind && a.Quotes!=null && quotes.All(q=>
                        a.Quotes.Any(old=>old!=null && old.Id==q.Id && old.Quote==q.Quote))));
        }

        internal DiaryWorkBatch GetLegacyAgreementBatch(string personaId)
        { return NextLegacyAgreementBatch(personaId,null); }

        // A name in this batch can point to an exchange that has already been reviewed.
        // Return bounded excerpts of readable originals, without advancing that exchange again.
        private List<DiaryEvidence> FindAgreementOriginals(DiaryWorkBatch batch,string query)
        {
            return Access(s=>{
                var owner=s.Character(batch.Owner);
                var archive=new DiaryArchive(this,owner);
                if (s.PersonaId!=batch.Owner || s.PersonaRevision!=batch.PersonaRevision ||
                    s.ModelRevision!=batch.ModelRevision || archive.World.Revision!=batch.Revision ||
                    Zhihu.Revision!=batch.PermissionRevision || Zhihu.ReadingScope!=batch.Scope)
                    throw new InvalidOperationException("补查过程中取材范围有变化，请重新补查。");
                int end=ContinuityStart(owner);
                var ids=new HashSet<string>(owner.Turns.Take(end).Select(e=>e.DiaryMessageId),StringComparer.Ordinal);
                long first=Math.Max(owner.CompletedRounds,owner.Turns.Count/2)-owner.Turns.Count/2;
                ids.UnionWith((owner.Letters??new List<ChatLetter>()).Where(l=>l.AfterRound<first+end/2).Select(l=>l.DiaryMessageId));
                var matches=archive.Ordered.Where(e=>ids.Contains(e.Id) && !e.Forwarded &&
                    e.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToList();
                // Show the earliest uses and the most recent amendments if a name recurs.
                return matches.Take(2).Concat(matches.Skip(Math.Max(2,matches.Count-2))).ToList();
            });
        }

        private DiaryWorkBatch NextLegacyAgreementBatch(string personaId,HashSet<string> retryLater)
        {
            bool migrated=false;
            return Access(s=>{
                var owner=s.Character(personaId);
                migrated=EnsureDiaryAddresses(owner);
                var archive=new DiaryArchive(this,owner);
                var batch=NewDiaryBatch(s,owner,archive);
                batch.AgreementBackfill=true;
                var ids=LegacyAgreementEvidence(owner,archive);
                if (retryLater!=null) ids.ExceptWith(retryLater);
                var selected=new HashSet<string>();
                foreach (var e in archive.Ordered.Where(e=>ids.Contains(e.Id))) {
                    if (selected.Contains(e.Id)) continue;
                    string partner=e.Partner==null ? null : e.Partner.DiaryMessageId;
                    bool addPartner=partner!=null && ids.Contains(partner) && !selected.Contains(partner);
                    if (selected.Count+(addPartner ? 2 : 1)>8) break;
                    selected.Add(e.Id);
                    if (addPartner) selected.Add(partner);
                }
                batch.Sources=archive.Ordered.Where(e=>selected.Contains(e.Id)).ToList();
                if (batch.Sources.Count==0) return batch;
                var partners=batch.Sources.Where(e=>e.Partner!=null && e.Partner.DiaryMessageId!=null && archive.Evidence.ContainsKey(e.Partner.DiaryMessageId))
                    .Select(e=>archive.Evidence[e.Partner.DiaryMessageId]).ToList();
                var turnIds=new HashSet<string>(selected);
                turnIds.UnionWith(partners.Select(e=>e.Id));
                batch.Pages=archive.World.Pages.Where(p=>p.EvidenceIds.Any(turnIds.Contains))
                    .OrderByDescending(p=>p.EvidenceIds.Count(turnIds.Contains)).Take(6).ToList();
                batch.Previous=partners
                    .Concat(archive.Ordered.Where(e=>e.Order<batch.Sources[0].Order).Reverse().Take(2))
                    .Concat(batch.Pages.Where(p=>p.Agreement!=null && p.Agreement.Quotes!=null)
                        .SelectMany(p=>p.Agreement.Quotes).Select(q=>archive.Evidence[q.Id]))
                    .Where(e=>!selected.Contains(e.Id)).Distinct().Take(12).OrderBy(e=>e.Order).ToList();
                return batch;
            },true,b=>migrated);
        }

        private sealed class RejectedBackfillDraft : Exception
        { internal RejectedBackfillDraft(string reason) : base(reason) {} }

        internal Task<int> BackfillLegacyAgreementsAsync(CancellationToken token)
        { return BackfillLegacyAgreementsWithProgressAsync(token,null); }

        internal async Task<int> BackfillLegacyAgreementsWithProgressAsync(CancellationToken token,IProgress<string> progress)
        {
            using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,learningLifetime.Token)) {
                var ct=lifetime.Token;
                await learningGate.WaitAsync(ct).ConfigureAwait(false);
                int changes=0,checkedSources=0;
                string lastFailure=null;
                var retryLater=new HashSet<string>(StringComparer.Ordinal);
                Func<string> counts=()=>"本次已核对 "+checkedSources+" 条原话，写入或更新 "+changes+" 页约定。";
                try {
                    var state=Access(s=>s);
                    var model=ConfiguredModel(state);
                    while (true) {
                        ct.ThrowIfCancellationRequested();
                        var batch=NextLegacyAgreementBatch(state.PersonaId,retryLater);
                        if (batch.Sources.Count==0) break;
                        if (model==null) { learningStatus="请先连接模型，再补查旧约定。"; return -1; }
                        learningStatus=counts()+"正在看接下来的 "+batch.Sources.Count+" 条。";
                        if (progress!=null) progress.Report(learningStatus);
                        int count;
                        try { count=await WriteDiaryBatchAsync(model,batch,false,ct).ConfigureAwait(false); }
                        catch (RejectedBackfillDraft ex) {
                            retryLater.UnionWith(batch.Sources.Select(e=>e.Id));
                            lastFailure=ex.Message;
                            continue;
                        }
                        if (count<0) { learningStatus=counts()+learningStatus; return -1; }
                        checkedSources+=batch.Sources.Count;
                        changes+=count;
                    }
                    if (retryLater.Count>0) {
                        learningStatus=counts()+"另有 "+retryLater.Count+" 条未完成，再点补查会从这些原话继续。"+lastFailure;
                        return -1;
                    }
                    string backfillStatus=checkedSources==0 ? "目前没有需要补查的已压缩原话。" : counts();
                    var preview=BuildCompactionPreview(Int32.MaxValue,true);
                    if (preview.NoReviewPending) { learningStatus=backfillStatus+preview.Reason; return changes; }
                    if (!preview.CanCompact || preview.Model.PersonaId!=state.PersonaId || preview.Model.PersonaRevision!=state.PersonaRevision) {
                        learningStatus=backfillStatus+"近期原话尚未复核。"+(preview.Reason??"人设已更换。"); return -1;
                    }
                    learningStatus=backfillStatus+"正在用近期原话复核生效约定。";
                    if (progress!=null) progress.Report(learningStatus);
                    var review=await CompactConversationAsync(preview,ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (!review.Success) { learningStatus=backfillStatus+review.Message; return -1; }
                    learningStatus=backfillStatus+"另用近期原话复核 "+review.ReviewedAgreementPages+" 页，更新 "+review.UpdatedAgreements+
                        " 处，其中 "+review.ActiveUpdatedAgreements+" 处仍生效。";
                    return changes+review.UpdatedAgreements;
                } catch (OperationCanceledException) { throw; }
                catch (Exception ex) {
                    // This user-initiated job can stop between its atomic batches. Let the window
                    // report the failure even if a provider or converter introduces a new exception.
                    var cause=ex.GetBaseException();
                    if (cause is OutOfMemoryException || cause is StackOverflowException || cause is AccessViolationException ||
                        cause is ThreadAbortException || cause is AppDomainUnloadedException) throw;
                    learningStatus="旧约定补查暂停。"+counts()+"未完成的原话可继续补查。"+ex.Message;
                    return -1;
                } finally { learningGate.Release(); }
            }
        }
    }
}
