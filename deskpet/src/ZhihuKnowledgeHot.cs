using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed partial class ZhihuKnowledgeService
    {
        private readonly ZhihuAccountService account;
        private List<ZhihuKnowledgeCard> pageHot = new List<ZhihuKnowledgeCard>();
        private List<ZhihuKnowledgeCard> officialHot = new List<ZhihuKnowledgeCard>();
        private DateTime pageHotUntil, officialHotUntil, hotRetry;
        private int hotRevision = -1;
        private Task hotRefresh = Task.FromResult(true);

        internal Task PendingHotRefresh { get { lock (gate) return hotRefresh; } }

        internal void AcceptHotPage(IEnumerable<ZhihuKnowledgeCard> cards)
        {
            var clean = NormalizeHot(cards);
            if (clean.Count == 0) return;
            lock (gate)
            {
                pageHot = clean;
                pageHotUntil = utcNow().AddHours(3);
            }
        }

        private static List<ZhihuKnowledgeCard> NormalizeHot(IEnumerable<ZhihuKnowledgeCard> cards)
        {
            return cards.Where(card => card != null && ZhihuOfficialClient.IsPostUrl(card.Url) &&
                    !String.IsNullOrWhiteSpace(card.Title) && !String.IsNullOrWhiteSpace(card.Text))
                .Select(card => new ZhihuKnowledgeCard {
                    Url = new Uri(card.Url).GetLeftPart(UriPartial.Path).TrimEnd('/'),
                    Title = Limit(Plain(card.Title), 200), Text = Limit(Plain(card.Text), 64),
                    Author = Limit(Plain(card.Author ?? ""), 80), SourceLabel = "知乎热榜 · 摘录"
                })
                .Where(card => card.Text.Length >= 12 && card.Title.Length > 0 &&
                    !card.Title.StartsWith(card.Text.TrimEnd('…'), StringComparison.Ordinal))
                .GroupBy(card => ZhihuOfficialClient.PostKey(card.Url), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).Take(20).ToList();
        }

        private static string Limit(string value, int max)
        {
            return value.Length <= max ? value : value.Substring(0, max - 1) + "…";
        }

        private ZhihuKnowledgeCard HotCard(DateTime now, bool preview)
        {
            Func<ZhihuKnowledgeCard,bool> eligible = card => SeenPosition(card.Url) < 0 &&
                (!preview || !declined.Contains(ZhihuOfficialClient.PostKey(card.Url)));
            if (pageHotUntil > now)
            {
                var hot = pageHot.FirstOrDefault(eligible);
                if (hot != null) return hot;
            }
            return account != null && account.Revision == hotRevision && officialHotUntil > now ?
                officialHot.FirstOrDefault(eligible) : null;
        }

        private void BeginHotRefresh(DateTime now, CancellationToken token)
        {
            if (account == null || account.ReadingScope == null || !hotRefresh.IsCompleted || pageHotUntil > now) return;
            int revision = account.Revision;
            if (revision != hotRevision)
            {
                hotRevision = revision;
                officialHot.Clear();
                hotRetry = DateTime.MinValue;
                officialHotUntil = DateTime.MinValue;
            }
            if (now < hotRetry || now < officialHotUntil) return;
            hotRetry = now.AddMinutes(20);
            hotRefresh = Task.Run(() => RefreshHotAsync(revision, token));
        }

        private async Task RefreshHotAsync(int revision, CancellationToken token)
        {
            try
            {
                var posts = await account.HotPostsAsync(revision, token).ConfigureAwait(false);
                var cards = NormalizeHot(posts.Select(post => new ZhihuKnowledgeCard {
                    Url = post.Url, Title = post.Title, Text = post.Summary, Author = post.Author
                }));
                lock (gate)
                {
                    if (token.IsCancellationRequested || revision != account.Revision) return;
                    officialHot = cards;
                    officialHotUntil = utcNow().AddHours(2);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is TimeoutException || error is IOException ||
                    error is HttpRequestException || error is WebException)) throw;
                lock (gate)
                    if (revision == account.Revision && (error is ZhihuQuotaException || error is ZhihuAuthorizationException))
                        hotRetry = utcNow().AddHours(1);
            }
        }
    }
}
