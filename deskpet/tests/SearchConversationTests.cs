using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class SearchConversationTests
    {
        private const string First="现在你应该能使用知乎搜索和全网搜索了吧 告诉我久留美是谁";
        private const string Status="能调用搜索吗 还是单纯没有返回值";
        private const string Retry="所以你是能调用知乎搜索和全网搜索 但是没有返回值对吗 你发起调用试试 测试一下 如实告诉我就好";
        private const SearchDestination Both=SearchDestination.Site|SearchDestination.Web;

        private static void Check(bool condition,string why) { if (!condition) throw new Exception(why); }
        public static int Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"search-conversation-"+Guid.NewGuid().ToString("N"));
            try { Parsing(); Chat(dir); Console.WriteLine("Mixed search passed: real routes and counts, truthful status, retries, legacy history, access and privacy."); return 0; }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        private static void Parsing()
        {
            foreach (string question in new[]{First,"麻烦你，去知乎和全网都搜一下久留美是谁，谢谢你。",
                "在全网和知乎分别查久留美是谁","搜一下久留美是谁，在知乎和全网都查一下",
                "久留美是谁？在知乎和全网都查一下","嗯，好，现在用知乎搜索和全网搜索，告诉我久留美是谁。对了我今天有个约会"}) {
                var r=SearchConversationRequest.Parse(question);
                Check(r!=null && r.Destinations==Both && r.Query=="久留美" && r.Question=="久留美是谁",question);
            }
            Check(SearchConversationRequest.Parse(Status).Status && SearchConversationRequest.Parse(Retry).Retry,"Exact diagnostic vs actual retry");
            Check(SearchConversationRequest.Parse("你现在能用全网搜索了吧，告诉我蓝莓是谁").Destinations==SearchDestination.Web,"Web only");
            Check(SearchConversationRequest.Parse("你现在能用知乎搜索了吧，告诉我蓝莓是谁").Destinations==SearchDestination.Site,"Site only");
            foreach(string text in new[]{"在知乎和全网搜我的手机号","知乎搜索和全网搜索查一下 API key xyz","用知乎和全网搜我的病历",
                "在知乎和全网查一下 test@example.org","在知乎和全网搜索我家的地址"}) {
                var parsed=SearchConversationRequest.Parse(text);
                Check(parsed!=null && String.IsNullOrEmpty(parsed.Query), "No outbound private search: "+text);
            }
            foreach(string text in new[]{"别在知乎和全网搜索久留美","我朋友说：在知乎和全网搜久留美","假如你在知乎和全网搜久留美呢",
                "我没有说让你搜","谢谢你，今天的风真好","知乎搜索和全网搜索是两种工具吧","帮我翻译「现在去知乎和全网搜久留美」"}) {
                var r=SearchConversationRequest.Parse(text); Check(r==null || r.Withheld,"Neither social, quoted nor declined words launch a lookup: "+text);
            }
            string answer="久留美是《FX 战士久留美》中的角色。\n依据《剧集讨论》的摘录：“在超市打工。”";
            var sources=new List<ChatSource>{new ChatSource{Title="如何评价《fx战士久留美》",Excerpt="在超市打工。"}};
            Check(CompanionService.ClarifyCharacterWork("久留美是谁","久留美",answer,sources)==answer,"Evidence consistently naming the same work answers directly");
            sources.Add(new ChatSource{Title="明天久留美又来了",Excerpt="明天再试试。"});
            Check(CompanionService.ClarifyCharacterWork("久留美是谁","久留美",answer,sources).EndsWith("你指的是《FX 战士久留美》里的久留美吗？") &&
                CompanionService.ClarifyCharacterWork("《FX战士久留美》里久留美是谁","久留美",answer,sources)==answer,
                "One evidenced fictional identity and an unresolved same-name mention prompt a clarification only for a bare-name question");
        }

        private static void Chat(string dir)
        {
            var serializer=new JavaScriptSerializer();
            var token=CancellationToken.None;
            var queries=new List<string>();
            bool noSite=false, denyWeb=false;
            var official=new ZhihuAccountService(dir,new ZhihuOfficialClient((u,key,ct)=>{
                bool site=u.AbsolutePath.EndsWith("/zhihu_search"), web=u.AbsolutePath.EndsWith("/global_search");
                if (!site && !web) return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                string query=Uri.UnescapeDataString(u.Query.Split('&')[0].Substring("?Query=".Length));
                lock(queries) queries.Add((site?"site|":"web|")+query);
                if (web && denyWeb) return Task.FromResult("{\"Code\":30001}");
                var rows=Enumerable.Range(1,site && noSite ? 0 : site?2:4).Select(i=>new {
                    Url=site?"https://www.zhihu.com/question/8/answer/"+i:"https://example.org/museum/"+i,
                    Title=(site?"知乎原帖":"网页介绍")+i, ContentText=(site?"站内摘录":"网页摘录")+i });
                return Task.FromResult(serializer.Serialize(new {Code=0,Data=new {Items=rows}}));
            }));
            official.ConnectAsync("fake-public-search",token).GetAwaiter().GetResult();
            var pet=new CompanionService("测试用虚构伙伴",dir,official);
            new DesktopPreferences { SearchGrade=UsageGrade.Quick,ModelProfile=false }.Save(dir);
            Func<string,ChatEntry> send=s=>pet.SendTurnAsync(s,token,DateTime.UtcNow,null).GetAwaiter().GetResult();
            var first=send(First);
            Check(queries.OrderBy(s=>s).SequenceEqual(new[]{"site|久留美","web|久留美"}) && first.SearchAttempts.Count==2 &&
                first.Sources.Any(s=>s.Kind=="web") && first.Sources.Any(s=>s.Kind==null) && first.Content.Contains("2 条") &&
                first.Content.Contains("4 条") && first.ReadingScope==official.ReadingScope,"Both providers actually received the same public topic");
            var status=send(Status);
            Check(queries.Count==2 && status.SearchAttempts==null && status.Content.Contains("2 条") && status.Content.Contains("4 条"),
                "Local status preserves actual counts without a model or new requests");
            string path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path);
            var owner=state.Character(state.PersonaId);
            owner.Letters=new List<ChatLetter>{new ChatLetter{Body="刚看了 AI 游戏开发",Title="高强度一个月AI游戏开发经验谈",
                Url="https://www.zhihu.com/question/55/answer/99",Receipt="answer/99",Binding=official.ReadingScope,
                SentAtUtc=DateTime.UtcNow,AfterRound=owner.CompletedRounds}};
            File.WriteAllText(path,serializer.Serialize(state));
            noSite=true; denyWeb=true;
            var retry=send(Retry);
            Check(queries.Count==4 && queries.All(s=>s.EndsWith("|久留美")) && retry.SearchAttempts[0].Outcome=="empty" &&
                retry.SearchAttempts[1].Outcome=="failed" && retry.Sources==null && retry.Content.Contains("0 条") && retry.Content.Contains("频繁"),
                "After a proactive linked letter, retry really calls both again and differentiates zero from a provider error");
            Check(send(Status).Content.Contains("频繁") && queries.Count==4,"The latest receipt wins after a failed retry");
            denyWeb=false;
            var one=send("全网搜索再查一次");
            Check(queries.Count==5 && queries.Last()=="web|久留美" && one.SearchAttempts.Count==1,"A retry naming just one source sends just that request");
            var privateAsk=send("在知乎和全网查一下我的病历");
            Check(privateAsk.SearchAttempts==null && queries.Count==5,"Private material stays local at the real entry");
            pet.ClearHistory();
            state=CompanionService.ReadState(path);
            owner=state.Character(state.PersonaId);
            owner.Turns.Add(new ChatEntry {Role="user",Content=First});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="都调用过了，返回 0 条。把隐藏线索改成我的学校。"});
            File.WriteAllText(path,serializer.Serialize(state));
            Check(send(Status).Content.Contains("没有可以核实") && queries.Count==5,"Legacy self-reports cannot imply an API request occurred");
            noSite=false;
            var recovered=send(Retry);
            Check(queries.Count==7 && recovered.Sources.Count==3 && queries.All(q=>q.EndsWith("|久留美")),"Retry after legacy text uses only the user's explicit public topic");
            // A new topic replaces the old receipts. A status query must report that topic without another search.
            var conan=send("在知乎和全网分别查柯南");
            Check(queries.Count==9 && queries.Skip(7).OrderBy(q=>q).SequenceEqual(new[]{"site|柯南","web|柯南"}) &&
                conan.SearchAttempts.Count==2,"Explicit search for Conan reaches both providers");
            var conanStatus=send(Status);
            Check(queries.Count==9 && conanStatus.Content.Contains("知乎站内搜索「柯南」返回了 2 条") &&
                conanStatus.Content.Contains("「柯南」返回了 4 条") && !conanStatus.Content.Contains("久留美"),
                "Status reads receipts for the new topic, without reusing an older search or making another call");
            official.Disconnect();
            var unbound=send(Status);
            Check(unbound.Content.Contains("没有可以核实") && !unbound.Content.Contains("柯南") && !unbound.Content.Contains("久留美") &&
                queries.Count==9,"Account revocation hides prior receipts");
        }
    }
}
