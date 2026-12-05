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
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>{
                var d=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                Check(((string)d["agreement_format"]).Contains("一方"),"The same diary request distinguishes whose words these are");
                var users=Rows(d,"sources").Where(r=>Equals(r["role"],"user")).ToList();
                string id=(string)users.Last()["id"],first=(string)users.First()["id"];
                return Json.Serialize(new {pages=new[]{new {id="p1",title="句号通行证",text="他既有自己的感受，也给我余地。",
                    kind="preference",state="留下",strength=65,reason="我想记得这份体谅",evidence=new[]{first,id},
                    agreement=new {status="active",scope="daily",duration="ongoing",daily_basis=new {id=id,quote="你按自己的节奏来就好。"},kind="permission",speaker="user",line=Rule,reason="后来他把选择留给我",
                        care=new {id=first,quote=Care},quotes=new[]{new {id=first,quote=Care},new {id=id,quote="你按自己的节奏来就好。"}}}}},links=new object[0]});
            });
            Check(service.ProcessDiaryAsync(false,CancellationToken.None).GetAwaiter().GetResult()==1,"Model agreement persisted: "+service.MemoryLearningStatus);
            var page=service.GetDiaryWorld(who).Pages.Single();
            Check(page.Agreement.Line==Rule && page.Strength==65 && page.Agreement.Quotes.First().Id==service.GetDiaryEvidence(who,page.Id).First().Id,
                "65-point diary, source and model's conditional wording survive storage");
            state=CompanionService.ReadState(path);
            state.Character(who).Continuity=new ConversationContinuity {CoveredTurns=4,Text="之前那段话告一段落。"};
            File.WriteAllText(path,Json.Serialize(state));
            service=new CompanionService("我平时话少。",dir);
            api.Steps.Enqueue(m=>{
                Check(((string)m[0]["content"]).Contains(Rule) && ((string)m[0]["content"]).Contains(Care) &&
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
            owner.Diary.Pages.Add(new DiaryPage{Id="diary-legacy",Title="称呼",Text=body,State="旧页",Kind="experience",
                Reason=reason,Strength=42,Aliases=aliases,EvidenceIds=new List<string>{"q"}});
            File.WriteAllText(path,Json.Serialize(state));
            api.Steps.Enqueue(m=>"{\"pages\":[{\"id\":\"p1\"}],\"links\":[]}");
            api.Steps.Enqueue(m=>{
                var data=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var page=Rows(data,"old_pages").Single();
                string format=(string)data["agreement_format"];
                int start=format.IndexOf("{\"status\"",StringComparison.Ordinal),end=format.IndexOf("。必填",StringComparison.Ordinal);
                var example=(Dictionary<string,object>)Json.DeserializeObject(format.Substring(start,end-start));
                Check(Equals(example["duration"],"ongoing") && example["daily_basis"] is Dictionary<string,object> &&
                    format.Contains("scope=scene"),"The actual example is complete JSON with duration and evidence for the daily scope.");
                var source=Rows(data,"previous").Single(row=>Equals(row["text"],words));
                Check(((string)data["correction"]).Contains("old_pages") && ((string)data["correction"]).Contains("d 号"),
                    "A new-page id in review produces actionable feedback without guessing a target.");
                var proof=new {id=(string)source["id"],quote=words};
                return Json.Serialize(new {pages=new[]{new {id=(string)page["id"],agreement=new {status="active",scope="daily",
                    duration="ongoing",kind="habit",speaker="user",line="平日叫他小陈",reason="他告诉过我这样叫",quotes=new[]{proof},daily_basis=proof}}},
                    links=new object[0]});
            });
            Check(pet.ReviewDiaryAsync(CancellationToken.None).GetAwaiter().GetResult()==1,"Review attaches just an agreement: "+pet.MemoryLearningStatus);
            var saved=pet.GetDiaryWorld(who).Pages.Single();
            Check(saved.Id=="diary-legacy" && saved.Strength==42 && saved.Agreement.InForce(DateTime.UtcNow) && saved.Text==body &&
                saved.Aliases.SequenceEqual(aliases) && saved.Reason==reason && saved.Revisions.Single().Text==body,
                "An agreement-only revision carries forward the complete original, strength, aliases and history without duplicating its quotes.");
            // Reproduce a model retaining the old shape: several new required daily fields are missing.
            api.Steps.Enqueue(m=>{
                var data=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var page=Rows(data,"old_pages").Single();
                var agreement=(Dictionary<string,object>)page["agreement"];
                agreement.Remove("duration"); agreement.Remove("daily_basis"); agreement.Remove("reason");
                return Json.Serialize(new {pages=new[]{page},links=new object[0]});
            });
            api.Steps.Enqueue(m=>{
                var data=(Dictionary<string,object>)Json.DeserializeObject((string)m.Last()["content"]);
                var page=Rows(data,"old_pages").Single();
                string fix=(string)data["correction"];
                Check(new[]{"第 1 页","agreement","duration","daily_basis","reason"}.All(fix.Contains),
                    "One redraft explains all missing fields on the affected agreement page.");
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
                var prompt=(string)m[0]["content"];
                Check(prompt.Contains("今天还适用的习惯") && !prompt.Contains("我曾经编了花环0") &&
                    Enumerable.Range(1,4).All(i=>prompt.Contains("我曾经编了花环"+i)) &&
                    prompt.Contains("当时的约定已经结束") && !prompt.Contains("早已收回的旧称呼"),
                    "A standing cue does not occupy any of the four bright story seats, and an ended agreement remains a past experience");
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
                    string prompt=(string)m[0]["content"];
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
            Check(goodnight.Pages.Count==7 && !goodnight.Text.Contains("亲自") && !goodnight.Text.Contains("收回") && !goodnight.Text.Contains("申请"),
                "More than four daily agreements work without irrelevant scenes, revoked instructions or expired Beijing deadlines");
            Check(CompanionService.PickAgreements(world,"日本冬季",now,480).Pages.Contains(snow),"Relevant scene is offered");
            var limited=CompanionService.PickAgreements(world,"晚安",now,25);
            Check(limited.Pages.First().Agreement.Kind=="boundary" && limited.Text.Contains("list_agreements"),"Overflow reserves boundaries and a way to read omitted entries");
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
                    PermissionChange(Path.Combine(dir,"scoped"));
                    BudgetSetting(Path.Combine(dir,"budget"),api);
                }
                finally { field.SetValue(null,old); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
            }
            Console.WriteLine("Living agreement storage, scope, visible wire prompts and withdrawals passed.");
        }
    }
}
