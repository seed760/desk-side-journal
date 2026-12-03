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
            internal Func<Task<string>> Delayed;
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
                var u=new ChatEntry{Role="user",Content=user,SentAtUtc=Now-age};
                var a=new ChatEntry{Role="assistant",Content=answer,SentAtUtc=Now-age};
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
        }
        private static async Task Run(string root)
        {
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
                Check(f.Calls==1 && post.Text==Article && f.LastInput.Contains("unanswered_letters"),"20 minutes plus one millisecond goes to the regular sources");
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
                Check(await f.Opportunity()==null && f.Outcome==LetterOutcome.Declined && f.Calls==1,"The model may leave this opportunity quiet");
                Check(await f.Opportunity()==null && f.Calls==1 && f.Pet.Transcript.All(e=>e.Role!="letter"),"Do not rejudge an unchanged recent round or replace silence with a post");
                f.Now=f.Now.AddMinutes(10);
                f.Decision=Json.Serialize(new {choice="continue",quote="剪歪的那个尖",text=Draft});
                Check(f.Reader.MarkShown(await f.Opportunity()) && f.Calls==2,"Earlier silence does not block the next independent opportunity while the chat is still recent");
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
                Check((await f.Opportunity()).Text==Article && f.Calls==3,"After a recent conversation letter is delivered, a fresh opportunity can change the subject exactly once");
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
                Check(await f.Opportunity()==null && f.Calls==1 && f.Outcome==LetterOutcome.Declined,"A ready post waits for the model to choose this opportunity");
                f.Now=f.Now.AddMinutes(11); f.NewTopic="s999";
                Check(await f.Opportunity()==null && f.Calls==2 && f.Outcome==LetterOutcome.UnusableDraft,"Unknown selection never sends an unrelated post");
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
