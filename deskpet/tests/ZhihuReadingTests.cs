using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class ZhihuReadingTests
    {
        private sealed class InterruptedLedger
        {
            public string Day { get; set; }
            public int Searches { get; set; }
            public long RetryAfterTicks { get; set; }
            public List<ReadingEntry> Entries { get; set; }
        }

        private sealed class Fixture
        {
            internal readonly ZhihuAccountService Account;
            internal readonly CompanionService Companion;
            internal readonly List<string> Queries = new List<string>();
            internal Func<string, Task<string>> Search;
            internal int FavoriteCalls;
            internal DateTime Now = new DateTime(2026, 8, 12, 9, 0, 0, DateTimeKind.Utc);

            internal Fixture(string path)
            {
                var client = new ZhihuOfficialClient((uri, key, token) => {
                    if (uri.AbsolutePath.EndsWith("/favlists")) return Task.FromResult(
                        "{\"Code\":0,\"Data\":{\"Items\":[{\"UrlToken\":7,\"Title\":\"图书角\",\"IsPublic\":true}]}}");
                    if (!uri.AbsolutePath.EndsWith("/zhihu_search"))
                    {
                        FavoriteCalls++;
                        return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[{\"Title\":\"天文观测\",\"Url\":\"https://zhuanlan.zhihu.com/p/79\"}]}}");
                    }
                    string topic = Uri.UnescapeDataString(uri.Query.Split('&')[0].Substring("?Query=".Length));
                    Queries.Add(topic);
                    return Search(topic);
                });
                Account = new ZhihuAccountService(path, client);
                Companion = new CompanionService("你喜欢玩游戏。", path, Account);
            }

            internal ZhihuReadingService Reader() { return new ZhihuReadingService(Companion, () => Now); }
        }

        private static string Rows(string topic, int first)
        {
            var rows = new[] {
                new { Title = "原有的收藏", ContentText = "原来就在夹里的摘要", Url = "https://zhuanlan.zhihu.com/p/79", AuthorName = "作者" },
                new { Title = topic + "只有标题", ContentText = "", Url = "https://zhuanlan.zhihu.com/p/78", AuthorName = "作者" },
                new { Title = topic + "第一篇", ContentText = topic + "摘要原句一", Url = "https://www.zhihu.com/question/81/answer/" + first + "?utm=ok", AuthorName = "作者甲" },
                new { Title = topic + "同一答", ContentText = topic + "另一条追踪链接", Url = "https://www.zhihu.com/answer/" + first, AuthorName = "作者甲" },
                new { Title = topic + "第二篇", ContentText = topic + "摘要原句二", Url = "https://zhuanlan.zhihu.com/p/" + (first + 1), AuthorName = "作者乙" }
            };
            return new JavaScriptSerializer().Serialize(new { Code = 0, Data = new { Items = rows } });
        }

        private static void Check(bool passed, string reason) { if (!passed) throw new Exception(reason); }

        private static async Task TopicsReadingAndLetters(string dir)
        {
            var f = new Fixture(dir);
            var token = CancellationToken.None;
            f.Search = q => Task.FromResult(Rows(q, q == "游戏" ? 100 : q == "天文" ? 200 : 300));
            string main = f.Companion.ActivePersona.Id;
            await f.Companion.SendAsync("记住我喜欢摄影", token);
            using (var reader = f.Reader())
            {
                Check((await reader.ReadAsync(token)).Entry == null && f.Queries.Count == 0, "Off blocks all autonomous network reads");
                reader.SetEnabled(true);
                Check((await reader.ReadAsync(token)).Entry == null && reader.SearchesToday == 0, "Missing connection costs no search");
                var folders = await f.Account.ConnectAsync("fake-reading-secret", token);
                await f.Account.SyncFavoritesNowAsync(token);
                var first = await reader.ReadAsync(token);
                Check(first.Entry.Title == "游戏第一篇" && first.Entry.Summary == "游戏摘要原句一" && first.Entry.Author == "作者甲" &&
                    first.Entry.Url.Contains("utm=ok") && first.Entry.Remembered && reader.IsCurrent(first), "Real summary, safe original and interest retention");
                var fact = reader.PrepareShare(false);
                var before = f.Companion.GetMemoryNodes(main).Count;
                Check(fact.Text == first.Entry.Summary && reader.MarkShown(fact) && !reader.MarkShown(fact) && reader.IsCurrent(fact) &&
                    before == f.Companion.GetMemoryNodes(main).Count, "Knowledge exposures never write memory");
                var letter = reader.PrepareShare(true);
                Check(letter.Entry.Url == fact.Entry.Url && !f.Companion.GetMemoryNodes(main).Any(n => n.Kind == MemoryKind.Letter),
                    "Merely preparing a letter does not remember it");
                Check(reader.MarkShown(letter) && reader.IsCurrent(letter) && !reader.MarkShown(letter) && reader.PrepareShare(true) == null &&
                    f.Companion.GetMemoryNodes(main).Single(n => n.Kind == MemoryKind.Letter).Text == letter.Text, "One shown letter, one permanent memory");
                var second = await reader.ReadAsync(token);
                var third = await reader.ReadAsync(token);
                var fourth = await reader.ReadAsync(token);
                Check(f.Queries.SequenceEqual(new[] { "游戏", "天文", "摄影" }) && f.FavoriteCalls == 1 &&
                    second.Entry.Reason.Contains("收藏") && third.Entry.Reason.Contains("主人") &&
                    fourth.Entry.Title == "游戏第二篇" && !second.Entry.Remembered && !third.Entry.Remembered &&
                    reader.SearchesToday == 3, "Three independent signals, existing collection snapshot, no duplicate, cached fourth read");
                reader.SetEnabled(false);
                Check(!reader.IsCurrent(letter) && reader.PrepareShare(false) == null && reader.Recent().Count == 4,
                    "Paused reader preserves journal but suppresses delivery");
                f.Account.SelectFolder(folders.Single());
                Check(reader.Recent().Count == 0 && !f.Companion.GetMemoryNodes(main).Any(n => CompanionService.IsPostMemory(n.Kind)),
                    "Changed binding hides old journal, letters and reading memories");
                f.Account.SelectFolder(null);
                Check(reader.Recent().Count == 4, "Returning to the same bound collection restores its history");
            }
            var restored = new ZhihuAccountService(dir, new ZhihuOfficialClient());
            var restoredCompanion = new CompanionService("占位人设", dir, restored);
            using (var restarted = new ZhihuReadingService(restoredCompanion, () => f.Now))
            {
                Check(restarted.Recent().Count == 4 && restarted.SearchesToday == 3 &&
                    restoredCompanion.GetMemoryNodes(main).Any(n => n.Kind == MemoryKind.Letter), "Account binding, journal and daily budget survive restart");
                // Simulate interruptions at both sides of the memory call: the letter hasn't
                // reached the chat DB yet; the reading node has, but its acknowledgement hasn't.
                string file = Path.Combine(dir, "zhihu-reading.json");
                var json = new JavaScriptSerializer();
                var interrupted = json.Deserialize<InterruptedLedger>(File.ReadAllText(file));
                var savedLetter = restoredCompanion.GetMemoryNodes(main).Single(n => n.Kind == MemoryKind.Letter);
                restoredCompanion.DeleteMemory(main, savedLetter.Id);
                var first = interrupted.Entries[0];
                first.ReadingMemoryPending = true;
                first.Remembered = false;
                first.LetterMemoryPending = savedLetter.Text;
                File.WriteAllText(file, json.Serialize(interrupted));
                restarted.SetEnabled(true);
                var recovered = restarted.Recent().Single(e => e.Url == first.Url);
                Check(recovered.Remembered && !recovered.ReadingMemoryPending && recovered.LetterShown && recovered.LetterMemoryPending == null &&
                    restoredCompanion.GetMemoryNodes(main).Count(n => n.Url == recovered.Url) == 2,
                    "Recovery completes a missing letter and acknowledges an already-stored reading exactly once");
            }
        }

        private static async Task LimitsAndFailures(string dir)
        {
            var token = CancellationToken.None;
            var f = new Fixture(dir);
            f.Search = q => Task.FromResult(Rows(q, 1000 + f.Queries.Count * 4));
            await f.Account.ConnectAsync("fake-budget", token);
            using (var reader = f.Reader())
            {
                reader.SetEnabled(true);
                for (int i = 0; i < ZhihuReadingService.DailySearchLimit; i++)
                {
                    Check((await reader.ReadAsync(token)).Entry != null, "Daily allocation");
                    reader.SetEnabled(false);
                    reader.SetEnabled(true);
                }
                var newPersona = f.Companion.SavePersona(null, "新角色", "你喜欢玩游戏。");
                f.Companion.SelectPersona(newPersona);
                Check(reader.Recent().Count == 0 && (await reader.ReadAsync(token)).Entry == null &&
                    f.Queries.Count == ZhihuReadingService.DailySearchLimit, "Character change preserves daily global budget");
                f.Now = f.Now.AddDays(1);
                f.Search = q => Task.FromResult("{\"Code\":30002}");
                Check((await reader.ReadAsync(token)).Message.Contains("额度") && reader.SearchesToday == 1, "New local day and charged quota failure");
            }
            using (var restarted = f.Reader())
            {
                restarted.SetEnabled(true);
                Check((await restarted.ReadAsync(token)).Message.Contains("退避") && restarted.SearchesToday == 1, "Quota backoff survives restart");
                f.Now = f.Now.AddMinutes(61);
                f.Search = q => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                Check((await restarted.ReadAsync(token)).Entry == null && restarted.SearchesToday == 2, "Empty result does not fabricate a post");
                await restarted.ReadAsync(token);
                Check(restarted.SearchesToday == 2 && restarted.PrepareShare(true) == null, "Empty batch is cached without repeated paid requests");
            }
        }

        private static async Task StaleReads(string dir)
        {
            var token = CancellationToken.None;
            var f = new Fixture(dir);
            string main = f.Companion.ActivePersona.Id;
            string other = f.Companion.SavePersona(null, "第二个角色", "你喜欢摄影。");
            var folders = await f.Account.ConnectAsync("fake-stale", token);
            using (var reader = f.Reader())
            {
                reader.SetEnabled(true);
                for (int i = 0; i < 3; i++)
                {
                    var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    f.Search = q => response.Task;
                    var read = reader.ReadAsync(token);
                    Check((await reader.ReadAsync(token)).Entry == null && reader.SearchesToday == i + 1, "Concurrent reads share one budgeted attempt");
                    if (i == 0) { reader.SetEnabled(false); reader.SetEnabled(true); }
                    else if (i == 1) { f.Companion.SelectPersona(other); f.Companion.SelectPersona(main); }
                    else { f.Account.SelectFolder(folders.Single()); f.Account.SelectFolder(null); }
                    response.SetResult(Rows("游戏", 2000 + i));
                    try { await read; throw new Exception("Stale read was accepted"); } catch (OperationCanceledException) { }
                    Check(reader.Recent().Count == 0 && f.Companion.GetMemoryNodes(main).Count == 1,
                        "Paused, switched or rebound during a request cannot commit or deliver old data");
                }
                f.Search = q => Task.FromResult(Rows(q, 2200));
                await reader.ReadAsync(token);
                var message = reader.PrepareShare(true);
                f.Account.Disconnect();
                Check(!reader.MarkShown(message) && !reader.IsCurrent(message) && reader.Recent().Count == 0, "Pending notification invalidated on disconnect");
            }
        }

        private static async Task RotateOnEmpty(string dir)
        {
            var f = new Fixture(dir);
            var token = CancellationToken.None;
            await f.Account.ConnectAsync("fake-rotate", token);
            await f.Account.SyncFavoritesNowAsync(token);
            f.Search = q => Task.FromResult(q == "游戏" ? "{\"Code\":0,\"Data\":{\"Items\":[]}}" : Rows(q, 3300));
            using (var reader = f.Reader())
            {
                reader.SetEnabled(true);
                Check((await reader.ReadAsync(token)).Entry == null && (await reader.ReadAsync(token)).Entry.Topic == "天文" &&
                    f.Queries.SequenceEqual(new[] { "游戏", "天文" }), "Empty personal topic gives the next source a turn");
                reader.SetEnabled(false);
                reader.SetEnabled(true);
                f.Search = q => { throw new System.Net.WebException("fixture offline"); };
                Check((await reader.ReadAsync(token)).Message.Contains("十二分钟"), "A transient failure backs off locally");
                f.Now = f.Now.AddMinutes(11);
                Check((await reader.ReadAsync(token)).Message.Contains("退避") && reader.SearchesToday == 3, "No attempts during the backoff");
                f.Now = f.Now.AddMinutes(2);
                f.Search = q => Task.FromResult(Rows(q, 3400));
                Check((await reader.ReadAsync(token)).Entry != null && reader.SearchesToday == 4, "Network recovery resumes normal discovery");
            }
        }

        private static async Task ReadMemoryDiscovery(string dir)
        {
            var f = new Fixture(dir);
            var token = CancellationToken.None;
            await f.Account.ConnectAsync("fake-discovery", token);
            await f.Account.SyncFavoritesNowAsync(token);
            await f.Companion.SendAsync("记住我喜欢摄影", token);
            f.Search = q => Task.FromResult(q == "游戏" ?
                Rows(q, 4400).Replace("游戏第一篇", "游戏音乐中的园艺故事和外部生僻原文") :
                Rows(q, q == "天文" ? 4500 : q == "摄影" ? 4600 : 4700));
            using (var reader = f.Reader())
            {
                reader.SetEnabled(true);
                var first = await reader.ReadAsync(token);
                Check(first.Entry.Remembered, "Only an actually retained reading can become a discovery signal");
                var nextTopics = ZhihuReadingTopics.Make(f.Companion.GetReadingPersona(), f.Account.CaptureReadingSource().Favorites);
                var extra = nextTopics.Where(t => t.Source == "我记过的帖子").Single();
                Check(nextTopics.Last() == extra && !extra.Personal && (extra.Query == "园艺" || extra.Query == "音乐"),
                    "One recognised safe title label, lower priority and excluded from retention scoring");
                await reader.ReadAsync(token);
                await reader.ReadAsync(token);
                var discovery = await reader.ReadAsync(token);
                Check(f.Queries.SequenceEqual(new[] { "游戏", "天文", "摄影", extra.Query }) && !discovery.Entry.Remembered &&
                    discovery.Entry.Reason.Contains("我记过的帖子"), "Old reading selects a real new topic without saving every result");
                var node = f.Companion.GetMemoryNodes(f.Companion.ActivePersona.Id).Single(n => n.Kind == MemoryKind.Reading);
                f.Companion.DeleteMemory(f.Companion.ActivePersona.Id, node.Id);
                Check(!ZhihuReadingTopics.Make(f.Companion.GetReadingPersona(), f.Account.CaptureReadingSource().Favorites)
                    .Any(t => t.Source == "我记过的帖子"), "Forgotten readings cease to influence discovery");
            }
            var json = new JavaScriptSerializer();
            string path = Path.Combine(dir, "zhihu-reading.json");
            var state = json.Deserialize<InterruptedLedger>(File.ReadAllText(path));
            state.Entries[0].Title = null;
            state.Entries[0].Reason = null;
            File.WriteAllText(path, json.Serialize(state));
            using (var reader = f.Reader())
            {
                reader.SetEnabled(true);
                try { reader.Recent(); throw new Exception("Invalid ledger accepted"); }
                catch (InvalidDataException ex) { Check(ex.Message.Contains("阅读记录"), "Damaged ledger has an actionable UI error"); }
            }
        }

        public static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "Zhihu-reading-" + Guid.NewGuid().ToString("N"));
            try
            {
                TopicsReadingAndLetters(Path.Combine(root, "topics")).GetAwaiter().GetResult();
                LimitsAndFailures(Path.Combine(root, "quota")).GetAwaiter().GetResult();
                StaleReads(Path.Combine(root, "stale")).GetAwaiter().GetResult();
                RotateOnEmpty(Path.Combine(root, "rotate")).GetAwaiter().GetResult();
                ReadMemoryDiscovery(Path.Combine(root, "discovery")).GetAwaiter().GetResult();
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            Console.WriteLine("Autonomous reading passed: topic signals, authentic excerpts, selective memory, delivery, cache, quota, isolation and in-flight cancellation.");
        }
    }
}
