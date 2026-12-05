using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class RecentLetterConversationTests
    {
        private const string Question="蓝纸剪歪的那个尖放进书里倒挺好认。";
        private const string Answer="翻到那一页就能看见它。";
        private const string Draft="那个歪尖倒把书签变成了一个路标。";
        private const string Article="排练时漏掉半拍也挺有意思。";
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }

        private sealed class Fixture : IDisposable
        {
            internal readonly CompanionService Pet;
            internal readonly ZhihuReadingService Reader;
            internal readonly string Dir;
            internal DateTime Now=new DateTime(2026,12,2,9,40,0,DateTimeKind.Utc);
            internal string LastInput, Decision, NewTopic="p0", DraftText="我忽然想在书页上画一只歪歪的小鸟。", PlannerInput;
            internal Func<string,string> SelectTopic;
            internal Func<string,string,string> ArchiveDecision;
            internal Func<Task<string>> Delayed;
            internal string WaitDecision="{\"choice\":\"other\",\"mood\":null,\"rapport\":null,\"keep_waiting\":false}";
            internal string QuietInput, QuietFeeling="{\"mood\":null,\"rapport\":null}";
            internal Func<Task<string>> PendingQuietFeeling;
            internal int Calls;
            internal LetterOutcome Outcome;

            internal Fixture(string dir, bool model=true)
            {
                Dir=dir;
                Console.WriteLine("Recent conversation fixture: "+Path.GetFileName(dir));
                var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,c)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
                Pet=new CompanionService("珍惜纸质的东西。",dir,account);
                account.ConnectAsync("local-fixture-account",CancellationToken.None).GetAwaiter().GetResult();
                if (model) Pet.SaveProfile(null,"本地测试","http://127.0.0.1:49523","local","",true);
                Reader=new ZhihuReadingService(Pet,()=>Now,(p,s,input,n,c)=>{
                    Calls++; LastInput=input;
                    Check(p.PersonaId==Pet.ActivePersona.Id,"Use the current persona");
                    if (Delayed!=null) return Delayed();
                    if (s.Contains("【沉默后的感受】")) {
                        QuietInput=input;
                        return PendingQuietFeeling==null ? Task.FromResult(QuietFeeling) : PendingQuietFeeling();
                    }
                    if (s.Contains("messages_since")) return Task.FromResult(WaitDecision);
                    if (ArchiveDecision!=null) return Task.FromResult(ArchiveDecision(s,input));
                    if (s.Contains("options")) { PlannerInput=input; return Task.FromResult(Json.Serialize(new{choice=SelectTopic==null ? NewTopic : SelectTopic(input)})); }
                    if (!s.Contains("recent")) return Task.FromResult(DraftText);
                    return Task.FromResult(Decision);
                });
                Reader.SetEnabled(true);
                var entry=new ReadingEntry{Scope=account.ReadingScope+"."+Pet.ActivePersona.Id,Title="节拍",Topic="练琴",
                    Reason="读过",Summary="排练里的半拍",Url="https://zhuanlan.zhihu.com/p/13456",
                    ReflectionVersion=1,Reflection="拍子会改变听感。",ReadUtc=Now.AddMinutes(-40),WantsToShare=true,LetterText=Article};
                File.WriteAllText(Path.Combine(dir,"zhihu-reading.json"),Json.Serialize(new { Entries=new[]{entry} }));
                Decision=Json.Serialize(new {choice="continue",quote="剪歪的那个尖",text=Draft});
            }
            internal void Edit(Action<StoredPersona> change)
            {
                string path=Path.Combine(Dir,"companion.json");
                var state=CompanionService.ReadState(path);
                change(state.Character(state.PersonaId));
                state.ConversationRevision++;
                File.WriteAllText(path,Json.Serialize(state));
            }
            internal void Pair(TimeSpan age, string user=Question,string answer=Answer,Action<ChatEntry,ChatEntry> edit=null)
            {
                var u=new ChatEntry{Role="user",Content=user,SentAtUtc=Now-age,DiaryMessageId="u"+Guid.NewGuid().ToString("N")};
                var a=new ChatEntry{Role="assistant",Content=answer,SentAtUtc=Now-age,DiaryMessageId="a"+Guid.NewGuid().ToString("N")};
                if (edit!=null) edit(u,a);
                Edit(p=>{ p.Turns.Add(u); p.Turns.Add(a); p.CompletedRounds++; });
            }
            internal Task<ReadingShare> Opportunity(ReplyExposure view=null,CancellationToken token=default(CancellationToken))
            {
                Outcome=LetterOutcome.None;
                var opening=Reader.ChooseLetterOpening(out Outcome);
                return Reader.PrepareOpportunityAsync(opening,true,view,token,r=>Outcome=r);
            }
            public void Dispose() { Reader.Dispose(); }

            internal StoredPersona Owner() { var data=CompanionService.ReadState(Path.Combine(Dir,"companion.json")); return data.Character(data.PersonaId); }
            internal void Online(int minutes) {
                var prefs=DesktopPreferences.Load(Dir);
                prefs.SpeechOnlineTicks=TimeSpan.FromMinutes(minutes).Ticks;
                prefs.Save(Dir);
            }
        }
        private static async Task WaitingCases(string root)
        {
            const string promise="开完会我再来告诉你怎么夹。";
            const string letter="那我先收好。\n你的也在。\n那个尖儿。\n挺好认。\n回头给我看看？";
            using(var f=new Fixture(Path.Combine(root,"waiting-for-letter"))) {
                f.Online(19); f.Pair(TimeSpan.FromMinutes(24),promise); f.Pair(TimeSpan.FromMinutes(4));
                f.Decision=Json.Serialize(new {choice="continue",quote="剪歪的那个尖",text=letter,
                    self=new {first="期待",strength="轻",quote="回头给我看看？"}});
                var cancelled=await f.Opportunity(); Check(cancelled!=null && f.Owner().Waiting==null &&
                    f.Owner().AffectEvents==null,"An undelivered draft cannot change her feelings");
                Check(f.Reader.MarkShown(cancelled) && !f.Reader.MarkShown(cancelled),"Only one successful delivery");
                var p=f.Owner();
                Check(p.Waiting.OnlineStart==TimeSpan.FromMinutes(19).Ticks && p.Waiting.InitialFeeling=="期待" &&
                    p.AffectEvents.Count==1 && f.Pet.Transcript.Count(t=>t.Role=="letter")==5,"Five bubbles create a single expectation after delivery: "+
                    p.Waiting.OnlineStart+"/"+p.Waiting.InitialFeeling+"/"+(p.AffectEvents==null?0:p.AffectEvents.Count)+"/"+f.Pet.Transcript.Count(t=>t.Role=="letter")+
                    "/draft="+(cancelled.SelfFeeling==null?"none":cancelled.SelfFeeling.first));
                // Leave the program for a night and resume with just twelve more eligible minutes.
                f.Now=f.Now.AddHours(17); f.Online(31);
                f.WaitDecision=Json.Serialize(new {choice="quiet",response="unknown",keep_waiting=true,
                    mood=new {first="失落",strength="轻"},rapport="hurt",user_quote="",reason="那句话还有一点惦记。"});
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.Declined && f.LastInput.Contains("\"online_wait_minutes\":12") &&
                    f.LastInput.Contains("\"messages_since\":0") && f.LastInput.Contains(promise) && f.LastInput.Contains("是否看到未知"),
                    "The unacknowledged letter includes actual words, promise and only online time");
                p=f.Owner(); int calls=f.Calls; int retained=p.AffectEvents.Count;
                Check(p.LastWaitReview.Feeling=="失落" && p.AffectEvents.Count(e=>e.First=="失落")==1 && DialogueBond.Score(p)==DialogueBond.Start,
                    "She can feel disappointed and choose silence while the relationship is unchanged");
                Check(await f.Opportunity()==null && f.Calls==calls && f.Owner().AffectEvents.Count==retained,"The same opportunity is idempotent");
                var restart=new CompanionService("原本的人设",f.Dir,f.Pet.Zhihu);
                Check(restart.WaitingAt(f.Now).AlreadyChecked && restart.MoodJournalFor(p.Id,f.Now).Status.Contains("等待回话"),
                    "The evaluated wait and the precise journal source survive restart");
                f.Now=f.Now.AddMinutes(14); f.Online(45);
                f.Pet.CountUnreadLetters(true); f.Pair(TimeSpan.FromMinutes(4),"我们先聊聊画笔吧。");
                f.WaitDecision=Json.Serialize(new {choice="quiet",response="other_topic",user_quote="聊聊画笔",mood=(string)null,keep_waiting=true});
                Check(await f.Opportunity()==null && f.LastInput.Contains("已打开手记") && f.LastInput.Contains("\"messages_since\":1") &&
                    f.Owner().LastWaitReview.Response=="聊了别的话" && f.Owner().AffectEvents.Count==retained,"Opening the notebook and changing topic supplies different evidence");
                f.Now=f.Now.AddMinutes(12); f.Online(57);
                f.Pair(TimeSpan.FromMinutes(3),"你问那个歪尖，我试好了。");
                f.WaitDecision=Json.Serialize(new {choice="continue",response="answered",user_quote="我试好了",keep_waiting=false,
                    mood=new {first="欣慰",strength="明显"},text="原来还真露出了一点。"});
                var answer=await f.Opportunity(); Check(answer!=null && f.Owner().LastWaitReview.Response=="聊了别的话",
                    "A proposed follow-up has not yet affected the journal");
                Check(f.Reader.MarkShown(answer) && f.Owner().LastWaitReview.Response=="接了上次的话" &&
                    f.Owner().LastWaitReview.Feeling=="欣慰" && f.Owner().AffectEvents.Count==retained+1,"A grounded response can settle the wait and send a letter together");
            }
            using(var f=new Fixture(Path.Combine(root,"waiting-concurrent"))) {
                f.Pair(TimeSpan.FromMinutes(4)); Check(f.Reader.MarkShown(await f.Opportunity()),"Set up a delivered letter");
                f.Now=f.Now.AddMinutes(14); f.Online(14);
                var wait=new TaskCompletionSource<string>(); f.Delayed=()=>wait.Task; var loading=f.Opportunity();
                f.Pair(TimeSpan.Zero,"我已经回来了。"); wait.SetResult("{\"choice\":\"quiet\",\"mood\":{\"first\":\"失落\",\"strength\":\"轻\"}}");
                Check(await loading==null && f.Outcome==LetterOutcome.Changed && f.Owner().LastWaitReview==null,
                    "A new user turn invalidates the waiting judgment in progress");
                f.Now=f.Now.AddMinutes(4); f.Delayed=null;
                f.WaitDecision="{\"choice\":\"quiet\",\"response\":\"answered\",\"user_quote\":\"我已经回来了\",\"keep_waiting\":true}";
                Check(await f.Opportunity()==null && f.Owner().LastWaitReview.Response=="接了上次的话","A fresh opportunity reads the new message");
                f.Online(35); f.Now=f.Now.AddMinutes(21); var user=f.Pet.ActivePersona.Id;
                wait=new TaskCompletionSource<string>(); f.Delayed=()=>wait.Task; loading=f.Opportunity();
                f.Pet.SelectPersona(f.Pet.SavePersona(null,"隔壁","不同的人设")); wait.SetResult("{\"choice\":\"quiet\",\"mood\":{\"first\":\"失落\",\"strength\":\"轻\"}}");
                Check(await loading==null && f.Owner().Waiting==null && f.Owner().AffectEvents==null,
                    "Switching persona cannot transfer a waiting feeling or a follow-up");
            }
            using(var f=new Fixture(Path.Combine(root,"shown-chat"))) {
                var when=DateTime.UtcNow; f.Now=when;
                string raw="{\"reply\":\"等你挑好。\\n你给我看看那张蓝纸？\",\"feeling\":null,"+
                    "\"self\":{\"first\":\"期待\",\"strength\":\"轻\",\"quote\":\"看看那张蓝纸\"}}";
                var note=CompanionService.TakeStructuredFeeling(ref raw,new ChatEntry{Role="user",Content="想挑两张纸。",SentAtUtc=when});
                f.Pair(TimeSpan.FromMinutes(3),"想挑两张纸。",raw,(q,a)=>{
                    ChatReplyBubbles.Store(a,raw.Split('\n')); a.OwnFeeling=note.Own;
                });
                var p=f.Owner(); var id=p.Turns.Last().DiaryMessageId;
                Check(f.Pet.ConfirmDiaryExposure(p.Id,id,new[]{-1,0}) && f.Owner().ChatWait==null,
                    "An unseen bubble cannot become her own spoken evidence");
                Check(f.Pet.ConfirmDiaryExposure(p.Id,id,null) && f.Owner().ChatWait.SourceId==id &&
                    !f.Pet.ConfirmDiaryExposure(p.Id,id,null) && f.Owner().AffectEvents.Count==1,"Actual display creates the ordinary-chat expectation once");
                f.Pair(TimeSpan.FromMinutes(2),"私人来源",raw,(q,a)=>{a.OwnFeeling=note.Own; a.ProfilePermissions=new[]{"favorites"};});
                var scoped=f.Owner().Turns.Last();
                f.Pet.ConfirmDiaryExposure(p.Id,scoped.DiaryMessageId,null);
                Check(f.Owner().ChatWait.SourceId==id && f.Owner().AffectEvents.Count==1,"Account-protected replies cannot become unscoped follow-ups");
            }
        }
        private static async Task WebsiteWait(string root)
        {
            using(var f=new Fixture(Path.Combine(root,"website-chat-wait"))) {
                const string who="https://www.zhihu.com/people/fixture";
                const string original="想听听你给这只画在头像上的水鸟取什么名字。";
                const string followup="我还惦记着那只水鸟的名字。";
                f.Now=DateTime.UtcNow;
                f.Pet.Zhihu.WebsiteRead=(d,o,u,p,a,t)=>Task.FromResult(new WebsitePage{Owner=who,Url=who});
                await f.Pet.Zhihu.SetWebsiteBrowsingAsync(true,CancellationToken.None);
                var grant=f.Pet.Zhihu.WebsitePermission;
                f.Pair(TimeSpan.FromMinutes(4),"头像上的画你喜欢吗？",original,(q,a)=>{
                    a.OwnFeeling=new OwnSpeechFeeling {first="期待",strength="轻",quote="水鸟取什么名字"};
                    a.ProfilePermissions=new[]{grant};
                });
                var owner=f.Owner(); var id=owner.Turns.Last().DiaryMessageId;
                Check(f.Pet.ConfirmDiaryExposure(owner.Id,id,null) && f.Owner().ChatWait.SourceId==id,"An authorized website-derived reply can carry its own expectation");
                f.Now=f.Now.AddMinutes(16); f.Online(16);
                f.WaitDecision=Json.Serialize(new {choice="continue",response="unknown",mood=new {first="好奇",strength="轻",reason="我还想知道那只水鸟的名字。"},text=followup});
                var next=await f.Opportunity();
                Check(next!=null && f.LastInput.Contains(original) && f.Reader.MarkShown(next),"A verified grant can ground a follow-up in actual words");
                owner=f.Owner(); var sent=owner.Letters.Last();
                Check(sent.WaitEvidenceIds.Contains(id) && sent.ReadAccess.Sources.Contains(grant) && owner.Memories.Find(n=>n.Id==sent.MemoryId).ReadAccess.Sources.Contains(grant) &&
                    owner.LastWaitReview.Reason.Contains("水鸟"),"Nested reason, source ID and both website grants survive delivery");
                f.Now=f.Now.AddMinutes(15); f.Online(31);
                var reloaded=new CompanionService("原来的人设",f.Dir);
                reloaded.Zhihu.WebsiteRead=f.Pet.Zhihu.WebsiteRead;
                Check(reloaded.WaitingAt(f.Now)==null && !reloaded.Transcript.Any(t=>t.Role=="letter" && t.Content==followup) &&
                    !(reloaded.MoodJournalFor(owner.Id,f.Now).Status??"").Contains("水鸟"),"Pending grant hides the source, follow-up and private mood wording on restart");
                await reloaded.Zhihu.VerifyWebsiteOwnerAsync(reloaded.Zhihu.Revision,CancellationToken.None);
                Check(reloaded.WaitingAt(f.Now).Context.Contains(followup) && reloaded.Transcript.Any(t=>t.Role=="letter" && t.Content==followup),
                    "Verifying the same owner restores the follow-up and waiting evidence");
                await reloaded.Zhihu.SetWebsiteBrowsingAsync(false,CancellationToken.None);
                Check(reloaded.WaitingAt(f.Now)==null && !reloaded.Transcript.Any(t=>t.Role=="letter" && t.Content==followup),"Explicit browser revocation withdraws derived evidence");
            }
            using(var f=new Fixture(Path.Combine(root,"forgotten-wait-source"))) {
                f.Now=DateTime.UtcNow;
                var note=new MemoryNode{Id="paper-note",Kind=MemoryKind.Shared,Source="日常聊天",Text="你给蓝纸起过一个秘密名字。",UpdatedUtc=f.Now};
                f.Edit(p=>p.Memories.Add(note));
                f.Pair(TimeSpan.FromMinutes(5),"纸找回来了。","那个名字我还记得，想听你再念一遍。",(q,a)=>{
                    a.MemoryIds=new List<string>{note.Id};
                    a.OwnFeeling=new OwnSpeechFeeling{first="期待",strength="轻",quote="想听你再念一遍"};
                });
                var owner=f.Owner();
                f.Pet.ConfirmDiaryExposure(owner.Id,owner.Turns.Last().DiaryMessageId,null);
                f.Now=f.Now.AddMinutes(15);f.Online(15);
                f.WaitDecision=Json.Serialize(new {choice="continue",text="我好像还能听到你念它的声调。"});
                Check(f.Reader.MarkShown(await f.Opportunity()),"Follow-up based on a remembered chat was delivered");
                f.Pet.DeleteMemory(owner.Id,note.Id);
                owner=f.Owner();var derived=owner.Letters.Last();
                Check(derived.DiaryForgotten && owner.LastWaitReview==null && owner.Memories.Find(n=>n.Id==derived.MemoryId).DiarySuperseded,
                    "Forgetting the underlying memory also retires the dependent wait review, letter and letter memory from replay");
            }
            using(var f=new Fixture(Path.Combine(root,"witnessed-hurt"))) {
                f.Pair(TimeSpan.FromMinutes(4)); Check(f.Reader.MarkShown(await f.Opportunity()),"Deliver an initial letter");
                f.Now=f.Now.AddMinutes(15); f.Online(15); f.Pair(TimeSpan.FromMinutes(4),"说好替你留的蓝纸，我已经扔了。");
                f.WaitDecision=Json.Serialize(new {choice="quiet",response="answered",user_quote="我已经扔了",rapport="hurt",keep_waiting=true});
                Check(await f.Opportunity()==null && DialogueBond.Score(f.Owner())==DialogueBond.Start-20,"A concrete exchange can change rapport while she stays quiet");
                f.Now=f.Now.AddMinutes(14); f.Online(29);
                Check(await f.Opportunity()==null && DialogueBond.Score(f.Owner())==DialogueBond.Start-20,"Reconsidering the same dialogue evidence cannot double-charge rapport");
            }
        }
        private static async Task SilentFeelings(string root)
        {
            const string waitForMe="晚点我再把试夹的结果给你。";
            var hurt=Json.Serialize(new {choice="quiet",response="unknown",keep_waiting=true,
                mood=new {first="失落",strength="轻"},rapport="hurt",basis="unanswered",reason="想听后续的那股劲有点退了。"});
            using(var f=new Fixture(Path.Combine(root,"silent-unanswered"))) {
                f.Pair(TimeSpan.FromMinutes(5),waitForMe);
                f.Decision=Json.Serialize(new {choice="continue",quote="试夹的结果",text="我也想知道蓝尖会露出来多少。"});
                Check(f.Reader.MarkShown(await f.Opportunity()),"Start with an actual letter");
                f.Now=f.Now.AddMinutes(15); f.Online(15);
                f.WaitDecision=hurt;
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.Declined && f.Calls==2 &&
                    f.LastInput.Contains("\"messages_since\":0") && f.LastInput.Contains("\"online_wait_minutes\":15"),"One waiting decision sees the unanswered, online interval");
                var p=f.Owner(); var score=DialogueBond.Score(p);
                Check(score<DialogueBond.Start && p.LastWaitReview.Feeling=="失落" && p.AffectEvents.Single().First=="失落" &&
                    f.Pet.Transcript.Count(t=>t.Role=="letter")==1 && f.Pet.GetMemoryNodes(p.Id).Count(n=>n.Kind==MemoryKind.Letter)==1,
                    "A real unanswered wait can affect her own mood and rapport without sending a second letter");
                var change=p.BondChanges.Single();
                Check(change.WaitingEvidence && change.AtUtc==f.Now && change.Quote.Contains("15 分钟"),
                    "The relationship journal dates an observed wait at assessment time and distinguishes it from the user's own words");
                Check(await f.Opportunity()==null && f.Calls==2 && DialogueBond.Score(f.Owner())==score,"An immediate retry has no effect");
                f.Now=f.Now.AddMinutes(15); f.Online(30);
                Check(await f.Opportunity()==null && f.Calls==3 && DialogueBond.Score(f.Owner())==score,"A later assessment of the same unanswered letter cannot charge the relationship twice");
            }
            using(var f=new Fixture(Path.Combine(root,"silent-replied"))) {
                f.Pair(TimeSpan.FromMinutes(4)); Check(f.Reader.MarkShown(await f.Opportunity()),"Start a wait before replying");
                f.Now=f.Now.AddHours(9);
                f.WaitDecision=hurt;
                Check(await f.Opportunity()==null && DialogueBond.Score(f.Owner())==DialogueBond.Start,
                    "Time spent offline does not supply a basis for relationship loss");
                f.Now=f.Now.AddMinutes(17); f.Online(17);
                f.Pair(TimeSpan.FromMinutes(4),"我刚试好，露了一小截。");
                Check(await f.Opportunity()==null && f.LastInput.Contains("\"messages_since\":1") &&
                    DialogueBond.Score(f.Owner())==DialogueBond.Start,"A real reply invalidates model claims of no reply");
            }
            using(var f=new Fixture(Path.Combine(root,"silent-closed-wait"))) {
                f.Pair(TimeSpan.FromMinutes(5)); Check(f.Reader.MarkShown(await f.Opportunity()),"Deliver a letter she can later let go");
                f.Now=f.Now.AddMinutes(15); f.Online(15);
                f.WaitDecision="{\"choice\":\"quiet\",\"keep_waiting\":false,\"mood\":null,\"rapport\":null}";
                Check(await f.Opportunity()==null && f.Owner().Waiting.Closed && f.Calls==2,"She explicitly lets the unanswered letter go");
                f.Now=f.Now.AddMinutes(15); f.Online(30);
                f.NewTopic="quiet"; f.QuietFeeling=hurt;
                Check(await f.Opportunity()==null && f.Calls==4 && f.QuietInput!=null,"A new opportunity still assesses independent silence");
                var reflection=Json.Deserialize<Dictionary<string,object>>(f.QuietInput);
                Check(reflection["online_wait_minutes"]==null && !f.QuietInput.Contains(Draft) &&
                    DialogueBond.Score(f.Owner())==DialogueBond.Start,"A closed wait supplies neither its text nor elapsed waiting time as grounds for another relationship change");
            }
            using(var f=new Fixture(Path.Combine(root,"silent-recent-bond-off"))) {
                var prefs=DesktopPreferences.Load(f.Dir); prefs.ModelBond=false; prefs.Save(f.Dir);
                f.Pair(TimeSpan.FromMinutes(4),"上次说要收好的书签，我已经扔掉了。");
                f.Decision="{\"choice\":\"quiet\"}";
                f.QuietFeeling=Json.Serialize(new {mood=new {first="失落",strength="轻"},rapport="hurt",user_quote="我已经扔掉了",reason="我原来还惦记着那枚书签。"});
                Check(await f.Opportunity()==null && f.QuietInput.Contains("我已经扔掉了") && f.Owner().AffectEvents.Single().First=="失落" &&
                    DialogueBond.Score(f.Owner())==DialogueBond.Start,"Turning off relationship judgments still allows a personal feeling at a quiet opportunity");
            }
            using(var f=new Fixture(Path.Combine(root,"silent-paused"))) {
                f.Edit(p=>p.PauseEmotionalContinuity=true);
                f.Pair(TimeSpan.FromMinutes(5)); f.Decision="{\"choice\":\"quiet\"}";
                Check(await f.Opportunity()==null && f.Calls==1 && f.QuietInput==null && f.Owner().AffectEvents==null &&
                    DialogueBond.Score(f.Owner())==DialogueBond.Start,"Paused emotional continuity makes no additional silence request or changes");
            }
            using(var f=new Fixture(Path.Combine(root,"silent-assessment-race"))) {
                f.Pair(TimeSpan.FromMinutes(4)); f.Decision="{\"choice\":\"quiet\"}";
                var pendingResult=new TaskCompletionSource<string>(); f.PendingQuietFeeling=()=>pendingResult.Task;
                var pending=f.Opportunity(); Check(f.QuietInput!=null,"The silence assessment is in flight");
                f.Pair(TimeSpan.Zero,"我回来了。");
                pendingResult.SetResult(hurt);
                Check(await pending==null && f.Owner().AffectEvents==null && DialogueBond.Score(f.Owner())==DialogueBond.Start &&
                    !f.Pet.Transcript.Any(t=>t.Role=="letter"),"A message arriving during her silent reflection invalidates the old evidence");
            }
            using(var f=new Fixture(Path.Combine(root,"silent-writer"))) {
                f.SelectTopic=input=>{
                    var data=(Dictionary<string,object>)Json.DeserializeObject(input);
                    var options=((System.Collections.IList)data["options"]).Cast<Dictionary<string,object>>();
                    return (string)options.Single(option=>Equals(option["kind"],"随想"))["id"];
                };
                f.DraftText="{\"text\":\"沉默\"}"; f.QuietFeeling="not json";
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.Declined && f.Calls==3 && f.QuietInput!=null &&
                    f.Owner().AffectEvents==null && DialogueBond.Score(f.Owner())==DialogueBond.Start && f.Pet.Transcript.Count==0,
                    "A writer can explicitly fall quiet; a malformed feeling response cannot invent a mood, a relationship change or a chat message");
            }
        }

        private static async Task Run(string root)
        {
            await WaitingCases(root);
            await WebsiteWait(root);
            await SilentFeelings(root);
            using (var f=new Fixture(Path.Combine(root,"old-archive"))) {
                var rows=Enumerable.Range(1,12).Select(i=>new ReadingEntry {Scope=f.Pet.Zhihu.ReadingScope+"."+f.Pet.ActivePersona.Id,
                    Title="纸张"+i,Url="https://www.zhihu.com/question/680/answer/"+(9500+i),Reason="想学折纸",Topic="折纸",
                    Summary="纸角折成山形。",Author="折纸手记",Reflection="当时喜欢第"+i+"条折痕。",ReflectionVersion=1,
                    ReadUtc=f.Now.AddDays(i-90),Remembered=false,WantsToShare=false}).ToList();
                string ledger=Path.Combine(f.Dir,"zhihu-reading.json");
                File.WriteAllText(ledger,Json.Serialize(new {Entries=rows}));
                Check(f.Reader.ArchivePage().Total==12,"Legacy archive import");
                File.WriteAllText(ledger,Json.Serialize(new {Entries=rows.Skip(6)}));
                f.Reader.SetEnabled(false);
                int step=0;
                f.ArchiveDecision=(sys,input)=>{
                    switch (++step) {
                        case 1: Check(input.Contains("\"total\":12") && !input.Contains("当时喜欢第1条折痕"),"Compact first page"); return "{\"choice\":\"archive_search\",\"page\":2,\"question\":\"question/680\"}";
                        case 2: Check(input.Contains("answer/9501"),"Last page contains the oldest entry"); return "{\"choice\":\"archive_open\",\"id\":\"answer/9501\"}";
                        case 3: Check(input.Contains("当时喜欢第1条折痕。"),"She can read her original reflection"); return "{\"choice\":\"archive_share\",\"id\":\"answer/9501\"}";
                        case 4: Check(!input.Contains("answer/9502") && input.Contains("当时喜欢第1条折痕。"),"Only the chosen post enters the writer"); return "{\"text\":\"还记得那道山形折痕。今天想给你看。\"}";
                        default: throw new Exception("Unexpected extra archive request");
                    }
                };
                var offer=await f.Reader.PrepareOpportunityAsync(LetterOpening.Either,false,null,CancellationToken.None,o=>f.Outcome=o);
                Check(offer!=null && offer.FromArchive && step==4 && f.Reader.MarkShown(offer) && !f.Reader.MarkShown(offer),
                    "An old, unstarred, previously unshared article can be delivered exactly once while new reading is paused.");
                Check(f.Reader.ArchiveEntry("answer/9501").SharedUtc==f.Now && f.Pet.Transcript.Last().Sources.Single().Url==rows[0].Url,
                    "Old article receipt preserves original link and actual delivery time.");
            }
            foreach(bool interrupt in new[]{false,true})
            using(var f=new Fixture(Path.Combine(root,interrupt ? "archive-interrupted-queue" : "archive-ready-queue"))) {
                var waiting=f.Reader.PrepareShare(true);
                Check(waiting!=null && waiting.Text==Article,"This archived entry really has a second ready draft in the short queue");
                var answers=new Queue<string>(new[]{"{\"choice\":\"archive_open\",\"id\":\"p/13456\"}",
                    "{\"choice\":\"archive_share\",\"id\":\"p/13456\"}","{\"text\":\"那个半拍，我今天还想给你听。\"}"});
                f.ArchiveDecision=(system,input)=>answers.Dequeue();
                var offer=await f.Opportunity();
                Check(offer!=null && offer.FromArchive,"The recent post can be selected through its long-term archive");
                FileStream locked=null;
                try {
                    if(interrupt) f.Pet.LetterDelivered+=delegate{locked=File.Open(Path.Combine(f.Dir,"zhihu-reading.json"),FileMode.Open,FileAccess.Read,FileShare.None);};
                    Check(f.Reader.MarkShown(offer),"A committed archive letter still displays during a temporary ledger write failure");
                } finally {if(locked!=null) locked.Dispose();}
                f.Now=f.Now.AddMinutes(46);
                Check(f.Reader.PrepareShare(true)==null && f.Reader.Recent().Single().LetterShown &&
                    f.Reader.ArchiveEntry("p/13456").SharedUtc==f.Now.AddMinutes(-46) && f.Pet.Transcript.Count(t=>t.Role=="letter")==1,
                    "After cooldown the short draft cannot consume another opportunity; its exact delivery date recovers from chat");
            }
            using(var f=new Fixture(Path.Combine(root,"cutoff"))) {
                f.Pair(TimeSpan.FromMinutes(20),Question,Answer);
                var available=f.Reader.PrepareShare(true);
                Check(available!=null && available.Text==Article,"There really is a competing, ready-to-send Zhihu article");
                var chosen=await f.Opportunity();
                Check(f.Calls==1 && f.LastInput.Contains(Question) && f.LastInput.Contains(Answer) &&
                    !f.LastInput.Contains("排练") && chosen.Text==Draft && chosen.Seed.Recent!=null,"The inclusive 20-minute boundary chooses actual recent chat before the ready draft");
                Check(f.Reader.MarkShown(chosen) && !f.Reader.MarkShown(chosen) && f.Pet.Transcript.Last().Content==Draft,"A real solitary letter is delivered once");
                var reloaded=new CompanionService("保留原档",f.Dir,f.Pet.Zhihu);
                Check(reloaded.Transcript.Last().Content==Draft && reloaded.GetMemoryNodes(f.Pet.ActivePersona.Id).Any(n=>n.Text==Draft),"Receipt and star survive restart");
            }
            using(var f=new Fixture(Path.Combine(root,"old"))) {
                f.Pair(TimeSpan.FromMinutes(20)+TimeSpan.FromMilliseconds(1));
                var post=await f.Opportunity();
                Check(f.Calls==1 && post.Text==Article && f.LastInput.Contains("letters_since_latest_exchange"),"20 minutes plus one millisecond goes to the regular sources");
            }
            using(var f=new Fixture(Path.Combine(root,"other"))) {
                f.Pair(TimeSpan.FromMinutes(5));
                f.Decision="{\"choice\":\"other\"}";
                var post=await f.Opportunity();
                Check(f.Calls==2 && post.Text==Article && f.Reader.MarkShown(post),"Only the model's explicit change of subject releases the ready article");
            }
            using(var f=new Fixture(Path.Combine(root,"quiet"))) {
                f.Pair(TimeSpan.FromMinutes(5));
                f.Decision="```json\n{\"choice\":\"quiet\"}\n```";
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.Declined && f.Calls==2 && f.QuietInput!=null &&
                    DialogueBond.Score(f.Owner())==DialogueBond.Start && f.Owner().AffectEvents==null,"The model can feel unchanged after choosing silence");
                Check(await f.Opportunity()==null && f.Calls==2 && f.Pet.Transcript.All(e=>e.Role!="letter"),"Do not rejudge an unchanged recent round or replace silence with a post");
                f.Now=f.Now.AddMinutes(10); f.Online(10);
                f.Decision=Json.Serialize(new {choice="continue",quote="剪歪的那个尖",text=Draft});
                Check(f.Reader.MarkShown(await f.Opportunity()) && f.Calls==3,"Earlier silence does not block the next independent opportunity while the chat is still recent");
            }
            using(var f=new Fixture(Path.Combine(root,"cancel"))) {
                f.Now=f.Now.AddTicks(47); // Production clocks are finer than JSON dates on disk.
                f.Pair(TimeSpan.FromMinutes(4));
                using(var cancellation=new CancellationTokenSource()) {
                    var waiting=new TaskCompletionSource<string>(); f.Delayed=()=>waiting.Task;
                    var pending=f.Opportunity(null,cancellation.Token);
                    cancellation.Cancel(); waiting.SetResult(f.Decision);
                    try { await pending; throw new Exception("Cancelled letter returned normally"); }
                    catch(OperationCanceledException) { }
                    f.Delayed=null;
                    Check(f.Reader.MarkShown(await f.Opportunity()) && f.Calls==2,"Cancelling a paused session releases the reservation for the resumed opportunity");
                }
                f.Now=f.Now.AddMinutes(10);
                Check((await f.Opportunity()).Text==Article && f.Calls==4,"The next opportunity assesses the delivered letter, then chooses another subject once");
            }
            using(var f=new Fixture(Path.Combine(root,"own-thought"))) {
                f.SelectTopic=input=>{
                    var data=Json.Deserialize<Dictionary<string,object>>(input);
                    var situation=(Dictionary<string,object>)data["situation"];
                    Check(Equals(situation["relationship"],"初识") && Convert.ToDecimal(situation["rapport"])==20m && situation["mood"]!=null,
                        "Initiative sees the same 20-point relationship and mood scale as the notebook");
                    var options=((System.Collections.IList)data["options"]).Cast<Dictionary<string,object>>();
                    return (string)options.Single(x=>Equals(x["kind"],"随想"))["id"];
                };
                var note=await f.Opportunity();
                Check(f.Calls==2 && note!=null && note.Seed.OwnThought && !f.LastInput.Contains("节拍") &&
                    f.Reader.MarkShown(note),"A model can start a personal thought instead of the available article, from a single-source writing prompt");
                var restarted=new CompanionService("恢复",f.Dir,f.Pet.Zhihu);
                Check(restarted.Transcript.Last().Content==f.DraftText,"The spontaneous letter survives restart");
            }
            using(var f=new Fixture(Path.Combine(root,"planner-quiet"))) {
                f.NewTopic="quiet";
                f.QuietFeeling=Json.Serialize(new {mood=new {first="好奇",strength="轻"},rapport="hurt",basis="unanswered",reason="今天忽然想看看纸张的纹路。"});
                Check(await f.Opportunity()==null && f.Calls==2 && f.Outcome==LetterOutcome.Declined && f.Owner().AffectEvents.Single().First=="好奇" &&
                    DialogueBond.Score(f.Owner())==DialogueBond.Start && !f.QuietInput.Contains(Article) && !f.QuietInput.Contains("节拍"),
                    "The planner can stay curious in silence; no phantom unanswered letter or account archive enters that review");
                f.Now=f.Now.AddMinutes(11); f.Online(11); f.NewTopic="s999";
                Check(await f.Opportunity()==null && f.Calls==3 && f.Outcome==LetterOutcome.UnusableDraft && f.Owner().AffectEvents.Count==1,
                    "Unknown selection never sends an unrelated post or triggers a feeling assessment");
            }
            using(var f=new Fixture(Path.Combine(root,"post-revision"))) {
                var pick=await f.Opportunity();
                f.Pair(TimeSpan.FromMinutes(6));
                var selected=pick.ChoiceStamp;
                var entry=pick.Entry;
                Check(!f.Reader.MarkShown(pick) && f.Pet.DeliverLetter(pick.Visit.Persona,pick.Visit.Source.Scope,entry.Post(),
                    pick.Text,ZhihuOfficialClient.PostKey(entry.Url),f.Now,access:ReadingAccess.From(entry),autonomousPost:true,
                    selectionStamp:selected)==LetterDelivery.Unavailable && !f.Pet.Transcript.Any(m=>m.Role=="letter"),
                    "A new conversation invalidates a selected post even at the final storage boundary");
            }
            using(var f=new Fixture(Path.Combine(root,"usage"))) {
                f.Reader.SetInitiativeEnabled(false);
                Check(await f.Opportunity()==null && f.Calls==0 && f.Reader.PrepareShare(true)==null,"Disabled initiative makes zero model calls and sends no cached posts");
                f.Reader.SetInitiativeEnabled(true);
                var waiting=new TaskCompletionSource<string>(); f.Delayed=()=>waiting.Task;
                var inFlight=f.Opportunity(); f.Reader.SetInitiativeEnabled(false); f.Reader.SetInitiativeEnabled(true);
                waiting.SetResult("{\"choice\":\"p0\"}");
                try { await inFlight; throw new Exception("A revoked opportunity returned normally"); } catch(OperationCanceledException) {}
                f.Delayed=null;
                var next=await f.Opportunity();
                Check(next!=null && next.Text==Article,"The cancelled reservation does not block a new opportunity after re-enabling");
                f.Reader.SetInitiativeEnabled(false); f.Reader.SetInitiativeEnabled(true);
                Check(!f.Reader.MarkShown(next),"A prepared letter cannot survive an off/on cycle");
            }
            using(var f=new Fixture(Path.Combine(root,"bad"))) {
                f.Pair(TimeSpan.FromMinutes(8)); f.Decision=Json.Serialize(new{choice="continue",quote="没有说过的证据",text=Draft});
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.UnusableDraft,"Invented supporting dialogue is not delivered");
            }
            using(var f=new Fixture(Path.Combine(root,"busy"))) {
                f.Pair(TimeSpan.FromSeconds(40));
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.RecentConversation && f.Calls==0,"An active exchange still defers the opportunity");
                f.Pair(TimeSpan.FromMinutes(4),"我想一个人静静。","好。");
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.QuietRequest && f.Calls==0,"A request for quiet still applies before any new topic");
            }
            using(var f=new Fixture(Path.Combine(root,"no-model"),false)) {
                f.Pair(TimeSpan.FromMinutes(4));
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.NoModel && f.Calls==0,"Without a configured model, don't guess whether to change the subject");
            }
            using(var f=new Fixture(Path.Combine(root,"privacy"))) {
                f.Pair(TimeSpan.FromMinutes(14),"绝不可发出的他人原话","他人内容", (q,a)=>q.ForwardedQuote=true);
                f.Pair(TimeSpan.FromMinutes(10),Question,"看得到的句子\n隐藏的第一段", (q,a)=>ChatReplyBubbles.Store(a,new[]{"看得到的句子","隐藏的第一段"}));
                f.Pair(TimeSpan.FromMinutes(4),"我把蓝纸拍了下来 https://example.org/p?token=private-token","刚才看到的标题\n隐藏的尾泡",(q,a)=>{
                    q.PictureId=Guid.NewGuid().ToString("N"); q.PreviousVisibleLengths=new[]{-1,0};
                    ChatReplyBubbles.Store(a,new[]{"刚才看到的标题","隐藏的尾泡"});
                    a.Sources=new List<ChatSource>{new ChatSource{Kind="web",Title="没展示的出处",Url="https://example.org/p"}};
                });
                var last=f.Pet.History.Last();
                var view=new ReplyExposure{Owner=f.Pet.ActivePersona.Id,SentAt=last.SentAtUtc.Value,FullText=last.Content,Lengths=new[]{-1,0}};
                var draft=await f.Opportunity(view);
                Check(draft!=null && f.LastInput.Contains("对方附了一张图片") && f.LastInput.Contains("刚才看到的标题") &&
                    !f.LastInput.Contains("private-token") && !f.LastInput.Contains("隐藏的") && !f.LastInput.Contains("没展示") &&
                    !f.LastInput.Contains("他人内容") && !f.LastInput.Contains("http"),"Visible prefixes and picture caption only, never raw URLs, forwarded words or unrevealed media");
            }
            using(var f=new Fixture(Path.Combine(root,"private-source"))) {
                f.Pair(TimeSpan.FromMinutes(4),"我的知乎收藏","私人摘录",(q,a)=>{a.ReadingScope=f.Pet.Zhihu.ReadingScope;a.ProfilePermissions=new[]{"favorites"};});
                Check((await f.Opportunity()).Text==Article && f.Calls==1 && !f.LastInput.Contains("私人摘录"),"Private profile topics cannot leak into unsolicited model calls");
            }
            using(var f=new Fixture(Path.Combine(root,"source-change"))) {
                f.Pair(TimeSpan.FromMinutes(4),Question,Answer,(q,a)=>{
                    a.ReadingScope=f.Pet.Zhihu.ReadingScope; a.ZhihuSearchQuery="书签";
                    SearchAttempt.Save(a,SearchAttempt.Site,"书签","found",1,null);
                    a.Sources=new List<ChatSource>{new ChatSource{Title="纸签的折角",Url="https://www.zhihu.com/question/17/answer/137"}};
                });
                var letter=await f.Opportunity();
                Check(f.LastInput.Contains("纸签的折角") && !f.LastInput.Contains("https:") && f.Reader.MarkShown(letter),"Public source titles can ground a letter");
                f.Pet.Zhihu.Disconnect();
                Check(!f.Reader.IsCurrent(letter) && f.Pet.Transcript.All(e=>e.Role!="letter") &&
                    !f.Pet.GetMemoryNodes(f.Pet.ActivePersona.Id).Any(n=>n.Text==Draft),"After disconnect, the scoped letter and its star disappear together");
            }
            using(var f=new Fixture(Path.Combine(root,"switch"))) {
                f.Pair(TimeSpan.FromMinutes(3));
                var waiting=new TaskCompletionSource<string>(); f.Delayed=()=>waiting.Task;
                var pending=f.Opportunity();
                string other=f.Pet.SavePersona(null,"另一位","喜欢晴天");
                f.Pet.SelectPersona(other);
                waiting.SetResult("{\"choice\":\"other\"}");
                Check(await pending==null && f.Outcome==LetterOutcome.Changed && f.Pet.Transcript.Count==0,"An in-flight decision cannot open a new topic in another persona");
            }
        }
        public static int Main()
        {
            var root=Path.Combine(Path.GetTempPath(),"pet-recent-letter-"+Guid.NewGuid().ToString("N"));
            try {
                Run(root).GetAwaiter().GetResult();
                Console.WriteLine("Recent letters passed: actual opportunity, competing article, 20-minute edge, silence, provenance, deduplication, persona and permissions.");
                return 0;
            } catch (Exception error) { Console.Error.WriteLine(error.GetType().Name+" "+error.Message+"\n"+error.StackTrace); return 1; }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
