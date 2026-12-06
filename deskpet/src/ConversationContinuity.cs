using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    // A cursor into the permanent paired-turn archive. The original messages remain on disk.
    internal sealed class ConversationContinuity
    {
        public int CoveredTurns { get; set; }
        public int? LegacyAgreementEnd { get; set; }
        public int? LegacyStandaloneAgreementEnd { get; set; }
        public List<string> DeferredAgreementSources { get; set; }
        public string Text { get; set; }
        public List<ConversationTopic> Topics { get; set; }
        // A proposal lives only for this request, until the same transaction saves both the diary and the cursor.
        internal readonly List<DiaryPage> AgreementEdits=new List<DiaryPage>();
        internal long OriginalDiaryRevision;
        internal int ReviewedAgreementPages;
        internal int? AgreementReviewPermissionRevision;
        internal string ReviewedAgreementWindow;
    }

    internal sealed class ConversationTopic
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public string State { get; set; }
        public List<string> EvidenceIds { get; set; }
        public int UpdatedThrough { get; set; }
    }

    internal sealed class ConversationHistoryLine
    {
        internal int EndIndex;
        internal Dictionary<string,string> Message;
        internal string EvidenceId;
        internal ChatEntry Entry;
    }

    internal sealed class ConversationHistoryLines : List<ConversationHistoryLine>
    {
        internal Dictionary<string,string> PreviousSummary;
        internal string Query;
        internal List<string> SummarySources = new List<string>();
    }

    public sealed partial class CompanionService
    {
        internal static int ContinuityStart(StoredPersona owner)
        {
            var checkpoint = owner.Continuity;
            return checkpoint != null && (checkpoint.Text??"").Length <= 16000 && (checkpoint.Text!=null || checkpoint.Topics!=null) &&
                checkpoint.CoveredTurns > 0 && checkpoint.CoveredTurns % 2 == 0 && checkpoint.CoveredTurns <= owner.Turns.Count
                ? checkpoint.CoveredTurns : 0;
        }

        private static void AddHistoryLine(List<Dictionary<string,string>> messages,List<ConversationHistoryLine> history,
            int endIndex,string evidenceId,string role,string text,ChatEntry entry=null)
        {
            var message = Message(role,text);
            messages.Add(message);
            if (history != null) history.Add(new ConversationHistoryLine { EndIndex=endIndex, EvidenceId=evidenceId, Message=message,Entry=entry });
        }

        private void AddSessionHistory(StoredPersona owner,int start,Dictionary<int,KeyValuePair<string,string>> pairs,
            List<Dictionary<string,string>> messages,List<ConversationHistoryLine> lines,ChatTemporalContext timeline,string scope)
        {
            var portable = lines==null ? null : PortableSources(owner);
            long firstRound = Math.Max(owner.CompletedRounds, owner.Turns.Count/2) - owner.Turns.Count/2;
            var localStars = NotebookNotes(owner).Where(n => n.Kind == MemoryKind.Letter && n.Binding == null && n.ReadAccess == null &&
                NotebookAccessAllowed(n,scope,Zhihu)).ToLookup(n => n.Id);
            var latest = FollowupLetter(owner,scope);
            // Account-bound letters are accessible via their current permissions. Local task/weather letter
            // wording belongs only on the desktop. An edited or forgotten star cannot reinsert an old letter.
            var letters = (owner.Letters ?? new List<ChatLetter>()).Where(l => l != latest && l.Binding == null && l.ReadAccess == null &&
                !String.IsNullOrWhiteSpace(l.Body) && !String.IsNullOrEmpty(l.Receipt) && !DesktopOccasion.Receipt.IsMatch(l.Receipt) &&
                localStars[l.MemoryId].Any(n => n.Text == Clip(l.Body,MaxMemoryText)) &&
                (start == 0 || l.AfterRound >= firstRound+start/2))
                .ToLookup(l => (int)(Math.Min(owner.Turns.Count/2,Math.Max(0L,l.AfterRound-firstRound))*2));
            for (int i=start; i<=owner.Turns.Count; i+=2) {
                KeyValuePair<string,string> pair;
                bool hasPair = pairs.TryGetValue(i,out pair);
                var question = i < owner.Turns.Count ? owner.Turns[i] : null;
                var answer = i < owner.Turns.Count ? owner.Turns[i+1] : null;
                string userId=hasPair && portable!=null && portable.Contains(question.DiaryMessageId) ? question.DiaryMessageId : null;
                string replyId=hasPair && portable!=null && portable.Contains(answer.DiaryMessageId) ? answer.DiaryMessageId : null;
                bool wroteQuestion = false;
                foreach (var letter in letters[i].OrderBy(l => l.SentAtUtc)) {
                    if (hasPair && !wroteQuestion && letter.SentAtUtc > question.SentAtUtc) {
                        AddHistoryLine(messages,lines,i+2,userId,"user",pair.Key,question);
                        wroteQuestion = true;
                    }
                    var text = timeline == null ? "【知乎娘主动来信】" + letter.Body : timeline.Label("知乎娘主动来信",letter.SentAtUtc,letter.Body);
                    AddHistoryLine(messages,lines,i+2,portable!=null && portable.Contains(letter.DiaryMessageId) ? letter.DiaryMessageId : null,"assistant",text);
                }
                if (!hasPair) continue;
                if (!wroteQuestion) AddHistoryLine(messages,lines,i+2,userId,"user",pair.Key,question);
                if (pair.Value.Length != 0) AddHistoryLine(messages,lines,i+2,replyId,"assistant",pair.Value,answer);
            }
        }

        private static bool PortableHistory(ChatEntry entry,HashSet<string> restrictedMemory,bool supportedContext=false)
        {
            return !entry.ExcludeFromContext && !entry.DiarySuperseded && (supportedContext || entry.ConversationSourceIds==null || entry.ConversationSourceIds.Count==0) &&
                (supportedContext || entry.DiaryPageIds == null || entry.DiaryPageIds.Count == 0) && entry.ReadingScope == null && entry.ProfilePermissions == null && entry.ProfileRequestKey == null &&
                entry.ProfileWebOwner == null && entry.ZhihuRead == null && entry.DiscussionExcerpt == null && entry.PictureId == null &&
                entry.Artwork==null && (entry.Sources == null || entry.Sources.Count == 0) && (entry.BrowserVisits == null || entry.BrowserVisits.Count == 0) &&
                (entry.MemoryIds == null || !entry.MemoryIds.Any(restrictedMemory.Contains));
        }

    }
}
