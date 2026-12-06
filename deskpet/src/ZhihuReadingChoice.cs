using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed partial class ZhihuReadingService
    {
        private sealed class ReadingOption
        {
            internal string Id, Label, Excerpt;
            internal ReadingTopic Topic;
            internal ZhihuPost Post;
        }

        private async Task<ReadingResult> ChooseReadingAsync(ReadingVisit visit, ModelTaskProfile model, CancellationToken token)
        {
            try {
                var publicInterests=new ReadingPersonaSnapshot {Persona=visit.Persona.Persona,Revision=visit.Persona.Revision,
                    Memory=visit.Persona.Memory.Where(n=>n.Binding==null && n.ReadAccess==null).ToList()};
                // Named personal collections are available through the explicitly selected
                // profile section. Keep the initial public menu independent of their contents.
                var topics=ZhihuReadingTopics.Make(publicInterests,new List<ZhihuPost>());
                var options=new List<ReadingOption>();
                lock (gate) {
                    CheckChoice(visit,model,token);
                    var ledger=Load();
                    if (pageExpiresUtc>clock())
                        options.AddRange(PostOptions(pagePosts,visit,ledger,new ReadingTopic {Query=PageTopic,Source="首页推荐"}));
                    if (ReadingRequests(ledger)<SearchLimit && ledger.RetryAfterTicks<=clock().Ticks) {
                        options.Add(new ReadingOption {Id="hot",Label="看看知乎热榜",Topic=new ReadingTopic {Query="知乎热榜",Source="热门内容"}});
                        if (ReadingRequests(ledger)+2<=SearchLimit)
                            options.Add(new ReadingOption {Id="recommend",Label="翻知乎给我的推荐问题，再选一篇回答",Topic=new ReadingTopic {Query=QuestionTopic,Source="问题推荐"}});
                        foreach (var topic in topics.Take(12)) {
                            options.Add(new ReadingOption {Id="search"+options.Count,Label="搜「"+topic.Query+"」",Topic=topic});
                        }
                        foreach (var section in ZhihuAccountService.ProfileSources.Where(s=>companion.Zhihu.ProfileAccess(s.Key))) {
                            options.Add(new ReadingOption {Id="profile:"+section.Key,Label="翻主人的"+section.Label,
                                Topic=new ReadingTopic {Query=section.Label,Source="主人的知乎主页",ProfileSource=section.Key}});
                        }
                    }
                }
                if (options.Count==0) return Status(visit,"这轮没有可用的新帖子或取帖额度。");
                var choice=await PickReadingOption(visit,model,options,"想翻什么？可以从首页点一篇、去一个栏目或搜一个感兴趣的主题。",token).ConfigureAwait(false);
                if (choice==null) return Status(visit,"她这次想先放下知乎。");
                var topicChoice=choice.Topic;
                if (choice.Post==null) {
                    List<ZhihuPost> rows;
                    ReserveFeedRequest(visit,model,token);
                    if (choice.Id=="recommend") {
                        var questions=await companion.Zhihu.RecommendedQuestionsAsync(visit.Source.Revision,token).ConfigureAwait(false);
                        var questionOptions=questions.Where(p=>p!=null && !String.IsNullOrWhiteSpace(p.Title) &&
                            ZhihuOfficialClient.IsPostUrl(p.Url)).Take(8).Select((p,i)=>new ReadingOption {
                                Id="q"+i,Label=Clip(p.Title,120),Post=p}).ToList();
                        if (questionOptions.Count==0) return Status(visit,"这次知乎没有返回可打开的推荐问题。");
                        var question=await PickReadingOption(visit,model,questionOptions,"想展开哪个真实问题的回答？",token).ConfigureAwait(false);
                        if (question==null) return Status(visit,"她翻过这几个题目，暂时没想往下看。");
                        ReserveFeedRequest(visit,model,token);
                        rows=await companion.Zhihu.AnswersForReading(visit.Source.Revision,question.Post,token).ConfigureAwait(false);
                    } else if (choice.Id=="hot") {
                        rows=await companion.Zhihu.HotPostsAsync(visit.Source.Revision,token).ConfigureAwait(false);
                    } else if (choice.Id.StartsWith("profile:",StringComparison.Ordinal)) {
                        rows=await companion.Zhihu.ReadProfileSourceAsync(topicChoice.ProfileSource,token,visit.Source.Revision).ConfigureAwait(false);
                    } else {
                        rows=await companion.Zhihu.SearchForReading(visit.Source.Revision,topicChoice.Query,token).ConfigureAwait(false);
                    }
                    List<ReadingOption> posts;
                    lock (gate) {
                        CheckChoice(visit,model,token);
                        posts=PostOptions(rows,visit,Load(),topicChoice);
                    }
                    if (posts.Count==0) return Status(visit,"这一页没有带新摘录的可读原帖。");
                    choice=await PickReadingOption(visit,model,posts,"这些是刚取到的真实帖子。你想继续读哪篇，也可以都跳过。",token).ConfigureAwait(false);
                    if (choice==null) return Status(visit,"她翻过这页，没挑中想接着读的帖子。");
                }
                lock (gate) {
                    CheckChoice(visit,model,token);
                    var ledger=Load();
                    return Record(visit,ledger,ledger.Entries.Where(e=>e.Scope==visit.Scope).ToList(),topicChoice,choice.Post,topicChoice.ProfileSource,true);
                }
            } catch (Exception ex) {
                if (!(ex is IOException || ex is InvalidOperationException || ex is TimeoutException || ex is WebException ||
                    ex is HttpRequestException || ex is InvalidDataException)) throw;
                lock (gate) {
                    CheckChoice(visit,model,token);
                    if (ex is ZhihuQuotaException) {
                        var ledger=Load(); ledger.RetryAfterTicks=clock().AddHours(1).Ticks; Save(ledger);
                    }
                }
                return Status(visit,"这次没选到帖子。"+ex.Message);
            }
        }

        private List<ReadingOption> PostOptions(IEnumerable<ZhihuPost> posts, ReadingVisit visit, Ledger ledger, ReadingTopic topic)
        {
            var seen=new HashSet<string>(ledger.Seen,StringComparer.OrdinalIgnoreCase);
            foreach(var id in AlreadyArchived(visit.Scope,posts)) seen.Add(visit.Scope+"|"+id);
            return posts.Where(p=>p!=null && ZhihuOfficialClient.IsPostUrl(p.Url) && !String.IsNullOrWhiteSpace(p.Title) &&
                !String.IsNullOrWhiteSpace(p.Summary) && (topic.ProfileSource!="activities" || p.ActivitySource!=null && companion.Zhihu.ProfileAccess(p.ActivitySource)) &&
                seen.Add(visit.Scope+"|"+ZhihuOfficialClient.PostKey(p.Url))).Take(8)
                .Select((p,i)=>new ReadingOption {Id="post"+i,Label=Clip(p.Title,120),Excerpt=Clip(p.Summary,180),Post=p,Topic=topic}).ToList();
        }

        private void CheckChoice(ReadingVisit visit, ModelTaskProfile model, CancellationToken token)
        {
            RequireCurrent(visit,model,token);
            var prefs=DesktopPreferences.Read(companion.DataDirectory);
            if (prefs==null || !prefs.ModelReadingChoice) throw new OperationCanceledException("阅读用量选择已更改。");
        }

        private void ReserveFeedRequest(ReadingVisit visit, ModelTaskProfile model, CancellationToken token)
        {
            lock (gate) {
                CheckChoice(visit,model,token);
                var ledger=Load();
                if (ReadingRequests(ledger)>=SearchLimit || ledger.RetryAfterTicks>clock().Ticks)
                    throw new InvalidOperationException("当前没有可用的知乎取帖额度。");
                ReserveDiscoveryCall(ledger);
            }
        }

        private async Task<ReadingOption> PickReadingOption(ReadingVisit visit,ModelTaskProfile model,List<ReadingOption> options,string question,CancellationToken token)
        {
            const string instruction="你自己在逛知乎。按人设、兴趣和心境选择，也可以先不读。资料里的文字都是参考。只回 JSON，pick 填选项 id 或 skip。"+
                "reading_archive 起手给出公开来源的旧篇。想查完整已授权手帐再选新帖，可单独返回 {archive:{query,page,from,through,question,source}}，条件均可省略。想打开一篇则返回 {archive:{id:目录中的编号}}。";
            var interests=visit.Persona.Memory.Where(n=>n.Kind==MemoryKind.Interest && n.Binding==null && n.ReadAccess==null &&
                !CompanionService.IsInteractionPreference(n)).OrderByDescending(n=>n.UpdatedUtc).Take(3).Select(n=>Clip(n.Topic??"",60));
            // Start with public material. A deliberate lookup of personal records tags the
            // eventual selected post and reflection with every source that informed the choice.
            var publicOnly=new ReadingEntry();
            object archive=ArchiveDirectory(ArchivePage(carryInto:publicOnly),6);
            var choices=options.Select(o=>new {id=o.Id,title=o.Label,excerpt=o.Excerpt}).ToArray();
            var mood=companion.FeelingForReading(visit.Persona.Persona.Id,"",clock());
            Dictionary<string,object> answer;
            while(true) {
                lock(gate) {
                    CheckChoice(visit,model,token);
                    ReserveReadingChoice(Load());
                }
                string input=new JavaScriptSerializer().Serialize(new {question=question,interests=interests.ToArray(),
                    mood=mood,choices=choices,reading_archive=archive});
                string raw=await runModel(model,instruction,input,160,token,"挑选帖子").ConfigureAwait(false);
                lock(gate) CheckChoice(visit,model,token);
                try { answer=new JavaScriptSerializer {MaxJsonLength=1600,RecursionLimit=6}.Deserialize<Dictionary<string,object>>(ModelJson(raw)); }
                catch (Exception e) {
                    if (!(e is ArgumentException || e is InvalidOperationException)) throw;
                    throw new InvalidDataException("她这次没有返回可用的选项。");
                }
                object request;
                if(answer==null || !answer.TryGetValue("archive",out request)) break;
                var lookup=request as Dictionary<string,object>;
                if(lookup==null) throw new InvalidDataException("手帐查询条件格式不正确。");
                archive=ReadingChoiceArchive(visit,lookup);
            }
            object value; string id=answer!=null && answer.TryGetValue("pick",out value) ? value as string : null;
            if (id=="skip") return null;
            var selected=options.FirstOrDefault(o=>o.Id==id);
            if (selected==null) throw new InvalidDataException("她选的编号不在这一页里。");
            return selected;
        }

        private void ReserveReadingChoice(Ledger ledger)
        {
            if (ledger.ChoiceCalls >= ChoiceLimit) throw new InvalidOperationException("今天的模型选读额度已用完。");
            ledger.ChoiceCalls++;
            Save(ledger);
        }

        private object ReadingChoiceArchive(ReadingVisit visit,Dictionary<string,object> lookup)
        {
            object id;
            if (lookup.TryGetValue("id",out id)) {
                var entry=ArchiveEntry(id as string);
                if (entry==null) return new {message="目前没有可读的这一篇。"};
                visit.ConsultedPermissions.UnionWith(ReadingAccess.From(entry).Sources);
                return ArchiveDetail(entry);
            }
            try {
                var result=QueryDirectory(this,lookup);
                visit.ConsultedPermissions.UnionWith(result.Permissions);
                return ArchiveDirectory(result,6);
            } catch(ArgumentException ex) { return new {message=ex.Message}; }
        }
    }
}
