using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        internal List<DiaryPage> SearchDiaryForWork(string personaId,DiaryWorkBatch batch,string query,int limit)
        {
            if (batch==null || batch.Owner!=personaId || String.IsNullOrWhiteSpace(query) || query.Length>500) return new List<DiaryPage>();
            return Access(s=>{
                var owner=s.Character(personaId);
                var world=BuildDiaryWorld(owner);
                if (s.PersonaId!=personaId || world.Revision!=batch.Revision || s.PersonaRevision!=batch.PersonaRevision ||
                    s.ModelRevision!=batch.ModelRevision || Zhihu.Revision!=batch.PermissionRevision) return new List<DiaryPage>();
                if (batch.ReviewSearchIds!=null) {
                    world.Pages.RemoveAll(p=>!batch.ReviewSearchIds.Contains(p.Id));
                    world.Links.RemoveAll(l=>!batch.ReviewSearchIds.Contains(l.FromId) || !batch.ReviewSearchIds.Contains(l.ToId));
                }
                var found=RankDiaryPages(world,query,limit);
                foreach (var p in found) if (!batch.Pages.Any(old=>old.Id==p.Id)) batch.Pages.Add(p);
                var ids=new HashSet<string>(batch.Pages.Select(p=>p.Id));
                batch.Links=world.Links.Where(l=>ids.Contains(l.FromId) && ids.Contains(l.ToId)).ToList();
                return found;
            });
        }

        internal List<DiaryPage> SearchDiaryWorld(string personaId,string query,int limit)
        {
            if (String.IsNullOrWhiteSpace(query) || query.Length>500) return new List<DiaryPage>();
            return RankDiaryPages(GetDiaryLibrary(personaId),query,limit);
        }

        internal static List<DiaryPage> RankDiaryPages(DiaryWorldSnapshot world,string query,int? limit=null,bool sceneOnly=false)
        {
            if (String.IsNullOrWhiteSpace(query)) return new List<DiaryPage>();
            query=query.Trim();
            var terms=Terms(query);
            foreach (Match token in Regex.Matches(query,@"[\u3400-\u9fff]+|[A-Za-z0-9]+"))
                if (token.Length<=100) terms.Add(token.Value);
            if (sceneOnly) terms.ExceptWith(MemoryConnectives);
            if (terms.Count==0) return new List<DiaryPage>();
            var clues=terms.OrderByDescending(t=>t.Length).Take(50).ToArray();
            var hits=new List<Tuple<DiaryPage,int[]>>();
            var frequency=new int[clues.Length];
            foreach (var p in world.Pages) {
                string head=p.Title+" "+String.Join(" ",DiaryTraits.Read(p))+" "+DiaryTraits.Labels(p)+" "+p.State+" "+String.Join(" ",p.Aliases ?? new List<string>());
                if (p.Agreement!=null) head+=" 相处约定 "+p.Agreement.Scene+" "+p.Agreement.Line;
                if (sceneOnly) head=p.Title+" "+String.Join(" ",p.Aliases??new List<string>())+" "+(p.Agreement==null ? "" : p.Agreement.Scene);
                int[] row=null;
                for (int i=0;i<clues.Length;i++) {
                    string clue=clues[i];
                    int weight=head.IndexOf(clue,StringComparison.OrdinalIgnoreCase)>=0 ? 4 :
                        !sceneOnly && (p.Text ?? "").IndexOf(clue,StringComparison.OrdinalIgnoreCase)>=0 ? 1 : 0;
                    if (weight==0) continue;
                    if (row==null) row=new int[clues.Length];
                    row[i]=weight; frequency[i]++;
                }
                if (row!=null) hits.Add(Tuple.Create(p,row));
            }
            var scores=new Dictionary<string,double>(StringComparer.Ordinal);
            foreach (var pair in hits) {
                double score=0;
                for (int i=0;i<clues.Length;i++) if (pair.Item2[i]!=0)
                    score+=pair.Item2[i]*(1+Math.Log((world.Pages.Count+1.0)/(frequency[i]+1.0)))*Math.Min(4,clues[i].Length);
                scores[pair.Item1.Id]=score;
            }
            var anchors=scores.OrderByDescending(v=>v.Value).Take(4).ToDictionary(v=>v.Key,v=>v.Value);
            foreach (var link in world.Links) {
                double score;
                string other;
                if (anchors.TryGetValue(link.FromId,out score)) other=link.ToId;
                else if (anchors.TryGetValue(link.ToId,out score)) other=link.FromId;
                else continue;
                double prior; scores.TryGetValue(other,out prior);
                scores[other]=Math.Max(prior,score*0.32);
            }
            var ranked=world.Pages.Where(p=>scores.ContainsKey(p.Id)).OrderByDescending(p=>scores[p.Id])
                .ThenBy(p=>p.Id,StringComparer.Ordinal);
            return limit.HasValue ? ranked.Take(Math.Max(1,Math.Min(limit.Value,30))).ToList() : ranked.ToList();
        }

        internal ChatEntry DiaryReceipt(string personaId,IEnumerable<string> pageIds)
        { return Access(s=>s.PersonaId==personaId ? DiaryReceipt(s.Character(personaId),pageIds) : new ChatEntry{ExcludeFromContext=true}); }

        internal ChatEntry DiaryReceipt(StoredPersona owner,IEnumerable<string> pageIds)
        { return MakeDiaryReceipt(owner,new DiaryArchive(this,owner),pageIds); }

        private ChatEntry MakeDiaryReceipt(StoredPersona owner,DiaryArchive archive,IEnumerable<string> requested,IEnumerable<string> extraSources=null)
        {
            var receipt=new ChatEntry();
            var ids=(requested ?? Enumerable.Empty<string>()).Distinct().ToList();
            var notebookIds=new HashSet<string>(ids.Where(id=>id!=null && id.StartsWith("note:",StringComparison.Ordinal)).Select(id=>id.Substring(5)));
            ids.RemoveAll(id=>id!=null && id.StartsWith("note:",StringComparison.Ordinal));
            if (ids.Any(id=>id==null || !archive.Pages.ContainsKey(id)) ||
                notebookIds.Count>0 && !notebookIds.IsSubsetOf(NotebookNotes(owner).Where(n=>NotebookAccessAllowed(n,Zhihu.ReadingScope,Zhihu)).Select(n=>n.Id))) {
                receipt.ExcludeFromContext=true;
                return receipt;
            }
            if (ids.Count>0) receipt.DiaryPageIds=ids;
            var permissions=new HashSet<string>();
            var notes=notebookIds;
            var sources=new HashSet<string>(ids.SelectMany(id=>archive.Pages[id].EvidenceIds));
            if (extraSources!=null) sources.UnionWith(extraSources);
            Action<ChatEntry> carry=e=>{
                if (e==null) return;
                receipt.ReadingScope=e.ReadingScope ?? receipt.ReadingScope;
                receipt.ProfileWebOwner=e.ProfileWebOwner ?? receipt.ProfileWebOwner;
                if (e.ProfilePermissions!=null) permissions.UnionWith(e.ProfilePermissions);
                if (e.MemoryIds!=null) notes.UnionWith(e.MemoryIds);
            };
            Action<ReadingAccess> read=a=>{
                if (a==null) return;
                if (a.Sources!=null) permissions.UnionWith(a.Sources);
                receipt.ProfileWebOwner=a.WebOwner ?? receipt.ProfileWebOwner;
            };
            foreach (string id in ids) { carry(archive.Pages[id].CorrectionAccess); carry(archive.Pages[id].ContextAccess); }
            foreach (string id in sources) {
                var e=archive.Evidence[id];
                carry(e.Entry);
                // A quote of the user's own standalone text did not use the contents of the reply.
                // When the model also saw the reply, its own source still carries its permissions.
                if (!e.StandaloneInput) carry(e.Partner);
                if (e.OriginLetter==null) continue;
                receipt.ReadingScope=e.OriginLetter.Binding ?? receipt.ReadingScope;
                read(e.OriginLetter.ReadAccess);
                if (e.OriginLetter.MemoryId!=null) notes.Add(e.OriginLetter.MemoryId);
            }
            foreach (var n in NotebookNotes(owner).Where(n=>notes.Contains(n.Id))) {
                receipt.ReadingScope=n.Binding ?? receipt.ReadingScope;
                read(n.ReadAccess);
            }
            if (permissions.Count!=0) receipt.ProfilePermissions=permissions.ToArray();
            if (notes.Count!=0) receipt.MemoryIds=notes.ToList();
            return receipt;
        }

        internal bool ConfirmDiaryExposure(string personaId,string answerId,int[] lengths)
        {
            if (String.IsNullOrWhiteSpace(answerId) || lengths!=null && lengths.Any(n=>n < -1)) return false;
            bool newFeeling=false;
            bool changed=Access(s=>{
                if (!s.Characters.Any(p=>p.Id==personaId)) return false;
                var owner=s.Character(personaId);
                var answer=owner.Turns.LastOrDefault();
                if (answer==null || answer.Role!="assistant" || answer.DiaryMessageId!=answerId || answer.Silent) return false;
                int count=ChatReplyBubbles.Read(answer).Length;
                if (lengths!=null && lengths.Length!=count) return false;
                int[] next=lengths==null ? Enumerable.Repeat(-1,count).ToArray() : (int[])lengths.Clone();
                if (answer.DiaryShown!=null && answer.DiaryShown.Length==count) {
                    for (int i=0;i<count;i++) next[i]=answer.DiaryShown[i]<0 || next[i]<0 ? -1 : Math.Max(next[i],answer.DiaryShown[i]);
                    if (answer.DiaryShown.SequenceEqual(next)) return false;
                }
                answer.DiaryShown=next;
                if (answer.OwnFeeling!=null && answer.SentAtUtc>owner.FeelingClearedUtc.GetValueOrDefault() &&
                    answer.OwnFeeling.Applies(ReplyExposure.Visible(answer,next)) && !owner.PauseEmotionalContinuity &&
                    OwnSpeechAccess(owner,answer)!=null) {
                    RememberOwnSpeech(owner,answer.DiaryMessageId,answer.OwnFeeling,answer.Content,DateTime.UtcNow);
                    answer.OwnFeeling=null;
                    AwardFeelingMilestones(s,owner,DateTime.UtcNow);
                    newFeeling=true;
                }
                return true;
            },true,ok=>ok);
            if (newFeeling) NotifyRelationship(personaId);
            return changed;
        }
    }
}
