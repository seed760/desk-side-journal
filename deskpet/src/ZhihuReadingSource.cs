using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class ReadingSource
    {
        internal string Scope;
        internal int Revision;
        internal List<ZhihuPost> Favorites;
    }

    internal sealed partial class ZhihuAccountService
    {
        private Account scopeAccount;
        private string scopeKey;

        // The existing encrypted binding is stable over restarts. A new login starts
        // a fresh notebook, even if someone reuses the same computer and character.
        internal string ReadingScope
        {
            get
            {
                lock (gate)
                {
                    if (syncStopped || !IsConnected || syncError is ZhihuAuthorizationException) return null;
                    if (!Object.ReferenceEquals(scopeAccount, account))
                    {
                        using (var sha = SHA256.Create())
                        {
                            var bytes = Encoding.UTF8.GetBytes(account.EncryptedSecret + "|" + account.FolderId);
                            scopeKey = Convert.ToBase64String(sha.ComputeHash(bytes));
                        }
                        scopeAccount = account;
                    }
                    return scopeKey;
                }
            }
        }

        internal ReadingSource CaptureReadingSource()
        {
            lock (gate)
                return new ReadingSource { Scope = ReadingScope, Revision = revision,
                    Favorites = favorites == null ? new List<ZhihuPost>() : favorites.ToList() };
        }

        internal Task<List<ZhihuPost>> SearchForReading(int expectedRevision, string topic, CancellationToken token)
        {
            return Read((current, secret, cancel) => client.SearchAsync(secret, topic, cancel), token, expectedRevision);
        }
    }
}
