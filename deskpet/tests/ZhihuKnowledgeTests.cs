using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class ZhihuKnowledgeTests
    {
        private const string Origin = "https://www.zhihu.com/question/12/answer/34";
        private const string Paragraph = "两颗鳃心负责把血液推向鳃，血液能够在那里获取氧气。";
        private const string Body = "<div class=\"answer\"><div class=\"meta\"><span class=\"author\">测试作者，</span>" +
            "<a href=\"" + Origin + "\" class=\"originUrl\" hidden>查看原文</a></div><div class=\"content\"><p>" + Paragraph + "</p></div></div>";
        private static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
        }

        public static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-knowledge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Run(dir).GetAwaiter().GetResult();
                HotSources(Path.Combine(dir, "hot")).GetAwaiter().GetResult();
                Decisions(Path.Combine(dir, "decisions")).GetAwaiter().GetResult();
            }
            finally { Directory.Delete(dir, true); }
            Console.WriteLine("Zhihu knowledge tests passed: canonical answer links, attribution, nonblocking refresh, offline fallback, cache, rotation, invalid feeds and cancellation.");
            return 0;
        }

        private static async Task Decisions(string dir)
        {
            Directory.CreateDirectory(dir);
            var service = new ZhihuKnowledgeService(dir, (url, token) => Task.FromResult("{\"stories\":[]}"), () => DateTime.UtcNow);
            var first = new ZhihuKnowledgeCard { Title = "话题一", Text = Paragraph, Url = "https://www.zhihu.com/question/1" };
            var second = new ZhihuKnowledgeCard { Title = "话题二", Text = Paragraph, Url = "https://www.zhihu.com/question/2" };
            service.AcceptHotPage(new[] { first, second });
            var preview = await service.PreviewAsync(CancellationToken.None);
            Check(preview.Url == first.Url, "Preview starts with an eligible hot card.");
            service.Declined(preview);
            var next = await service.PreviewAsync(CancellationToken.None);
            Check(next.Url == second.Url, "An unshared preview makes room for a different candidate.");
            service.Shown(next);
            var state = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(dir,"zhihu-knowledge.json")));
            Check(((System.Collections.IEnumerable)state["Seen"]).Cast<string>().SequenceEqual(new[] { second.Url }),
                "Only the actually displayed card is saved as seen.");
            Check((await service.NextAsync(CancellationToken.None)).Url == first.Url,
                "The user can still ask to see an item declined by automatic sharing.");
        }

        private static async Task HotSources(string dir)
        {
            Directory.CreateDirectory(dir);
            int hotCalls = 0;
            const string page = "https://www.zhihu.com/question/12";
            const string official = "https://zhuanlan.zhihu.com/p/516";
            const string officialExcerpt = "当地研究人员公布了第一次观测到的完整迁徙路径。";
            var token = CancellationToken.None;
            var account = new ZhihuAccountService(dir, new ZhihuOfficialClient((url, secret, ct) => {
                if (!url.AbsolutePath.EndsWith("/hot_list"))
                    return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                hotCalls++;
                return Task.FromResult(new JavaScriptSerializer().Serialize(new {
                    Code = 0, Data = new { Items = new[] {
                        new { Title = "一个热门问题", Url = "https://zhihu.com/question/12?utm_source=hot", Summary = Paragraph },
                        new { Title = "只有标题也不是知识", Url = "https://www.zhihu.com/question/13", Summary = "" },
                        new { Title = "城市迁徙观察", Url = official, Summary = officialExcerpt }
                    } }
                }));
            }));
            await account.ConnectAsync("fixture-hot", token);
            var now = new DateTime(2026, 11, 25, 9, 0, 0, DateTimeKind.Utc);
            var service = new ZhihuKnowledgeService(dir, (url, ct) => Task.FromResult("{\"stories\":[]}"), () => now, account);
            service.AcceptHotPage(new[] {
                new ZhihuKnowledgeCard { Title = "一个热门问题", Text = Paragraph, Url = page + "?ref=page" },
                new ZhihuKnowledgeCard { Title = "重复标题", Text = "重复标题", Url = "https://www.zhihu.com/question/222" }
            });
            var fromPage = await service.NextAsync(token);
            Check(fromPage.Url == page && fromPage.Text == Paragraph && fromPage.SourceLabel.Contains("热榜") && hotCalls == 0,
                "Real page excerpt wins and is available immediately");
            var fallback = await service.NextAsync(token);
            Check(fallback.SourceLabel.Contains("本地精选") && hotCalls == 0, "Seen page items and title-only rows are not repeated");
            now = now.AddHours(4);
            await service.NextAsync(token);
            await service.PendingHotRefresh;
            var fromOfficial = await service.NextAsync(token);
            Check(fromOfficial.Url == official && fromOfficial.Text == officialExcerpt &&
                fromOfficial.SourceLabel.Contains("热榜") && hotCalls == 1,
                "Expired page falls back to official hot content without replaying the same tracked URL");
            account.Disconnect();
            Check((await service.NextAsync(token)).SourceLabel.Contains("本地精选") && hotCalls == 1,
                "Disconnect discards bound hot cache and keeps offline cards available");
        }

        private static async Task Run(string dir)
        {
            Check(ZhihuKnowledgeService.IsOriginalUrl(Origin) && ZhihuKnowledgeService.IsOriginalUrl("https://zhuanlan.zhihu.com/p/123"), "article and answer links");
            foreach (string value in new[] { null, "https://www.zhihu.com/search?q=x", "http://www.zhihu.com/question/1/answer/2",
                "https://www.zhihu.com.evil.test/question/1/answer/2", Origin + "?next=x", Origin + "#x", Origin + "\n", "file:///test" })
                Check(!ZhihuKnowledgeService.IsOriginalUrl(value), "invalid URL accepted: " + value);
            var parsed = ZhihuKnowledgeService.ParseAnswer("测试问题", Body);
            Check(parsed != null && parsed.Url == Origin && parsed.Author == "测试作者" && parsed.Text == "「" + Paragraph + "」", "source attribution");
            Check(ZhihuKnowledgeService.ParseAnswer("测试问题", Body.Replace("originUrl", "otherLink")) == null, "requires original answer anchor");
            Check(ZhihuKnowledgeService.ParseAnswer("测试问题", Body.Replace(Paragraph, "今天说个故事。") + Body) == null, "no excerpts from different author");
            Check(ZhihuKnowledgeService.ParseAnswer("测试问题", Body.Replace(Paragraph, "（在这个例子中，我们可以看到很多不同的变化。")) == null, "skip partial parenthetical quote");
            Check(ZhihuKnowledgeSeeds.Create().All(card => ZhihuKnowledgeService.IsOriginalUrl(card.Url) && card.Text.Length <= 64), "seed sources and card length");
            var clock = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var pending = new TaskCompletionSource<string>();
            var json = new JavaScriptSerializer();
            string story = json.Serialize(new { id = 1, title = "测试问题", body = Body });
            var service = new ZhihuKnowledgeService(dir, (url, token) => url.EndsWith("/latest") ? pending.Task : Task.FromResult(story), () => clock);
            var first = await service.NextAsync(CancellationToken.None);
            Check(first.SourceLabel.Contains("本地精选") && !service.PendingRefresh.IsCompleted, "first card available before network");
            pending.SetResult("{\"stories\":[{\"id\":1,\"type\":0,\"title\":\"测试问题\"},{\"id\":1,\"type\":0,\"title\":\"测试问题\"}]}");
            await service.PendingRefresh;
            Check(service.RefreshStatus == "日报已更新", "fresh feed status");
            var live = await service.NextAsync(CancellationToken.None);
            Check(live.Url == Origin && live.SourceLabel.Contains("原文摘句"), "fresh answer and not a repeated seed");
            int calls = 0;
            var offline = new ZhihuKnowledgeService(dir, (url, token) => { calls++; throw new HttpRequestException(); }, () => clock);
            var unique = new HashSet<string> { first.Url, live.Url };
            for (int i = 1; i < ZhihuKnowledgeSeeds.Create().Count; i++)
                Check(unique.Add((await offline.NextAsync(CancellationToken.None)).Url), "persistent rotation");
            Check(calls == 0 && offline.RefreshStatus == "已加载日报缓存", "fresh cache avoids network");
            clock = clock.AddDays(1);
            Check((await offline.NextAsync(CancellationToken.None)).Url == first.Url, "least recently shown first");
            await offline.PendingRefresh;
            Check(offline.RefreshStatus == "暂时无法更新日报", "network error distinct from empty feed");
            var cached = await offline.NextAsync(CancellationToken.None);
            Check(cached.Url == Origin && cached.SourceLabel.Contains("缓存") && calls == 1, "offline feed and retry cooldown");

            File.WriteAllText(Path.Combine(dir, "zhihu-knowledge.json"), "{bad");
            var malformed = new ZhihuKnowledgeService(dir, (url, token) => Task.FromResult("{\"stories\":[]}"), () => clock);
            Check((await malformed.NextAsync(CancellationToken.None)).SourceLabel.Contains("本地精选"), "broken cache recovers");
            await malformed.PendingRefresh;
            Check(malformed.RefreshStatus.Contains("没有合适"), "empty feed status");
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                try { await malformed.NextAsync(cts.Token); throw new Exception("cancelled call returned a card"); }
                catch (OperationCanceledException) { }
            }
            using (var lifetime = new CancellationTokenSource())
            {
                var started = new TaskCompletionSource<bool>();
                var slow = new ZhihuKnowledgeService(dir, async (url, token) => {
                    started.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite, token);
                    return "";
                }, () => clock);
                await slow.NextAsync(lifetime.Token);
                await started.Task;
                lifetime.Cancel();
                await slow.PendingRefresh;
                Check(slow.RefreshStatus == "已取消", "closing the pet cancels in-flight network refresh");
            }
        }
    }
}
