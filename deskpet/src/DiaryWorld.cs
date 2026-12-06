using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ZhihuPet
{
    internal sealed class DiaryRevision
    {
        public List<string> Traits { get; set; }
        public LivingAgreement Agreement { get; set; }
        public string Text { get; set; }
        public string Reason { get; set; }
        public string AtUtc { get; set; }
        public int Strength { get; set; }
        public string State { get; set; }
    }

    internal sealed class DiaryPage
    {
        public LivingAgreement Agreement { get; set; }
        // Only the window's read projection carries a notebook record.
        internal MemoryNode NotebookSource;
        public string Id { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public string Kind { get; set; }
        public List<string> Traits { get; set; }
        public string CatalogLine { get; set; }
        public string State { get; set; }
        public string Reason { get; set; }
        public string UpdatedAtUtc { get; set; }
        public string LastScheduledReviewUtc { get; set; }
        public int Strength { get; set; }
        public List<string> Aliases { get; set; }
        public List<string> EvidenceIds { get; set; }
        public List<DiaryRevision> Revisions { get; set; }
        public bool UserEdited { get; set; }
        public string CorrectionId { get; set; }
        public ChatEntry CorrectionAccess { get; set; }
        public ChatEntry ContextAccess { get; set; }
        public List<string> RestrictedSourceIds { get; set; }
        internal DiaryPage CopyForAgreement()
        {
            var copy=(DiaryPage)MemberwiseClone();
            copy.Revisions=new List<DiaryRevision>(Revisions??new List<DiaryRevision>());
            return copy;
        }
    }

    internal static class DiaryTraits
    {
        private static readonly Dictionary<string,string> labels=new Dictionary<string,string> {
            {"experience","经历"},{"promise","承诺"},{"preference","相处习惯"},
            {"interest","兴趣"},{"plan","计划"},{"reflection","感想"}
        };
        internal static IList<string> Read(DiaryPage page)
        {
            if (page.Traits!=null && page.Traits.Count>0) return page.Traits;
            // v0.34.2 allowed a free-form or absent kind, displayed as an experience.
            if (page.NotebookSource!=null) return new[]{"notebook"};
            return new[]{page.Kind!=null && labels.ContainsKey(page.Kind) ? page.Kind : "experience"};
        }
        internal static bool Valid(IList<string> traits)
        { return traits.Count>=1 && traits.Count<=3 && traits.All(t=>t!=null && labels.ContainsKey(t)); }
        internal static string Label(string key)
        {
            string value;
            return key!=null && labels.TryGetValue(key,out value) ? value : key=="notebook" ? "旧手记" : "经历";
        }
        internal static string Labels(DiaryPage page)
        { return String.Join(" · ",Read(page).Select(Label)); }
    }

    internal sealed class DiaryLink
    {
        public ChatEntry ContextAccess { get; set; }
        public List<string> RestrictedSourceIds { get; set; }
        public string FromId { get; set; }
        public string ToId { get; set; }
        public string Kind { get; set; }
        public string Reason { get; set; }
        public List<string> EvidenceIds { get; set; }
    }

    internal sealed class DiaryVisit
    {
        public string PageId { get; set; }
        public string Kind { get; set; }
        public string AtUtc { get; set; }
    }

    internal class DiaryWorldSnapshot
    {
        public long Revision { get; set; }
        public List<DiaryPage> Pages { get; set; }
        public List<DiaryLink> Links { get; set; }
        public List<DiaryVisit> Visits { get; set; }
        public DiaryWorldSnapshot()
        {
            Pages=new List<DiaryPage>(); Links=new List<DiaryLink>(); Visits=new List<DiaryVisit>();
        }
    }

    internal sealed class StoredDiary : DiaryWorldSnapshot
    {
        public int ReviewOffset { get; set; }
        public List<string> ReviewRemaining { get; set; }
        public List<string> ReviewedThisRound { get; set; }
        public List<string> LegacyAgreementSources { get; set; }
        public string ReviewedAgreementWindow { get; set; }
    }

    internal sealed class DiaryEvidence
    {
        public string Id { get; set; }
        public string Role { get; set; }
        public string AtUtc { get; set; }
        public string Text { get; set; }
        public bool Letter { get; set; }
        public bool Forwarded { get; set; }
        public bool HasImage { get; set; }
        internal ChatEntry Entry, Partner;
        internal bool StandaloneInput;
        internal ChatLetter OriginLetter;
        internal int Order;
        internal bool Considered {
            get { return Entry!=null ? Entry.DiaryConsidered : OriginLetter==null || OriginLetter.DiaryConsidered; }
            set { if (Entry!=null) Entry.DiaryConsidered=value; else if (OriginLetter!=null) OriginLetter.DiaryConsidered=value; }
        }
    }

    internal sealed class DiaryWorkBatch
    {
        public long Revision { get; set; }
        public List<DiaryPage> Pages = new List<DiaryPage>();
        public List<DiaryLink> Links = new List<DiaryLink>();
        public List<DiaryEvidence> Sources = new List<DiaryEvidence>();
        public List<DiaryEvidence> Previous = new List<DiaryEvidence>();
        internal string Owner, Scope;
        internal long PersonaRevision, ModelRevision;
        internal bool Review;
        internal bool Correctable;
        internal string FailureReason;
        internal bool Decline(string explanation,bool correctable=false)
        {
            FailureReason=explanation;
            Correctable=correctable;
            return false;
        }
        internal int PermissionRevision;
        internal List<string> RemainingAfterReview;
        internal List<string> ScheduledReviewIds;
        internal HashSet<string> ReviewSearchIds;
        internal bool AgreementBackfill;
        internal ILookup<string,string> ReviewClues;
    }

    public sealed partial class CompanionService
    {
        internal event Action<string> DiaryWorldChanged;
        private void NotifyDiaryWorld(string owner)
        { var changed=DiaryWorldChanged; if (changed!=null) changed(owner); }
        private static string NewDiaryId(string prefix) { return prefix+Guid.NewGuid().ToString("N"); }
        private static string DiaryTime(DateTime? moment)
        { return moment.HasValue ? moment.Value.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture) : null; }
        private static bool EnsureDiaryAddresses(StoredPersona owner)
        {
            bool changed=false;
            foreach (var row in owner.Turns.Where(x=>String.IsNullOrEmpty(x.DiaryMessageId))) {
                row.DiaryMessageId=NewDiaryId(row.Role=="user" ? "u" : "a"); changed=true;
            }
            if (owner.Letters!=null) foreach (var row in owner.Letters.Where(l=>l.Body!=null && String.IsNullOrEmpty(l.DiaryMessageId))) {
                row.DiaryMessageId=NewDiaryId("l"); changed=true;
            }
            return changed;
        }

        // A read-side projection of the permanent journal. Source text lives only in the transcript.
        // Rebuild the projection with today's account permissions; no search snippet bypasses it.
        private sealed class DiaryArchive
        {
            internal readonly Dictionary<string,DiaryEvidence> Evidence=new Dictionary<string,DiaryEvidence>(StringComparer.Ordinal);
            internal readonly Dictionary<string,DiaryPage> Pages=new Dictionary<string,DiaryPage>(StringComparer.Ordinal);
            internal readonly List<DiaryEvidence> Ordered=new List<DiaryEvidence>();
            internal readonly DiaryWorldSnapshot World=new DiaryWorldSnapshot();
            internal DiaryArchive(CompanionService service,StoredPersona owner)
            {
                string scope=service.Zhihu.ReadingScope;
                var letters=(owner.Letters ?? new List<ChatLetter>()).Where(l=>l.DiaryMessageId!=null && !l.DiaryForgotten &&
                    service.VisibleLetter(l,scope) && !(l.Binding==null && DesktopOccasion.Receipt.IsMatch(l.Receipt ?? "")));
                var notes=NotebookNotes(owner).ToLookup(n=>n.Id);
                long firstRound=Math.Max(owner.CompletedRounds,owner.Turns.Count/2)-owner.Turns.Count/2;
                var groups=letters.Where(l=>l.MemoryId==null || notes[l.MemoryId].Any(n=>NotebookAccessAllowed(n,scope,service.Zhihu) &&
                    n.Text==Clip(l.Body,MaxMemoryText))).ToLookup(l=>(int)Math.Max(0,Math.Min(owner.Turns.Count/2,l.AfterRound-firstRound)));
                for (int i=0;i<=owner.Turns.Count;i+=2) {
                    var incoming=groups[i/2].OrderBy(l=>l.SentAtUtc).ToList();
                    var question=i<owner.Turns.Count ? owner.Turns[i] : null;
                    var answer=question==null ? null : owner.Turns[i+1];
                    int k=0;
                    while (k<incoming.Count && (question==null || !(incoming[k].SentAtUtc>question.SentAtUtc))) AddLetter(incoming[k++]);
                    bool allowed=question!=null && !question.DiarySuperseded && !answer.DiarySuperseded && service.CanReplayOriginalEntry(owner,question,scope) &&
                        service.CanReplayOriginalEntry(owner,answer,scope) && !ZhihuChatRequest.IsUnverifiedProfileAnswer(question,answer);
                    bool standalone=question!=null && service.StandaloneDiaryInput(owner,question,answer,scope);
                    bool independent=question!=null && (standalone || service.IndependentDiaryQuestion(owner,question,answer,scope)) &&
                        !ZhihuChatRequest.IsUnverifiedProfileAnswer(question,answer);
                    if ((allowed || independent) && question.DiaryMessageId!=null) Add(new DiaryEvidence { Id=question.DiaryMessageId,Role="user",
                        Text=question.Content,AtUtc=DiaryTime(question.SentAtUtc),HasImage=question.PictureId!=null,
                        Entry=question,Partner=answer,StandaloneInput=standalone,Forwarded=question.ForwardedQuote });
                    while (k<incoming.Count) AddLetter(incoming[k++]);
                    // The next real input records exactly how much of the reply was visible.
                    // Until then a reply may still be animating on the desktop.
                    if (!allowed || answer.Silent || answer.DiaryMessageId==null || i+2>=owner.Turns.Count && answer.DiaryShown==null) continue;
                    var lengths=i+2<owner.Turns.Count ? owner.Turns[i+2].PreviousVisibleLengths ?? answer.DiaryShown : answer.DiaryShown;
                    string seen=ReplyExposure.Visible(answer,lengths);
                    if (String.IsNullOrWhiteSpace(seen) || ContainsMisplacedToolMarkup(seen)) continue;
                    Add(new DiaryEvidence {Id=answer.DiaryMessageId,Role="assistant",Text=seen,AtUtc=DiaryTime(answer.SentAtUtc),
                        HasImage=seen==answer.Content && (answer.PictureId!=null || answer.Artwork!=null),Entry=answer,Partner=question});
                }
                if (owner.Diary==null) return;
                World.Revision=owner.Diary.Revision;
                foreach (var p in owner.Diary.Pages.Where(p=>p.UserEdited && p.CorrectionId!=null && p.CorrectionAccess!=null &&
                    service.CanReadDiaryCorrection(owner,p,scope)))
                    Add(new DiaryEvidence {Id=p.CorrectionId,Role="user",Text=p.Text,AtUtc=p.UpdatedAtUtc});
                foreach (var p in owner.Diary.Pages) if (p.EvidenceIds!=null && p.EvidenceIds.Count>0 && p.EvidenceIds.All(Evidence.ContainsKey) &&
                    service.WritingAccessAllowed(owner,p.ContextAccess,scope) && (p.RestrictedSourceIds==null || p.RestrictedSourceIds.All(Evidence.ContainsKey))) Pages[p.Id]=p;
                // Permission inheritance is a greatest fixed point. A diary can legitimately recur in
                // its own subsequent conversation. Only a missing/withdrawn dependency invalidates it.
                var affected=new Dictionary<string,List<string>>(StringComparer.Ordinal);
                var invalid=new Queue<string>();
                foreach (var p in Pages.Values) foreach (var source in p.EvidenceIds) {
                    var row=Evidence[source];
                    foreach (var dep in Dependencies(row)) {
                        List<string> children;
                        if (!affected.TryGetValue(dep,out children)) affected[dep]=children=new List<string>();
                        children.Add(p.Id);
                        if (!Pages.ContainsKey(dep)) invalid.Enqueue(p.Id);
                    }
                }
                while (invalid.Count>0) {
                    string id=invalid.Dequeue();
                    List<string> kids;
                    if (Pages.Remove(id) && affected.TryGetValue(id,out kids)) foreach (var child in kids) invalid.Enqueue(child);
                }
                foreach (var e in Ordered.Where(e=>Dependencies(e).Any(dep=>!Pages.ContainsKey(dep))).ToList()) Evidence.Remove(e.Id);
                Ordered.RemoveAll(e=>!Evidence.ContainsKey(e.Id));
                World.Pages=Pages.Values.ToList();
                World.Links=owner.Diary.Links.Where(l=>Pages.ContainsKey(l.FromId) && Pages.ContainsKey(l.ToId) &&
                    l.EvidenceIds!=null && l.EvidenceIds.All(Evidence.ContainsKey) && service.WritingAccessAllowed(owner,l.ContextAccess,scope) &&
                    (l.RestrictedSourceIds==null || l.RestrictedSourceIds.All(Evidence.ContainsKey))).ToList();
                World.Visits=owner.Diary.Visits.Where(v=>Pages.ContainsKey(v.PageId)).ToList();
            }
            private static IEnumerable<string> Dependencies(DiaryEvidence e)
            {
                if (e.Entry==null) yield break;
                if (e.Entry.DiaryPageIds!=null) foreach (var id in e.Entry.DiaryPageIds) yield return id;
                if (e.Role!="user" && e.Partner.DiaryPageIds!=null) foreach (var id in e.Partner.DiaryPageIds) yield return id;
            }
            private void Add(DiaryEvidence row)
            {
                if (Evidence.ContainsKey(row.Id)) return;
                row.Order=Ordered.Count; Ordered.Add(row); Evidence.Add(row.Id,row);
            }
            private void AddLetter(ChatLetter l)
            { Add(new DiaryEvidence {Id=l.DiaryMessageId,Role="assistant",Letter=true,Text=l.Body,AtUtc=DiaryTime(l.SentAtUtc),OriginLetter=l}); }
        }

        internal DiaryWorldSnapshot BuildDiaryWorld(StoredPersona owner)
        { return owner.Diary==null || owner.Diary.Pages.Count==0 ? new DiaryWorldSnapshot {Revision=owner.Diary==null ? 0 : owner.Diary.Revision} : new DiaryArchive(this,owner).World; }

        // A correction has its own user-written source, while keeping every account/source
        // restriction attached to the original. A removed or unauthorized origin closes it.
        private bool CanReadDiaryCorrection(StoredPersona owner,DiaryPage page,string scope)
        {
            var access=page.CorrectionAccess;
            if (access==null || access.ExcludeFromContext || !CanUseProfileEntry(access,scope)) return false;
            foreach (string id in access.MemoryIds ?? new List<string>()) {
                var n=NotebookNotes(owner).FirstOrDefault(m=>m.Id==id);
                if (n==null || n.DiarySuperseded && n.SupersededByDiaryPage!=page.Id || n.Binding!=null && n.Binding!=scope ||
                    !ReadingAccess.Allowed(n.ReadAccess,Zhihu,n.Binding!=null && IsPostMemory(n.Kind) && n.LearningKind!="discussion")) return false;
            }
            return true;
        }

        private bool WritingAccessAllowed(StoredPersona owner,ChatEntry access,string scope)
        {
            if (access==null) return true;
            return CanReplayOriginalEntry(owner,access,scope) &&
                (access.MemoryIds==null || access.MemoryIds.All(id=>NotebookNotes(owner).Any(n=>n.Id==id)));
        }

        internal DiaryWorldSnapshot GetDiaryWorld(string personaId)
        { return Access(s=>BuildDiaryWorld(s.Character(personaId))); }

        internal List<DiaryEvidence> GetDiaryEvidence(string personaId,string pageId)
        {
            return Access(s=>{
                var archive=new DiaryArchive(this,s.Character(personaId));
                DiaryPage page;
                return pageId!=null && archive.Pages.TryGetValue(pageId,out page)
                    ? page.EvidenceIds.Select(id=>archive.Evidence[id]).OrderBy(e=>e.Order).ToList() : new List<DiaryEvidence>();
            });
        }

        internal DiaryWorkBatch GetDiaryWork(string personaId,int maxSources,bool markedOnly=false)
        {
            bool migrated=false;
            return Access(s=>{
                var owner=s.Character(personaId);
                migrated=EnsureDiaryAddresses(owner);
                var archive=new DiaryArchive(this,owner);
                var batch=NewDiaryBatch(s,owner,archive);
                Func<DiaryEvidence,bool> marked=e=>e.OriginLetter!=null ? e.OriginLetter.DiaryMarked : e.Entry!=null && (e.Entry.DiaryMarked || e.Partner.DiaryMarked);
                var pending=archive.Ordered.Where(e=>!e.Considered && (!markedOnly || marked(e))).ToList();
                int limit=Math.Max(1,Math.Min(80,maxSources));
                var ordinary=archive.World.Revision%2==0 ? pending.AsEnumerable().Reverse() : pending.AsEnumerable();
                var fresh=pending.Where(marked).Reverse().Concat(ordinary).Distinct().Take(limit).OrderBy(e=>e.Order).ToList();
                batch.Sources=fresh;
                var freshIds=new HashSet<string>(fresh.Select(e=>e.Id));
                var nearby=new HashSet<int>(fresh.SelectMany(e=>Enumerable.Range(Math.Max(0,e.Order-3),e.Order-Math.Max(0,e.Order-3))));
                batch.Previous=archive.Ordered.Where(e=>nearby.Contains(e.Order) && !freshIds.Contains(e.Id)).Take(16).ToList();
                var targets=new HashSet<string>(fresh.Where(e=>e.Entry!=null).SelectMany(e=>new[]{e.Entry.DiaryReviewTarget,e.Partner.DiaryReviewTarget}).Where(id=>id!=null));
                targets.UnionWith(fresh.Where(e=>e.OriginLetter!=null && e.OriginLetter.DiaryReviewTarget!=null).Select(e=>e.OriginLetter.DiaryReviewTarget));
                var pairedIds=new HashSet<string>(fresh.Where(e=>e.Partner!=null).Select(e=>e.Partner.DiaryMessageId));
                batch.Pages=archive.World.Pages.Where(p=>targets.Contains(p.Id)).Concat(archive.World.Pages.Where(p=>p.EvidenceIds.Any(pairedIds.Contains)))
                    .Concat(archive.World.Pages.Where(p=>p.Strength>70).OrderByDescending(p=>p.Strength)).Distinct().Take(14).ToList();
                var ids=new HashSet<string>(batch.Pages.Select(p=>p.Id));
                batch.Links=archive.World.Links.Where(l=>ids.Contains(l.FromId) && ids.Contains(l.ToId)).ToList();
                return batch;
            },true,result=>migrated);
        }

        private DiaryWorkBatch NewDiaryBatch(CompanionState s,StoredPersona owner,DiaryArchive archive)
        { return new DiaryWorkBatch {Revision=archive.World.Revision,Owner=owner.Id,Scope=Zhihu.ReadingScope,PermissionRevision=Zhihu.Revision,PersonaRevision=s.PersonaRevision,ModelRevision=s.ModelRevision}; }

        internal DiaryWorkBatch GetDiaryReview(string personaId,int limit)
        {
            int budget=DesktopPreferences.Load(DataDirectory).ReviewPageBudget;
            bool queueChanged=false;
            return Access(s=>{
                var owner=s.Character(personaId);
                var archive=new DiaryArchive(this,owner);
                var batch=NewDiaryBatch(s,owner,archive);
                batch.Review=true;
                var diary=owner.Diary;
                if (diary==null) return batch;
                var done=diary.ReviewedThisRound??new List<string>();
                var pending=diary.ReviewRemaining==null ? SelectReviewPages(archive,budget,diary.ReviewOffset) :
                    diary.ReviewRemaining.Where(archive.Pages.ContainsKey).Distinct().ToList();
                if (budget>0) {
                    if (pending.Count>Math.Max(0,budget-done.Count)) pending=pending.Take(Math.Max(0,budget-done.Count)).ToList();
                    batch.ReviewSearchIds=new HashSet<string>(done.Concat(pending),StringComparer.Ordinal);
                }
                // Freeze before the first request so a failure or restart doesn't select a different batch.
                if (pending.Count==0) {
                    if (diary.ReviewRemaining!=null) {
                        diary.ReviewRemaining=null; diary.ReviewedThisRound=null;
                        owner.DiaryLastReviewUtc=DateTime.UtcNow; queueChanged=true;
                    }
                    return batch;
                }
                if (diary.ReviewRemaining==null || !pending.SequenceEqual(diary.ReviewRemaining)) {
                    diary.ReviewRemaining=pending; queueChanged=true;
                }
                foreach (string id in pending.Take(Math.Min(3,Math.Max(limit,1)))) batch.Pages.Add(archive.Pages[id]);
                batch.ScheduledReviewIds=batch.Pages.Select(p=>p.Id).ToList();
                batch.RemainingAfterReview=pending.Skip(batch.Pages.Count).ToList();
                var clues=DiaryReviewClues(archive,batch.Pages);
                var newClues=clues.Select(pair=>pair.Item2).Distinct().Take(4).ToList();
                batch.ReviewClues=clues.Where(pair=>newClues.Contains(pair.Item2) &&
                    pair.Item1.EvidenceIds.All(id=>archive.Evidence[id].Order<pair.Item2.Order) && IndependentDiaryClue(pair.Item2,pair.Item1))
                    .ToLookup(pair=>pair.Item1.Id,pair=>pair.Item2.Id);
                var oldEvidence=batch.Pages.SelectMany(p=>p.EvidenceIds).Distinct().Select(id=>archive.Evidence[id]);
                var actualQuotes=batch.Pages.Where(p=>p.Agreement!=null && p.Agreement.Quotes!=null)
                    .SelectMany(p=>p.Agreement.Quotes).Select(q=>archive.Evidence[q.Id]);
                batch.Previous=newClues.Concat(actualQuotes).Concat(oldEvidence.Reverse()).Distinct().Take(12).OrderBy(e=>e.Order).ToList();
                var ids=new HashSet<string>(batch.Pages.Select(p=>p.Id));
                batch.Links=archive.World.Links.Where(l=>ids.Contains(l.FromId) && ids.Contains(l.ToId)).ToList();
                return batch;
            },true,result=>queueChanged);
        }

        private static List<string> SelectReviewPages(DiaryArchive archive,int budget,int legacyOffset)
        {
            var pages=archive.World.Pages.OrderBy(p=>p.Id,StringComparer.Ordinal).ToList();
            if (pages.Count==0) return new List<string>();
            if (legacyOffset>0 || budget==0 || pages.Count<=budget) {
                int start=Math.Max(0,legacyOffset)%pages.Count;
                return pages.Skip(start).Concat(pages.Take(start)).Take(budget==0 ? pages.Count : budget).Select(p=>p.Id).ToList();
            }
            var recent=new HashSet<string>(archive.Ordered.AsEnumerable().Reverse().Where(e=>!e.Forwarded && e.AtUtc!=null).Take(32).Select(e=>e.Id));
            var lastVisits=archive.World.Visits.Where(v=>v.Kind=="复核").ToLookup(v=>v.PageId);
            var candidates=pages.Select(page=>{
                string reviewed=page.LastScheduledReviewUtc ?? lastVisits[page.Id].Select(v=>v.AtUtc).LastOrDefault();
                var sources=page.EvidenceIds.Select(id=>archive.Evidence[id]).ToList();
                string oldest=sources.Select(e=>e.AtUtc).Where(t=>t!=null).OrderBy(t=>t,StringComparer.Ordinal).FirstOrDefault()??"";
                string latest=sources.Where(e=>recent.Contains(e.Id)).Select(e=>e.AtUtc).OrderByDescending(t=>t,StringComparer.Ordinal).FirstOrDefault();
                if (page.UserEdited && String.CompareOrdinal(page.UpdatedAtUtc,latest)>0) latest=page.UpdatedAtUtc;
                return new {page.Id,waitingSince=reviewed??oldest,signal=String.CompareOrdinal(latest,reviewed??"")>0 ? latest : null};
            }).ToList();
            var priority=candidates.Where(c=>c.signal!=null).OrderByDescending(c=>c.signal,StringComparer.Ordinal)
                .ThenBy(c=>c.waitingSince,StringComparer.Ordinal).ThenBy(c=>c.Id,StringComparer.Ordinal).Take(budget/4).Select(c=>c.Id);
            var rotation=candidates.OrderBy(c=>c.waitingSince,StringComparer.Ordinal).ThenBy(c=>c.Id,StringComparer.Ordinal).Select(c=>c.Id);
            return priority.Concat(rotation).Distinct().Take(budget).ToList();
        }

        private static List<Tuple<DiaryPage,DiaryEvidence>> DiaryReviewClues(DiaryArchive archive,List<DiaryPage> pages)
        {
            var result=new List<Tuple<DiaryPage,DiaryEvidence>>();
            var index=new DiaryWorldSnapshot { Pages=pages };
            var visits=archive.World.Visits.Where(v=>v.Kind=="复核").ToLookup(v=>v.PageId);
            foreach (var row in archive.Ordered.AsEnumerable().Reverse().Where(e=>!e.Forwarded && e.AtUtc!=null).Take(32)) {
                foreach (var page in RankDiaryPages(index,Clip(row.Text,220),2)) {
                    if (page.EvidenceIds.Contains(row.Id) || page.EvidenceIds.All(id=>archive.Evidence[id].Order>=row.Order) ||
                        String.CompareOrdinal(page.LastScheduledReviewUtc,row.AtUtc)>=0 ||
                        visits[page.Id].Any(v=>String.CompareOrdinal(v.AtUtc,row.AtUtc)>=0)) continue;
                    result.Add(Tuple.Create(page,row));
                }
            }
            return result;
        }
    }
}
