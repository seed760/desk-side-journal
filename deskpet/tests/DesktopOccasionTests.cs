using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class DesktopOccasionTests
    {
        private static readonly CancellationToken None = CancellationToken.None;
        private static readonly DateTime Tuesday = new DateTime(2026,12,1,6,53,0,DateTimeKind.Utc);
        private static void Check(bool value,string message)
        { if (!value) throw new Exception(message); }

        private sealed class Scene : IDisposable
        {
            internal readonly CompanionService Pet;
            internal readonly ZhihuReadingService Reader;
            internal readonly DesktopPreferences Prefs = new DesktopPreferences { MuteTimeLetters=true, MuteWeatherLetters=true, MuteAgendaLetters=true };
            internal readonly string Directory;
            internal DateTime Now = Tuesday;
            internal string Draft = "【这一处】\n我也想跟你翻翻这一页。";
            internal int Calls;
            internal string Input;
            internal Action BeforeReply;
            internal Func<string,string,string> Respond;
            internal Scene(string dir, ZhihuAccountService account=null)
            {
                Directory=dir; Prefs.Save(dir);
                Pet=new CompanionService("说话安静，熟悉纸笔。",dir,account);
                Pet.SaveProfile(null,"合成模型","http://127.0.0.1:58971/v1","synthetic","",true);
                Reader=new ZhihuReadingService(Pet,()=>Now,(profile,system,input,budget,cancel)=>{
                    Calls++; Input=system+input;
                    if (BeforeReply!=null) BeforeReply();
                    return Task.FromResult(Respond==null ? Draft : Respond(system,input));
                });
            }
            internal ReadingShare Offer()
            { return Reader.PrepareQuietLetterAsync(None,0).GetAwaiter().GetResult(); }
            internal void Save() { Prefs.Save(Directory); }
            public void Dispose() { Reader.Dispose(); }
        }

        private static void Agenda(string path)
        {
            using (var s=new Scene(path)) {
                s.Prefs.MuteAgendaLetters=false; s.Save();
                var agenda = new AgendaStore(path);
                var now = new DateTimeOffset(s.Now);
                var first=agenda.AddRange(new[]{new AgendaDraft {Title="午睡",Due=now.AddMinutes(7),Notes="乙组保密备注",Location="北楼五层"}},now).Single();
                var notice = File.ReadAllText(Path.Combine(path,"agenda.json"));
                var draft=s.Offer();
                Check(draft!=null && draft.Text.Contains("午睡") && draft.Text.Contains("今天 15:00") &&
                    s.Input.Contains("午睡") && s.Input.Contains("15:00") && s.Input.Contains("北楼五层") && s.Input.Contains("乙组保密备注"),
                    "The enabled agenda occasion gives the letter model the selected live task");
                Check(File.ReadAllText(Path.Combine(path,"agenda.json"))==notice,"Letters never acknowledge or change deadline reminders");
                agenda.Reschedule(first.Id,now.AddHours(1),now);
                Check(!s.Reader.MarkShown(draft) && s.Pet.Transcript.Count==0,"Rescheduled task invalidates pending letter");
                agenda.Add("交装订稿",now.AddHours(2),now);
                s.Now=s.Now.AddMinutes(11); draft=s.Offer();
                Check(draft!=null && s.Reader.MarkShown(draft),"New agenda can be delivered");
                Check(!s.Reader.MarkShown(draft) && s.Pet.Transcript.Any(t=>t.Content.Contains("交装订稿")),"One durable letter receipt");
                var reopened=new CompanionService("占位",path);
                string persona = reopened.ActivePersona.Id;
                Check(reopened.Transcript.Any(t=>t.Content.Contains("交装订稿")) &&
                    !reopened.GetMemoryNodes(persona).Any(n=>n.Text.Contains("交装订稿")),"Store private text only in local transcript, with a general letter star");
                bool scoped;
                var owner=CompanionService.ReadState(Path.Combine(path,"companion.json")).Character(persona);
                var context=reopened.Context(owner,"有事吗？",false,null,owner.Memories,out scoped);
                Check(!context.Any(m=>m["content"].Contains("交装订稿")),"No private local letter in future model context");
                s.Now=s.Now.AddMinutes(11); Check(s.Offer()==null,"No paid retry after declined/stale or delivered topic");
                agenda.Add("交剪纸",new DateTimeOffset(s.Now.AddHours(2)),new DateTimeOffset(s.Now));
                s.BeforeReply=()=>{s.Prefs.MuteAgendaLetters=true;s.Save();};
                Check(s.Offer()==null,"Source switch during model call cancels the material");
                var stateFile=Path.Combine(path,"companion.json");
                var state=CompanionService.ReadState(stateFile);
                state.Character(persona).Memories.Add(new MemoryNode {Id=Guid.NewGuid().ToString("N"),Kind=MemoryKind.Interest,
                    Text="我喜欢手工剪纸", Source="主人在聊天中提起", UpdatedUtc=s.Now});
                File.WriteAllText(stateFile,new JavaScriptSerializer().Serialize(state));
                s.Now=s.Now.AddMinutes(11); s.BeforeReply=null; s.Draft="折一下，应该就能剪出一对翅膀。";
                Check(s.Offer()!=null && s.Input.Contains("手工剪纸") && !s.Input.Contains("交装订稿") && !s.Input.Contains("乙组"),
                    "The next ordinary model-written letter never receives earlier local agenda text");
                s.Prefs.MuteAgendaLetters=false; s.Prefs.MuteWeatherLetters=false; s.Save();
                s.Now=s.Now.AddMinutes(11);
                agenda.Add("约好还书",new DateTimeOffset(s.Now.AddHours(2)),new DateTimeOffset(s.Now));
                WriteWeather(path,s.Now,"manual"); s.Draft="【这一处】";
                var firstGroup=s.Reader.PrepareQuietLetterAsync(None,.51).GetAwaiter().GetResult();
                Check(firstGroup!=null && firstGroup.Seed.Occasion.Kind=="agenda",
                    "A personal memory and past deliveries must still allow the first desktop category to be drawn");
                s.Now=s.Now.AddMinutes(11);
                agenda.Add("打包本子",new DateTimeOffset(s.Now.AddHours(2)),new DateTimeOffset(s.Now));
                var lastGroup=s.Reader.PrepareQuietLetterAsync(None,.99).GetAwaiter().GetResult();
                Check(lastGroup!=null && lastGroup.Seed.Occasion.Kind=="weather","Same personal-memory draw can reach the last source too");
            }
        }

        private static void WriteWeather(string dir,DateTime seen,string source,string city="纸鸢城",int code=61)
        {
            var reading=new WeatherReading { Place=new WeatherPlace {name=city,latitude=38.7,longitude=116.2,Source=source},
                SavedUtc=seen.ToString("O",CultureInfo.InvariantCulture),Observation=new WeatherResponse {timezone="Asia/Shanghai",
                    current=new WeatherNow { time=BeijingTime.FromUtc(seen).ToString("yyyy-MM-dd'T'HH:mm"),temperature_2m=11.5,weather_code=code}} };
            File.WriteAllText(Path.Combine(dir,"weather.json"),new JavaScriptSerializer().Serialize(reading));
        }

        private static void Weather(string path)
        {
            using (var s=new Scene(path)) {
                s.Prefs.MuteWeatherLetters=false; s.Save();
                WriteWeather(path,s.Now.AddHours(-3),null);
                Check(s.Offer()==null && s.Calls==0,"Stale weather and missing location trigger no API calls");
                WriteWeather(path,s.Now.AddMinutes(-8),null);
                Check(s.Offer()==null && s.Calls==0,"Unknown historical source is never treated as a manually selected city");
                WriteWeather(path,s.Now.AddMinutes(-8),"windows");
                var permission=new DevicePermissions(path); permission.Set(DeviceFeature.Location,false);
                Check(s.Offer()==null && s.Calls==0,"A revoked location cache cannot be reused");
                WriteWeather(path,s.Now.AddMinutes(-8),"manual"); // Explicit manual city works without GPS permission.
                var draft=s.Offer();
                Check(draft!=null && draft.Text.Contains("纸鸢城 14:45") && draft.Text.Contains("小雨") && draft.Text.Contains("11.5℃") &&
                    s.Input.Contains("天气大类是雨") && !s.Input.Contains("纸鸢城") && !s.Input.Contains("38.7") && !s.Input.Contains("116.2") && !s.Input.Contains("11.5"),"Weather uses actual buffered observations, keeping location on device");
                WriteWeather(path,s.Now.AddMinutes(-8),"manual","别处城");
                Check(!s.Reader.MarkShown(draft),"Selecting another city's reading invalidates the original draft");
                WriteWeather(path,s.Now.AddMinutes(-8),"manual");
                s.Now=s.Now.AddHours(3);
                Check(!s.Reader.MarkShown(draft),"Weather that becomes stale in flight cannot be delivered");
                s.Now=s.Now.AddDays(1); WriteWeather(path,s.Now,"windows"); permission.Set(DeviceFeature.Location,true);
                s.BeforeReply=()=>permission.Set(DeviceFeature.Location,false);
                Check(s.Offer()==null,"Revocation while a GPS-based letter is drafted prevents delivery");
                s.Now=new DateTime(2026,12,4,16,5,0,DateTimeKind.Utc);
                WriteWeather(path,s.Now.AddMinutes(-10),"manual"); s.BeforeReply=null;
                var afterMidnight=DesktopOccasion.FromDesk(s.Pet,s.Now).Single();
                var beforeMidnight=DesktopOccasion.FromDesk(s.Pet,s.Now.AddMinutes(-8)).Single();
                Check(afterMidnight.Fact.Contains("12月4日 23:55") && afterMidnight.Key==beforeMidnight.Key,
                    "Previous-day observation needs its Beijing date and midnight never renews its identity");
                WriteWeather(path,s.Now,"manual","晴城",0);
                var clear=DesktopOccasion.FromDesk(s.Pet,s.Now).Single();
                Check(clear.Render("【这一处】外面在飘雪呢。")==null && clear.Render("【这一处】我喜欢听雨声，窗外在飘雪。")==null &&
                    clear.Render("【这一处】我喜欢听雨声。")!=null,"Reject an invented weather observation while allowing a personal association");
            }
        }

        private static void Calendar(string path)
        {
            using (var s=new Scene(path)) {
                s.Prefs.MuteTimeLetters=false; s.Save();
                s.Now=new DateTime(2026,3,31,16,3,0,DateTimeKind.Utc); // Beijing April 1, 00:03.
                Check(s.Offer()==null && s.Calls==0,"Midnight never creates a sleep or wake-up prompt");
                s.Now=s.Now.AddHours(10);
                var share=s.Offer();
                Check(share!=null && share.Text.Contains("4月") && s.Input.Contains("月初") && s.Reader.MarkShown(share),"Uses newly turned month in Beijing and actual delivery");
                s.Now=s.Now.AddMinutes(49);
                Check(s.Offer()==null && s.Calls==1,"One clock occasion per Beijing day, independent of ticks and minutes");
                s.Now=new DateTime(2026,4,2,4,15,0,DateTimeKind.Utc);
                Check(DesktopOccasion.FromDesk(s.Pet,s.Now.AddMinutes(-15)).Single().Fact.Contains("正好十二点"),
                    "12:00 is noon exactly in Beijing");
                s.Respond=(system,input)=>system.Contains("【沉默后的感受】") ? "{\"mood\":null,\"rapport\":null}" : "沉默";
                Check(s.Offer()==null && s.Calls==3,"The persona can decline even a valid time opportunity and consider her feeling");
                s.Now=s.Now.AddMinutes(11); Check(s.Offer()==null && s.Calls==3,"No repeat charge after silence");
                var fact=DesktopOccasion.FromDesk(s.Pet,s.Now).Single();
                Check(fact.Render("现在肯定凌晨一点半。") == null && fact.Render("【这一处】\n你怎么还没睡？")==null &&
                    fact.Render("【这一处】【这一处】")==null,"Malformed markers and invented clocks/routines fail closed");
                var friday=DesktopOccasion.FromDesk(s.Pet,new DateTime(2026,4,3,9,0,0,DateTimeKind.Utc)).Single();
                Check(friday.Fact.Contains("星期五") && friday.Render("【这一处】周一啦。")==null &&
                    friday.Render("【这一处】礼拜天啦。")==null,"A free reaction cannot replace a verified weekday");
            }
        }

        private static async Task Profile(string path)
        {
            int calls=0;
            var api=new ZhihuOfficialClient((uri,key,ct)=>{
                calls++; string rows=uri.AbsolutePath.EndsWith("/contents") ?
                    "{\"Title\":\"自己订的蓝本子\",\"Summary\":\"正文里解释了线装方法\",\"ContentType\":\"article\",\"Url\":\"https://zhuanlan.zhihu.com/p/83941\"}" :
                    uri.AbsolutePath.EndsWith("/followees") ? "{\"Fullname\":\"示例画师\",\"Headline\":\"画画\",\"Url\":\"https://www.zhihu.com/people/fixture-artist\"}" : "";
                return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":["+rows+"]}}");
            });
            var acc=new ZhihuAccountService(path,api);
            await acc.ConnectAsync("synthetic-profile",None);
            acc.SetProfileAccess("article",true);
            await acc.ReadProfileSourceAsync("article",None);
            int alreadyRead=calls;
            using (var s=new Scene(path,acc)) {
                s.Now=DateTime.UtcNow;
                Check(s.Offer()==null && s.Calls==0,"A disabled autonomous reader does not use profile caches");
                s.Reader.SetEnabled(true);
                var share=s.Offer();
                Check(share!=null && share.Text.Contains("文章里有「自己订的蓝本子」") && !s.Input.Contains("蓝本子") && calls==alreadyRead,
                    "Authorized page material from a real profile lookup can start a letter without another web read");
                Check(s.Reader.MarkShown(share),"Profile letter delivered");
                var reloaded=new CompanionService("占位",path,acc);
                var entry=reloaded.Transcript.Single(t=>t.Sources!=null);
                Check(entry.Sources[0].Url=="https://zhuanlan.zhihu.com/p/83941" &&
                    reloaded.GetMemoryNodes(reloaded.ActivePersona.Id).Any(n=>n.Kind==MemoryKind.Letter && n.ReadAccess.Sources.Contains("article")),
                    "Source link and scoped memory survive restart");
                acc.SetProfileAccess("article",false);
                Check(!s.Reader.IsCurrent(share) && reloaded.Transcript.Count==0 &&
                    !reloaded.GetMemoryNodes(reloaded.ActivePersona.Id).Any(n=>n.Kind==MemoryKind.Letter),"Withdrawing a column hides letter and star");
                acc.SetProfileAccess("followees",true);
                await acc.ReadProfileSourceAsync("followees",None);
                s.Now=s.Now.AddMinutes(11);
                string selection=null;
                s.Respond=(system,input)=>{
                    if (!system.Contains("options")) return s.Draft;
                    selection=input;
                    var json=new JavaScriptSerializer();
                    var candidates=(System.Collections.IList)json.Deserialize<Dictionary<string,object>>(input)["options"];
                    var artistOption=candidates.Cast<Dictionary<string,object>>().Single(o=>((string)o["detail"]).Contains("示例画师"));
                    return json.Serialize(new{choice=artistOption["id"]});
                };
                LetterOutcome why;
                var opening=s.Reader.ChooseLetterOpening(out why);
                var artist=await s.Reader.PrepareOpportunityAsync(opening,true,null,None,outcome=>why=outcome);
                Check(selection!=null && !selection.Contains("蓝本子") && !selection.Contains("fixture-artist") && !selection.Contains("https:"),
                    "Model can select a currently authorized title; the withdrawn article and private URL do not cross into selection");
                Check(artist!=null && artist.Text.Contains("示例画师") && !s.Input.Contains("示例画师") && s.Reader.MarkShown(artist),
                    "An actually observed account can start a letter without treating the profile as a post");
                var later=new CompanionService("占位",path,acc);
                Check(later.Transcript.Single(t=>t.Sources!=null).Sources.Single().Url=="https://www.zhihu.com/people/fixture-artist" &&
                    later.GetMemoryNodes(later.ActivePersona.Id).Any(n=>n.ReadAccess!=null && n.ReadAccess.Sources.Contains("followees")),
                    "Non-post source and memory remain correctly scoped after a restart");
            }
        }

        [STAThread]
        public static void Main()
        {
            var dir=Path.Combine(Path.GetTempPath(),"ZhihuPet-occasions-"+Guid.NewGuid().ToString("N"));
            try {
                Agenda(Path.Combine(dir,"agenda")); Weather(Path.Combine(dir,"weather")); Calendar(Path.Combine(dir,"time"));
                Profile(Path.Combine(dir,"profile")).GetAwaiter().GetResult();
                Console.WriteLine("Desktop letter occasions passed: Beijing calendar, live agenda, fresh weather, authorized profile links, privacy, silence, revocation and restart.");
            } finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
