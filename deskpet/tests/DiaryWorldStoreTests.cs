using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class DiaryWorldStoreTests
    {
        private static void Check(bool ok,string message) { if (!ok) throw new InvalidOperationException(message); }
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer {MaxJsonLength=Int32.MaxValue};
        private static void Save(string path,CompanionState state) { File.WriteAllText(path,Json.Serialize(state)); }
        private static void Pair(StoredPersona owner,string user,string assistant,DateTime at,string identity=null)
        {
            owner.Turns.Add(new ChatEntry {Role="user",Content=user,SentAtUtc=at,DiaryMessageId=identity==null ? null : "u"+identity});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content=assistant,SentAtUtc=at.AddSeconds(2),DiaryMessageId=identity==null ? null : "a"+identity});
            owner.CompletedRounds++;
        }
        private static DiaryPage Draft(string id,string title,string text,int strength,params string[] origin)
        {
            return new DiaryPage {Id=id,Title=title,Text=text,Strength=strength,Kind="promise",State="待续",
                Reason="当时说好还会回来讲。",EvidenceIds=origin.ToList(),Aliases=new List<string>{"初雪","出国以后讲给我听","关于雪的约定"}};
        }
        private static void Lifecycle(string dir)
        {
            var service=new CompanionService("蓝纸",dir);
            string ownerId=service.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path);
            var owner=state.Character(ownerId);
            DateTime at=new DateTime(2025,1,8,9,0,0,DateTimeKind.Utc);
            Pair(owner,"雪的事我还记得。","你看过雪吗？",at);
            Pair(owner,"没有。明年去日本留学，到时候再说给你听。","那我等你的消息。",at.AddMinutes(1));
            Pair(owner,"暂时还没有出发。","还在准备。\n刚才把行李收好了。",at.AddDays(1));
            owner.Turns.Last().BubbleBreaks=new[]{5};
            Save(path,state);
            var batch=service.GetDiaryWork(ownerId,12);
            Check(batch.Sources.Count==5 && !batch.Sources.Any(e=>e.Text.Contains("行李")),"Unconfirmed current reply stays out.");
            var user=batch.Sources.First(e=>e.Text.StartsWith("没有"));
            var opening=batch.Sources.First(e=>e.Text=="你看过雪吗？");
            var one=Draft("p1","等冬天的消息","我想听听他第一次见到雪的样子。",37,opening.Id,user.Id);
            var two=Draft("p2","行前安排","他还在准备出发。",71,batch.Sources.Last().Id);
            var link=new DiaryLink{FromId="p1",ToId="p2",Kind="需要先发生",Reason="说好去日本后才讲那里的冬天。",
                EvidenceIds=new List<string>{user.Id,batch.Sources.Last().Id}};
            Check(service.ApplyDiaryWork(ownerId,batch,new[]{one,two},new[]{link}),"Both draft ids map atomically.");
            Check(!service.ApplyDiaryWork(ownerId,batch,new[]{one,two},new[]{link}),"A replay cannot add another diary.");
            var restart=new CompanionService("蓝纸",dir);
            var world=restart.GetDiaryWorld(ownerId);
            var snow=world.Pages.Single(p=>p.Title==one.Title);
            Check(world.Links.Single().FromId==snow.Id && world.Links.Single().EvidenceIds.Count==2,"Edge points to real stable pages and both sources.");
            var proof=restart.GetDiaryEvidence(ownerId,snow.Id);
            Check(proof.Any(e=>e.Role=="user" && e.Text==user.Text) && proof.Any(e=>e.Role=="assistant" && e.Text==opening.Text) &&
                proof.All(e=>!String.IsNullOrEmpty(e.AtUtc) && restart.Transcript.Any(t=>t.DiaryMessageId==e.Id)),"Both speakers' complete words reopen in the transcript.");
            Check(restart.SearchDiaryWorld(ownerId,"出国以后讲给我听",5).Any(p=>p.Id==snow.Id) && restart.GetDiaryWorld(ownerId).Pages.Single(p=>p.Id==snow.Id).Strength==37,"Searching a dark star does not brighten it.");
            Check(!restart.ReviseDiaryPage(ownerId,snow.Id,80,"只是我又翻到它了",user.Id),"Replaying an existing clue does not promote.");
            var pending=restart.GetDiaryReview(ownerId,3);
            Check(pending.Sources.Count==0 && !restart.ApplyDiaryWork(ownerId,pending,new[]{Draft(snow.Id,snow.Title,snow.Text,80,user.Id)},new DiaryLink[0]),"A review cannot promote on old evidence.");
            state=CompanionService.ReadState(path); owner=state.Character(ownerId);
            Pair(owner,"新长出的叶子是粉的。","你提过的那件事我也想起来了。",at.AddDays(2),"flower");
            owner.Turns.Last().DiaryPageIds=new List<string>{snow.Id};
            Save(path,state);
            Check(restart.ConfirmDiaryExposure(ownerId,"aflower",new[]{3}),"UI registers how much actually appeared.");
            Check(restart.GetDiaryWork(ownerId,20).Sources.Any(e=>e.Id=="aflower" && e.Text=="你提过"),"Only rendered characters enter the writer.");
            Check(restart.EditDiaryPage(ownerId,snow.Id,"更正后的约定","后来确认会去北海道。",world.Revision),"Owner correction.");
            Check(!restart.ApplyDiaryWork(ownerId,pending,new DiaryPage[0],new DiaryLink[0]) && !pending.Correctable &&
                pending.FailureReason.Contains("更新"),"Pending model loses to a human change, without asking it to redraft stale private material.");
            var corrected=restart.GetDiaryWorld(ownerId).Pages.Single(p=>p.Id==snow.Id);
            Check(corrected.Revisions.Count>0 && corrected.Text.Contains("北海道") && restart.GetDiaryEvidence(ownerId,snow.Id).All(e=>e.Text==corrected.Text),"Correction keeps an audit history but exposes only the new user-written source.");
            var fresh=restart.GetDiaryWork(ownerId,16);
            Check(!fresh.Sources.Any(e=>e.Text==user.Text || e.Id=="aflower") && fresh.Sources.Any(e=>e.Id=="uflower"),"Correction blocks its paraphrases while preserving unrelated later user words.");
            var other=restart.SavePersona(null,"另一本","绿纸");
            Check(restart.GetDiaryEvidence(other,snow.Id).Count==0,"Stable addresses cannot cross personas.");
            restart.SelectPersona(ownerId);
            string receipt=restart.SendAsync("忘记：更正后的约定",CancellationToken.None).GetAwaiter().GetResult();
            Check(receipt.Contains("日记") && !restart.SearchDiaryWorld(ownerId,"北海道",5).Any(p=>p.Id==snow.Id),"An explicit chat request forgets the real diary and its endpoints.");
            Check(restart.Transcript.Any(e=>e.Content==user.Text),"User still owns the original conversation.");
            restart.ClearHistory();
            Check(restart.GetDiaryWorld(ownerId).Pages.Count==0,"Clearing this book also clears its derived world.");
        }

        private static void ScopedBatch(string dir)
        {
            var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((url,key,token)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var service=new CompanionService("蓝纸",dir,account);
            account.ConnectAsync("diary-test-access",CancellationToken.None).GetAwaiter().GetResult();
            account.SetProfileAccess("favorites",true);
            string path=Path.Combine(dir,"companion.json"),who=service.ActivePersona.Id;
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            Pair(owner,"请看我的收藏。","收藏材料。",DateTime.UtcNow.AddHours(-1),"private");
            var answer=owner.Turns.Last(); answer.ReadingScope=account.ReadingScope; answer.ProfilePermissions=new[]{"favorites"};
            Pair(owner,"午饭吃了什么？","今天吃饭了。",DateTime.UtcNow,"public");
            Save(path,state);
            var work=service.GetDiaryWork(who,16);
            Check(work.Sources.Any(e=>e.Id=="aprivate"),"The writing batch actually saw the authorized favorites.");
            var page=Draft("p1","饭桌","今天的聊天让我想起一些事。",86,"upublic");
            Check(service.ApplyDiaryWork(who,work,new[]{page},new DiaryLink[0]),"Write based on an unscoped quote in a mixed batch.");
            string pageId=service.GetDiaryWorld(who).Pages.Single().Id;
            account.SetProfileAccess("favorites",false);
            Check(service.GetDiaryWorld(who).Pages.Count==0 && service.GetDiaryEvidence(who,pageId).Count==0 &&
                service.SearchDiaryWorld(who,"饭桌",5).Count==0,"Uncited private input also gates the resulting page and search.");
            account.SetProfileAccess("favorites",true);
            Check(service.GetDiaryWorld(who).Pages.Count==1,"Restoring the same account and permission restores the page.");
            // The user's independent question was portable. Only the account-bound answer needed a deferred decision.
            state=CompanionService.ReadState(path); owner=state.Character(who);
            var deferred=CompanionService.DeferredAtCompaction(owner,null,2,new[]{"uprivate"});
            Check(deferred.SequenceEqual(new[]{"aprivate"}),"Only the unexamined side of the compressed exchange is deferred");
            owner.Continuity=new ConversationContinuity {CoveredTurns=2,Topics=new List<ConversationTopic>(),LegacyAgreementEnd=0,
                DeferredAgreementSources=deferred};
            Save(path,state);
            var pending=service.GetLegacyAgreementBatch(who);
            Check(pending.Sources.Single().Id=="aprivate" && pending.Previous.Any(e=>e.Id=="uprivate"),
                "Deferred material sees the permitted counterpart without reviewing it twice");
            account.SetProfileAccess("favorites",false);
            Check(service.GetLegacyAgreementBatch(who).Sources.Count==0 &&
                !service.ApplyDiaryWork(who,pending,new DiaryPage[0],new DiaryLink[0]),"Revocation hides account sources and cancels the previous batch");
            account.SetProfileAccess("favorites",true);
            var restored=service.GetLegacyAgreementBatch(who);
            state=CompanionService.ReadState(path); state.Character(who).Turns[1].Content="更正后的回复"; Save(path,state);
            Check(!service.ApplyDiaryWork(who,restored,new DiaryPage[0],new DiaryLink[0]),
                "Editing the origin between reading and committing invalidates exactly that batch");
            var current=service.GetLegacyAgreementBatch(who);
            Check(current.Sources.Single().Text=="更正后的回复" && service.ApplyDiaryWork(who,current,new DiaryPage[0],new DiaryLink[0]) &&
                new CompanionService("蓝纸",dir,account).GetLegacyAgreementBatch(who).Sources.Count==0,
                "After reauthorization the corrected source is checked once and a restart remembers the outcome");
            state=CompanionService.ReadState(path); owner=state.Character(who); owner.Diary.LegacyAgreementSources.Clear();
            owner.Turns[1].DiarySuperseded=true; Save(path,state);
            Check(service.GetLegacyAgreementBatch(who).Sources.Count==0,"A withdrawn message cannot return from the deferred queue");
        }

        private static void CorrectPageNumbers(string dir)
        {
            var service=new CompanionService("蓝纸",dir); string who=service.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var s=CompanionService.ReadState(path); var owner=s.Character(who);
            Pair(owner,"书签夹在第37页，等我读完告诉你。","我刚才以为你说的是73页。",DateTime.UtcNow.AddDays(-3),"old");
            owner.Turns.Last().DiaryShown=new[]{-1};
            Save(path,s);
            var batch=service.GetDiaryWork(who,10);
            var record=Draft("p1","那枚蓝书签","他说的是第37页，我刚才把它听成了73。",80,"uold","aold");
            record.Traits=new List<string>{"experience","promise","plan","interest"};
            Check(!service.ApplyDiaryWork(who,batch,new[]{record},new DiaryLink[0]) && batch.Correctable && batch.FailureReason.Contains("traits"),
                "Four unique traits are rejected together without consuming evidence.");
            record.Traits=new List<string>{"experience","promise","pending"};
            Check(!service.ApplyDiaryWork(who,batch,new[]{record},new DiaryLink[0]) && batch.Correctable,"A status cannot become a trait.");
            record.Traits=new List<string>{"experience","promise","plan"};
            Check(service.ApplyDiaryWork(who,batch,new[]{record},new DiaryLink[0]),"First entry records both perspectives.");
            string id=service.GetDiaryWorld(who).Pages.Single().Id;
            s=CompanionService.ReadState(path); owner=s.Character(who);
            Pair(owner,"刚确认，现在夹在第41页了。还没读完。","那我等你读完。",DateTime.UtcNow,"new");
            owner.Turns.Last().DiaryShown=new[]{-1}; Save(path,s);
            batch=service.GetDiaryWork(who,10);
            var forged=Draft(id,record.Title,"已经读完了。",81,"fabricated-confirmation");
            Check(!service.ApplyDiaryWork(who,batch,new[]{forged},new DiaryLink[0]) && batch.Correctable &&
                batch.FailureReason.Contains("原话编号") && !batch.FailureReason.Contains("fabricated"),
                "Imaginary completion evidence does not alter a promise; expose a redraftable reason without the invalid private input.");
            var update=Draft(id,record.Title,"那枚书签从37页移到了41页。73是我上次听错的数。还在等他读完。",81,"unew","anew");
            Check(service.ApplyDiaryWork(who,batch,new[]{update},new DiaryLink[0]) && batch.FailureReason==null && !batch.Correctable,
                "Verified later words update the same event and clear any previous rejection.");
            var result=service.GetDiaryWorld(who).Pages.Single();
            var proof=service.GetDiaryEvidence(who,id);
            Check(result.Revisions.Single().Traits.SequenceEqual(record.Traits) && result.Revisions.Single().Text==record.Text && result.State=="待续" && proof.Count==4 &&
                proof.Single(e=>e.Text.Contains("37")).Role=="user" && proof.Single(e=>e.Text.Contains("73")).Role=="assistant" &&
                proof.Single(e=>e.Text.Contains("41")).Role=="user","37 / 41 came from the owner, 73 belongs only to the character, completion stays open.");
        }

        private static void ReviewEvidence(string dir)
        {
            var pet=new CompanionService("蓝纸",dir);
            string who=pet.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path); var owner=state.Character(who);
            var at=DateTime.UtcNow.AddDays(-4);
            Pair(owner,"车票的事我记得。","好。",at,"first");
            Pair(owner,"车票在哪里？","背包里。",at.AddDays(1),"early");
            Pair(owner,"已经把车票放好了。","行。",at.AddDays(2),"last");
            Pair(owner,"车票找到了，夹进日记里了。","我也想记住。",at.AddDays(3),"late");
            owner.Turns.Last().DiaryShown=new[]{-1};
            owner.Diary=new StoredDiary();
            var page=Draft("ticket","车票","那张旧车票",43,"ufirst","ulast");
            owner.Diary.Pages.Add(page); Save(path,state);
            var work=pet.GetDiaryReview(who,3);
            Check(work.Previous.Any(e=>e.Id=="uearly") && work.ReviewClues[page.Id].SequenceEqual(new[]{"ulate"}),
                "An older matching line is available as context; only an independent clue later than the last source can raise strength.");
            var change=Draft(page.Id,page.Title,page.Text,58,"uearly");
            Check(!pet.ApplyDiaryWork(who,work,new[]{change},new DiaryLink[0]) && work.FailureReason.Contains("43"),
                "A review cannot gain strength on a once-uncited line older than the last recorded change.");
            change.EvidenceIds=new List<string>{"ulate"};
            Check(pet.ApplyDiaryWork(who,work,new[]{change},new DiaryLink[0]) && pet.GetDiaryWorld(who).Pages.Single().Strength==58,
                "The same reviewed page can gain strength from a verified later independent clue.");
            state=CompanionService.ReadState(path); owner=state.Character(who);
            owner.Diary.Pages.Add(Draft("z-window","玻璃花窗","窗边的光",31,"ufirst"));
            Save(path,state);
            work=pet.GetDiaryReview(who,1);
            Check(work.Pages.Single().Id=="ticket" && pet.SearchDiaryForWork(who,work,"玻璃花窗",1).Single().Id=="z-window",
                "The model can look up a different page while reviewing its scheduled page.");
            Check(pet.ApplyDiaryWork(who,work,new DiaryPage[0],new DiaryLink[0]) &&
                !pet.GetDiaryWorld(who).Visits.Any(v=>v.PageId=="z-window" && v.Kind=="复核") &&
                pet.GetDiaryReview(who,1).Pages.Single().Id=="z-window","A lookup alone does not consume the other page's review or later clue.");
        }

        private static void RecallOneLinkedPage()
        {
            var world=new DiaryWorldSnapshot();
            world.Pages.AddRange(new[] {
                new DiaryPage {Id="bag",Title="赴日行李",Text="临走装好一条蓝围巾。",Strength=82},
                new DiaryPage {Id="snow",Title="初雪",Text="山城落白，颈间温热。",Strength=35},
                new DiaryPage {Id="book",Title="周末书单",Text="选定两册诗集。",Strength=46},
                new DiaryPage {Id="garden",Title="窗台水仙",Text="圆盆冒出嫩芽。",Strength=57},
                new DiaryPage {Id="kitchen",Title="烤箱温度",Text="下回换个烤盘。",Strength=68},
                new DiaryPage {Id="park",Title="公园长椅",Text="傍晚听见鸟鸣。",Strength=79}
            });
            var originalStrengths=world.Pages.Select(p=>p.Strength).ToArray();
            const string query="赴日行李";
            var unlinked=CompanionService.RankDiaryPages(world,query,5);
            Check(unlinked.Select(p=>p.Id).SequenceEqual(new[]{"bag"}),"Without a link only the luggage page matches.");
            world.Links.Add(new DiaryLink {FromId="bag",ToId="snow",Kind="同一件物品",Reason="下雪时戴的是出发那天装好的围巾。"});
            var linked=CompanionService.RankDiaryPages(world,query,5);
            Check(linked.Select(p=>p.Id).SequenceEqual(new[]{"bag","snow"}),"A single link brings first snow into second place for the same query.");
            Check(world.Pages.Select(p=>p.Strength).SequenceEqual(originalStrengths),"Search keeps the original strength of every page.");
        }

        private static void YearOfStars(string dir)
        {
            var service=new CompanionService("人设",dir);
            string id=service.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path);
            var owner=state.Character(id);
            owner.Diary=new StoredDiary();
            var at=new DateTime(2025,1,8,9,0,0,DateTimeKind.Utc);
            Pair(owner,"我还没看过雪，明年去日本留学，到时候讲给你听。","那我等你的消息。",at,"promise");
            owner.Diary.Pages.Add(Draft("snow","冬天再回信","我想听他在日本头一次遇到雪的样子。",22,"upromise","apromise"));
            for (int i=0;i<10000;i++) {
                string key=i.ToString();
                string topic=i==0 ? "明年一起去滑雪" : i<220 ? "公园雪景照片"+i : "午饭记录"+i;
                Pair(owner,"今天谈的是"+topic+"。","我记下了"+topic+"。",at.AddMinutes(i+1),key);
                owner.Diary.Pages.Add(new DiaryPage {Id="p"+key,Title=topic,Text="这一页记下"+topic,Kind="experience",
                    Strength=90,State=i==0 ? "待续" : "",EvidenceIds=new List<string>{"u"+key},Aliases=new List<string>{i==0 ? "滑雪的约定" : topic}});
            }
            owner.Turns.Last().DiaryShown=new[]{-1};
            Save(path,state);
            var timer=Stopwatch.StartNew();
            var direct=service.SearchDiaryWorld(id,"还记得那个关于雪的约定吗",5);
            var paraphrase=service.SearchDiaryWorld(id,"出国以后讲给我听",5);
            var indirect=service.SearchDiaryWorld(id,"你当时说等到了那边，把头一回看到的景色讲给我。后来有下文了吗？",5);
            timer.Stop();
            Check(direct.Any(p=>p.Id=="snow") && paraphrase.Any(p=>p.Id=="snow") && indirect.Any(p=>p.Id=="snow"),
                "A dated low-strength promise ranks in the top five for the original, an alias and an unseen paraphrase.");
            var proof=service.GetDiaryEvidence(id,"snow");
            Check(proof.Count==2 && proof[0].Role=="user" && proof[1].Role=="assistant" &&
                proof[0].Text.Contains("明年") && direct.First(p=>p.Id=="snow").State=="待续","Passage of a year did not fulfill the promise.");
            Console.WriteLine("Synthetic diary: 10001 stars, 220 snow distractors, ranks {0}/{1}/{2}, {3} ms for three on-disk searches, {4} bytes, local search uses zero model tokens.",
                direct.FindIndex(p=>p.Id=="snow")+1,paraphrase.FindIndex(p=>p.Id=="snow")+1,indirect.FindIndex(p=>p.Id=="snow")+1,timer.ElapsedMilliseconds,new FileInfo(path).Length);
        }
        public static void Main()
        {
            RecallOneLinkedPage();
            string root=Path.Combine(Path.GetTempPath(),"diary-store-"+Guid.NewGuid().ToString("N"));
            try { Lifecycle(Path.Combine(root,"lifecycle")); ScopedBatch(Path.Combine(root,"scoped")); CorrectPageNumbers(Path.Combine(root,"numbers")); ReviewEvidence(Path.Combine(root,"review-evidence")); YearOfStars(Path.Combine(root,"year")); }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
            Console.WriteLine("Diary world storage tests passed.");
        }
    }
}
