using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private const string EmptyTopicEdits="{\"topics\":[],\"agreements\":[]}";
        private const string CompactAgreementPrompt=
            "\n同时判断将移出窗口的这批话：即使以后没人提，也需要记住怎样和这个人相处吗？返回一个 JSON 对象，顶层必须列出 topics 和 agreements 两个数组。"+
            "邀请没得到回应、单次技术说明、转述、纯感想可只写话题。谁设的边界或实际答应什么，后来给的自由，都按原话。"+AgreementMeaningPrompt+
            "agreements 每项含 page(给出的旧日记页号，或 new)、agreement。已有日记能承接就沿用它；新页还填 title、text（用我的口吻记下经过）、strength（0至100的整数，日常想起的频度）。可给 traits 选1至3个 experience/promise/preference/interest/plan/reflection。"+
            "agreement 填 status(active/ended)、scope(daily/scene)、duration(ongoing/once)、kind(boundary/promise/habit/permission)、speaker(user/assistant/both)、line(140字内)、reason(200字内)、quotes:[{id,quote}]，引逐字原话，至少一个本批 r。结束旧约定只需 status=ended、reason、quotes。"+
            "daily 生效时还要 daily_basis:{id,quote} 引持续适用的原句；scene 填场合和结束条件。可用 care:{id,quote} 保留以前的感受，release_care 引其后来改口。"+
            "时间按原话的北京日期。相对期限填 deadline:{source:已引消息id,days:到截止日期相差天数,clock:'HH:mm'}（今天别提=1天后00:00）；绝对日期可填 until:'yyyy-MM-dd HH:mm'。事件期限写在 scene。到期保留当年的经过。"+
            "\n完整回包示例（用本批原话和判断替换示例内容）：" +
            "{\"topics\":[{\"id\":\"new\",\"title\":\"私下的称呼\",\"text\":\"用户允许她私下叫自己阿蓝。\",\"state\":\"closed\",\"sources\":[\"r1\"]}],"+
            "\"agreements\":[{\"page\":\"new\",\"title\":\"阿蓝\",\"text\":\"他告诉我平时可以怎样叫他。\",\"strength\":52,"+
            "\"agreement\":{\"status\":\"active\",\"scope\":\"scene\",\"scene\":\"私下两人聊天时\",\"duration\":\"ongoing\",\"kind\":\"permission\",\"speaker\":\"user\","+
            "\"line\":\"私下我可以叫他阿蓝。\",\"reason\":\"他给了我这个私下的称呼。\",\"quotes\":[{\"id\":\"r1\",\"quote\":\"私下叫我阿蓝吧\"}]}}]}。"+
            "如果明确是不分场合的平日习惯，则换成 scope=daily、duration=ongoing，另填 daily_basis:{\"id\":\"r1\",\"quote\":\"平时叫我阿蓝吧\"}。只写话题时保留空的 agreements 数组，两种都没有时返回 "+EmptyTopicEdits+"。";

        private sealed class CompactAgreementDraft
        {
            public string page {get;set;}
            public string title {get;set;}
            public string text {get;set;}
            public string catalog_line {get;set;}
            public object strength {get;set;}
            public List<string> traits {get;set;}
            public AgreementDraft agreement {get;set;}
        }

        private static List<DiaryPage> OverlayAgreementPages(IEnumerable<DiaryPage> pages,ConversationContinuity checkpoint)
        {
            var changed=checkpoint.AgreementEdits.ToDictionary(p=>p.Id,StringComparer.Ordinal);
            return pages.Where(p=>!changed.ContainsKey(p.Id)).Concat(checkpoint.AgreementEdits).ToList();
        }

        internal DiaryWorldSnapshot CompactedDiaryWorld(StoredPersona owner,ConversationContinuity checkpoint)
        {
            var world=BuildDiaryWorld(owner);
            if (checkpoint!=null && checkpoint.AgreementEdits.Count>0) world.Pages=OverlayAgreementPages(world.Pages,checkpoint);
            return world;
        }

        private Dictionary<string,DiaryPage> OfferAgreementPages(StoredPersona owner,DiaryArchive archive,ConversationContinuity checkpoint,
            List<TopicSource> batch,Dictionary<string,string> index,Dictionary<string,string> shown,List<Dictionary<string,string>> messages,int budget)
        {
            var result=new Dictionary<string,DiaryPage>(StringComparer.Ordinal);
            var portable=PortableSources(owner);
            var visible=OverlayAgreementPages(archive.World.Pages,checkpoint).Where(p=>!p.UserEdited &&
                (p.RestrictedSourceIds==null || p.RestrictedSourceIds.Count==0) && p.ContextAccess==null &&
                p.EvidenceIds.All(portable.Contains)).ToList();
            if (visible.Count==0) return result;
            var current=new HashSet<string>(batch.Select(s=>s.Id));
            var matching=RankDiaryPages(new DiaryWorldSnapshot {Pages=visible},String.Join(" ",batch.Select(s=>TopicClue(s.Text))),null);
            var candidates=visible.Where(p=>p.EvidenceIds.Any(current.Contains)).OrderByDescending(p=>p.EvidenceIds.Count(current.Contains))
                .Concat(matching).Distinct();
            int excerptCount=0;
            foreach (var p in candidates) {
                string alias="d"+(result.Count+1);
                var a=p.Agreement;
                var quotes=a==null ? new List<AgreementQuote>() : (a.Quotes??new List<AgreementQuote>()).Concat(new[]{a.DailyBasis,a.Care})
                    .Where(q=>q!=null).GroupBy(q=>q.Id+"\n"+q.Quote).Select(g=>g.First()).ToList();
                var excerpts=quotes.Select((q,i)=>new {id="e"+(excerptCount+i+1),speaker=q.Role,words=q.Quote}).ToArray();
                var card=new {page=alias,title=p.Title,traits=DiaryTraits.Read(p),line=a==null ? null : a.Line,
                    status=a==null ? null : a.Status, matches=index.Where(kv=>kv.Key[0]=='r' && p.EvidenceIds.Contains(kv.Value)).Select(kv=>kv.Key).ToArray(),
                    quotes=excerpts};
                string line="\n可承接的旧日记："+Serializer().Serialize(card);
                if (ContextWindowBudget.MeasureMessages(messages)+ContextWindowBudget.Estimate(line)+80>budget) continue;
                messages[1]["content"]+=line;
                result.Add(alias,p);
                for (int i=0;i<excerpts.Length;i++) {
                    index.Add(excerpts[i].id,quotes[i].Id);
                    shown.Add(excerpts[i].id,excerpts[i].words);
                }
                excerptCount+=excerpts.Length;
            }
            return result;
        }

        private static List<DiaryPage> ReadCompactAgreements(CompactAgreementDraft[] drafts,DiaryArchive archive,
            Dictionary<string,DiaryPage> offered,Dictionary<string,string> index,Dictionary<string,string> shown)
        {
            var result=new List<DiaryPage>();
            for (int n=0;n<drafts.Length;n++) {
                try {
                    var draft=drafts[n];
                    DiaryPage prior=null;
                    if (draft==null || draft.page==null || draft.agreement==null || draft.page!="new" && !offered.TryGetValue(draft.page,out prior))
                        throw new TopicFormatException("每条约定填 page=new 或已展示的 d 页号，并附上 agreement。");
                    Func<string,string> resolve=id=>{
                        string real;
                        if (id==null || !index.TryGetValue(id,out real) || !archive.Evidence.ContainsKey(real))
                            throw new TopicFormatException("约定的引文请用本批给出的可核对原话编号。");
                        return real;
                    };
                    var submitted=draft.agreement;
                    var cited=(submitted.quotes??new List<AgreementQuote>()).Concat(new[]{submitted.daily_basis,submitted.care,submitted.release_care});
                    if (cited.Where(q=>q!=null).Any(q=>q.Id==null || !shown.ContainsKey(q.Id) || String.IsNullOrEmpty(q.Quote) || !shown[q.Id].Contains(q.Quote)))
                        throw new TopicFormatException("每一段引文都要在这个编号本批展示的原话里逐字找得到。");
                    if (submitted.quotes==null || !submitted.quotes.Any(q=>q!=null && q.Id!=null && q.Id.StartsWith("r",StringComparison.Ordinal)))
                        throw new TopicFormatException("约定至少引一段本次移出的 r 原话。");
                    var agreement=ReadAgreement(submitted,resolve);
                    var quotes=(agreement.Quotes??new List<AgreementQuote>()).Where(q=>q!=null).ToList();
                    var evidence=new HashSet<string>(quotes.Concat(new[]{agreement.Care,agreement.ReleasedCare,agreement.DailyBasis})
                        .Where(q=>q!=null).Select(q=>q.Id),StringComparer.Ordinal);
                    bool overlaps=prior==null && offered.Values.Any(p=>p.Agreement!=null && p.Agreement.Kind==agreement.Kind &&
                        (p.Agreement.Quotes??new List<AgreementQuote>()).Any(q=>quotes.Any(now=>now.Id==q.Id && now.Quote==q.Quote)));
                    // A single later message can amend two distinct existing promises.
                    // For new pages, also guard against creating the same agreement twice.
                    if (overlaps || result.Any(p=>prior!=null ? p.Id==prior.Id :
                        p.Agreement.Kind==agreement.Kind && p.Agreement.Quotes.Any(q=>quotes.Any(now=>now.Id==q.Id && now.Quote==q.Quote))))
                        throw new TopicFormatException("同一段约定请合到已有页；同一页本批给一次当前理解。");
                    string error=CheckAgreement(agreement,prior,evidence,archive);
                    if (error!=null) throw new TopicFormatException(error);
                    if (draft.traits!=null && !DiaryTraits.Valid(draft.traits)) throw new TopicFormatException("traits 可从六个笔记特征里选1至3个。");
                    DiaryPage page;
                    if (prior==null) {
                        var strength=ReadDiaryStrength(draft.strength);
                        if (!DiaryField(draft.title,120) || !DiaryField(draft.text,1600) || !strength.HasValue)
                            throw new TopicFormatException("新约定星要填 title、text 和 0 至 100 的 strength。");
                        page=new DiaryPage {Id=NewDiaryId("d"),Title=draft.title.Trim(),Text=draft.text.Trim(),Reason=agreement.Reason,
                            Strength=strength.Value,Kind=agreement.Kind=="promise" ? "promise" : "preference",Revisions=new List<DiaryRevision>()};
                    } else {
                        page=prior.CopyForAgreement();
                        page.Revisions.Add(PreviousVersion(prior));
                        evidence.UnionWith(prior.EvidenceIds);
                    }
                    if (draft.traits!=null) {
                        page.Traits=draft.traits.Distinct().ToList();
                        page.Kind=page.Traits[0];
                    }
                    page.EvidenceIds=evidence.OrderBy(id=>archive.Evidence[id].Order).ToList();
                    page.Agreement=agreement;
                    page.UpdatedAtUtc=DiaryTime(DateTime.UtcNow);
                    result.Add(page);
                }
                catch (TopicFormatException error) { error.AgreementIndex=n; throw; }
                catch (System.IO.InvalidDataException error) { throw new TopicFormatException(error.Message) {AgreementIndex=n}; }
            }
            return result;
        }

        private void InstallCompaction(CompanionState state,StoredPersona owner,ConversationContinuity checkpoint,bool advanceCursor=true)
        {
            if (checkpoint.AgreementReviewPermissionRevision.HasValue && checkpoint.AgreementReviewPermissionRevision.Value!=Zhihu.Revision ||
                (checkpoint.ReviewedAgreementPages>0 || checkpoint.AgreementEdits.Count>0) &&
                (owner.Diary==null ? 0 : owner.Diary.Revision)!=checkpoint.OriginalDiaryRevision)
                throw new InvalidOperationException("整理期间日记或取材权限已变化，请重新整理。");
            if (checkpoint.AgreementEdits.Count>0) {
                var portable=PortableSources(owner);
                var archived=new DiaryArchive(this,owner);
                foreach (var edit in checkpoint.AgreementEdits) {
                    DiaryPage prior;
                    archived.Pages.TryGetValue(edit.Id,out prior);
                    // An existing scoped page keeps its own readable evidence. New references
                    // introduced by this review must be safe to carry across conversations.
                    if (edit.EvidenceIds.Any(id=>!portable.Contains(id) &&
                        (prior==null || !prior.EvidenceIds.Contains(id) || !archived.Evidence.ContainsKey(id))))
                        throw new InvalidOperationException("约定引用的原话已不可读，请重新整理。");
                }
                if (owner.Diary==null) owner.Diary=new StoredDiary();
                owner.Diary.Pages=OverlayAgreementPages(owner.Diary.Pages,checkpoint);
                if (checkpoint.AgreementEdits.Any(p=>p.Agreement!=null && p.Agreement.InForce(DateTime.UtcNow)))
                    AwardAchievement(state,"agreement");
                owner.Diary.Revision++;
                owner.PortableSourceIds=null;
            }
            if (owner.Diary!=null && checkpoint.ReviewedAgreementPages>0)
                owner.Diary.ReviewedAgreementWindow=checkpoint.ReviewedAgreementWindow;
            if (advanceCursor) owner.Continuity=checkpoint;
        }
    }
}
