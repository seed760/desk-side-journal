using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class ZhihuProfileSource
    {
        internal readonly string Key, Label;
        internal readonly bool Web;
        internal ZhihuProfileSource(string key, string label, bool web = false)
        { Key = key; Label = label; Web = web; }
    }

    internal sealed class ProfileWebPage
    {
        public string Owner { get; set; }
        public List<ZhihuPost> Items { get; set; }
        public string Next { get; set; }
    }

    internal sealed partial class ZhihuAccountService
    {
        internal static readonly ZhihuProfileSource[] ProfileSources = {
            new ZhihuProfileSource("favorites","收藏"), new ZhihuProfileSource("activities","动态",true),
            new ZhihuProfileSource("answer","回答"), new ZhihuProfileSource("zvideo","视频"),
            new ZhihuProfileSource("question","提问"), new ZhihuProfileSource("article","文章"),
            new ZhihuProfileSource("columns","专栏",true), new ZhihuProfileSource("pin","想法"),
            new ZhihuProfileSource("highlights","划线",true), new ZhihuProfileSource("votes","赞同",true),
            new ZhihuProfileSource("followees","关注的用户"), new ZhihuProfileSource("subscriptions","订阅的问题",true),
            new ZhihuProfileSource("followedTopics","关注的话题",true), new ZhihuProfileSource("followedColumns","关注的专栏",true),
            new ZhihuProfileSource("followedCollections","关注的收藏夹",true)
        };
        private sealed class ProfileState
        {
            internal string Next, Status;
            internal int Polls, Sample;
            internal List<ZhihuPost> Rows = new List<ZhihuPost>();
            internal List<ZhihuPost> RecentlyObserved = new List<ZhihuPost>();
            internal DateTime FreshUntil, LastReadUtc;
            internal readonly SemaphoreSlim Request = new SemaphoreSlim(1, 1);
        }
        private readonly Dictionary<string,ProfileState> profileStates = new Dictionary<string,ProfileState>();
        private int profileRound, profileTurn;
        internal Func<string,string,string,string,string,int,CancellationToken,Task<ProfileWebPage>> ProfileWebRead = ZhihuProfileWeb.ReadAsync;

        internal string ProfileWebOwner { get { lock (gate) return account.WebOwner; } }
        internal static bool UsesWebProfile(string[] keys)
        { return keys != null && ProfileSources.Any(s => s.Web && keys.Contains(s.Key)); }

        internal bool ProfileAccess(string key)
        {
            lock (gate)
            {
                bool enabled;
                return account.ProfilePermissions != null && account.ProfilePermissions.TryGetValue(key, out enabled) ? enabled : key == "favorites";
            }
        }

        private void RequireProfileAccess(string key)
        {
            if (!ProfileAccess(key))
                throw new InvalidOperationException("请先在「设置 → 知乎」允许查看" + ProfileSources.First(s => s.Key == key).Label + "。");
        }

        private void ResetProfileReads() { profileStates.Clear(); profileRound = profileTurn = 0; }

        // Use only snapshots already read by this account. A speaking opportunity
        // never starts another website visit or expands the enabled profile columns.
        internal List<DesktopOccasion> RecentProfileOccasions(DateTime now)
        {
            lock (gate) {
                var result = new List<DesktopOccasion>();
                string scope = ReadingScope;
                if (scope == null) return result;
                foreach (var section in ProfileSources.Where(s => ProfileAccess(s.Key))) {
                    IEnumerable<ZhihuPost> rows;
                    DateTime seen;
                    if (section.Key == "favorites") {
                        if (favorites == null || !lastSyncUtc.HasValue || syncError != null) continue;
                        seen = lastSyncUtc.Value;
                        rows = favorites;
                    } else {
                        ProfileState state;
                        if (!profileStates.TryGetValue(section.Key,out state) || state.LastReadUtc==default(DateTime)) continue;
                        seen = state.LastReadUtc;
                        rows = state.RecentlyObserved;
                    }
                    if (seen > now || now-seen > TimeSpan.FromHours(2)) continue;
                    foreach (var row in rows.Where(p => p != null && ZhihuOfficialClient.IsChatSourceUrl(p.Url)).Take(3)) {
                        if (section.Key=="activities" && (String.IsNullOrEmpty(row.ActivitySource) || row.ActivitySource=="activities" ||
                            row.ActivitySource=="votes" || !ProfileAccess(row.ActivitySource))) continue;
                        var title = DesktopOccasion.ShortLabel(row.Title,21);
                        if (title == null) continue;
                        var access = ReadingAccess.From(new ReadingEntry { ProfileSource=section.Key,ActivitySource=row.ActivitySource,ProfileWebOwner=account.WebOwner });
                        if (!ReadingAccess.Allowed(access,this)) continue;
                        string key = ZhihuOfficialClient.PostKey(row.Url) ?? row.Url;
                        var subject = section.Label+"里有「"+title+"」。";
                        result.Add(new DesktopOccasion("profile",scope+"|"+key,subject,"聊到过知乎主页中已经读到的一项内容。") {
                            Post=row, Binding=scope, Access=access, AccountRevision=Revision,
                            Cue="获准看到的知乎主页栏目「"+section.Label+"」里有一条记录，仅知道它在清单上"
                        });
                    }
                }
                return result;
            }
        }

        internal void SetProfileAccess(string key, bool allowed)
        {
            if (!ProfileSources.Any(s => s.Key == key)) throw new ArgumentException("未知的主页栏目。");
            SetProfilePermissions(new[] { key }, allowed);
        }

        internal void SetAllProfileAccess(bool allowed)
        { SetProfilePermissions(ProfileSources.Select(s => s.Key).ToArray(), allowed); }

        private void SetProfilePermissions(string[] keys, bool allowed)
        {
            lock (gate)
            {
                CheckRunning();
                if (!IsConnected) throw new InvalidOperationException("请先连接知乎账号。");
                if (keys.All(key => allowed == ProfileAccess(key))) return;
                var permissions = account.ProfilePermissions == null ? new Dictionary<string,bool>() :
                    new Dictionary<string,bool>(account.ProfilePermissions);
                foreach (var key in keys) permissions[key] = allowed;
                var updated = new Account { EncryptedSecret = account.EncryptedSecret, FolderId = account.FolderId,
                    FolderTitle = account.FolderTitle, WebOwner = account.WebOwner, ProfilePermissions = permissions };
                // Forget the browser-account pairing when every browser-backed permission is withdrawn.
                if (!ProfileSources.Any(s => s.Web && permissions.ContainsKey(s.Key) && permissions[s.Key])) updated.WebOwner = null;
                Save(updated);
                ResetTo(updated);
                if (!ProfileAccess("favorites")) knownFolders.Clear();
                connectionAttempt++;
            }
            NotifyChange();
        }

        internal string ProfileSourceStatus(string key)
        {
            lock (gate)
            {
                if (!ProfileAccess(key)) return "已关闭";
                if (key == "favorites") {
                    var sync = FavoritesSyncStatus;
                    return sync.Error ?? (sync.HasSnapshot ? "已读 " + sync.Count + " 条" : "等待同步");
                }
                ProfileState state;
                return profileStates.TryGetValue(key, out state) && state.Status != null ? state.Status : "等待查看";
            }
        }

        // Rotate authoring, follows and subscriptions. Every third opportunity samples approvals.
        internal ZhihuProfileSource NextProfileSource()
        {
            lock (gate)
            {
                if (!IsConnected) return null;
                var normal = ProfileSources.Where(s => s.Key != "votes" && s.Key != "favorites" && ProfileAccess(s.Key)).ToArray();
                bool votes = ProfileAccess("votes");
                if (votes && (normal.Length == 0 || profileTurn++ % 3 == 0)) return ProfileSources.First(s => s.Key == "votes");
                return normal.Length == 0 ? null : normal[profileRound++ % normal.Length];
            }
        }

        internal Task<List<ZhihuPost>> ReadProfileSourceAsync(string key, CancellationToken token)
        { return ReadProfileSourceAsync(key, token, null); }

        internal async Task<List<ZhihuPost>> ReadProfileSourceAsync(string key, CancellationToken token, int? expectedRevision)
        {
            var source = ProfileSources.FirstOrDefault(s => s.Key == key);
            if (source == null) throw new ArgumentException("未知的主页栏目。");
            RequireProfileAccess(key);
            if (key == "favorites") return await FavoritesAsync("",token).ConfigureAwait(false);
            return await Read(async (current,secret,cancel) => {
                ProfileState state;
                lock (gate)
                {
                    cancel.ThrowIfCancellationRequested();
                    RequireProfileAccess(key);
                    if (!profileStates.TryGetValue(key,out state)) profileStates.Add(key,state = new ProfileState());
                }
                await state.Request.WaitAsync(cancel).ConfigureAwait(false);
                try
                {
                    string cursor;
                    lock (gate)
                    {
                        cancel.ThrowIfCancellationRequested();
                        // A website read must recheck the logged-in browser identity, including on a cache hit.
                        if (!source.Web && state.FreshUntil > DateTime.UtcNow) return state.Rows.ToList();
                        cursor = (state.Polls % 4 == 3) ? null : state.Next;
                    }
                    var page = await FetchProfilePage(current,secret,source,cursor,state.Sample,cancel).ConfigureAwait(false);
                    var items = page.Items;
                    var next = page.NextOffset;
                    lock (gate)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (!ReferenceEquals(account,current)) throw new OperationCanceledException();
                        state.Polls++;
                        if (state.Polls % 4 != 0 || state.Next == null) state.Next = next;
                        if (key == "votes") { state.Rows = items.Take(2).ToList(); state.Sample += 2; }
                        else
                        {
                            // A first-page refresh removes obsolete entries for single-page categories.
                            var old = next == null && cursor == null ? Enumerable.Empty<ZhihuPost>() : state.Rows;
                            state.Rows = items.Concat(old).GroupBy(p => p.Url,StringComparer.OrdinalIgnoreCase)
                                .Select(g => g.First()).Take(120).ToList();
                        }
                        state.RecentlyObserved = items.Take(key == "votes" ? 2 : 20).ToList();
                        state.LastReadUtc = DateTime.UtcNow;
                        state.FreshUntil = state.LastReadUtc.AddMinutes(5);
                        state.Status = String.Format("{0:HH:mm} · {1} {2} 条",BeijingTime.Now,key == "votes" ? "抽看" : "已读",state.Rows.Count);
                        return state.Rows.ToList();
                    }
                }
                catch (Exception ex)
                {
                    lock (gate) {
                        if (!cancel.IsCancellationRequested) {
                            state.Status = ex.Message;
                            state.LastReadUtc = default(DateTime);
                            if (source.Web) { state.Rows.Clear(); state.Next = null; }
                        }
                    }
                    throw;
                }
                finally { state.Request.Release(); }
            },token,expectedRevision,false).ConfigureAwait(false);
        }

        private async Task<ZhihuPostPage> FetchProfilePage(Account current, string secret, ZhihuProfileSource source,
            string cursor, int sample, CancellationToken cancel)
        {
            RequireProfileAccess(source.Key);
            if (!source.Web) return await client.ProfilePageAsync(secret,source.Key,cursor,cancel).ConfigureAwait(false);
            string owner, allowed;
            lock (gate) {
                cancel.ThrowIfCancellationRequested();
                owner = current.WebOwner;
                allowed = String.Join(",", ProfileSources.Where(s => ProfileAccess(s.Key)).Select(s => s.Key));
            }
            var result = await ProfileWebRead(BrowserDataDirectory,source.Key,cursor,allowed,owner,sample,cancel).ConfigureAwait(false);
            lock (gate) {
                cancel.ThrowIfCancellationRequested();
                if (result == null || !ZhihuProfileWeb.IsPerson(result.Owner)) throw new InvalidOperationException("请先在内置知乎页面登录本人账号。");
                if ((owner != null && owner != result.Owner) || (current.WebOwner != null && current.WebOwner != result.Owner))
                    throw new InvalidOperationException("内置网页的登录账号已变化。请切回原账号，或关闭全部网页栏目后为当前账号重新授权。");
                if (current.WebOwner == null) {
                    current.WebOwner = result.Owner;
                    try { Save(current); } catch { current.WebOwner = null; throw; }
                }
            }
            var items = result.Items ?? new List<ZhihuPost>();
            if (source.Key == "activities")
                items = items.Where(p => p != null && ProfileSources.Any(s => s.Key == p.ActivitySource &&
                    s.Key != "activities" && s.Key != "votes") && ProfileAccess(p.ActivitySource)).ToList();
            return new ZhihuPostPage { Items = items, NextOffset = result.Next, IsEnd = result.Next == null };
        }
    }
}
