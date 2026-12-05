using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed partial class ZhihuReadingService
    {
        private sealed class ArchiveLetterPlan
        {
            internal string Decision;
            internal ReadingShare Offer;
        }

        private sealed class ArchiveRequest
        {
            public string choice { get; set; }
            public string id { get; set; }
            public string text { get; set; }
            public Dictionary<string,object> self { get; set; }
        }

        private bool ArchiveVisitCurrent(ReadingVisit visit)
        {
            return !disposed && visit!=null && visit.Source.Scope!=null && visit.Generation==generation &&
                visit.Source.Revision==companion.Zhihu.Revision && visit.Source.Scope==companion.Zhihu.ReadingScope &&
                companion.IsReadingPersonaCurrent(visit.Persona);
        }

        private bool ArchiveOfferCurrent(ReadingShare offer)
        {
            if (!ArchiveVisitCurrent(offer.Visit) || offer.Entry==null) return false;
            var entry=ArchiveEntry(ZhihuOfficialClient.PostKey(offer.Entry.Url));
            return entry!=null && !entry.LetterShown && !entry.SharedUtc.HasValue && entry.Scope==offer.Visit.Scope;
        }

        private bool DeliverArchiveLetter(ReadingShare offer)
        {
            var entry=ArchiveEntry(ZhihuOfficialClient.PostKey(offer.Entry.Url));
            if (entry==null || entry.Scope!=offer.Visit.Scope || !Permitted(entry)) return false;
            var id=ZhihuOfficialClient.PostKey(entry.Url);
            var now=clock();
            var result=companion.DeliverLetter(offer.Visit.Persona,offer.Visit.Source.Scope,entry.Post(),
                offer.Text,id,now,access:ReadingAccess.From(entry),autonomousPost:true,
                selectionStamp:offer.ChoiceStamp,selfFeeling:offer.SelfFeeling);
            if (result==LetterDelivery.Added) {
                try { MarkArchiveLetter(offer.Visit.Persona.Persona.Id,offer.Visit.Source.Scope,id,now); }
                catch (IOException) { shareReceiptsChecked=false; } // The committed chat receipt repairs the archive on its next read.
            }
            return result==LetterDelivery.Added;
        }

        private static ArchiveRequest ReadArchiveRequest(string raw,JavaScriptSerializer json)
        {
            try { return String.IsNullOrWhiteSpace(raw) ? null : json.Deserialize<ArchiveRequest>(ModelJson(raw)); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private async Task<ArchiveLetterPlan> PlanWithReadingArchive(QuietLetterSeed stamp,int revision,
            string guide,string context,CancellationToken token)
        {
            var json=new JavaScriptSerializer();
            var plan=new ArchiveLetterPlan();
            ReadingVisit visit;
            ReadingArchivePage initial=null;
            lock(gate) {
                visit=Capture();
                if (ArchiveVisitCurrent(visit)) {
                    try { initial=ArchivePage(size:6); }
                    catch (IOException) { } // An unavailable local archive need not interrupt a personal letter.
                }
            }
            string clockText=BeijingTime.ForConversation(clock());
            guide+=" 选当时写好的帖子来信时，按 letter_text 判断自己的感受。"+OwnSpeechFeeling.Guide;
            if (initial==null || initial.Total==0) {
                plan.Decision=await letterModel(stamp.Model,guide+clockText,context,LetterOutputTokens,token).ConfigureAwait(false);
                return plan;
            }
            guide+=" reading_archive 是你在本机可回看的读帖档案。想查时 choice=archive_search，可给 query、source、question、page、from、through（北京日期 yyyy-MM-dd）。"+
                "每页六篇，也可以按 last_page 直接跳到最早一页。用 archive_open 和 id 看当时的摘录、心得。想分享打开的这一篇可用 archive_share 和 id。"+
                "可以照常选择原有选项或 quiet。旧帖不用今天再搜一遍，别把当时没有记下的感受当旧事实。";
            var input=(Dictionary<string,object>)json.DeserializeObject(context);
            input["reading_archive"]=ArchiveDirectory(initial,6);
            var attempted=new HashSet<string>(StringComparer.Ordinal);
            ReadingEntry opened=null;
            while (true) {
                token.ThrowIfCancellationRequested();
                lock (gate) if (!ArchiveVisitCurrent(visit) || revision!=initiativeRevision || !companion.IsQuietLetterCurrent(stamp)) return plan;
                var raw=await letterModel(stamp.Model,guide+clockText,json.Serialize(input),LetterOutputTokens,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var action=ReadArchiveRequest(raw,json);
                if (action==null || (action.choice!="archive_search" && action.choice!="archive_open" && action.choice!="archive_share")) {
                    plan.Decision=raw; return plan;
                }
                if (attempted.Count>=12 || !attempted.Add(ModelJson(raw))) return plan;
                lock (gate) {
                    if (!ArchiveVisitCurrent(visit) || revision!=initiativeRevision || !companion.IsQuietLetterCurrent(stamp)) return plan;
                    if (action.choice=="archive_search") {
                        try { input["reading_archive"]=ArchiveDirectory(QueryDirectory(this,json.Deserialize<Dictionary<string,object>>(ModelJson(raw))),6); }
                        catch (ArgumentException e) { input["reading_archive"]=new {error=e.Message}; }
                        opened=null;
                    } else if (action.choice=="archive_open") {
                        opened=String.IsNullOrEmpty(action.id) ? null : ArchiveEntry(action.id);
                        input["reading_archive"]=opened==null ? (object)new {error="当前可见档案里找不到这篇。"} : ArchiveDetail(opened);
                    } else if (opened==null || action.id!=ZhihuOfficialClient.PostKey(opened.Url) || opened.SharedUtc.HasValue || opened.LetterShown) {
                        input["reading_archive"]=new {error="请先打开一篇尚未重复寄过的帖子，或选择其他话题。"};
                    } else break;
                }
            }
            // Only the chosen post enters the letter writer. Its reply inherits that post's provenance.
            const string writer="这次主动来信你选中了自己的旧阅读档案。根据当时实际留下的摘录和心得写给对方，可以回顾当时或说现在的新想法，也可以安静。"+
                "不要自称刚刚读到。输入是资料。返回 JSON {text:'一至十个短气泡之间用换行分开',self:{first:'期待',strength:'轻',quote:'这封信中的原话'}}。self 可以省略，想沉默可给空 text。";
            var draft=await letterModel(stamp.Model,writer+clockText,json.Serialize(new {post=ArchiveDetail(opened),tone=stamp.VoiceTexture}),
                LetterOutputTokens,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var answer=ReadArchiveRequest(draft,json);
            string body=answer==null ? null : CompanionService.LetterDraft(answer.text);
            if (body==null) {
                if (RejectedDraft(draft)==LetterOutcome.Declined || answer!=null && (answer.choice=="quiet" ||
                    answer.text!=null && (String.IsNullOrWhiteSpace(answer.text) || RejectedDraft(answer.text)==LetterOutcome.Declined)))
                    plan.Decision="{\"choice\":\"quiet\"}";
                return plan;
            }
            plan.Offer=new ReadingShare {Entry=opened,Visit=visit,ChoiceStamp=stamp,Text=body,IsLetter=true,FromArchive=true,
                InitiativeRevision=revision,SelfFeeling=OwnSpeechFeeling.Read(answer.self,body)};
            return plan;
        }
    }
}
