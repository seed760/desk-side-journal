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
    internal static class NotebookGradingTests
    {
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        private const string Persona="我喜欢听雨，每页都用自己的话写。";
        private static void Check(bool ok,string text) { if (!ok) throw new Exception(text); }

        private sealed class Endpoint : HttpMessageHandler
        {
            internal Func<List<Dictionary<string,object>>,string> Reply;
            internal int Calls;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
            {
                Calls++;
                var body=Json.Deserialize<Dictionary<string,object>>(await req.Content.ReadAsStringAsync());
                Check(Json.Serialize(body["response_format"]).Contains("json_object") && (string)body["reasoning_effort"]=="max" &&
                    (int)body["max_tokens"]>=6144+16384,"Official grading uses JSON output with room for the chosen reasoning level.");
                var messages=Json.Deserialize<List<Dictionary<string,string>>>(Json.Serialize(body["messages"]));
                Check(messages.Count==2 && messages[0]["content"].Contains(Persona) && messages[0]["content"].Contains("没有各档名额"),
                    "The real persona and scoring directions must accompany each batch.");
                var payload=Json.Deserialize<Dictionary<string,object>>(messages[1]["content"]);
                var notes=Json.Deserialize<List<Dictionary<string,object>>>(Json.Serialize(payload["notes"]));
                Check(notes.Count>=1 && notes.Count<=8 && notes.All(n=>n.Keys.All(k=>new[]{"id","kind","source","title","text","excerpts","updated_beijing"}.Contains(k))),
                    "The model grades the notes blind to their old pins and automatic strength.");
                Check(!notes.Any(n=>(string)n["text"]=="已替代") && notes.All(n=>(string)n["text"]=="收藏材料")==
                    notes.Any(n=>(string)n["text"]=="收藏材料"),"Withdrawable columns have their own request.");
                string result=Reply(notes);
                if (result==null) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(
                    Json.Serialize(new {choices=new[]{new {message=new {content=result}}}}),Encoding.UTF8,"application/json")};
            }
        }

        private static string Grades(IEnumerable<Dictionary<string,object>> notes)
        {
            return Json.Serialize(new {grades=notes.Select(n=>new {id=n["id"],
                strength=(string)n["text"]=="收藏材料" ? 82 : (string)n["text"]=="旧读后感" ? 0 : 64,
                reason="我会这样记得"+n["text"]+"。"}).ToArray()});
        }

        private static MemoryNode Note(string key,string text)
        {
            return new MemoryNode {Id=key,Text=text,Kind=MemoryKind.Shared,Source="合成旧手记",
                UpdatedUtc=new DateTime(2025,4,9,6,55,0,DateTimeKind.Utc),Evidence=new[]{"虚构的旧摘录"}};
        }

        private static async Task Verify(string dir,Endpoint http)
        {
            var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((url,key,ct)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var pet=new CompanionService(Persona,dir,account);
            await account.ConnectAsync("notebook-grade-fixture",CancellationToken.None);
            account.SetProfileAccess("favorites",true);
            var profile=pet.ActiveProfile;
            pet.SaveProfileWithThinking(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"synthetic-test-secret",true,"max");
            string who=pet.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path);
            var owner=state.Character(who);
            var old=Note("f1","旧读后感"); old.Pinned=true;
            var fav=Note("p","收藏材料"); fav.Pinned=true; fav.Binding=account.ReadingScope;
            fav.Kind=MemoryKind.Reading; fav.ReadAccess=new ReadingAccess {Sources=new[]{"favorites"}};
            fav.Url="https://www.zhihu.com/question/123/answer/456";
            var hidden=Note("retired","已替代"); hidden.DiarySuperseded=true;
            owner.Memories.AddRange(new[]{old,Note("f2","普通笔记"),fav,hidden});
            owner.NotebookArchive=new List<MemoryNode>{Note("archived","柜里的笔记")};
            File.WriteAllText(path,Json.Serialize(state));
            http.Reply=notes=>http.Calls==1 ? Grades(notes.Take(1)) : null;
            bool invalid=false;
            try {await pet.RegradeNotebookAsync(CancellationToken.None);} catch (InvalidOperationException) {invalid=true;}
            var pages=pet.GetDiaryLibrary(who).Pages;
            var first=pages.Single(p=>p.Id=="note:f1");
            Check(invalid && http.Calls==2 && pages.Count==4 && pages.Count(p=>p.NotebookSource.NotebookScore.HasValue)==1 &&
                first.Strength==0 && first.Reason.Contains("旧读后感") && !first.NotebookSource.Pinned &&
                first.NotebookSource.UpdatedUtc==old.UpdatedUtc && first.NotebookSource.Evidence.SequenceEqual(old.Evidence),
                "A valid zero is distinct from pending. Partially completed answers survive a failed later call, without changing the original.");
            pet=new CompanionService(Persona,dir,account);
            bool split=false;
            http.Reply=notes=>{
                Check(notes.All(n=>(string)n["text"]!="旧读后感"),"Completed rows do not re-enter the queue on restart.");
                if (notes.Count==2 && !split) { split=true; return "{\"grades\":["; }
                if (notes.Any(n=>(string)n["text"]=="收藏材料")) account.SetProfileAccess("favorites",false);
                return Grades(notes);
            };
            bool revoked=false;
            try {await pet.RegradeNotebookAsync(CancellationToken.None);} catch (OperationCanceledException) {revoked=true;}
            var saved=CompanionService.ReadState(path).Character(who);
            Check(split && revoked && !saved.Memories.Single(n=>n.Id=="p").NotebookScore.HasValue && pet.GetDiaryLibrary(who).Pages.Count==3,
                "Withdrawing consent during a request discards its result.");
            await pet.RegradeNotebookAsync(CancellationToken.None);
            Check(pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id=="note:archived").Strength==64,"A remaining archived note is graded.");
            int before=http.Calls;
            Check(await pet.RegradeNotebookAsync(CancellationToken.None)==0 && http.Calls==before,
                "Inaccessible work never triggers a request.");
            account.SetProfileAccess("favorites",true);
            http.Reply=notes=>Grades(notes);
            var runs=await Task.WhenAll(pet.RegradeNotebookAsync(CancellationToken.None),pet.RegradeNotebookAsync(CancellationToken.None));
            Check(runs.Sum()==1 && http.Calls==before+1 && pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id=="note:p").Strength==82,
                "On reauthorization the model can assign a post more than 70; concurrent runs do not repeat it.");

            var card=pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id=="note:f2");
            Check(pet.ChangeNotebookNote(who,card,card.Title,"改后的原文"),"An edited note must be regraded.");
            http.Reply=notes=>{
                var live=pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id==card.Id);
                Check(pet.ChangeNotebookNote(who,live,live.Title,"又改了一次"),"Concurrent correction succeeds.");
                return Grades(notes);
            };
            bool stale=false;
            try {await pet.RegradeNotebookAsync(CancellationToken.None);} catch (OperationCanceledException) {stale=true;}
            var updated=pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id==card.Id);
            Check(stale && updated.Text=="又改了一次" && !updated.NotebookSource.NotebookScore.HasValue && updated.Reason==null,
                "An in-flight judgment never attaches to an edited note.");
            var other=pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id=="note:archived");
            pet.ChangeNotebookNote(who,other,other.Title,"另外一条能成功的笔记");
            before=http.Calls;
            http.Reply=notes=>notes.Any(n=>(string)n["text"]=="又改了一次") ?
                "{\"grades\":[{\"id\":\"n1\",\"strength\":60.7,\"reason\":\"私人原文不会回显\"}]}" : Grades(notes);
            bool bounded=false;
            try { await pet.RegradeNotebookAsync(CancellationToken.None); } catch (InvalidDataException e) {
                bounded=!e.Message.Contains("私人原文") && e.Message.Contains("1 条");
            }
            Check(bounded && http.Calls-before==3 && pet.GetDiaryLibrary(who).Pages.Single(p=>p.Id==other.Id).Strength==64,
                "Repeatedly invalid single rows are deferred; remaining notes still get graded and errors stay private.");
        }

        internal static int Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"ZhihuPet-grading-"+Guid.NewGuid().ToString("N"));
            var client=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
            var previous=client.GetValue(null);
            try {
                using (var endpoint=new Endpoint()) using (var http=new HttpClient(endpoint)) {
                    client.SetValue(null,http); Verify(dir,endpoint).GetAwaiter().GetResult();
                }
                Console.WriteLine("Notebook grading passed: persona, blind scores, partial answers, restart, permissions, archive and concurrent correction.");
                return 0;
            } catch (Exception e) {Console.Error.WriteLine(e); return 1;}
            finally {client.SetValue(null,previous); if (Directory.Exists(dir)) Directory.Delete(dir,true);}
        }
    }
}
