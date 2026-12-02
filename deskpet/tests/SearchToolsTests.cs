using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class SearchToolsTests
    {
        private static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }

        public static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "public-search-tools-" + Guid.NewGuid().ToString("N"));
            try { Run(dir); Console.WriteLine("Public search tools passed: provider calls, receipts, retry, history, scope and private context."); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        private static void Run(string dir)
        {
            var serializer = new JavaScriptSerializer();
            var queries = new List<string>();
            bool emptySite = false, failWeb = false;
            var account = new ZhihuAccountService(dir, new ZhihuOfficialClient((uri, key, ct) => {
                bool site = uri.AbsolutePath.EndsWith("/zhihu_search");
                if (!site && !uri.AbsolutePath.EndsWith("/global_search")) return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                string query = Uri.UnescapeDataString(uri.Query.Split('&')[0].Substring("?Query=".Length));
                lock (queries) queries.Add((site ? "zhihu|" : "web|") + query);
                if (!site && failWeb) return Task.FromResult("{\"Code\":30001}");
                var items = Enumerable.Range(1, site ? (emptySite ? 0 : 1) : 4).Select(i => new {
                    Url = site ? "https://www.zhihu.com/question/45/answer/" + i : "https://example.org/book/" + i,
                    Title = (site ? "柯南动画" : "漫画出版") + i, ContentText = "可核实的摘录" + i });
                return Task.FromResult(serializer.Serialize(new { Code = 0, Data = new { Items = items } }));
            }));
            var token = CancellationToken.None;
            account.ConnectAsync("fake-test-key", token).GetAwaiter().GetResult();
            var pet = new CompanionService("虚构的角色", dir, account);
            string path = Path.Combine(dir, "companion.json");
            var state = CompanionService.ReadState(path);
            var owner = state.Character(state.PersonaId);
            Func<string,string,string,string,ChatEntry> tool = (name,query,source,user) =>
                pet.RunSearchToolAsync(name, new Dictionary<string,object>{{"query",query},{"source",source}},
                    owner, user, account.Revision, token).GetAwaiter().GetResult();
            var schemas = serializer.Serialize(CompanionService.SearchToolDefinitions());
            Check(schemas.Contains("search_public") && schemas.Contains("search_history"), "Both native functions are advertised");
            owner.Turns.Add(new ChatEntry { Role = "user", Content = "你搜到过吗？" });
            owner.Turns.Add(new ChatEntry { Role = "assistant", Content = "我以前搜到过二百条。" });
            Check(tool("search_history",null,null,"那次有结果吗").Content.Contains("没有可核实"), "Old claims without real receipts are unknown");
            var found = tool("search_public","柯南 漫画","both","刚才在聊天呢。漫画这事我还挂着，重温柯南好不好？我的邮箱是 nobody@example.org");
            Check(queries.OrderBy(q=>q).SequenceEqual(new[]{"web|柯南 漫画","zhihu|柯南 漫画"}), "Real public queries from conversational wording and reordered terms");
            Check(found.SearchAttempts.Count == 2 && found.Content.Contains("1 条") && found.Content.Contains("4 条") &&
                found.Sources.Count == 3 && found.Sources.All(s=>s.Excerpt.Contains("可核实的摘录")) && found.ReadingScope == account.ReadingScope,
                "Each provider count, excerpts, link cards and account scope survive");
            owner.Turns.Add(new ChatEntry { Role = "user", Content = "好想重温柯南漫画。" });
            found.SentAtUtc = DateTime.UtcNow; owner.Turns.Add(found);
            owner.Turns.Add(new ChatEntry { Role = "user", Content = "换个话题。" });
            owner.Turns.Add(new ChatEntry { Role = "assistant", Content = "换个轻松的话题也好。" });
            File.WriteAllText(path, serializer.Serialize(state));
            state = CompanionService.ReadState(path); owner = state.Character(state.PersonaId);
            var saved = tool("search_history","柯南",null,"刚才有没有返回？");
            Check(queries.Count == 2 && saved.Content.Contains("1 条") && saved.Content.Contains("4 条") && saved.Content.Contains("回执时间") &&
                saved.Sources.Count == 3 && saved.SearchAttempts == null, "Reloaded history crosses unrelated conversation without new searches");
            Check(tool("search_history","没有查过的词",null,"核对一下").Content.Contains("没有可核实"), "Topic filters do not disclose an unrelated result");
            emptySite = true; failWeb = true;
            var retried = tool("search_public","柯南 漫画","both","那就再跑一次看看。");
            Check(queries.Count == 4 && retried.SearchAttempts[0].Outcome == "empty" && retried.SearchAttempts[1].Outcome == "failed" &&
                retried.Content.Contains("0 条") && retried.Content.Contains("频繁"), "A real retry differentiates no result from a provider error");
            owner.Turns.Add(retried);
            Check(tool("search_history",null,null,"看看刚才的情况").Content.Contains("频繁") && queries.Count == 4, "Newest genuine receipt is used");
            foreach (string leak in new[]{"nobody@example.org", "秘密代号", "海棠巷"}) {
                var outgoing = tool("search_public",leak,"both","我家的住址是海棠巷，帮我查一下刚才那部漫画");
                Check(outgoing.SearchAttempts.Count == 2 && outgoing.SearchAttempts.All(a=>a.Outcome == "unsent") &&
                    !serializer.Serialize(outgoing).Contains(leak) && queries.Count == 4, "Private/invented terms are withheld without being copied to receipts");
            }
            emptySite=false;
            Action<string,string,bool> previous=(utterance,keyword,allowed) => {
                owner.Turns.Add(new ChatEntry { Role="user", Content=utterance });
                owner.Turns.Add(new ChatEntry { Role="assistant", Content="嗯，接着说。" });
                int before=queries.Count;
                var answer=tool("search_public",keyword,"zhihu","帮我搜搜刚才说的那个角色。");
                Check(allowed ? queries.Count==before+1 && queries.Last()=="zhihu|"+keyword :
                    queries.Count==before && answer.SearchAttempts.Single().Outcome=="unsent",
                    "A follow-up may carry only public words in the user's direct previous turn: "+utterance);
                owner.Turns.RemoveRange(owner.Turns.Count-2,2);
            };
            previous("周末打算重看星际牛仔，你看过吗？","星际牛仔",true);
            previous("我从小就喜欢灰原哀。","灰原哀",true);
            previous("我只说过路飞。","蒙奇·D·路飞",false);
            previous("我以前给你看的病历，小张也知道。","小张",false);
            previous("朋友说：“我想了解青山。”","青山",false);
            owner.Turns.Add(new ChatEntry {Role="user",Content="雨燕，这个名字真好听。"});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content="来自你的主页。",ReadingScope=account.ReadingScope});
            Check(tool("search_public","雨燕","zhihu","查查刚说的那个吧。").SearchAttempts.Single().Outcome=="unsent",
                "A profile-related turn cannot supply a name to an outbound search");
            int oldRevision = account.Revision;
            account.Disconnect();
            Check(tool("search_history",null,null,"还是刚才那次").Content.Contains("没有可核实"), "Revoking the account hides the earlier receipts");
            try {
                pet.RunSearchToolAsync("search_history",null,owner,"",oldRevision,token).GetAwaiter().GetResult();
                throw new Exception("A stale account revision was accepted");
            } catch (OperationCanceledException) { }
        }
    }
}
