using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal static class ZhihuFavoritesSyncTests
    {
        private const string Folders = "{\"Code\":0,\"Data\":{\"Items\":[{\"UrlToken\":34,\"Title\":\"资料\",\"IsPublic\":true}]}}";
        private static string Rows(int id)
        {
            string post = id == 0 ? "" : "{\"Url\":\"https://zhuanlan.zhihu.com/p/" + id + "\",\"Title\":\"条目" + id + "\"}";
            return "{\"Code\":0,\"Data\":{\"Items\":[" + post + "],\"Paging\":{\"IsEnd\":true}}}";
        }

        private static void Check(bool passed, string reason) { if (!passed) throw new Exception(reason); }

        private static async Task Wait(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 5) await Task.Delay(10);
            Check(ready(), reason);
        }

        private static async Task ExpectFailure(Task task)
        {
            try { await task; throw new Exception("Expected failure"); }
            catch (InvalidOperationException) { }
        }

        private static async Task Run(string dir)
        {
            var token = CancellationToken.None;
            var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var nextRows = Rows(22);
            int reads = 0, folderReads = 0;
            var api = new ZhihuOfficialClient((uri, key, ct) => {
                if (uri.AbsolutePath.EndsWith("/favlists")) return Task.FromResult(Folders);
                if (uri.AbsolutePath.EndsWith("/favlist_contents")) { Interlocked.Increment(ref folderReads); return Task.FromResult(Rows(77)); }
                return Interlocked.Increment(ref reads) == 1 ? first.Task : Task.FromResult(Volatile.Read(ref nextRows));
            });
            var account = new ZhihuAccountService(dir, api, TimeSpan.FromMilliseconds(140));
            account.StartFavoritesSync();
            account.StartFavoritesSync();
            var folders = await account.ConnectAsync("fixture-favorites-sync", token);
            await Wait(() => Volatile.Read(ref reads) == 1 && account.FavoritesSyncStatus.IsSyncing, "Connect starts first read without chat");
            var shared = account.FavoritesAsync("", token);
            using (var leave = new CancellationTokenSource())
            {
                var cancelled = account.SyncFavoritesNowAsync(leave.Token);
                leave.Cancel();
                try { await cancelled; throw new Exception("Caller did not cancel"); } catch (OperationCanceledException) { }
            }
            Check(!shared.IsCompleted && reads == 1, "A cancelled waiter leaves the one shared request running");
            first.SetResult(Rows(11));
            Check((await shared).Single().Title == "条目11" && account.FavoritesSyncStatus.IsPartial, "Recent snapshot available with its scope");
            await Wait(() => reads >= 2 && account.FavoritesSyncStatus.Count == 1, "Automatic next poll");
            Check((await account.FavoritesAsync("", token)).Single().Title == "条目22", "Newly saved post replaces removed one");
            Volatile.Write(ref nextRows, "{\"Code\":30002}");
            await ExpectFailure(account.SyncFavoritesNowAsync(token));
            var status = account.FavoritesSyncStatus;
            Check(status.Error.Contains("额度") && status.HasSnapshot && status.UpdatedUtc.HasValue, "Transient errors retain labelled last successful snapshot");
            Check((await account.FavoritesAsync("", token)).Single().Title == "条目22", "Offline lookup available");
            var beforeBackoff = reads;
            await Task.Delay(330);
            Check(beforeBackoff == reads, "Quota failure backs off beyond regular tick");
            Volatile.Write(ref nextRows, "{\"Code\":10001}");
            await ExpectFailure(account.SyncFavoritesNowAsync(token));
            Check(!account.FavoritesSyncStatus.HasSnapshot, "Unusable source loses its old posts");
            Volatile.Write(ref nextRows, Rows(22));
            await account.SyncFavoritesNowAsync(token);
            Volatile.Write(ref nextRows, "{\"Code\":20001}");
            await ExpectFailure(account.SyncFavoritesNowAsync(token));
            Check(!account.FavoritesSyncStatus.HasSnapshot && !account.FavoritesSyncStatus.UpdatedUtc.HasValue, "Auth failure evicts cached data");
            await ExpectFailure(account.FavoritesAsync("", token));
            Volatile.Write(ref nextRows, Rows(0));
            await account.SyncFavoritesNowAsync(token);
            Check(account.FavoritesSyncStatus.HasSnapshot && account.FavoritesSyncStatus.Count == 0 && account.FavoritesSyncStatus.Error == null,
                "Manual recovery distinguishes genuine emptiness");
            folders = await account.ListFoldersAsync(token);
            account.SelectFolder(folders.Single());
            await Wait(() => folderReads > 0 && account.FavoritesSyncStatus.Count == 1, "Selecting a folder immediately syncs it");
            Check(!account.FavoritesSyncStatus.IsPartial, "Selected folder is complete once its endpoint reaches IsEnd");
            account.StopFavoritesSync();
            var postShutdown = folderReads;
            account.StartFavoritesSync();
            await Task.Delay(330);
            Check(postShutdown == folderReads, "Terminal shutdown stops even if Start is called again");
            var restored = new ZhihuAccountService(dir, api);
            restored.StartFavoritesSync();
            await Wait(() => restored.FavoritesSyncStatus.HasSnapshot && folderReads > postShutdown, "New process refreshes saved scope automatically");
            restored.Disconnect();
            Check(!restored.FavoritesSyncStatus.HasSnapshot && restored.FavoritesSyncStatus.Error == null, "Account disconnect clears personal data and errors");
            restored.StopFavoritesSync();
        }

        public static void Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-favorites-sync-" + Guid.NewGuid().ToString("N"));
            try { Run(dir).GetAwaiter().GetResult(); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            Console.WriteLine("Zhihu favorites sync passed: proactive reads, polling, shared lookups, scoped replacement, stale/error handling, restart and shutdown.");
        }
    }
}
