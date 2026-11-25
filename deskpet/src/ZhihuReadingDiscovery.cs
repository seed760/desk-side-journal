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
    internal sealed partial class ZhihuReadingService
    {
        private const string PageTopic = "知乎首页推荐";
        private const string QuestionTopic = "知乎画像荐题";
        private List<ZhihuPost> pagePosts = new List<ZhihuPost>();
        private DateTime pageExpiresUtc;
        private List<ZhihuPost> questions = new List<ZhihuPost>();
        private readonly Dictionary<string, List<ZhihuPost>> questionAnswers = new Dictionary<string, List<ZhihuPost>>();
        private DateTime questionExpiresUtc;
        private DateTime discoveryRetryUtc;

        internal void SetPageRecommendations(IEnumerable<ZhihuKnowledgeCard> cards, int expectedRevision)
        {
            lock (gate)
            {
                if (!enabled || disposed || companion.Zhihu.Revision != expectedRevision || companion.Zhihu.ReadingScope == null) return;
                pagePosts = cards.Where(c => c != null && ZhihuOfficialClient.IsPostUrl(c.Url) &&
                        !String.IsNullOrWhiteSpace(c.Title) && !String.IsNullOrWhiteSpace(c.Text))
                    .Select(c => new ZhihuPost { Title = Clip(c.Title.Trim(), 200), Summary = Clip(c.Text.Trim(), 1200),
                        Author = Clip((c.Author ?? "").Trim(), 80), Url = c.Url })
                    .GroupBy(p => ZhihuOfficialClient.PostKey(p.Url), StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First()).Take(25).ToList();
                pageExpiresUtc = clock().AddHours(3);
            }
        }

        private void ClearDiscovery()
        {
            pagePosts.Clear();
            questions.Clear();
            questionAnswers.Clear();
            pageExpiresUtc = questionExpiresUtc = DateTime.MinValue;
        }

        private static bool IsDiscovery(ReadingEntry entry)
        {
            return entry.Topic == PageTopic || entry.Topic == QuestionTopic;
        }

        private static int ReadingRequests(Ledger ledger) { return ledger.Searches + ledger.DiscoveryCalls; }

        private async Task<ReadingResult> TryDiscoveryAsync(ReadingVisit visit, List<ReadingTopic> topics, CancellationToken token)
        {
            ZhihuPost question;
            bool refresh;
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (!Current(visit)) throw new OperationCanceledException();
                var ledger = Load();
                var recent = ledger.Entries.Where(e => e.Scope == visit.Scope).ToList();
                var last = recent.LastOrDefault();
                if (last != null && IsDiscovery(last)) return null;

                var page = pageExpiresUtc > clock() ? Choose(pagePosts, visit, topics, ledger) : null;
                if (page != null)
                    return Record(visit, ledger, recent, new ReadingTopic { Query = PageTopic, Source = "随手翻翻" }, topics, page);

                // A successful search gives the recommendations the next turn.
                // Keep manual repeated reads responsive and preserve the two API calls
                // needed to discover a question and then fetch a real answer excerpt.
                if (last == null || clock() - last.ReadUtc < TimeSpan.FromMinutes(5) ||
                    clock() - last.ReadUtc > TimeSpan.FromHours(2) || discoveryRetryUtc > clock()) return null;
                refresh = questionExpiresUtc <= clock();
                if (!refresh)
                {
                    var cached = Choose(questionAnswers.Values.SelectMany(x => x).ToList(), visit, topics, ledger);
                    if (cached != null) return RecordQuestionAnswer(visit, topics, ledger, recent, cached);
                }
                if (ledger.RetryAfterTicks > clock().Ticks || ReadingRequests(ledger) + (refresh ? 2 : 1) > SearchLimit) return null;
                question = refresh ? null : NextQuestion();
                if (!refresh && question == null) return null;
                ReserveDiscoveryCall(ledger);
            }

            try
            {
                if (refresh)
                {
                    var recommended = await companion.Zhihu.RecommendedQuestionsAsync(visit.Source.Revision, token).ConfigureAwait(false);
                    lock (gate)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!Current(visit)) throw new OperationCanceledException();
                        questions = recommended;
                        questionAnswers.Clear();
                        questionExpiresUtc = clock().AddHours(3);
                        question = NextQuestion();
                        var ledger = Load();
                        if (question == null || ReadingRequests(ledger) >= SearchLimit) return null;
                        ReserveDiscoveryCall(ledger);
                    }
                }

                var posts = await companion.Zhihu.AnswersForReading(visit.Source.Revision, question, token).ConfigureAwait(false);
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Current(visit)) throw new OperationCanceledException();
                    questionAnswers[ZhihuOfficialClient.PostKey(question.Url)] = posts;
                    var ledger = Load();
                    var post = Choose(posts, visit, topics, ledger);
                    if (post == null) return null;
                    return RecordQuestionAnswer(visit, topics, ledger, ledger.Entries.Where(e => e.Scope == visit.Scope).ToList(), post);
                }
            }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is TimeoutException || error is IOException ||
                    error is HttpRequestException || error is WebException)) throw;
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Current(visit)) throw new OperationCanceledException();
                    discoveryRetryUtc = clock().AddMinutes(error is ZhihuQuotaException || error is ZhihuAuthorizationException ? 60 : 12);
                }
                return null;
            }
        }

        private ZhihuPost NextQuestion()
        {
            return questions.FirstOrDefault(p => !questionAnswers.ContainsKey(ZhihuOfficialClient.PostKey(p.Url)));
        }

        private void ReserveDiscoveryCall(Ledger ledger)
        {
            ledger.DiscoveryCalls++;
            Save(ledger);
        }

        private ReadingResult RecordQuestionAnswer(ReadingVisit visit, List<ReadingTopic> topics, Ledger ledger,
            List<ReadingEntry> recent, ZhihuPost post)
        {
            return Record(visit, ledger, recent, new ReadingTopic { Query = QuestionTopic, Source = "问题推荐 · 回答摘要" }, topics, post);
        }
    }
}
