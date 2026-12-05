using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class DiaryNotebookTests
    {
        private static void Check(bool ok,string why) { if (!ok) throw new Exception(why); }

        private static void CheckLibrary(string dir)
        {
            var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((url,key,ct)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var service=new CompanionService("纸上的蓝星",dir,account);
            account.ConnectAsync("notebook-test",CancellationToken.None).GetAwaiter().GetResult();
            account.SetProfileAccess("favorites",true);
            string who=service.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path);
            var owner=state.Character(who);
            var now=DateTime.UtcNow;
            for (int i=0;i<113;i++) owner.Memories.Add(new MemoryNode { Id="old"+i,Kind=MemoryKind.Interest,
                Topic="手作练习 "+i,Text="过去存下的内容 第"+i+"条",Source="旧手记的来源",LearnedWith="原来的模型",
                Pinned=i==1,UpdatedUtc=i==2 ? now.AddYears(-2) : now,Evidence=new[]{"第三种纸适合上色 "+i} });
            var privateNote=new MemoryNode { Id="post",Kind=MemoryKind.Reading,Text="收藏夹里那篇拆书笔记。",Source="本人的收藏夹",
                Url="https://www.zhihu.com/question/123/answer/987",Binding=account.ReadingScope,
                ReadAccess=new ReadingAccess { Sources=new[]{"favorites"} },Pinned=true,UpdatedUtc=now };
            owner.Memories.Add(privateNote);
            owner.Memories.Add(new MemoryNode {Id="retired",Kind=MemoryKind.Shared,Text="旧的写法",Source="手动更正前",
                UpdatedUtc=now,DiarySuperseded=true,Pinned=true});
            var archived=owner.Memories.Single(n=>n.Id=="old1");
            owner.Memories.Remove(archived);
            owner.NotebookArchive=new List<MemoryNode>{archived};
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
            var world=service.GetDiaryLibrary(who);
            var after=File.ReadAllBytes(path);
            var migrated=CompanionService.ReadState(path).Character(who);
            Check(world.Pages.Count==114 && !migrated.Memories.Concat(migrated.NotebookArchive).Any(n=>n.Pinned) &&
                migrated.NotebookArchive.Single().Id=="old1" && service.GetDiaryLibrary(who).Pages.Count==114 &&
                after.SequenceEqual(File.ReadAllBytes(path)),"One migration clears all pins even in the archive and superseded material. Reopening does not write again.");
            var ranked=CompanionService.RankDiaryPages(world,"第三种纸适合上色 64",30);
            Check(ranked.Any(p=>p.NotebookSource.Id=="old64"),"Saved excerpts are searchable.");
            var saved=world.Pages.Single(p=>p.NotebookSource.Id=="old1");
            Check(!saved.NotebookSource.Pinned && !saved.NotebookSource.NotebookScore.HasValue && saved.NotebookSource.LearnedWith=="原来的模型" &&
                saved.Text=="过去存下的内容 第1条" && saved.NotebookSource.Evidence.Single()=="第三种纸适合上色 1",
                "Authorship, original record and quote survive exactly; no score is fabricated.");
            Check(service.GetDiaryEvidence(who,saved.Id).Count==0 && service.GetDiaryWorld(who).Pages.Count==0 &&
                service.SearchDiaryWorld(who,"过去存下",5).Count==5,"Unscored notebook entries can be searched without fabricating original chat evidence.");
            var article=world.Pages.Single(p=>p.NotebookSource.Id=="post");
            Check(service.NotebookPostUrl(who,article)==privateNote.Url,"Original post is available.");
            account.SetProfileAccess("favorites",false);
            Check(service.GetDiaryLibrary(who).Pages.Count==113 && service.NotebookPostUrl(who,article)==null &&
                !service.ChangeNotebookNote(who,article,null,null),"Withdrawing a column removes its results, links and stale writes.");
            account.SetProfileAccess("favorites",true);
            var expired=world.Pages.Single(p=>p.NotebookSource.Id=="old2");
            Check(service.ChangeNotebookNote(who,saved,"留在原处",saved.Text) && !service.ChangeNotebookNote(who,saved,"旧标题","覆盖"),
                "Retitling rechecks the original and makes the other editor stale.");
            var restarted=new CompanionService("占位",dir,account);
            var again=restarted.GetDiaryLibrary(who);
            Check(again.Pages.Count==114 && again.Pages.Select(p=>p.Id).Distinct().Count()==114 &&
                restarted.GetMemoryNodes(who).Any(n=>n.Id=="old2"),"Old, as-yet-ungraded notes survive reopening and elapsed time.");
            Check(restarted.ChangeNotebookNote(who,expired,"一张旧纸","我记得是第二种纸。") &&
                !restarted.ChangeNotebookNote(who,expired,null,null),"An old page can be corrected; stale deletion is rejected.");
            var updated=restarted.GetDiaryLibrary(who).Pages.Single(p=>p.Id==expired.Id);
            Check(updated.Title=="一张旧纸" && updated.Text=="我记得是第二种纸。" && restarted.ChangeNotebookNote(who,updated,null,null),
                "User can delete this one archived record.");
            var other=restarted.SavePersona(null,"另一份日记","人设二");
            restarted.SelectPersona(other);
            Check(restarted.GetDiaryLibrary(who).Pages.Count==0 && restarted.GetDiaryLibrary(other).Pages.Count==0 &&
                restarted.NotebookPostUrl(who,article)==null,"A closed persona cannot be reached through a stale card.");
            restarted.SelectPersona(who);
            Check(restarted.GetDiaryLibrary(who).Pages.Count==113,"Unrelated notes survive edits, revocation and restart.");

            // A diary may already cite a record when it crosses the old active-memory limit.
            state=CompanionService.ReadState(path); owner=state.Character(who);
            var origin=owner.Memories.Single(n=>n.Id=="post");
            owner.Memories.Remove(origin); owner.NotebookArchive.Add(origin);
            owner.Turns.Add(new ChatEntry {Role="user",Content="我在整理这个收藏。",
                DiaryMessageId="u-before",MemoryIds=new List<string>{origin.Id},SentAtUtc=now});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="我记得那段讨论。",DiaryMessageId="a-before",DiaryShown=new[]{-1},SentAtUtc=now});
            var realPage=new DiaryPage {Id="d-before",Kind="experience",Title="当时的讨论",Text="我记得那次聊天。",Strength=78,State="待续",
                EvidenceIds=new List<string>{"u-before","a-before"},ContextAccess=new ChatEntry {MemoryIds=new List<string>{origin.Id}},
                RestrictedSourceIds=new List<string>{"u-before"}};
            owner.Diary=new StoredDiary(); owner.Diary.Pages.Add(realPage);
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
            Check(restarted.GetDiaryWorld(who).Pages.Count==1,"A diary retains its archived reference.");
            account.SetProfileAccess("favorites",false);
            Check(restarted.GetDiaryWorld(who).Pages.Count==0 && restarted.NotebookPostUrl(who,article)==null &&
                !restarted.GetDiaryLibrary(who).Pages.Any(p=>p.Id==article.Id),"Archived references protect both views.");
            account.SetProfileAccess("favorites",true);
            Check(restarted.EditDiaryPage(who,realPage.Id,"更正后的讨论","这篇来自收藏。") &&
                restarted.GetDiaryWorld(who).Pages.Single().Text=="这篇来自收藏。" &&
                !restarted.GetDiaryLibrary(who).Pages.Any(p=>p.Id==article.Id),"Correcting a diary also retires its archived old wording.");
            account.SetProfileAccess("favorites",false);
            Check(restarted.GetDiaryWorld(who).Pages.Count==0,"The replacement still follows the archived source's current permission.");
            account.SetProfileAccess("favorites",true);
            Check(restarted.ForgetDiaryPage(who,realPage.Id) && !restarted.GetDiaryLibrary(who).Pages.Any(p=>p.Id==article.Id || p.Id==realPage.Id),
                "Forgetting the final page does not make the superseded archived material reappear.");
        }

        [STAThread]
        internal static int Main()
        {
            var dir=Path.Combine(Path.GetTempPath(),"ZhihuPet-notebook-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { CheckLibrary(dir); Console.WriteLine("Notebook archive passed: 114 originals, unpinning, search, archived quotes, account permissions, editing, forgetting and restart."); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error.GetType().FullName+" "+error.Message); Console.Error.WriteLine(error.StackTrace); return 1; }
            finally { Directory.Delete(dir,true); }
        }
    }
}
