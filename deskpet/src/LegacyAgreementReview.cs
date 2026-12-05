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
            foreach (var row in owner.Turns.Take(end)) if (row.DiaryMessageId!=null) pending.Add(row.DiaryMessageId);
            long endRound=Math.Max(owner.CompletedRounds,owner.Turns.Count/2)-(owner.Turns.Count-end)/2;
            foreach (var letter in owner.Letters??new List<ChatLetter>())
                if (letter.AfterRound<endRound && letter.DiaryMessageId!=null) pending.Add(letter.DiaryMessageId);
            pending.IntersectWith(archive.Evidence.Keys);
            if (owner.Diary!=null && owner.Diary.LegacyAgreementSources!=null) pending.ExceptWith(owner.Diary.LegacyAgreementSources);
            return pending;
        }

        internal DiaryWorkBatch GetLegacyAgreementBatch(string personaId)
        {
            bool migrated=false;
            return Access(s=>{
                var owner=s.Character(personaId);
                migrated=EnsureDiaryAddresses(owner);
                var archive=new DiaryArchive(this,owner);
                var batch=NewDiaryBatch(s,owner,archive);
                batch.AgreementBackfill=true;
                var ids=LegacyAgreementEvidence(owner,archive);
                batch.Sources=archive.Ordered.Where(e=>ids.Contains(e.Id)).Take(8).ToList();
                if (batch.Sources.Count==0) return batch;
                var selected=new HashSet<string>(batch.Sources.Select(e=>e.Id));
                var related=RankDiaryPages(archive.World,String.Join(" ",batch.Sources.Select(e=>Clip(e.Text,180))),6);
                batch.Pages=archive.World.Pages.Where(p=>p.EvidenceIds.Any(selected.Contains))
                    .OrderByDescending(p=>p.EvidenceIds.Count(selected.Contains)).Concat(related).Distinct().Take(6).ToList();
                batch.Previous=batch.Sources.Where(e=>e.Partner!=null && e.Partner.DiaryMessageId!=null && archive.Evidence.ContainsKey(e.Partner.DiaryMessageId))
                    .Select(e=>archive.Evidence[e.Partner.DiaryMessageId])
                    .Concat(archive.Ordered.Where(e=>e.Order<batch.Sources[0].Order).Reverse().Take(2))
                    .Concat(batch.Pages.Where(p=>p.Agreement!=null && p.Agreement.Quotes!=null)
                        .SelectMany(p=>p.Agreement.Quotes).Select(q=>archive.Evidence[q.Id]))
                    .Concat(batch.Pages.SelectMany(p=>p.EvidenceIds).Select(id=>archive.Evidence[id]))
                    .Where(e=>!selected.Contains(e.Id)).Distinct().Take(12).OrderBy(e=>e.Order).ToList();
                return batch;
            },true,b=>migrated);
        }

        internal async Task<int> BackfillLegacyAgreementsAsync(CancellationToken token)
        {
            using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,learningLifetime.Token)) {
                var ct=lifetime.Token;
                await learningGate.WaitAsync(ct).ConfigureAwait(false);
                try {
                    var state=Access(s=>s);
                    var model=ConfiguredModel(state);
                    int changes=0,checkedSources=0;
                    while (true) {
                        ct.ThrowIfCancellationRequested();
                        var batch=GetLegacyAgreementBatch(state.PersonaId);
                        if (batch.Sources.Count==0) break;
                        if (model==null) { learningStatus="请先连接模型，再补查旧约定。"; return -1; }
                        int count=await WriteDiaryBatchAsync(model,batch,false,ct).ConfigureAwait(false);
                        if (count<0) return -1;
                        checkedSources+=batch.Sources.Count;
                        changes+=count;
                    }
                    learningStatus=checkedSources==0 ? "目前没有需要补查的已压缩原话。" :
                        "已补查 "+checkedSources+" 条已压缩的原话，写入 "+changes+" 处相处约定。";
                    return changes;
                } catch (Exception ex) {
                    if (!(ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is System.Net.Http.HttpRequestException ||
                        ex is InvalidOperationException || ex is TimeoutException || ex is ArgumentException)) throw;
                    learningStatus="旧约定补查暂停，已完成的批次已保存。"+ex.Message;
                    return -1;
                } finally { learningGate.Release(); }
            }
        }
    }
}
