using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class AgreementTests
    {
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        private const string Rule="他看到句尾的句号有时会觉得远，也愿意让我照自己的节奏来。";
        private const string Care="我偶尔会觉得有点疏远";
        private static void Check(bool ok,string why) { if (!ok) throw new Exception(why); }

        private sealed class Api : HttpMessageHandler
        {
            internal readonly Queue<Func<Dictionary<string,object>[],string>> Steps=new Queue<Func<Dictionary<string,object>[],string>>();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
            {
                var data=(Dictionary<string,object>)Json.DeserializeObject(await req.Content.ReadAsStringAsync());
                var messages=((object[])data["messages"]).Cast<Dictionary<string,object>>().ToArray();
                Check(Steps.Count>0,"Unexpected model request");
                string reply=Steps.Dequeue()(messages);
                return new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(Json.Serialize(
                    new {choices=new[]{new {message=new {role="assistant",content=reply}}}}),Encoding.UTF8,"application/json")};
            }
        }

        private static Dictionary<string,object>[] Rows(Dictionary<string,object> data,string key)
        { return ((object[])data[key]).Cast<Dictionary<string,object>>().ToArray(); }

        private static string ChatNotes(Dictionary<string,object>[] messages)
        {
            var notes=messages[messages.Length-2];
            Check(Equals(notes["role"],"user") && ((string)notes["content"]).StartsWith("【本轮手记】"),
                "Current diary and agreement cues follow the replayed conversation.");
            return (string)notes["content"];
        }

        private static void StoredModelDecision(string dir,Api api)
        {
            var service=new CompanionService("我平时话少。",dir);
            service.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            new DesktopPreferences{DiaryReviewFrequency="manual"}.Save(dir);
            string path=Path.Combine(dir,"companion.json"),who=service.ActivePersona.Id;
            var state=CompanionService.ReadState(path);
            var owner=state.Character(who);
            DateTime now=DateTime.UtcNow;
            owner.PauseEmotionalContinuity=true;
            owner.Turns.Add(new ChatEntry {Role="user",Content="短句的末尾只有一个句号时，"+Care+"。",SentAtUtc=now.AddDays(-2)});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="是聊天里的感觉啊。",SentAtUtc=now.AddDays(-2).AddSeconds(1)});
            owner.Turns.Add(new ChatEntry {Role="user",Content="你按自己的节奏来就好。",SentAtUtc=now.AddDays(-1)});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="嗯，我会自己选。",SentAtUtc=now.AddDays(-1).AddSeconds(1),DiaryShown=new[]{8}});
            owner.CompletedRounds=2;
            owner.Continuity=new ConversationContinuity {CoveredTurns=4,Text="早先谈过标点。"};
            File.WriteAllText(path,Json.Serialize(state));
            Func<Dictionary<string,object>[],string> offer=m=>{
                var d=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(((string)d["agreement_format"]).Contains("一方"),"The same diary request distinguishes whose words these are");
                var users=Rows(d,"sources").Where(r=>Equals(r["role"],"user")).ToList();
                string id=(string)users.Last()["id"],first=(string)users.First()["id"];
                return Json.Serialize(new {pages=new[]{new {id="p1",title="句号通行证",text="他既有自己的感受，也给我余地。",
                    kind="preference",state="留下",strength=65,reason="我想记得这份体谅",evidence=new[]{first,id},
                    agreement=new {status="active",scope="daily",duration="ongoing",daily_basis=new {id=id,quote="你按自己的节奏来就好。"},kind="permission",speaker="user",line=Rule,reason="后来他把选择留给我",
                        care=new {id=first,quote=Care},quotes=new[]{new {id=first,quote=Care},new {id=id,quote="你按自己的节奏来就好。"}}}}},links=new object[0]});
            };
            // The Framework Int32 converter wraps these fractional model values in a plain Exception.
            api.Steps.Enqueue(m=>offer(m).Replace("\"strength\":65","\"strength\":0.9"));
            api.Steps.Enqueue(m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(((string)input["correction"]).Contains("strength") && ((string)input["correction"]).Contains("整数"),
                    "An out-of-scale score is explained to the model in the correction");
                return offer(m).Replace("\"strength\":65","\"strength\":\"0.82\"");
            });
            Check(service.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()<0 &&
                service.GetLegacyAgreementBatch(who).Sources.Count==4 && service.GetDiaryWorld(who).Pages.Count==0,
                "Two invalid scores leave this batch pending without creating a false star or closing the application");
            api.Steps.Enqueue(m=>"{\"pages\":[{\"agreement\":{\"signals\":[{\"id\":\"s1\",\"quote\":\"蓝羽毛\"}]}}],\"links\":[]}");
            api.Steps.Enqueue(m=>{
                Check(((string)m.Last()["content"]).Contains("agreement.signals[0]"),"An object in a list of strings names its actual draft field");
                return "{\"pages\":[{\"evidence\":[{\"id\":\"s1\"}]}],\"links\":[]}";
            });
            Check(service.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()<0 &&
                service.MemoryLearningStatus.Contains("evidence[0]") && service.GetLegacyAgreementBatch(who).Sources.Count==4,
                "Unexpected nested list items preserve the raw material for retry");
            api.Steps.Enqueue(m=>"{\"read\":[{\"id\":\"s1\",\"offset\":0.82}]}");
            api.Steps.Enqueue(m=>{
                Check(((string)m.Last()["content"]).Contains("read.offset"),"The wrapped integer error on an offset is also correctable");
                return offer(m);
            });
            Check(!service.IsAchievementUnlocked("agreement"),"Old conversation alone does not grant an agreement star.");
            Check(service.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==1,"Legacy checkpoint agreement persisted: "+service.MemoryLearningStatus);
            Check(service.IsAchievementUnlocked("agreement"),"The first accepted agreement star earns the achievement.");
            var page=service.GetDiaryWorld(who).Pages.Single();
            Check(page.Agreement.Line==Rule && page.Strength==65 && page.Agreement.Quotes.First().Id==service.GetDiaryEvidence(who,page.Id).First().Id,
                "65-point diary, source and model's conditional wording survive storage");
            state=CompanionService.ReadState(path);
            state.Character(who).Continuity=null;
            File.WriteAllText(path,Json.Serialize(state));
            service=new CompanionService("我平时话少。",dir);
            api.Steps.Enqueue(m=>{
                Check(!ChatNotes(m).Contains(Rule) && m.Any(x=>((string)x["content"]).Contains(Care)) &&
                    m.Any(x=>((string)x["content"]).Contains("你按自己的节奏来就好。")),
                    "The real chat sends the two original remarks with no second cue before compression");
                return "嗯";
            });
            service.SendTurnAsync("晚上好",CancellationToken.None,now,null).GetAwaiter().GetResult();
            state=CompanionService.ReadState(path);
            state.Character(who).Continuity=new ConversationContinuity {CoveredTurns=4,Text="之前那段话告一段落。"};
            File.WriteAllText(path,Json.Serialize(state));
            service=new CompanionService("我平时话少。",dir);
            api.Steps.Enqueue(m=>{
                Check(ChatNotes(m).Contains(Rule) && ChatNotes(m).Contains(Care) &&
                    m.All(x=>!((string)x["content"]).Contains("短句的末尾只有一个句号时")),
                    "After restart the actual chat request gets the agreement without the archived originals");
                return "晚安";
            });
            service.SendTurnAsync("晚安",CancellationToken.None,now,null).GetAwaiter().GetResult();
            Check(service.History.Last().AgreementPageIds.Contains(page.Id) && service.LastAgreementChoice(who,page.Id).Contains("平日"),
                "The delivered turn has a source and a local selection explanation");
            var seed=new QuietLetterSeed {OwnThought=true};
            Check(Json.Serialize(service.LetterSituation(who,now,seed)).Contains(Rule) && seed.Agreements.Pages.Single().Id==page.Id,
                "Proactive writing receives the same boundary with a retractable source");
            var review=service.GetDiaryReview(who,3);
            var current=review.Pages.Single();
            var draft=new DiaryPage{Id=current.Id,Title=current.Title,Text=current.Text,Kind=current.Kind,Strength=65,Reason="复核原话",EvidenceIds=current.EvidenceIds};
            draft.Agreement=new LivingAgreement {Status="active",Scope="daily",Kind="promise",Speaker="both",Line="我们都答应不用句号",Reason="猜了一下",
                Quotes=new List<AgreementQuote>{new AgreementQuote {Id=current.Agreement.Quotes[0].Id,Quote="答应不用句号"}}};
            Check(!service.ApplyDiaryWork(who,review,new[]{draft},new DiaryLink[0]) && review.Correctable,"Fabricated quotation is refused");
            draft.Agreement.Quotes=current.Agreement.Quotes;
            draft.Agreement.Duration="ongoing"; draft.Agreement.DailyBasis=current.Agreement.DailyBasis;
            Check(!service.ApplyDiaryWork(who,review,new[]{draft},new DiaryLink[0]),"One person's permission cannot be recorded as a mutual pledge");
            draft.Agreement.Speaker="user"; draft.Agreement.Duration="once";
            Check(!service.ApplyDiaryWork(who,review,new[]{draft},new DiaryLink[0]) && review.FailureReason.Contains("once"),
                "Even a genuine promise accepted by the model for a single occasion cannot be marked as a daily habit");
            draft.Agreement=null;
            Check(service.ApplyDiaryWork(who,review,new[]{draft},new DiaryLink[0]) && service.GetDiaryWorld(who).Pages.Single().Agreement.Line==Rule,
                "Omitting agreement on ordinary review preserves it");
            review=service.GetDiaryReview(who,3);
            draft.Agreement=new LivingAgreement {Status="active",Scope="daily",Duration="ongoing",DailyBasis=current.Agreement.DailyBasis,Kind="permission",Speaker="user",Line="平时我可以自己选，抄写仍照原样。",Reason="我更清楚自己的选择",Quotes=current.Agreement.Quotes};
            Check(service.ApplyDiaryWork(who,review,new[]{draft},new DiaryLink[0]) &&
                service.GetDiaryWorld(who).Pages.Single().Agreement.Cue().Contains(Care),
                "Later permission and concision keep an independently sourced feeling on the same active line");
            Check(service.EditDiaryPage(who,current.Id,"更正","原来那句理解错了。") &&
                service.GetDiaryWorld(who).Pages.Single().Agreement==null && !seed.Agreements.Current(CompanionService.ReadState(path).Character(who),now),
                "A manual correction withdraws the previous cue and pending letter");
            Check(service.ForgetDiaryPage(who,current.Id) && service.GetDiaryWorld(who).Pages.Count==0 && api.Steps.Count==0,"Deleting the page retires the cue");
        }

        private static void PartialReview(string dir,Api api)
        {
            var pet=new CompanionService("测试日记。",dir);
            pet.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string path=Path.Combine(dir,"companion.json"),who=pet.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            string words="平常叫我小陈就好。",body=new string('旧',950)+"应完整保留。";
            string reason=new string('忆',170)+"完整的判断理由。";
            var aliases=Enumerable.Range(1,12).Select(i=>"别称"+i).ToList();
            owner.PauseEmotionalContinuity=true;
            owner.Turns.Add(new ChatEntry{Role="user",Content=words,DiaryMessageId="q",SentAtUtc=DateTime.UtcNow.AddDays(-3),DiaryConsidered=true});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="好",DiaryMessageId="a",SentAtUtc=DateTime.UtcNow.AddDays(-3).AddSeconds(1),DiaryShown=new[]{-1},DiaryConsidered=true});
            owner.CompletedRounds=1; owner.Diary=new StoredDiary();
            owner.Continuity=new ConversationContinuity {CoveredTurns=2,Text="旧版的称呼摘要"};
            owner.Diary.Pages.Add(new DiaryPage{Id="diary-legacy",Title="称呼",Text=body,State="旧页",Kind="experience",
                Reason=reason,Strength=42,Aliases=aliases,EvidenceIds=new List<string>{"q"}});
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>"{\"pages\":[{\"id\":\"d999\"}],\"links\":[]}");
            api.Steps.Enqueue(m=>{
                var data=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var page=Rows(data,"old_pages").Single();
                string format=(string)data["agreement_format"];
                int start=format.IndexOf("{\"status\"",StringComparison.Ordinal),end=format.IndexOf("。必填",StringComparison.Ordinal);
                var example=(Dictionary<string,object>)Json.DeserializeObject(format.Substring(start,end-start));
                Check(Equals(example["duration"],"ongoing") && example["daily_basis"] is Dictionary<string,object> &&
                    format.Contains("scope=scene"),"The actual example is complete JSON with duration and evidence for the daily scope.");
                var source=Rows(data,"sources").Single(row=>Equals(row["text"],words));
                Check(((string)data["correction"]).Contains("旧页"),"An unknown old-page id produces actionable feedback.");
                var proof=new {id=(string)source["id"],quote=words};
                return Json.Serialize(new {pages=new[]{new {id=(string)page["id"],agreement=new {status="active",scope="daily",
                    duration="ongoing",kind="habit",speaker="user",line="平日叫他小陈",reason="他告诉过我这样叫",quotes=new[]{proof},daily_basis=proof}}},
                    links=new object[0]});
            });
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==1,"Backfill attaches just an agreement: "+pet.MemoryLearningStatus);
            var saved=pet.GetDiaryWorld(who).Pages.Single();
            Check(saved.Id=="diary-legacy" && saved.Strength==42 && saved.Agreement.InForce(DateTime.UtcNow) && saved.Text==body &&
                saved.Aliases.SequenceEqual(aliases) && saved.Reason==reason && saved.Revisions.Single().Text==body,
                "An agreement-only revision carries forward the complete original, strength, aliases and history without duplicating its quotes.");
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==0 && api.Steps.Count==0,
                "A completed backfill does not call the model again.");
            api.Steps.Enqueue(m=>{
                var data=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var page=Rows(data,"old_pages").Single();
                Check(data["agreement_format"]==null && page["agreement"]==null,"A diary sweep reads the experience without repeating the agreement list.");
                Check(((string)page["text"]).Length<body.Length && ((string)page["reason"]).Length<reason.Length &&
                    ((object[])page["aliases"]).Length<aliases.Count,"Fixture sees the same truncated previews as the actual writer.");
                page["strength"]=40;
                return Json.Serialize(new {pages=new[]{page},links=new object[0]});
            });
            Check(pet.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()==1,"Review can echo the old card while changing a different field.");
            saved=pet.GetDiaryWorld(who).Pages.Single();
            Check(saved.Strength==40 && saved.Text==body && saved.Reason==reason && saved.Aliases.SequenceEqual(aliases) &&
                saved.Agreement!=null && saved.Revisions.All(r=>r.Text==body),"Repeating a preview cannot truncate a long saved page, reason or alias list.");

            Func<Dictionary<string,object>[],string> invalid=m=>"{\"pages\":[{\"id\":\"d1\",\"evidence\":[\"s999\"]}],\"links\":[]}";
            api.Steps.Enqueue(invalid); api.Steps.Enqueue(invalid);
            long revision=pet.GetDiaryWorld(who).Revision;
            Check(pet.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()<0 && pet.MemoryLearningStatus.Contains("旧页复核") &&
                pet.MemoryLearningStatus.Contains("出处") && pet.GetDiaryWorld(who).Revision==revision,
                "A second invalid draft identifies the failed stage and keeps this page and its review progress untouched.");

            state=CompanionService.ReadState(path); owner=state.Character(who);
            owner.Turns.Add(new ChatEntry{Role="user",Content="有一件新事。",SentAtUtc=DateTime.UtcNow});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="嗯",SentAtUtc=DateTime.UtcNow,DiaryShown=new[]{-1}}); owner.CompletedRounds++;
            File.WriteAllText(path,Json.Serialize(state));
            Func<Dictionary<string,object>[],string> missing=m=>"{\"pages\":[{\"id\":\"p1\",\"strength\":45,\"evidence\":[\"s1\"]}],\"links\":[]}";
            api.Steps.Enqueue(missing); api.Steps.Enqueue(missing);
            Check(pet.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()<0 && pet.MemoryLearningStatus.Contains("title") &&
                pet.MemoryLearningStatus.Contains("尚未复核旧页") && pet.GetDiaryWork(who,12).Sources.Count>0 && api.Steps.Count==0,
                "A failed fresh batch tells the user which field failed and that the requested review of old pages was not reached.");
        }

        private static void DeferredReplyRecovery(string dir,Api api)
        {
            var pet=new CompanionService("同桌",dir);
            pet.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string path=Path.Combine(dir,"companion.json"),who=pet.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            DateTime then=DateTime.UtcNow.AddDays(-1);
            const string background="排练时请叫我小松。",habit="平时叫我小苗吧。";
            for (int i=0;i<85;i++) {
                owner.Turns.Add(new ChatEntry {Role="user",Content=i==9 ? habit : "随口聊聊天。",DiaryMessageId="q"+i,SentAtUtc=then.AddMinutes(i)});
                owner.Turns.Add(new ChatEntry {Role="assistant",Content=i==0 ? background : "我听着。",DiaryMessageId="a"+i,SentAtUtc=then.AddMinutes(i).AddSeconds(1),DiaryShown=new[]{-1}});
            }
            owner.CompletedRounds=85;
            owner.Continuity=new ConversationContinuity {CoveredTurns=20,LegacyAgreementEnd=0,Text="最早的十轮已压缩",
                DeferredAgreementSources=Enumerable.Range(1,9).Select(i=>"a"+i).ToList()};
            File.WriteAllText(path,Json.Serialize(state));
            Func<Dictionary<string,object>,string> propose=row=>{
                string words=(string)row["text"];
                var quote=new {id=(string)row["id"],quote=words};
                return Json.Serialize(new {pages=new[]{new {id="p1",title="相处时的称呼",text="我记得怎样称呼对方。",strength=58,
                    agreement=new {status="active",scope="scene",scene="两人聊天时",duration="ongoing",kind="permission",speaker=(string)row["role"],
                        line=words,reason="对方亲口说过",quotes=new[]{quote}}}},links=new object[0]});
            };
            Func<Dictionary<string,object>[],string> wrongBatch=m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(Rows(input,"sources").Length==16 && Rows(input,"sources").All(s=>!Equals(s["text"],background)),
                    "Eight deferred replies carry their real, visible partners and no adjacent background as writable evidence");
                var earlier=Rows(input,"previous").Single(s=>Equals(s["text"],background));
                if (input["correction"]!=null) Check(((string)input["correction"]).Contains("略过") && ((string)input["correction"]).Contains("s16"),
                    "Correction identifies the actual acceptable IDs and lets the model omit an unsupported item.");
                return propose(earlier);
            };
            api.Steps.Enqueue(wrongBatch); api.Steps.Enqueue(wrongBatch);
            api.Steps.Enqueue(m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var rows=Rows(input,"sources");
                Check(rows.Length==2 && Equals(rows[1]["role"],"assistant"),"A later batch after the failure is actually examined.");
                return propose(rows.Single(s=>Equals(s["text"],habit)));
            });
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()<0 &&
                pet.MemoryLearningStatus.Contains("8 条未完成") && pet.MemoryLearningStatus.Contains("更新 1 页"),"Partial progress is reported: "+pet.MemoryLearningStatus);
            var world=pet.GetDiaryWorld(who); var star=world.Pages.Single();
            Check(star.Agreement.Quotes.Single().Id=="q9" && star.Agreement.InForce(DateTime.UtcNow) &&
                pet.GetDiaryEvidence(who,star.Id).Any(s=>s.Id=="q9" && s.Text==habit) && pet.IsAchievementUnlocked("agreement"),
                "A visible user quote from the same deferred reply can create the first star on its own.");
            owner=CompanionService.ReadState(path).Character(who);
            Check(owner.Diary.LegacyAgreementSources.SequenceEqual(new[]{"a9"}) && owner.Turns.Count==170,
                "Only successfully examined pending IDs advance; original turns and all 75 retained rounds survive.");
            var resumed=new CompanionService("同桌",dir);
            api.Steps.Enqueue(m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(Rows(input,"sources").Length==16 && Rows(input,"sources").All(s=>!Equals(s["text"],habit)),
                    "Reopening starts at the unresolved sources without repeating the accepted batch.");
                return "{\"pages\":[],\"links\":[]}";
            });
            api.Steps.Enqueue(m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(Rows(input,"catalog").Length==1 && Rows(input,"conversation").All(r=>Equals(r["retained"],true)),
                    "After legacy sources are checked the recovered page is compared with the retained conversation.");
                return "{\"agreements\":[]}";
            });
            Check(resumed.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==0 &&
                resumed.GetDiaryWorld(who).Pages.Count==1 && resumed.GetLegacyAgreementBatch(who).Sources.Count==0 && api.Steps.Count==0,
                "Background-only refusals never become extra stars; an explicit empty decision completes those sources.");
        }

        private static void FindMeaningAcrossBatches(string dir,Api api)
        {
            var pet=new CompanionService("同桌",dir);
            pet.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string file=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(file); var owner=state.Character(pet.ActivePersona.Id);
            string permission="以后写信时，蓝羽毛要不要画由你决定。";
            string reminder="还记得蓝羽毛吗？";
            for (int i=0;i<10;i++) {
                string user=i==0 ? permission : i==7 ? reminder : i==9 ? "蓝羽毛留在窗口" : "今天路过书店。";
                owner.Turns.Add(new ChatEntry {Role="user",Content=user,DiaryMessageId="q"+i,SentAtUtc=DateTime.UtcNow.AddDays(i-10)});
                owner.Turns.Add(new ChatEntry {Role="assistant",Content=i==2 ? "蓝羽毛，受限原话" : "嗯。",DiaryMessageId="a"+i,
                    ReadingScope=i==2 ? "inactive-account" : null,DiaryShown=new[]{-1}});
            }
            owner.CompletedRounds=10;
            owner.Continuity=new ConversationContinuity {Text="之前的聊天",CoveredTurns=16,LegacyAgreementEnd=0,
                DeferredAgreementSources=new List<string>{"q7"}};
            File.WriteAllText(file,Json.Serialize(state));
            api.Steps.Enqueue(m=>{ throw new ApplicationException("测试接口转换失败"); });
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()<0 &&
                pet.MemoryLearningStatus.Contains("测试接口转换失败") && pet.GetLegacyAgreementBatch(owner.Id).Sources.Count==1,
                "Unexpected provider errors pause the job with a reason and leave the failed input available.");
            api.Steps.Enqueue(m=>{
                Check(!((string)m.Last()["content"]).Contains(permission),"The earlier exchange isn't preloaded with the later nickname.");
                return "{\"search\":{\"query\":\"蓝羽毛\"}}";
            });
            api.Steps.Enqueue(m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(Rows(input,"found_originals").Any(r=>Equals(r["text"],permission)),
                    "An explicit query object runs the same grounded lookup as an array of words");
                return "{\"search\":\"蓝羽毛\"}";
            });
            api.Steps.Enqueue(m=>{
                var input=(string)m.Last()["content"];
                var data=(Dictionary<string,object>)Json.DeserializeObject(input);
                Check(!input.Contains("受限原话") && !input.Contains("留在窗口"),"Search respects the archive permissions and compaction boundary.");
                var original=Rows(data,"found_originals").Single(r=>Equals(r["text"],permission));
                var current=Rows(data,"sources").Single(r=>Equals(r["text"],reminder));
                return Json.Serialize(new {pages=new[]{new {id="p1",title="蓝羽毛",text="写信时我可以自己选。",reason="对方给了我选择权。",strength=61,
                    agreement=new {status="active",scope="scene",scene="给对方写信时",duration="ongoing",kind="permission",speaker="user",
                        line="在信里画不画羽毛由我决定。",reason="他当时说过，后来也提起过。",
                        quotes=new[]{new {id=original["id"],quote=permission},new {id=current["id"],quote=reminder}}}}},links=new object[0]});
            });
            api.Steps.Enqueue(m=>{
                var input=(string)m.Last()["content"];
                Check(input.Contains("留在窗口") && !input.Contains("受限原话"),"Only the second pass reads the permitted retained window.");
                return "{\"agreements\":[]}";
            });
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==1,pet.MemoryLearningStatus);
            var saved=CompanionService.ReadState(file).Character(owner.Id);
            Check(saved.Diary.Pages.Single().Agreement.Quotes.Select(q=>q.Id).SequenceEqual(new[]{"q0","q7"}) &&
                saved.Diary.LegacyAgreementSources.SequenceEqual(new[]{"q7"}) && api.Steps.Count==0,
                "A recalled agreement keeps its original evidence without moving the progress of other batches.");
        }

        private static void ReviewWithoutMovingCursor(string dir,Api api)
        {
            var pet=new CompanionService("同桌",dir);
            pet.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string path=Path.Combine(dir,"companion.json"),who=pet.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            var words=new[]{"这几天检查桌上的纸鹤。","以后寄到门房就好。","今天天气很好。"};
            for (int i=0;i<words.Length;i++) {
                owner.Turns.Add(new ChatEntry{Role="user",Content=words[i],DiaryMessageId="q"+i,SentAtUtc=DateTime.UtcNow.AddDays(-3+i)});
                owner.Turns.Add(new ChatEntry{Role="assistant",Content="好。",DiaryMessageId="a"+i,DiaryShown=new[]{-1}});
            }
            owner.CompletedRounds=3;
            owner.Continuity=new ConversationContinuity{CoveredTurns=4,Text="两件旧事。",LegacyAgreementEnd=0};
            owner.Diary=new StoredDiary();
            for (int i=0;i<2;i++) owner.Diary.Pages.Add(new DiaryPage{Id="sheet-"+i,Title="原来的经历"+i,Text="记录经过，并保留它。",Kind="experience",Strength=55,
                EvidenceIds=new List<string>{"q"+i},Agreement=new LivingAgreement{Status="active",Speaker="user",Kind="promise",Scope="scene",Duration="once",
                    Scene="这一次",Line=words[i],Reason="他开口约定了。",Quotes=new List<AgreementQuote>{new AgreementQuote{Id="q"+i,Role="user",Quote=words[i]}}}});
            File.WriteAllText(path,Json.Serialize(state));
            var preview=pet.PreviewCompaction(75);
            Check(preview.CanCompact && preview.ReviewOnly && preview.CompactRounds==0 && preview.KeepRounds==1,
                "Keeping all available rounds still enables an agreement-only review.");
            api.Steps.Enqueue(m=>"{\"agreements\":[]}");
            var review=pet.CompactConversationAsync(preview,CancellationToken.None).GetAwaiter().GetResult();
            Check(review.Success && review.Requests==1 && review.ReviewedAgreementPages==2 && review.UpdatedAgreements==0,
                "An unchanged decision records a real review without writing summaries: "+review.Message);
            state=CompanionService.ReadState(path); owner=state.Character(who);
            Check(owner.Continuity.CoveredTurns==4 && owner.Continuity.Text=="两件旧事。" &&
                pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==0 &&
                pet.MemoryLearningStatus.Contains("已经一起复核"),"Repeat uses no model request and leaves the original cursor and text intact.");
            string release="纸鹤的测试做完了，以后不用检查了。";
            owner.CompletedRounds++;
            owner.Turns.Add(new ChatEntry{Role="user",Content=release,DiaryMessageId="release"});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="好呀。",DiaryShown=new[]{-1},DiaryMessageId="ack"});
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>{
                var d=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var row=Rows(d,"conversation").Single(r=>((string)r["words"]).Contains(release));
                var card=Rows(d,"catalog").Single(p=>Equals(p["line"],words[0]));
                return Json.Serialize(new {agreements=new[]{new {page=card["page"],agreement=new {status="ended",
                    reason="他说测试做完了。",quotes=new[]{new {id=row["id"],quote=release}}}}}});
            });
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==1 &&
                pet.MemoryLearningStatus.Contains("复核 2 页"),"Even with zero unchecked old lines, the new release is sent: "+pet.MemoryLearningStatus);
            var saved=pet.GetDiaryWorld(who);
            Check(saved.Pages.Single(p=>p.Id=="sheet-0").Agreement.Status=="ended" && saved.Pages.Single(p=>p.Id=="sheet-1").Agreement.Status=="active" &&
                saved.Pages.Single(p=>p.Id=="sheet-0").Text=="记录经过，并保留它。" && !pet.PreviewCompaction(75).CanCompact &&
                pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==0 && api.Steps.Count==0,
                "Ending one page leaves its history, the unrelated promise, and a persisted post-review watermark.");
            state=CompanionService.ReadState(path); state.Character(who).Continuity.DeferredAgreementSources=new List<string>{"q0"};
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>{
                var d=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var q=Rows(d,"sources").Single(x=>Equals(x["text"],words[0]));
                return Json.Serialize(new {pages=new[]{new{id="p1",title="旧事重现",text="还要查",strength=53,
                    agreement=new{status="active",speaker="user",scope="scene",scene="这一次",kind="promise",duration="once",line=words[0],
                        reason="重读到当年的原话",quotes=new[]{new{id=q["id"],quote=words[0]}}}}},links=new object[0]});
            });
            api.Steps.Enqueue(m=>{
                var d=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(Convert.ToString(d["correction"]).Contains("后来结束"),"The duplicate is rejected with a reason: "+d["correction"]);
                return "{\"pages\":[],\"links\":[]}";
            });
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==0 && pet.GetDiaryWorld(who).Pages.Count==2,
                "Revisiting the original promise cannot create a second active star from its retired original evidence: "+pet.MemoryLearningStatus);
        }

        private static void ResumableSweep(string dir,Api api)
        {
            var pet=new CompanionService("日记测试。",dir);
            pet.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string path=Path.Combine(dir,"companion.json"),who=pet.ActivePersona.Id;
            var state=CompanionService.ReadState(path);
            var owner=state.Character(who);
            owner.CompletedRounds=1;
            owner.Diary=new StoredDiary();
            owner.Turns.Add(new ChatEntry{Role="user",Content="让我想想。",DiaryMessageId="u",DiaryConsidered=true});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="嗯。",DiaryMessageId="a",DiaryConsidered=true,DiaryShown=new[]{-1}});
            for (int i=0;i<11;i++) owner.Diary.Pages.Add(new DiaryPage{Id="p"+i,Title="第"+i+"页",Text="旧日记",Strength=i*9,
                Kind="experience",Reason="原来的判断",EvidenceIds=new List<string>{"u"}});
            File.WriteAllText(path,Json.Serialize(state));
            var seen=new HashSet<string>();
            Func<Dictionary<string,object>[],string> retain=m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var pages=Rows(input,"old_pages");
                Check(pages.Length<=3 && pages.All(p=>seen.Add((string)p["title"])) && input["agreement_format"]==null,
                    "A review batch covers distinct pending pages without requesting agreement extraction.");
                return "{\"pages\":[],\"links\":[]}";
            };
            api.Steps.Enqueue(retain);
            for (int i=0;i<2;i++) api.Steps.Enqueue(m=>"{}");
            Check(pet.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()<0 &&
                CompanionService.ReadState(path).Character(who).Diary.ReviewRemaining.Count==8,
                "A failed second batch retains all eight remaining pages.");
            pet=new CompanionService("日记测试。",dir);
            for (int i=0;i<3;i++) api.Steps.Enqueue(retain);
            Check(pet.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()==0 && seen.Count==11 &&
                CompanionService.ReadState(path).Character(who).Diary.ReviewRemaining==null && api.Steps.Count==0,
                "One click after restart completes the sweep, including low and high scores and a partial final batch.");
            Check(pet.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==0,
                "An uncompressed transcript needs no agreement backfill.");

            new DesktopPreferences{DiaryReviewFrequency="fortnightly"}.Save(dir);
            state=CompanionService.ReadState(path);
            owner=state.Character(who);
            owner.DiaryRetryAfterUtc=null;
            owner.DiaryLastReviewUtc=DateTime.UtcNow.AddDays(-13);
            File.WriteAllText(path,Json.Serialize(state));
            seen.Clear();
            api.Steps.Enqueue(retain);
            Check(pet.ProcessDiaryAsync(false,CancellationToken.None).GetAwaiter().GetResult()==0 && api.Steps.Count==1,
                "Thirteen days after the last full sweep, a fortnightly check makes no model request.");
            owner.DiaryLastReviewUtc=DateTime.UtcNow.AddDays(-14);
            File.WriteAllText(path,Json.Serialize(state));
            Check(pet.ProcessDiaryAsync(false,CancellationToken.None).GetAwaiter().GetResult()==0 && api.Steps.Count==0 &&
                seen.Count==3 && CompanionService.ReadState(path).Character(who).Diary.ReviewRemaining.Count==8,
                "After fourteen days an automatic check handles just the first three eligible pages and saves the remaining eight.");
        }

        private static void CappedSweep(string dir,Api api)
        {
            var service=new CompanionService("日记测试",dir);
            service.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string path=Path.Combine(dir,"companion.json"),who=service.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            owner.CompletedRounds=1; owner.Diary=new StoredDiary();
            owner.Turns.Add(new ChatEntry{Role="user",Content="你好",DiaryMessageId="u",DiaryConsidered=true});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="你好",DiaryMessageId="a",DiaryConsidered=true,DiaryShown=new[]{-1}});
            for (int i=0;i<11;i++) owner.Diary.Pages.Add(new DiaryPage {Id="p"+i.ToString("00"),Title="日记"+i,Text="日记",
                Strength=i*9,UserEdited=i==10,UpdatedAtUtc=i==10?DateTime.UtcNow.AddHours(-1).ToString("o"):null,
                EvidenceIds=new List<string>{"u"}});
            File.WriteAllText(path,Json.Serialize(state));
            var prefs=new DesktopPreferences {DiaryReviewLimit=-1,CustomDiaryReviewPages=4};
            prefs.Save(dir);
            var work=service.GetDiaryReview(who,3);
            Check(work.Pages.First().Id=="p10" && work.ReviewSearchIds.SetEquals(new[]{"p10","p00","p01","p02"}),
                "A recent user edit gets a priority seat; the three waiting pages include a zero-strength page.");
            Check(service.SearchDiaryForWork(who,work,"日记9",3).All(p=>work.ReviewSearchIds.Contains(p.Id)),"Review lookup stays inside the selected round.");
            var visits=new HashSet<string>();
            Func<Dictionary<string,object>[],string> unchanged=m=>{
                var input=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                foreach (var p in Rows(input,"old_pages")) visits.Add((string)p["title"]);
                return "{\"pages\":[],\"links\":[]}";
            };
            for(int i=0;i<6;i++) api.Steps.Enqueue(unchanged);
            for(int round=1;round<=3;round++) {
                Check(service.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()==0 &&
                    api.Steps.Count==6-2*round && visits.Count==Math.Min(11,round*4),"Manual rounds each cost two batches and rotate across the whole notebook");
                service=new CompanionService("重启",dir);
            }
            work=service.GetDiaryReview(who,3);
            Check(service.ApplyDiaryWork(who,work,new DiaryPage[0],new DiaryLink[0]),"The already running three-page batch is committed");
            prefs.CustomDiaryReviewPages=2; prefs.Save(dir);
            Check(service.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()==0 && api.Steps.Count==0 &&
                CompanionService.ReadState(path).Character(who).Diary.ReviewRemaining==null,"Lowering below the spent budget finishes this round without another request");
            state=CompanionService.ReadState(path); owner=state.Character(who);
            owner.Diary.ReviewRemaining=new List<string>{"revoked","p10","p09","p08","p07"}; owner.Diary.ReviewedThisRound=null;
            File.WriteAllText(path,Json.Serialize(state));
            work=service.GetDiaryReview(who,3);
            Check(work.ScheduledReviewIds.SequenceEqual(new[]{"p10","p09"}) && work.RemainingAfterReview.Count==0,
                "A legacy queue drops inaccessible pages and takes at most the saved limit after upgrade");
        }

        private static void BrightHistory(string dir,Api api)
        {
            var service=new CompanionService("我会记得那些经历。",dir);
            service.SaveProfile(null,"回环","http://127.0.0.1:8140","diary-test","",true);
            string who=service.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            owner.PauseEmotionalContinuity=true; owner.CompletedRounds=1;
            owner.Turns.Add(new ChatEntry{Role="user",Content="试试编花环",DiaryMessageId="flower",SentAtUtc=DateTime.UtcNow.AddYears(-1)});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="好",DiaryMessageId="answer",SentAtUtc=DateTime.UtcNow.AddYears(-1),DiaryShown=new[]{1}});
            owner.Diary=new StoredDiary();
            for(int i=0;i<5;i++) owner.Diary.Pages.Add(new DiaryPage{Id="p"+i,Title="花环"+i,Text="我曾经编了花环"+i,
                Strength=99-i,EvidenceIds=new List<string>{"flower"},UpdatedAtUtc="2025-01-01T00:00:00Z"});
            owner.Diary.Pages[0].Agreement=new LivingAgreement {Status="active",Scope="daily",Kind="habit",Line="今天还适用的习惯"};
            owner.Diary.Pages[1].Agreement=new LivingAgreement {Status="ended",Scope="daily",Kind="habit",Line="早已收回的旧称呼"};
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>{
                var prompt=ChatNotes(m);
                Check(prompt.Contains("今天还适用的习惯") && prompt.Contains("我曾经编了花环0") &&
                    Enumerable.Range(1,4).All(i=>prompt.Contains("我曾经编了花环"+i)) &&
                    prompt.Contains("当时的约定已经结束") && !prompt.Contains("早已收回的旧称呼"),
                    "The same star can have an active promise and its own story. An ended agreement only returns as a past experience.");
                return "我在";
            });
            service.SendTurnAsync("晚上好",CancellationToken.None,DateTime.UtcNow,null).GetAwaiter().GetResult();
        }

        private static void BudgetSetting(string dir,Api api)
        {
            var service=new CompanionService("我记得我们的习惯。",dir);
            service.SaveProfile(null,"本机","http://127.0.0.1:8140","diary-test","",true);
            string who=service.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            var now=DateTime.UtcNow;
            owner.PauseEmotionalContinuity=true; owner.CompletedRounds=1; owner.Diary=new StoredDiary();
            owner.Turns.Add(new ChatEntry {Role="user",Content="我们整理过这些相处习惯。",DiaryMessageId="q",SentAtUtc=now.AddDays(-2)});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="嗯。",DiaryMessageId="a",DiaryShown=new[]{-1},SentAtUtc=now.AddDays(-2)});
            for(int i=0;i<25;i++) {
                var id="habit"+i.ToString("D2");
                owner.Diary.Pages.Add(new DiaryPage {Id=id,Title=id,Text="当时的日记",Strength=30,EvidenceIds=new List<string>{"q"},
                    Agreement=new LivingAgreement {Status="active",Scope="daily",Kind="habit",Line=id+" "+new string('蓝',65)}});
            }
            File.WriteAllText(path,Json.Serialize(state));
            var seed=new QuietLetterSeed {OwnThought=true};
            var counts=new Dictionary<int,int>();
            int previousCount=0,previousMeter=0,previousPlan=0;
            foreach (int budget in new[]{480,1200,2400}) {
                DesktopPreferences.Load(dir).SaveChoice(dir,p=>p.AgreementBudgetTokens=budget);
                service.LetterSituation(who,now,seed);
                int count=seed.Agreements.Pages.Count;
                var meter=service.PreviewContextUsage("草稿",false,null);
                var plan=service.PreviewCompaction(1).Plan;
                Check(count>previousCount && meter.UsedTokens>previousMeter && plan.BeforeTokens>previousPlan,
                    "A change on disk increases actual letter cues, draft estimate and manual compaction preview at "+budget);
                counts[budget]=count;
                previousCount=count; previousMeter=meter.UsedTokens; previousPlan=plan.BeforeTokens;
            }
            foreach (int budget in new[]{480,1200,2400}) {
                DesktopPreferences.Load(dir).SaveChoice(dir,p=>p.AgreementBudgetTokens=budget);
                api.Steps.Enqueue(m=>{
                    string prompt=ChatNotes(m);
                    Check(owner.Diary.Pages.Count(p=>prompt.Contains(p.Agreement.Line))==counts[budget],
                        "Normal chat sends the same number of actual daily cues as the letter at "+budget);
                    return "嗯。";
                });
                service.SendTurnAsync("聊聊今天的事情吧",CancellationToken.None,now,null).GetAwaiter().GetResult();
            }
            service=new CompanionService("我记得我们的习惯。",dir);
            service.LetterSituation(who,now,seed);
            Check(seed.Agreements.Pages.Count==25 && api.Steps.Count==0,"The largest budget survives restart without another model request");
        }

        private static void Selection()
        {
            var world=new DiaryWorldSnapshot();
            Func<string,string,string,string,DiaryPage> add=(id,kind,scope,line)=>{
                var p=new DiaryPage{Id=id,Title=id,Text=id,Strength=1,Agreement=new LivingAgreement{Scope=scope,Kind=kind,Status="active",Line=line}};
                world.Pages.Add(p); return p;
            };
            for (int i=0;i<6;i++) add("日常"+i,"habit","daily","第"+i+"个习惯");
            add("自己说","boundary","daily","人多时不用小名");
            var snow=add("初雪","promise","scene","留给对方看到后亲自说"); snow.Agreement.Scene="日本冬季";
            var ended=add("旧称呼","habit","daily","已经收回"); ended.Agreement.Status="ended";
            var timed=add("有期限","habit","daily","这次申请的称呼"); timed.Agreement.Until="2026-06-11 00:00";
            var now=new DateTime(2026,6,10,16,0,0,DateTimeKind.Utc);
            var goodnight=CompanionService.PickAgreements(world,"晚安",now,480);
            Check(goodnight.Pages.Count==8 && goodnight.Text.Contains("亲自") && goodnight.Text.Contains("限场景") && !goodnight.Text.Contains("收回") && !goodnight.Text.Contains("申请"),
                "Roomy directory includes every active rule with its scope and omits ended or expired items");
            Check(CompanionService.PickAgreements(world,"日本冬季",now,480).Pages.Contains(snow),"Relevant scene is offered");
            var firstPerson=new DiaryWorldSnapshot();
            foreach (var speaker in new[]{"user","assistant","both"})
                firstPerson.Pages.Add(new DiaryPage {Id=speaker,Title="初雪",Agreement=new LivingAgreement {Status="active",Scope="daily",Kind="promise",Speaker=speaker,Line="我会讲给你听"}});
            string attribution=CompanionService.PickAgreements(firstPerson,"",now,480).Text;
            Check(attribution.Contains("承诺人：用户 · 我会讲给你听") && attribution.Contains("承诺人：我（知乎娘） · 我会讲给你听") &&
                attribution.Contains("承诺人：双方 · 我会讲给你听"),"Directory disambiguates first-person notes and does not deduplicate different speakers");
            var limited=CompanionService.PickAgreements(world,"晚安",now,40);
            Check(limited.Pages.First().Agreement.Kind=="boundary" && limited.Text.Contains("list_agreements"),"Overflow reserves boundaries and a way to read omitted entries");
            snow.Agreement.Quotes=new List<AgreementQuote>{new AgreementQuote{Id="q1",Quote="看雪时再说"},new AgreementQuote{Id="a1",Quote="那我等你"}};
            snow.Agreement.Care=new AgreementQuote {Id="q0",Quote="别催"};
            var shown=new Dictionary<string,string>{{"q1","我看雪时再说"},{"a1","那我等你"},{"q0","你好"}};
            Check(CompanionService.PickAgreements(world,"",now,480,shown).Pages.Contains(snow),"A missing qualifier keeps the entire cue");
            shown["q0"]="别催呀";
            Check(!CompanionService.PickAgreements(world,"",now,480,shown).Pages.Contains(snow),"All original quotes and the exception suffice without another cue");
        }

        private static void RelativeExpiry(string dir,Api api)
        {
            var service=new CompanionService("我记得说话的那一天。",dir);
            service.SaveProfile(null,"本机","http://127.0.0.1:8140","diary-test","",true);
            string path=Path.Combine(dir,"companion.json"),who=service.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            DateTime then=new DateTime(2020,12,3,15,50,0,DateTimeKind.Utc);
            const string request="今天别再提前天那件事了。";
            owner.Turns.Add(new ChatEntry {Role="user",Content=request,DiaryMessageId="q",SentAtUtc=then});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="好。",DiaryMessageId="a",DiaryShown=new[]{-1},SentAtUtc=then.AddSeconds(2)});
            owner.CompletedRounds=1;
            owner.Continuity=new ConversationContinuity{CoveredTurns=2,Text="早年的边界。"};
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>{
                var d=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var user=Rows(d,"sources").Single(r=>Equals(r["role"],"user"));
                string id=(string)user["id"];
                return Json.Serialize(new {pages=new[]{new {id="p1",title="那一天的边界",text="那天聊到此为止。",
                    strength=65,reason="我记下当时怎样相处",evidence=new[]{id},agreement=new {status="active",scope="scene",duration="once",
                    kind="boundary",speaker="user",line="今天暂时别提",scene="他说这句话的当天",reason="他明确给了期限",
                    quotes=new[]{new {id=id,quote=request}},deadline=new {source=id,days=1,clock="00:00"}}}},links=new object[0]});
            });
            Check(service.BackfillLegacyAgreementsAsync(CancellationToken.None).GetAwaiter().GetResult()==1,"Delayed diary write with a relative deadline");
            var a=service.GetDiaryWorld(who).Pages.Single().Agreement;
            Check(a.Until=="2020-12-04 00:00" && a.InForce(then.AddMinutes(9)) && !a.InForce(then.AddMinutes(10)),
                "An old message at 23:50 Beijing expires ten minutes later even if the model first reads it years later.");
        }

        private static void PermissionChange(string dir)
        {
            var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((url,key,ct)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var service=new CompanionService("我的手记。",dir,account);
            account.ConnectAsync("agreement-fixture",CancellationToken.None).GetAwaiter().GetResult();
            account.SetProfileAccess("favorites",true);
            string path=Path.Combine(dir,"companion.json"),who=service.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            owner.CompletedRounds=1;
            owner.Turns.Add(new ChatEntry{Role="user",Content="请帮我看看收藏里的那篇。",DiaryMessageId="q",SentAtUtc=DateTime.UtcNow.AddDays(-1)});
            owner.Turns.Add(new ChatEntry{Role="assistant",Content="下次聊收藏中的那位作者时，用作品称呼就好。",DiaryMessageId="r",DiaryShown=new[]{-1},
                SentAtUtc=DateTime.UtcNow.AddDays(-1),ReadingScope=account.ReadingScope,ProfilePermissions=new[]{"favorites"}});
            owner.Diary=new StoredDiary();
            owner.Diary.Pages.Add(new DiaryPage{Id="private",Title="收藏时的相处",Text="我当时的小偏好",Strength=45,EvidenceIds=new List<string>{"q","r"},
                Agreement=new LivingAgreement{Scope="daily",Kind="habit",Status="active",Line="只称作品"}});
            File.WriteAllText(path,Json.Serialize(state));
            var seed=new QuietLetterSeed{OwnThought=true};
            Check(Json.Serialize(service.LetterSituation(who,DateTime.UtcNow,seed)).Contains("只称作品") &&
                seed.Agreements.Access.ProfilePermissions.Contains("favorites"),"Letters carry the source's access along with an authorized agreement");
            account.SetProfileAccess("favorites",false);
            Check(service.GetDiaryWorld(who).Pages.Count==0 && !Json.Serialize(service.LetterSituation(who,DateTime.UtcNow,seed)).Contains("只称作品"),
                "Revoking a source removes even an always-on agreement from both archive and proactive prompts");
        }

        private static void OpportunityWindow(string dir)
        {
            var service=new CompanionService("同桌",dir);
            var owner=new StoredPersona {Diary=new StoredDiary()};
            DateTime now=new DateTime(2026,12,4,15,58,0,DateTimeKind.Utc);
            const string words="今天先别提排练。", cue="今晚暂时放下排练。";
            var page=new DiaryPage {Id="rehearsal",Title="晚上的排练",Text="她想留个安静的晚上",UpdatedAtUtc=now.AddMinutes(-1).ToString("o"),
                Strength=40,Agreement=new LivingAgreement {Status="active",Until="2026-12-05 00:00",Scope="scene",Kind="boundary",
                    Speaker="user",Line=cue,Scene="今天晚上",Quotes=new List<AgreementQuote>{new AgreementQuote {Id="u1",Quote=words}}}};
            owner.Diary.Pages.Add(page);
            var world=new DiaryWorldSnapshot {Pages=owner.Diary.Pages};
            var history=new ConversationHistoryLines();
            Func<string,string,Dictionary<string,string>> message=(role,text)=>new Dictionary<string,string>{{"role",role},{"content",text}};
            var context=new List<Dictionary<string,string>> {message("system","你们正在聊天。")};
            Action<int,string,string,string> add=(round,id,role,text)=>{
                var line=message(role,text);
                context.Add(line); history.Add(new ConversationHistoryLine {EndIndex=round,Entry=new ChatEntry{DiaryMessageId=id,Role=role},
                    EvidenceId=id,Message=line});
            };
            add(2,"u1","user",words); add(2,"a1","assistant","这段原回答应该跟问题一起移除");
            add(4,"u2","user",new string('蓝',520)); add(4,"a2","assistant","第二轮");
            add(6,"u3","user","再坐一会。"); add(6,"a3","assistant","嗯。");
            context.Add(message("user","【本轮手记】"));
            context.Add(message("user","这是一份主动开口决定。"));
            int all=ContextWindowBudget.MeasureMessages(context);
            Check(CompanionService.FitOpportunityAgreements(owner,world,context,history,"",now,480,all).Pages.Count==0 && history.Count==6,
                "There is enough room for the genuine original quote; the letter does not repeat the cue.");
            var catalog=CompanionService.FitOpportunityAgreements(owner,world,context,history,"",now,480,all-1);
            Check(catalog.Pages.Single().Id==page.Id && CompanionService.TurnNotes(context)["content"].Contains(cue) && context.All(m=>!m["content"].Contains(words)) &&
                history.Select(h=>h.EvidenceId).SequenceEqual(new[]{"u3","a3"}) && ContextWindowBudget.MeasureMessages(context)<=all-1,
                "Dropping the original restores the cue; if the extra cue crosses the limit, another whole older round leaves first.");
            var toolOnly=new AgreementSelection {PermissionRevision=service.Zhihu.Revision};
            toolOnly.ToolPages.Add(page); toolOnly.ActiveToolAgreements.Add(page);
            Check(service.CurrentAgreements(owner,toolOnly,now) && !service.CurrentAgreements(owner,toolOnly,now.AddMinutes(2)),
                "A letter's only agreement can be one it chose with a tool; its Beijing deadline still invalidates the draft.");
            owner.Diary.Pages.Clear();
            Check(!service.CurrentAgreements(owner,toolOnly,now),"Removing a tool-only star invalidates an undelivered draft.");
        }

        public static void Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"agreements-"+Guid.NewGuid().ToString("N"));
            var field=typeof(CompanionService).GetField("Client",BindingFlags.NonPublic|BindingFlags.Static);
            object old=field.GetValue(null);
            var api=new Api();
            using(var client=new HttpClient(api)) {
                field.SetValue(null,client);
                try {
                    Selection(); StoredModelDecision(Path.Combine(dir,"diary"),api); BrightHistory(Path.Combine(dir,"bright"),api);
                    PartialReview(Path.Combine(dir,"partial-review"),api);
                    DeferredReplyRecovery(Path.Combine(dir,"deferred-replies"),api);
                    FindMeaningAcrossBatches(Path.Combine(dir,"originals"),api);
                    ReviewWithoutMovingCursor(Path.Combine(dir,"window-review"),api);
                    ResumableSweep(Path.Combine(dir,"resume-review"),api);
                    CappedSweep(Path.Combine(dir,"capped-review"),api);
                    PermissionChange(Path.Combine(dir,"scoped"));
                    BudgetSetting(Path.Combine(dir,"budget"),api);
                    RelativeExpiry(Path.Combine(dir,"relative"),api);
                    OpportunityWindow(Path.Combine(dir,"letter-window"));
                }
                finally { field.SetValue(null,old); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
            }
            Console.WriteLine("Living agreement storage, scope, visible wire prompts and withdrawals passed.");
        }
    }
}
