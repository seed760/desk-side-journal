using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private static bool DiaryField(string value,int limit,bool optional=false)
        { return optional && String.IsNullOrEmpty(value) || !String.IsNullOrWhiteSpace(value) && value.Length<=limit; }

        internal bool ApplyDiaryWork(string personaId,DiaryWorkBatch batch,IList<DiaryPage> pages,IList<DiaryLink> links,
            Action<StoredPersona,ChatEntry> afterApply=null)
        {
            if (batch==null) return false;
            batch.FailureReason=null; batch.Correctable=false;
            if (batch.Owner!=personaId) return batch.Decline("这份素材属于另一份人设。");
            if (pages==null || links==null || pages.Count>24 || links.Count>48)
                return batch.Decline("草稿缺少日记页或连线列表，或本次列出的项目太多。",true);
            bool saved=Access(s=>{
                if (s.PersonaId!=personaId || s.PersonaRevision!=batch.PersonaRevision) return batch.Decline("写日记期间切换或编辑了人设。");
                if (s.ModelRevision!=batch.ModelRevision) return batch.Decline("写日记期间更换了模型或接口配置。");
                if (Zhihu.ReadingScope!=batch.Scope || Zhihu.Revision!=batch.PermissionRevision) return batch.Decline("写日记期间知乎账号或授权发生变化。");
                var owner=s.Character(personaId);
                var archive=new DiaryArchive(this,owner);
                if (archive.World.Revision!=batch.Revision) return batch.Decline("日记已由另一笔整理或手动编辑更新。");
                if (batch.Review && (owner.Diary==null || owner.Diary.ReviewRemaining==null ||
                    !owner.Diary.ReviewRemaining.Take(batch.ScheduledReviewIds.Count).SequenceEqual(batch.ScheduledReviewIds)))
                    return batch.Decline("本轮巡检队列已改变，下次从保存的位置继续。");
                if (batch.Review ? batch.Pages.Count==0 : batch.Sources.Count==0) return batch.Decline("这一批没有可写的新原话或可复核的旧页。");
                foreach (var row in batch.Sources.Concat(batch.Previous)) {
                    DiaryEvidence current;
                    if (!archive.Evidence.TryGetValue(row.Id,out current) || current.Text!=row.Text) return batch.Decline("当时的原话或气泡可见范围已变化。");
                }
                if (batch.AgreementBackfill) {
                    var remaining=LegacyAgreementEvidence(owner,archive);
                    if (batch.Sources.Any(e=>!remaining.Contains(e.Id))) return batch.Decline("需要补查的原话已变化，请继续下一批。");
                } else if (batch.Sources.Any(e=>archive.Evidence[e.Id].Considered)) return batch.Decline("其中一条原话已经被另一批整理过。");
                if (batch.Pages.Any(p=>!archive.Pages.ContainsKey(p.Id))) return batch.Decline("整理时看到的某张旧页目前无权读取。");
                var authorizedPages=new HashSet<string>(batch.Pages.Select(p=>p.Id));
                var allowedEvidence=new HashSet<string>(batch.Sources.Concat(batch.Previous).Select(e=>e.Id));
                var fresh=new HashSet<string>(batch.Sources.Select(e=>e.Id));
                var turnSources=batch.AgreementBackfill ? new HashSet<string>(BackfillTurnEvidence(batch).Select(e=>e.Id)) : null;
                var contextSources=new HashSet<string>(allowedEvidence);
                foreach (var p in batch.Pages) allowedEvidence.UnionWith(p.EvidenceIds);
                var inputAccess=MakeDiaryReceipt(owner,archive,authorizedPages,contextSources);
                if (inputAccess.MemoryIds!=null) inputAccess.MemoryIds.RemoveAll(id=>!NotebookNotes(owner).Any(n=>n.Id==id && (n.Binding!=null || n.ReadAccess!=null)));
                inputAccess.DiaryPageIds=null;
                if (inputAccess.ReadingScope==null && inputAccess.ProfilePermissions==null && inputAccess.ProfileWebOwner==null &&
                    (inputAccess.MemoryIds==null || inputAccess.MemoryIds.Count==0)) inputAccess=null;
                var restricted=new HashSet<string>();
                if (inputAccess!=null) {
                    foreach (var p in batch.Pages) {
                        if (p.RestrictedSourceIds!=null) restricted.UnionWith(p.RestrictedSourceIds);
                        contextSources.UnionWith(p.EvidenceIds);
                    }
                    foreach (string id in contextSources) {
                        var access=MakeDiaryReceipt(owner,archive,new string[0],new[]{id});
                        if (access.ReadingScope!=null || access.ProfilePermissions!=null || access.ProfileWebOwner!=null) restricted.Add(id);
                    }
                }
                var mapped=new Dictionary<string,string>(StringComparer.Ordinal);
                var accepted=new List<DiaryPage>();
                var byId=new Dictionary<string,DiaryPage>(archive.Pages,StringComparer.Ordinal);
                string now=DiaryTime(DateTime.UtcNow);
                foreach (var draft in pages) {
                    if (draft==null || !DiaryField(draft.Id,80) || mapped.ContainsKey(draft.Id) || draft.Id=="identity")
                        return batch.Decline("日记页号缺失、重复或选中了人设恒星。",true);
                    if (!DiaryField(draft.Title,120) || !DiaryField(draft.Text,1600) || !DiaryField(draft.Kind,40,true) ||
                        !DiaryField(draft.State,120,true) || !DiaryField(draft.Reason,500) || draft.Strength<0 || draft.Strength>100)
                        return batch.Decline("请补齐页名、正文、理由和 0 到 100 的强度，并缩短过长的段落。",true);
                    if (draft.EvidenceIds==null || draft.EvidenceIds.Count==0 || draft.EvidenceIds.Count>128 ||
                        draft.EvidenceIds.Any(id=>id==null || !allowedEvidence.Contains(id)))
                        return batch.Decline("某页的出处缺失或不是这次实际提供的原话编号。",true);
                    if (draft.Aliases!=null && (draft.Aliases.Count>32 || draft.Aliases.Any(a=>!DiaryField(a,120))))
                        return batch.Decline("别称列表含空白或过长的线索，请缩短。",true);
                    var traits=DiaryTraits.Read(draft).Distinct(StringComparer.Ordinal).ToList();
                    if (draft.Traits!=null && draft.Traits.Count==0 || !DiaryTraits.Valid(traits))
                        return batch.Decline("traits 须从 experience、promise、preference、interest、plan、reflection 中选择一至三种特征。",true);
                    if (draft.CatalogLine!=null && !DiaryField(draft.CatalogLine,90))
                        return batch.Decline("catalog_line 请用 90 字以内记下这件事与珍惜它的缘由。",true);
                    DiaryPage old;
                    bool exists=archive.Pages.TryGetValue(draft.Id,out old);
                    if (exists && old.UserEdited && (old.Text!=draft.Text || old.Title!=draft.Title))
                        return batch.Decline("用户亲自更正过这一页，须保留其页名与正文。",true);
                    if (exists && !authorizedPages.Contains(old.Id) ||
                        !exists && (batch.Review || owner.Diary!=null && owner.Diary.Pages.Any(p=>p.Id==draft.Id)))
                        return batch.Decline("要修订的页号不在这次实际读到的日记中。",true);
                    var references=new HashSet<string>(draft.EvidenceIds,StringComparer.Ordinal);
                    if (draft.Agreement!=null) {
                        if (batch.AgreementBackfill && !(draft.Agreement.Quotes??new List<AgreementQuote>()).Any(q=>q!=null && turnSources.Contains(q.Id)))
                            return batch.Decline("第 "+(accepted.Count+1)+" 页仅引用了背景。请在 quotes 中引用本批对话里真正表明约定的原话；这件事只在背景出现时请略过这一页。",true);
                        string error=CheckAgreement(draft.Agreement,old,references,archive);
                        if (error!=null) return batch.Decline("第 "+(accepted.Count+1)+" 页的 agreement："+error,true);
                        if (batch.AgreementBackfill && RepeatsRetiredAgreement(draft.Agreement,old,archive))
                            return batch.Decline("这组原引文已在后来结束的约定里。请略过这一项，或在原页引用结束以后重新约定的原话。",true);
                    }
                    bool newClue=references.Any(id=>fresh.Contains(id) && (old==null || !old.EvidenceIds.Contains(id)) &&
                        IndependentDiaryClue(archive.Evidence[id],old));
                    if (!newClue && batch.AgreementBackfill && draft.Agreement!=null)
                        newClue=draft.Agreement.Quotes.Any(q=>(exists ? fresh : turnSources).Contains(q.Id) && (old==null || !old.EvidenceIds.Contains(q.Id)) &&
                            IndependentAgreementQuote(q,old,archive));
                    if (!newClue && !exists) return batch.Decline("新页须引用本批新原话；如果只是翻到旧材料，可以不写。",true);
                    if (!newClue && draft.Strength>old.Strength) {
                        if (batch.ReviewClues==null || !batch.ReviewClues[old.Id].Any(references.Contains))
                            return batch.Decline("这一页当前为 "+old.Strength+" 分。升分须引用本次给这页的、晚于旧出处的独立线索。只补约定可以省略 strength，沿用原分。",true);
                    }
                    foreach (var id in draft.EvidenceIds) {
                        var partner=archive.Evidence[id].Partner;
                        if (partner!=null && partner.DiaryMessageId!=null && archive.Evidence.ContainsKey(partner.DiaryMessageId) &&
                            !(partner.Role=="assistant" && partner.DiaryPageIds!=null && partner.DiaryPageIds.Count>0))
                            references.Add(partner.DiaryMessageId);
                    }
                    if (old!=null) references.UnionWith(old.EvidenceIds);
                    var next=new DiaryPage {Id=exists ? old.Id : NewDiaryId("d"),Title=draft.Title.Trim(),Text=draft.Text.Trim(),
                        Agreement=draft.Agreement ?? (exists ? old.Agreement : null),
                        Kind=traits[0],Traits=traits,CatalogLine=draft.CatalogLine==null ? null : draft.CatalogLine.Trim(),
                        State=draft.State,Reason=draft.Reason.Trim(),Strength=draft.Strength,UpdatedAtUtc=now,
                        LastScheduledReviewUtc=exists ? old.LastScheduledReviewUtc : null,
                        Aliases=(draft.Aliases ?? new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        EvidenceIds=references.OrderBy(id=>archive.Evidence[id].Order).ToList(),
                        Revisions=exists && old.Revisions!=null ? new List<DiaryRevision>(old.Revisions) : new List<DiaryRevision>(),
                        ContextAccess=inputAccess,RestrictedSourceIds=restricted.Count>0 ? restricted.ToList() : null,
                        UserEdited=exists && old.UserEdited,CorrectionId=exists ? old.CorrectionId : null,
                        CorrectionAccess=exists ? old.CorrectionAccess : null };
                    if (exists) next.Revisions.Add(PreviousVersion(old));
                    mapped.Add(draft.Id,next.Id);
                    accepted.Add(next); byId[next.Id]=next;
                }
                var acceptedLinks=new List<DiaryLink>();
                foreach (var l in links) {
                    if (l==null || l.FromId==null || l.ToId==null || !DiaryField(l.Kind,60) || !DiaryField(l.Reason,500))
                        return batch.Decline("连线缺少两端页号、关系或理由。",true);
                    string from,to;
                    if (!mapped.TryGetValue(l.FromId,out from)) from=l.FromId;
                    if (!mapped.TryGetValue(l.ToId,out to)) to=l.ToId;
                    if (from==to || !byId.ContainsKey(from) || !byId.ContainsKey(to) ||
                        !mapped.ContainsValue(from) && !authorizedPages.Contains(from) || !mapped.ContainsValue(to) && !authorizedPages.Contains(to))
                        return batch.Decline("每条线需要两个不同的页号，并且两页都在本次新写或读到的范围内。",true);
                    var refs=l.EvidenceIds==null || l.EvidenceIds.Count==0
                        ? byId[from].EvidenceIds.Concat(byId[to].EvidenceIds).Distinct().ToList() : l.EvidenceIds.Distinct().ToList();
                    if (!refs.Any(byId[from].EvidenceIds.Contains) || !refs.Any(byId[to].EvidenceIds.Contains) ||
                        refs.Any(id=>id==null || !byId[from].EvidenceIds.Contains(id) && !byId[to].EvidenceIds.Contains(id)))
                        return batch.Decline("连线的出处要分别来自两端的日记页，缺一侧时可以暂时不连。",true);
                    acceptedLinks.Add(new DiaryLink {FromId=from,ToId=to,Kind=l.Kind,Reason=l.Reason,EvidenceIds=refs,
                        ContextAccess=inputAccess,RestrictedSourceIds=restricted.Count>0 ? restricted.ToList() : null});
                }
                var world=owner.Diary ?? (owner.Diary=new StoredDiary());
                foreach (var p in accepted) {
                    int at=world.Pages.FindIndex(old=>old.Id==p.Id);
                    if (at<0) world.Pages.Add(p); else world.Pages[at]=p;
                    RecordVisit(world,p.Id,batch.Review ? "复核" : "写日记",now);
                }
                foreach (var l in acceptedLinks) {
                    int at=world.Links.FindIndex(old=>old.FromId==l.FromId && old.ToId==l.ToId && old.Kind==l.Kind);
                    if (at<0) world.Links.Add(l); else world.Links[at]=l;
                }
                if (batch.Review) {
                    world.ReviewOffset=0;
                    foreach (var id in batch.ScheduledReviewIds) byId[id].LastScheduledReviewUtc=now;
                    var remaining=world.ReviewRemaining.Skip(batch.ScheduledReviewIds.Count).ToList();
                    world.ReviewRemaining=remaining.Count==0 ? null : remaining;
                    if (world.ReviewRemaining==null) {
                        owner.DiaryLastReviewUtc=DateTime.UtcNow;
                        world.ReviewedThisRound=null;
                    } else {
                        if (world.ReviewedThisRound==null) world.ReviewedThisRound=new List<string>();
                        world.ReviewedThisRound.AddRange(batch.ScheduledReviewIds);
                    }
                    foreach (var id in batch.ScheduledReviewIds.Where(id=>!accepted.Any(a=>a.Id==id))) RecordVisit(world,id,"复核",now);
                } else if (batch.AgreementBackfill) {
                    if (world.LegacyAgreementSources==null) world.LegacyAgreementSources=new List<string>();
                    world.LegacyAgreementSources.AddRange(batch.Sources.Select(e=>e.Id));
                } else foreach (var e in batch.Sources) archive.Evidence[e.Id].Considered=true;
                world.Revision++;
                if (accepted.Any(p=>p.Agreement!=null && p.Agreement.InForce(DateTime.UtcNow))) AwardAchievement(s,"agreement");
                if (afterApply!=null) {
                    afterApply(owner,inputAccess);
                    AwardFeelingMilestones(s,owner,DateTime.UtcNow);
                }
                return true;
            },true,ok=>ok);
            if (saved) NotifyDiaryWorld(personaId);
            return saved;
        }

        private static bool IndependentDiaryClue(DiaryEvidence row,DiaryPage prior)
        {
            if (row.Forwarded) return false;
            if (row.Entry==null || row.Role=="user") return true;
            return row.Entry.DiaryPageIds==null || (prior!=null && !row.Entry.DiaryPageIds.Contains(prior.Id));
        }
        private static DiaryRevision PreviousVersion(DiaryPage page)
        { return new DiaryRevision { Text=page.Text,AtUtc=page.UpdatedAtUtc,Reason=page.Reason,Strength=page.Strength,State=page.State,Agreement=page.Agreement,Traits=DiaryTraits.Read(page).ToList() }; }
        private static void RecordVisit(StoredDiary world,string id,string kind,string now)
        {
            world.Visits.Add(new DiaryVisit {PageId=id,Kind=kind,AtUtc=now});
            if (world.Visits.Count>64) world.Visits.RemoveRange(0,world.Visits.Count-64);
        }

        internal bool ReviseDiaryPage(string personaId,string pageId,int strength,string reason,string clueId)
        {
            if (pageId==null || clueId==null || strength<0 || strength>100 || !DiaryField(reason,500)) return false;
            bool changed=Access(s=>{
                if (s.PersonaId!=personaId) return false;
                var owner=s.Character(personaId);
                var archive=new DiaryArchive(this,owner);
                DiaryPage page;
                DiaryEvidence clue;
                if (!archive.Pages.TryGetValue(pageId,out page) || !archive.Evidence.TryGetValue(clueId,out clue) ||
                    page.EvidenceIds.Contains(clueId) || !IndependentDiaryClue(clue,page)) return false;
                if (page.Revisions==null) page.Revisions=new List<DiaryRevision>();
                page.Revisions.Add(PreviousVersion(page));
                page.EvidenceIds.Add(clueId); page.Strength=strength; page.Reason=reason; page.CatalogLine=null; page.UpdatedAtUtc=DiaryTime(DateTime.UtcNow);
                if (clue.Partner!=null && clue.Partner.DiaryMessageId!=null && archive.Evidence.ContainsKey(clue.Partner.DiaryMessageId) && !page.EvidenceIds.Contains(clue.Partner.DiaryMessageId))
                    page.EvidenceIds.Add(clue.Partner.DiaryMessageId);
                owner.Diary.Revision++;
                RecordVisit(owner.Diary,pageId,"重读",page.UpdatedAtUtc);
                return true;
            },true,ok=>ok);
            if (changed) NotifyDiaryWorld(personaId);
            return changed;
        }

        internal bool EditDiaryPage(string personaId,string pageId,string title,string text,long? expectedRevision=null)
        {
            if (!DiaryField(title,120) || !DiaryField(text,1600)) return false;
            return ChangeDiaryByHand(personaId,pageId,title.Trim(),text.Trim(),expectedRevision);
        }
        internal bool ForgetDiaryPage(string personaId,string pageId,long? expectedRevision=null)
        { return ChangeDiaryByHand(personaId,pageId,null,null,expectedRevision); }

        private bool ChangeDiaryByHand(string personaId,string pageId,string title,string text,long? expectedRevision)
        {
            if (pageId==null) return false;
            bool changed=Access(s=>ChangeDiaryInTransaction(s,personaId,pageId,title,text,expectedRevision),true,ok=>ok);
            if (changed) NotifyDiaryWorld(personaId);
            return changed;
        }

        private bool ChangeDiaryInTransaction(CompanionState s,string personaId,string pageId,string title,string text,long? expectedRevision)
        {
                var owner=s.Character(personaId);
                if (owner.Diary==null || expectedRevision.HasValue && owner.Diary.Revision!=expectedRevision.Value) return false;
                var archive=new DiaryArchive(this,owner);
                DiaryPage page;
                if (!archive.Pages.TryGetValue(pageId,out page)) return false;
                var correctedAccess=title==null ? null : MakeDiaryReceipt(owner,archive,new[]{pageId});
                var sources=new HashSet<string>(page.EvidenceIds);
                var legacyOrigins=new HashSet<string>();
                // Record an exclusion from model replay, keeping the actual journal available to its owner.
                foreach (var e in owner.Turns.Where(e=>sources.Contains(e.DiaryMessageId) || e.DiaryPageIds!=null && e.DiaryPageIds.Contains(pageId))) {
                    if (sources.Contains(e.DiaryMessageId) && e.Role=="user" && e.MemoryIds!=null) legacyOrigins.UnionWith(e.MemoryIds);
                    e.DiarySuperseded=true; e.DiaryConsidered=true; e.ExcludeFromContext=true;
                }
                foreach (var l in (owner.Letters ?? new List<ChatLetter>()).Where(l=>sources.Contains(l.DiaryMessageId))) {
                    l.DiaryForgotten=true; l.DiaryConsidered=true;
                    if (l.MemoryId!=null) legacyOrigins.Add(l.MemoryId);
                }
                foreach (var n in NotebookNotes(owner).Where(n=>legacyOrigins.Contains(n.Id))) {
                    n.DiarySuperseded=true; n.SupersededByDiaryPage=title==null ? null : page.Id;
                }
                RetireWaitingEvidence(owner,page.Id);
                if (title==null) {
                    owner.Diary.Pages.Remove(page);
                    owner.Diary.Links.RemoveAll(l=>l.FromId==pageId || l.ToId==pageId);
                    owner.Diary.Visits.RemoveAll(v=>v.PageId==pageId);
                } else {
                    if (page.Revisions==null) page.Revisions=new List<DiaryRevision>();
                    page.Revisions.Add(PreviousVersion(page));
                    page.Title=title; page.Text=text; page.UserEdited=true;
                    page.Agreement=null; page.CatalogLine=null;
                    page.CorrectionId=NewDiaryId("c"); page.CorrectionAccess=correctedAccess;
                    // The old source is deliberately superseded below this page. Its permissions
                    // live on in CorrectionAccess. Unrelated restricted inputs still gate the page.
                    page.ContextAccess=null;
                    if (page.RestrictedSourceIds!=null) page.RestrictedSourceIds.RemoveAll(sources.Contains);
                    page.EvidenceIds=new List<string>{page.CorrectionId};
                    page.Reason="主人在日记页更正了这段记载。"; page.State="已更正";
                    page.Aliases=new List<string>(); page.UpdatedAtUtc=DiaryTime(DateTime.UtcNow);
                }
                RetireInvalidTopics(owner);
                AwardFeelingMilestones(s,owner,DateTime.UtcNow);
                owner.Diary.Revision++;
                s.ConversationRevision++;
                return true;
        }

        private string ApplyDiaryCommand(CompanionState s,StoredPersona owner,ChatMemoryCommand command)
        {
            if (owner.Diary==null || command.Action=="remember" || String.IsNullOrWhiteSpace(command.Target)) return null;
            string target=command.Target;
            var matches=BuildDiaryWorld(owner).Pages.Where(p=>String.Equals(p.Title,target,StringComparison.OrdinalIgnoreCase) ||
                String.Equals(p.Text,target,StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (matches.Count==0) return null;
            if (matches.Count>1) return "有两页日记都叫这个名字。点我的头像，可以选出你指的那一页。";
            var page=matches[0];
            bool forget=command.Action=="forget";
            if (!forget && !DiaryField(command.Replacement,1600)) return "这次更正的内容需要在 1 到 1600 字之间。";
            if (!ChangeDiaryInTransaction(s,owner.Id,page.Id,forget ? null : page.Title,forget ? null : command.Replacement,null))
                return "这页日记刚有变动，可以打开星图核对。";
            return forget ? "我把这页日记收走了。" : "我已经把这页日记改好了。";
        }
    }
}
