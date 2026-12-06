using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    // One instance is shared by settings, both chat surfaces and the idle card.
    internal sealed partial class ZhihuAccountService
    {
        private sealed class Account
        {
            public string EncryptedSecret { get; set; }
            public string FolderId { get; set; }
            public string FolderTitle { get; set; }
            public Dictionary<string, bool> ProfilePermissions { get; set; }
            public string WebOwner { get; set; }
            public string SiteOwner { get; set; }
            public string SiteGrant { get; set; }
            internal Account Copy() { return (Account)MemberwiseClone(); }
        }

        private readonly object gate = new object();
        private readonly string file;
        private readonly ZhihuOfficialClient client;
        private readonly Func<string> browserDataDirectory;
        internal string BrowserDataDirectory { get { return browserDataDirectory(); } }
        private Account account = new Account();
        private List<ZhihuFolder> knownFolders = new List<ZhihuFolder>();
        private int revision, connectionAttempt, topicIndex;
        private readonly List<string> displayed = new List<string>();
        private CancellationTokenSource lifetime = new CancellationTokenSource();

        internal ZhihuAccountService(string directory, ZhihuOfficialClient client)
            : this(directory, client, TimeSpan.FromMinutes(5)) { }

        internal ZhihuAccountService(string directory, ZhihuOfficialClient client, TimeSpan favoritesInterval, Func<string> browserDirectory = null)
        {
            if (favoritesInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException("favoritesInterval");
            syncInterval = favoritesInterval;
            browserDataDirectory = browserDirectory ?? (() => directory);
            file = Path.Combine(directory, "zhihu-account.json");
            this.client = client;
            if (!File.Exists(file)) return;
            try
            {
                if (new FileInfo(file).Length <= 64 * 1024)
                    account = new JavaScriptSerializer().Deserialize<Account>(File.ReadAllText(file, Encoding.UTF8)) ?? new Account();
            }
            catch (ArgumentException) { }  // Settings can replace an unreadable account without blocking ordinary chat.
            catch (InvalidOperationException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal bool IsConnected { get { lock (gate) return !String.IsNullOrEmpty(account.EncryptedSecret); } }
        internal int Revision { get { lock (gate) return revision; } }
        internal string SelectedFolderId { get { lock (gate) return account.FolderId; } }
        internal string SelectedFolderTitle { get { lock (gate) return account.FolderTitle; } }
        internal event Action Changed;

        internal async Task<List<ZhihuFolder>> ConnectAsync(string secret, CancellationToken token)
        {
            int attempt;
            bool sameKey;
            lock (gate) {
                CheckRunning(); token.ThrowIfCancellationRequested(); attempt = ++connectionAttempt;
                try { sameKey = IsConnected && String.Equals((secret ?? "").Trim(), CompanionService.UnprotectKey(account.EncryptedSecret), StringComparison.Ordinal); }
                catch (InvalidDataException) { sameKey=false; }
                catch (InvalidOperationException) { sameKey=false; }
                // Re-entering a known secret cannot grant access to closed favorites.
                if (sameKey && !ProfileAccess("favorites")) return new List<ZhihuFolder>();
            }
            var folders = await client.ListFoldersAsync(secret, token).ConfigureAwait(false);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (attempt != connectionAttempt) throw new OperationCanceledException();
                // Reading and website permissions, selected folder and historical scope
                // belong to the saved credential. A new DPAPI ciphertext also changes that scope.
                var replacement = sameKey ? account : new Account { EncryptedSecret = CompanionService.ProtectKey(secret) };
                if (!sameKey) Save(replacement);
                ResetTo(replacement);
                knownFolders = folders.ToList();
            }
            NotifyChange();
            return folders;
        }

        internal Task<List<ZhihuFolder>> ListFoldersAsync(CancellationToken token)
        {
            return Read(async (current, secret, cancel) => {
                RequireProfileAccess("favorites");
                var folders = await client.ListFoldersAsync(secret, cancel).ConfigureAwait(false);
                lock (gate) { cancel.ThrowIfCancellationRequested(); knownFolders = folders.ToList(); }
                return folders;
            }, token);
        }

        internal void SelectFolder(ZhihuFolder folder)
        {
            lock (gate)
            {
                if (!IsConnected) throw new InvalidOperationException("请先连接知乎。");
                var selected = folder == null ? null : knownFolders.FirstOrDefault(f => f.Id == folder.Id);
                if (folder != null && selected == null) throw new InvalidOperationException("请刷新列表后重新选择收藏夹。");
                if (account.FolderId == (selected == null ? null : selected.Id)) return;
                var updated = account.Copy();
                updated.FolderId = selected == null ? null : selected.Id;
                updated.FolderTitle = selected == null ? null : selected.Title;
                Save(updated);
                ResetTo(updated);
                ++connectionAttempt;
            }
            NotifyChange();
        }

        internal void Disconnect()
        {
            lock (gate)
            {
                if (File.Exists(file)) File.Delete(file);
                ++connectionAttempt;
                ResetTo(new Account());
                knownFolders.Clear();
            }
            NotifyChange();
        }

        private void Save(Account value)
        {
            CompanionService.Persist(file, Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(value)));
        }

        private void ResetTo(Account updated)
        {
            account = updated;
            revision++;
            ResetProfileReads();
            ResetFavoritesSync();
            topicIndex = 0;
            displayed.Clear();
            lifetime.Cancel();
            lifetime.Dispose();
            lifetime = new CancellationTokenSource();
        }

        private void NotifyChange()
        {
            ScheduleFirstSync();
            var changed = Changed;
            if (changed != null) changed();
            NotifyFavoritesSync();
        }

        private async Task<T> Read<T>(Func<Account, string, CancellationToken, Task<T>> fetch, CancellationToken token,
            int? expectedRevision = null, bool invalidateAuthorization = true)
        {
            Account current;
            int binding;
            CancellationTokenSource request;
            lock (gate)
            {
                CheckRunning();
                if (expectedRevision.HasValue && (revision != expectedRevision.Value || ReadingScope == null))
                    throw new OperationCanceledException();
                if (!IsConnected) throw new InvalidOperationException("请先到「设置 → 知乎」连接你的账号。");
                current = account;
                binding = revision;
                request = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            }
            using (request)
            {
                request.Token.ThrowIfCancellationRequested();
                try
                {
                    var result = await fetch(current, CompanionService.UnprotectKey(current.EncryptedSecret), request.Token).ConfigureAwait(false);
                    request.Token.ThrowIfCancellationRequested();
                    lock (gate)
                    {
                        if (binding != revision)
                        {
                            if (Object.ReferenceEquals(current, account) && syncError is ZhihuAuthorizationException)
                                throw new InvalidOperationException(syncError.Message);
                            throw new OperationCanceledException();
                        }
                    }
                    return result;
                }
                catch (ZhihuAuthorizationException error)
                {
                    if (invalidateAuthorization) InvalidateCredentials(binding, error);
                    throw;
                }
            }
        }

        internal Task<List<ZhihuPost>> FavoritesAsync(string query, CancellationToken token)
        {
            var terms = Regex.Split((query ?? "").Trim(), @"[\s，、,]+").Where(s => s.Length > 0).ToArray();
            return Read(async (current, secret, cancel) => {
                var posts = await GetSyncedFavorites(current, false, cancel).ConfigureAwait(false);
                return posts.Where(p => terms.All(term => (p.Title + " " + p.Summary + " " + p.Author)
                    .IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            }, token);
        }

        internal Task<ZhihuPostPage> BrowseAsync(string offset, CancellationToken token)
        {
            return Read(async (current, secret, cancel) => {
                RequireProfileAccess("favorites");
                if (!String.IsNullOrEmpty(current.FolderId))
                    return await client.GetFolderPageAsync(secret, current.FolderId, offset, cancel).ConfigureAwait(false);
                return new ZhihuPostPage { Items = await client.RecentAsync(secret, cancel).ConfigureAwait(false), IsEnd = true };
            }, token);
        }

        internal Task<List<WebSearchHit>> GlobalSearchAsync(string query, CancellationToken token)
        {
            // A credential may have user-data access without the global-search entitlement.
            return Read((current, secret, cancel) => client.GlobalSearchAsync(secret, query, cancel),
                token, invalidateAuthorization: false);
        }

        internal Task<List<ZhihuPost>> SearchAsync(string query, CancellationToken token)
        {
            // A missing search entitlement does not revoke access to separate account APIs.
            return Read((current, secret, cancel) => client.SearchAsync(secret, query, cancel), token,
                invalidateAuthorization: false);
        }

        internal Task<List<ZhihuPost>> RecommendAsync(string query, CancellationToken token)
        {
            if (!String.IsNullOrWhiteSpace(query)) return SearchAsync(query, token);
            return Read(async (current, secret, cancel) => {
                var saved = await GetSyncedFavorites(current, false, cancel).ConfigureAwait(false);
                string topic;
                lock (gate)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (saved.Count == 0) return new List<ZhihuPost>();
                    // A different saved title provides a new search topic on each visit.
                    topic = saved[topicIndex % saved.Count].Title;
                    topicIndex = (topicIndex + 1) % saved.Count;
                }
                var results = await client.SearchAsync(secret, topic, cancel).ConfigureAwait(false);
                var existing = new HashSet<string>(saved.Select(p => ZhihuOfficialClient.PostKey(p.Url)));
                return results.Where(p => !existing.Contains(ZhihuOfficialClient.PostKey(p.Url))).ToList();
            }, token);
        }

        // A search hit is not an exposure. Record only the source about to be shown on this device.
        internal ZhihuPost TakeForCard(List<ZhihuPost> posts, int expectedRevision)
        {
            lock (gate)
            {
                if (revision != expectedRevision || !IsConnected) return null;
                var post = posts.OrderBy(p => displayed.IndexOf(ZhihuOfficialClient.PostKey(p.Url))).FirstOrDefault();
                if (post == null) return null;
                var key = ZhihuOfficialClient.PostKey(post.Url);
                displayed.Remove(key);
                displayed.Add(key);
                if (displayed.Count > 40) displayed.RemoveAt(0);
                return post;
            }
        }
    }
}
