using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class ReadingArchiveTests
    {
        private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
        private static async Task Run(string dir)
        {
            new DesktopPreferences {AllowPublicBrowsing=false, AllowZhihuReading=true}.Save(dir);
            var json=new JavaScriptSerializer();
            var token=CancellationToken.None;
            var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t)=>
                Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var pet=new CompanionService("喜欢读手工笔记。",dir,account);
            pet.StopMemoryLearning();
            pet.SaveProfile(null,"本地","http://127.0.0.1:24681","read","",true);
            var owner=pet.ActivePersona.Id;
            var other=pet.SavePersona(null,"墨水","爱看水彩。"); pet.SelectPersona(owner);
            await account.ConnectAsync("fictional-access",token);
            account.SetAllProfileAccess(false); account.SetProfileAccess("favorites",true);
            var binding=account.ReadingScope;
            var day=new DateTime(2025,8,1,15,55,0,DateTimeKind.Utc);
            var rows=new List<ReadingEntry>();
            for(int i=0;i<192;i++) {
                string who=i<48 ? owner : i<96 ? other : "other-"+i/48;
                rows.Add(new ReadingEntry {Scope=binding+"."+who,Title="印章"+i,Author="小木",Topic="手工",Reason="随手翻翻 · 手工",
                    Url="https://www.zhihu.com/question/"+(i<2 ? 333 : 400+i)+"/answer/"+(1000+i),Summary="旧日读过的摘录"+i,
                    Reflection=i==47 ? null : "那天的想法"+i,ReadUtc=day.AddMinutes(i*10),ProfileSource=i==1 ? "favorites" : null,
                    ReflectionVersion=i==47 ? 0 : 1});
            }
            rows[46].Summary=null; rows[46].ReflectionVersion=0; rows[46].Reflection=null;
            File.WriteAllText(Path.Combine(dir,"zhihu-reading.json"),json.Serialize(new {Entries=rows}));
            string fresh="https://zhuanlan.zhihu.com/p/2222"; var now=day.AddMonths(2);
            int step=0;
            using(var reader=new ZhihuReadingService(pet,()=>now,(model,system,input,budget,cancel)=>{
                if(step++==0) return Task.FromResult("{\"archive\":{\"id\":\"answer/1001\"}}");
                if(step==2) {
                    Check(input.Contains("那天的想法1"),"A background reading decision can open a permitted private entry.");
                    return Task.FromResult("{\"pick\":\"post0\"}");
                }
                return Task.FromResult("{\"reflection\":\"我记下换纸时的手感。\",\"share\":false,\"remember\":false}");
            })) {
                reader.SetEnabled(true);
                reader.SetPageRecommendations(new[]{new ZhihuKnowledgeCard {Title="新纸",Text="换了一张素色纸。",Url=fresh}},account.Revision);
                var result=await reader.ReadAsync(token);
                Check(result.Entry!=null && result.Entry.Url==fresh && result.Entry.ArchivePermissions.Contains("favorites"),"49th record retains the sources consulted during selection");
                var last=reader.ArchivePage(page:9);
                Check(last.Total==49 && last.Entries.Single().Title=="印章0" && reader.ArchiveEntry("answer/1000").Reflection=="那天的想法0",
                    "Oldest unshared record survives the active 48 articles and 192 total.");
                Check(reader.ArchivePage(question:"question/333").Total==2 && reader.ArchivePage("小木 想法0").Total==1,"Same question, distinct answers; search includes author and thought");
                Check(reader.ArchivePage(from:new DateTime(2025,8,1),through:new DateTime(2025,8,1)).Total==1 &&
                    reader.ArchivePage(source:"favorites").Total==1 && reader.ArchiveEntry("answer/1047").Reflection==null,"Beijing day, source, excerpt-only legacy record");
                string titleOnly=json.Serialize(ZhihuReadingService.ArchiveDetail(reader.ArchiveEntry("answer/1046")));
                Check(titleOnly.Contains("仅标题") && titleOnly.Contains("\"excerpt\":null") && titleOnly.Contains("\"thought\":null"),"A legacy title cannot turn into an invented excerpt or thought");
                reader.SetEnabled(false); var old=reader.ArchiveEntry("answer/1000"); Check(old!=null && reader.SearchesToday==0,"Turning off new reading leaves local archive reachable");
                reader.MarkArchiveLetter(owner,binding,"answer/1000",now);
                Check(reader.ArchiveEntry("answer/1000").SharedUtc==now,"An actual delivery date is attached to the old record");
                account.SetProfileAccess("favorites",false);
                Check(reader.ArchivePage().Total==47 && reader.ArchiveEntry("answer/1001")==null && reader.ArchiveEntry("p/2222")==null,
                    "Revoking hides both the private original and the reading that used it");
                pet.SelectPersona(other); Check(reader.ArchivePage().Total==48 && reader.ArchiveEntry("answer/1000")==null,"Other persona has a separate directory");
                pet.SelectPersona(owner);
            }
            // Simulate the app closing after the chat saved a delivery but before the archive
            // stamp: answer/1000 has already been evicted from the 48-item working ledger.
            Check(pet.DeliverLetter(pet.GetReadingPersona(),binding,rows[0].Post(),"纸背上的那一笔。","answer/1000",
                now.AddMinutes(2),access:ReadingAccess.From(rows[0]))==LetterDelivery.Added,"A letter really committed while the archive writer was stopped");
            using(var reader=new ZhihuReadingService(pet)) {
                Check(reader.ArchivePage().Total==47 && reader.ArchiveEntry("answer/1000").SharedUtc==now.AddMinutes(2),
                    "Replaying the ledger is idempotent; the committed letter repairs its archive date even outside the hot list");
                reader.ClearArchive(owner,binding); Check(reader.ArchivePage().Total==0,"Clear affects only visible records");
                account.SetProfileAccess("favorites",true);
                Check(reader.ArchivePage().Total==2,"Hidden records survive scoped clearing");
                pet.SelectPersona(other); Check(reader.ArchivePage().Total==48,"Other persona survives clearing");
            }
            pet.SelectPersona(owner);
            using(var reader=new ZhihuReadingService(pet)) {
                Check(reader.ArchivePage().Total==2 && reader.ArchiveEntry("answer/1000")==null,"Cleared records stay gone after restarting both stores");
                await account.ConnectAsync("fictional-other-account",token);
                Check(reader.ArchivePage().Total==0,"A different binding cannot browse the old archive");
            }
            account.StopFavoritesSync();
        }
        public static int Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"reading-archive-"+Guid.NewGuid().ToString("N"));
            try { Run(dir).GetAwaiter().GetResult(); Console.WriteLine("Reading archive passed: 193 records, migration, pagination, full detail, same-question answers, offline browsing, sourced selection, isolation and manual clearing."); return 0; }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if(Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
