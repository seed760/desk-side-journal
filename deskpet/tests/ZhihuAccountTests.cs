using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class ZhihuAccountTests
    {
        private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }

        private static object Post(int id)
        {
            return new { Url = "https://zhuanlan.zhihu.com/p/" + id, Title = "学习笔记 " + id,
                Summary = "英语阅读", ContentText = "如何练习", AuthorName = "学习者" };
        }

        private static string Rows(IEnumerable<object> items, object paging = null)
        {
            return new JavaScriptSerializer().Serialize(new { Code = 0, Data = new { Items = items, Paging = paging } });
        }

        private static async Task Run(string dir)
        {
            int pages = 0, recents = 0;
            var none = CancellationToken.None;
            var started = new TaskCompletionSource<bool>();
            bool hang = false;
            var api = new ZhihuOfficialClient(async (url, key, token) => {
                if (key == "bad") return "{\"Code\":20001}";
                if (url.AbsolutePath.EndsWith("/favlists"))
                    return Rows(new[] { new { UrlToken = 23, IsPublic = true, Title = "学习" } });
                if (url.AbsolutePath.EndsWith("/collections"))
                {
                    recents++;
                    return Rows(new[] { Post(key == "first-secret" ? 11 : 22) });
                }
                if (url.AbsolutePath.EndsWith("/favlist_contents"))
                {
                    pages++;
                    var offset = url.Query.Split('&').Single(part => part.StartsWith("Offset=", StringComparison.Ordinal));
                    int index = Int32.Parse(offset.Substring("Offset=".Length));
                    return Rows(new[] { Post(71), Post(810 + index) }, new { IsEnd = false, NextOffset = (index + 1).ToString() });
                }
                if (hang) { started.SetResult(true); await Task.Delay(Timeout.Infinite, token); }
                return Rows(new[] { Post(71), Post(901), Post(902) });
            });
            var store = new ZhihuAccountService(dir, api);
            var folders = await store.ConnectAsync("first-secret", none);
            string file = Path.Combine(dir, "zhihu-account.json");
            Check(store.IsConnected && !File.ReadAllText(file).Contains("first-secret"), "credential protected on disk");
            Check((await store.FavoritesAsync("", none)).Count == 1 && recents == 1, "default source is recent snapshot");
            store.SelectFolder(folders.Single());
            var result = await store.FavoritesAsync("英语 笔记", none);
            Check(result.Count == 4 && pages == 3, "bounded paging and cross-page dedup");
            Check((await store.FavoritesAsync("没有这个词", none)).Count == 0 && pages == 3, "filters cached titles and summaries");
            Check((await store.BrowseAsync("3", none)).Items.Any(p => p.Title.EndsWith("813")), "manual browsing goes beyond the search limit");
            var restarted = new ZhihuAccountService(dir, api);
            Check(restarted.IsConnected && restarted.SelectedFolderTitle == "学习" && restarted.SelectedFolderId == "23",
                "saved binding and choice restored together");
            var newPosts = await store.RecommendAsync(null, none);
            Check(newPosts.Count == 2 && newPosts.All(p => !p.Url.EndsWith("/71")), "suggested posts exclude favorites");
            int firstRevision = store.Revision;
            Check(store.TakeForCard(newPosts, firstRevision).Url != store.TakeForCard(newPosts, firstRevision).Url, "rotate idle results");
            try { await store.ConnectAsync("bad", none); throw new Exception("Invalid key replaced the account"); }
            catch (InvalidOperationException) { }
            Check(store.Revision == firstRevision && store.SelectedFolderId == "23", "failed replacement preserves state");
            hang = true;
            var inFlight = store.SearchAsync("阅读", none);
            await started.Task;
            await store.ConnectAsync("new-secret", none);
            try { await inFlight; throw new Exception("Superseded account returned results"); }
            catch (OperationCanceledException) { }
            Check(store.TakeForCard(newPosts, firstRevision) == null && store.SelectedFolderId == null, "old card and folder discarded");
            Check((await store.FavoritesAsync("", none)).Single().Url.EndsWith("/22"), "new credential cannot reuse old cached posts");
            store.Disconnect();
            Check(!store.IsConnected && !File.Exists(file) && !new ZhihuAccountService(dir, api).IsConnected, "disconnect survives restart");
        }

        public static void Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-account-" + Guid.NewGuid().ToString("N"));
            try { Run(dir).GetAwaiter().GetResult(); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            Console.WriteLine("Zhihu account tests passed: encrypted storage, selection, bounded lookup, browsing, recommendations, cancellation and disconnect.");
        }
    }
}
