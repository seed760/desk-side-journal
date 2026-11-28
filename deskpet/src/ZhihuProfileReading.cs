using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed partial class ZhihuReadingService
    {
        private bool Permitted(ReadingEntry entry)
        {
            return (entry.ProfileSource == null || companion.Zhihu.ProfileAccess(entry.ProfileSource)) &&
                (entry.ProfileSource != "activities" || entry.ActivitySource != null && companion.Zhihu.ProfileAccess(entry.ActivitySource));
        }

        private async Task<ReadingResult> TryProfileAsync(ReadingVisit visit,List<ReadingTopic> topics,CancellationToken token)
        {
            ZhihuProfileSource source;
            lock (gate)
            {
                if (!Current(visit)) throw new OperationCanceledException();
                var ledger = Load();
                if (ReadingRequests(ledger) >= SearchLimit || ledger.RetryAfterTicks > clock().Ticks) return null;
                source = companion.Zhihu.NextProfileSource();
                if (source == null) return null;
                ReserveDiscoveryCall(ledger);
            }
            List<ZhihuPost> rows;
            try {
                rows = await companion.Zhihu.ReadProfileSourceAsync(source.Key,token,visit.Source.Revision).ConfigureAwait(false);
            }
            catch (Exception ex) {
                if (!(ex is InvalidOperationException || ex is TimeoutException || ex is IOException || ex is WebException)) throw;
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Current(visit)) throw new OperationCanceledException();
                    if (ex is ZhihuQuotaException)
                    {
                        var ledger = Load();
                        ledger.RetryAfterTicks = clock().AddHours(1).Ticks;
                        Save(ledger);
                    }
                }
                return null;
            }
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (!Current(visit)) throw new OperationCanceledException();
                var ledger = Load();
                var recent = ledger.Entries.Where(e => e.Scope == visit.Scope).ToList();
                // Leave room for her own interests and public recommendations as well.
                if (recent.Count > 0 && recent.Last().ProfileSource != null) return null;
                var posts = rows.Where(p => ZhihuOfficialClient.IsPostUrl(p.Url)).ToList();
                var post = Choose(posts,visit,topics,ledger);
                if (post == null && rows.Count > 0) {
                    // A followee or a column is a source of topics, not a post to quote as if she read it.
                    // Short labels are already public on Zhihu. The next search still uses its usual budget.
                    string title = rows.First().Title;
                    if (!String.IsNullOrWhiteSpace(title) && title.Length <= 36 && !title.Any(Char.IsControl))
                        topics.Insert(0,new ReadingTopic { Query=title, Source="主人的" + source.Label,
                            ProfileSource=source.Key, ActivitySource=rows[0].ActivitySource });
                    return null;
                }
                if (post == null) return null;
                return Record(visit,ledger,recent,new ReadingTopic { Query=source.Label, Source="主人的知乎主页" },
                    topics,post,source.Key);
            }
        }
    }
}
