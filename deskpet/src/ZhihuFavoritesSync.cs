using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class ZhihuFavoritesSyncStatus
    {
        internal readonly bool HasSnapshot, IsSyncing, IsPartial;
        internal readonly int Count;
        internal readonly DateTime? UpdatedUtc;
        internal readonly string Error;

        internal ZhihuFavoritesSyncStatus(bool hasSnapshot, bool syncing, bool partial, int count, DateTime? updated, string error)
        {
            HasSnapshot = hasSnapshot; IsSyncing = syncing; IsPartial = partial; Count = count; UpdatedUtc = updated; Error = error;
        }
    }

    internal sealed partial class ZhihuAccountService
    {
        private readonly TimeSpan syncInterval;
        private List<ZhihuPost> favorites;
        private bool favoritesPartial, syncStopped;
        private DateTime? lastSyncUtc;
        private DateTime nextSyncUtc;
        private Exception syncError;
        private Timer syncTimer;
        private Task pendingSync;

        internal event Action FavoritesSyncChanged;
        internal ZhihuFavoritesSyncStatus FavoritesSyncStatus
        {
            get
            {
                lock (gate) return new ZhihuFavoritesSyncStatus(favorites != null, pendingSync != null, favoritesPartial,
                    favorites == null ? 0 : favorites.Count, lastSyncUtc, syncError == null ? null : syncError.Message);
            }
        }

        internal void StartFavoritesSync()
        {
            lock (gate)
            {
                if (syncStopped || syncTimer != null) return;
                syncTimer = new Timer(PollFavorites, null, Timeout.Infinite, Timeout.Infinite);
                ScheduleFirstSync();
            }
        }

        internal void StopFavoritesSync()
        {
            lock (gate)
            {
                if (syncStopped) return;
                syncStopped = true;
                ++connectionAttempt;
                ++revision;
                if (syncTimer != null) syncTimer.Dispose();
                syncTimer = null;
                ResetFavoritesSync();
                lifetime.Cancel();
            }
        }

        private void CheckRunning()
        {
            if (syncStopped) throw new OperationCanceledException();
        }

        private void ResetFavoritesSync()
        {
            favorites = null;
            favoritesPartial = false;
            lastSyncUtc = null;
            syncError = null;
            pendingSync = null;
            nextSyncUtc = DateTime.MinValue;
        }

        private void ScheduleFirstSync()
        {
            lock (gate)
            {
                if (syncTimer != null) syncTimer.Change(IsConnected && ProfileAccess("favorites") ? 0 : Timeout.Infinite, Timeout.Infinite);
            }
        }

        private void NotifyFavoritesSync()
        {
            var changed = FavoritesSyncChanged;
            if (changed != null) changed();
        }

        // A one-shot timer is rearmed only after a read finishes. Manual refresh, chat and
        // idle polling join the same request. Each successful read also postpones the timer.
        private void PollFavorites(object state)
        {
            lock (gate)
            {
                if (syncStopped || !IsConnected || !ProfileAccess("favorites") || syncError is ZhihuAuthorizationException) return;
                var remaining = nextSyncUtc - DateTime.UtcNow;
                if (pendingSync == null && remaining > TimeSpan.Zero)
                    syncTimer.Change(remaining, Timeout.InfiniteTimeSpan);
                else BeginSync();
            }
        }

        private Task BeginSync()
        {
            // Called under gate. Queue decryption and HTTP work off the WPF dispatcher.
            if (pendingSync == null)
            {
                var current = account;
                int binding = revision;
                var token = lifetime.Token;
                pendingSync = Task.Run(() => RefreshSnapshot(current, binding, token));
            }
            return pendingSync;
        }

        private async Task RefreshSnapshot(Account current, int binding, CancellationToken token)
        {
            List<ZhihuPost> replacement = null;
            bool partial = false;
            Exception failure = null;
            try
            {
                token.ThrowIfCancellationRequested();
                NotifyFavoritesSync();
                string secret = CompanionService.UnprotectKey(current.EncryptedSecret);
                if (String.IsNullOrEmpty(current.FolderId))
                {
                    replacement = (await client.RecentAsync(secret, token).ConfigureAwait(false)).Take(20).ToList();
                    // The recent endpoint exposes a window, not total collection coverage.
                    partial = true;
                }
                else
                {
                    replacement = new List<ZhihuPost>();
                    string offset = "0";
                    for (int i = 0; i < 3; i++)
                    {
                        var page = await client.GetFolderPageAsync(secret, current.FolderId, offset, token).ConfigureAwait(false);
                        replacement.AddRange(page.Items.Take(50));
                        partial = !page.IsEnd;
                        if (!partial || page.NextOffset == null) break;
                        offset = page.NextOffset;
                    }
                    replacement = replacement.GroupBy(p => ZhihuOfficialClient.PostKey(p.Url)).Select(g => g.First()).ToList();
                }
            }
            catch (OperationCanceledException error)
            {
                if (token.IsCancellationRequested) return;
                failure = error;
            }
            catch (Exception error) { failure = error; }

            bool revoke = failure is ZhihuAuthorizationException;
            lock (gate)
            {
                if (binding != revision || token.IsCancellationRequested) return;
                pendingSync = null;
                syncError = failure;
                if (failure == null)
                {
                    favorites = replacement;
                    favoritesPartial = partial;
                    lastSyncUtc = DateTime.UtcNow;
                }
                if (revoke) ClearRevokedSnapshot();
                else
                {
                    if (failure is ZhihuSourceUnavailableException)
                    {
                        favorites = null;
                        favoritesPartial = false;
                        lastSyncUtc = null;
                    }
                    TimeSpan delay = failure is ZhihuQuotaException ? TimeSpan.FromMinutes(30) : syncInterval;
                    nextSyncUtc = DateTime.UtcNow.Add(delay);
                    if (syncTimer != null) syncTimer.Change(delay, Timeout.InfiniteTimeSpan);
                }
            }
            if (revoke) NotifyAccessRevoked();
            NotifyFavoritesSync();
        }

        private void ClearRevokedSnapshot()
        {
            ++revision;
            pendingSync = null;
            favorites = null;
            lastSyncUtc = null;
            favoritesPartial = false;
            nextSyncUtc = DateTime.MaxValue;
            knownFolders.Clear();
            displayed.Clear();
            if (syncTimer != null) syncTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        private void NotifyAccessRevoked() { var changed = Changed; if (changed != null) changed(); }

        private void InvalidateCredentials(int binding, ZhihuAuthorizationException error)
        {
            lock (gate)
            {
                if (binding != revision || syncStopped || syncError is ZhihuAuthorizationException) return;
                syncError = error;
                ClearRevokedSnapshot();
            }
            NotifyAccessRevoked();
            NotifyFavoritesSync();
        }

        internal async Task SyncFavoritesNowAsync(CancellationToken token)
        {
            Account current;
            lock (gate) current = account;
            await GetSyncedFavorites(current, true, token).ConfigureAwait(false);
        }

        private async Task<List<ZhihuPost>> GetSyncedFavorites(Account current, bool force, CancellationToken token)
        {
            Task sync;
            lock (gate)
            {
                CheckRunning();
                token.ThrowIfCancellationRequested();
                RequireProfileAccess("favorites");
                if (!Object.ReferenceEquals(account, current)) throw new OperationCanceledException();
                if (!IsConnected) throw new InvalidOperationException("请先到「设置 → 知乎」连接你的账号。");
                if (!force && pendingSync == null && DateTime.UtcNow < nextSyncUtc) return AvailableSnapshot(false);
                sync = BeginSync();
            }
            if (token.CanBeCanceled && !sync.IsCompleted)
            {
                // The caller can leave while another view or the timer still needs this snapshot.
                var leave = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (token.Register(() => leave.TrySetResult(true)))
                    await Task.WhenAny(sync, leave.Task).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            await sync.ConfigureAwait(false);
            lock (gate)
            {
                CheckRunning();
                token.ThrowIfCancellationRequested();
                if (!Object.ReferenceEquals(account, current)) throw new OperationCanceledException();
                return AvailableSnapshot(force);
            }
        }

        private List<ZhihuPost> AvailableSnapshot(bool force)
        {
            if (syncError != null && (force || favorites == null)) throw new InvalidOperationException(syncError.Message, syncError);
            return favorites;
        }
    }
}
