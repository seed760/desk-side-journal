using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed class ChatLetter
    {
        public string Binding { get; set; }
        public ReadingAccess ReadAccess { get; set; }
        public string Receipt { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
        public string Body { get; set; }
        public bool HasSegments { get; set; }
        public bool Unread { get; set; }
        public string MemoryId { get; set; }
        public long AfterRound { get; set; }
        public DateTime? SentAtUtc { get; set; }
    }

    internal sealed class QuietLetterSeed
    {
        internal ReadingPersonaSnapshot Persona;
        internal ModelTaskProfile Model;
        internal string NodeId, Text, InteractionPreference, TopicId, Feeling;
        internal long ConversationRevision, AttemptUtcTicks;

        internal string Receipt(string body)
        {
            if (TopicId != null) return "topic:" + TopicId;
            if (NodeId != null) return "quiet:" + NodeId;
            // A persona-only note has no source node. Keep a content receipt even after chat is cleared.
            string comparable = Regex.Replace(body.Trim().Normalize(), @"[\s\p{P}]+", "").ToLowerInvariant();
            using (var hash = SHA256.Create())
                return "aside:" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(comparable))).Replace("-", "").ToLowerInvariant();
        }
    }

    internal enum LetterDelivery { Unavailable, Withheld, Existing, Added }

    public sealed partial class CompanionService
    {
        internal event Action<string> LetterDelivered;
        internal int CountUnreadLetters(bool markRead)
        {
            int found = Access(s => {
                var letters = s.Character(s.PersonaId).Letters;
                if (letters == null) return 0;
                string scope = Zhihu.ReadingScope;
                var unread = letters.Where(l => l.Unread && !String.IsNullOrEmpty(l.Body) &&
                    (l.Binding == null || l.Binding == scope) && ReadingAccess.Allowed(l.ReadAccess,Zhihu,l.Binding != null)).ToList();
                if (markRead) foreach (var letter in unread) letter.Unread = false;
                return unread.Count;
            }, markRead, count => count != 0);
            return markRead ? 0 : found;
        }
        private const string QuietLetterSource = "知乎娘来信 · 聊天里的小事";
        private const string PersonaLetterSource = "知乎娘来信 · 随想";
        private const string TopicLetterSource = "知乎娘来信 · 约好回头聊的事";
        internal const int MaxLetterLength = 48;
        internal static readonly TimeSpan MinimumLetterInterval = TimeSpan.FromMinutes(10);

        internal static string[] LetterSegments(string text)
        {
            return (text ?? "").Replace("\r\n", "\n").Split('\n').Select(s => s.Trim()).ToArray();
        }

        internal static bool BriefLetter(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > MaxLetterLength * 2) return false;
            var parts = LetterSegments(text);
            return parts.Length <= 3 && parts.All(part => part.Length > 0 && part.Length <= MaxLetterLength &&
                !Regex.IsMatch(part, @"[\r\n<>\[\]{}]|https?://|www\.|^(?:主题[：:]|亲爱的主人|尊敬的|知乎娘来信[：:]|推荐理由[：:])", RegexOptions.IgnoreCase) &&
                Regex.Split(part, @"[。！？!?]+").Count(phrase => !String.IsNullOrWhiteSpace(phrase)) <= 2);
        }

        private static bool ValidLetters(StoredPersona owner)
        {
            return owner.Letters == null || (owner.Letters.Count <= 256 && owner.Letters.All(l =>
                l != null && l.AfterRound >= 0 && !String.IsNullOrEmpty(l.Receipt) &&
                    (l.Binding == null ? Regex.IsMatch(l.Receipt, @"\A(?:(?:quiet|topic):[0-9a-f]{32}|aside:[0-9a-f]{64})\z") && l.Title == null &&
                    l.Url == null && (l.Body == null || BriefLetter(l.Body)) :
                    !String.IsNullOrEmpty(l.Binding) && (l.Body == null || (l.Body.Length <= 600 &&
                    !String.IsNullOrWhiteSpace(l.Title) && l.Receipt == ZhihuOfficialClient.PostKey(l.Url))))));
        }

        // A letter is an independent assistant message. Keep the paired turns used
        // by the chat and learning APIs intact, including transcripts from v0.6.0.
        internal List<ChatEntry> Transcript
        {
            get
            {
                return Access(s => {
                    var owner = s.Character(s.PersonaId);
                    string scope = Zhihu.ReadingScope;
                    var messages = new List<ChatEntry>();
                    var letters = (owner.Letters ?? new List<ChatLetter>()).Where(l =>
                        (l.Binding == null || l.Binding == scope) && ReadingAccess.Allowed(l.ReadAccess,Zhihu,l.Binding != null) &&
                        !String.IsNullOrEmpty(l.Body)).OrderBy(l => l.AfterRound).ToList();
                    long completed = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
                    int index = 0;
                    for (int i = 0; i <= owner.Turns.Count; i += 2)
                    {
                        long round = completed - (owner.Turns.Count - i) / 2;
                        while (index < letters.Count && letters[index].AfterRound <= round)
                        {
                            var letter = letters[index++];
                            var parts = letter.HasSegments ? LetterSegments(letter.Body) : new[] { letter.Body };
                            for (int n = 0; n < parts.Length; n++)
                                messages.Add(new ChatEntry { Role = "letter", Content = parts[n], ReadingScope = letter.Binding,
                                    SentAtUtc = letter.SentAtUtc, Sources = n + 1 < parts.Length || letter.Url == null ? null :
                                        new List<ChatSource> { new ChatSource { Title = letter.Title, Url = letter.Url } } });
                        }
                        if (i < owner.Turns.Count)
                        {
                            var answer = owner.Turns[i+1];
                            if (!CanUseProfileEntry(answer, scope) || HiddenReadingEvidence(owner,answer))
                                continue;
                            InsertTranscriptQuestion(messages, owner.Turns[i]);
                            if (answer.Silent) continue;
                            var parts = ChatReplyBubbles.Read(answer, owner.Turns[i].ExcludeFromContext ? null : owner.Turns[i].Content);
                            if (parts.Length == 1) messages.Add(answer);
                            else for (int n = 0; n < parts.Length; n++)
                                messages.Add(new ChatEntry { Role = answer.Role, Content = parts[n], SentAtUtc = answer.SentAtUtc,
                                    ReadingScope = answer.ReadingScope, Sources = n == parts.Length - 1 ? answer.Sources : null });
                        }
                    }
                    return messages;
                });
            }
        }

        internal static void InsertTranscriptQuestion(List<ChatEntry> transcript, ChatEntry question)
        {
            // A letter received while waiting for a reply shares its round anchor with
            // letters received before the question. Keep undated legacy entries in place.
            int at = transcript.Count;
            while (at > 0 && transcript[at - 1].Role == "letter" && transcript[at - 1].SentAtUtc > question.SentAtUtc)
                at--;
            transcript.Insert(at, question);
        }

        private static bool LetterDue(CompanionState state, DateTime now)
        {
            long last = state.LastLetterUtcTicks;
            // v0.7 saved a dated star for each delivered message, but no global timestamp.
            if (last == 0) last = state.Characters.SelectMany(p => p.Memories).Where(n => n.Kind == MemoryKind.Letter)
                .Select(n => n.UpdatedUtc.ToUniversalTime().Ticks).DefaultIfEmpty(0).Max();
            return last == 0 || now.ToUniversalTime().Ticks - last >= MinimumLetterInterval.Ticks;
        }

        internal bool CanDeliverLetter(DateTime now) { return Access(s => LetterDue(s, now)); }

        internal bool WasReadingLetterDelivered(ReadingPersonaSnapshot snapshot, string binding, string receipt)
        {
            return Access(s => {
                if (!SameReadingPersona(s, snapshot) || Zhihu.ReadingScope != binding) return false;
                var letters = s.Character(s.PersonaId).Letters;
                return letters != null && letters.Any(l => l.Binding == binding && l.Receipt == receipt && ReadingAccess.Allowed(l.ReadAccess,Zhihu));
            });
        }

        internal QuietLetterSeed ReserveQuietLetter(DateTime now)
        {
            return Access(s => {
                var model = ConfiguredModel(s);
                if (model == null || !LetterDue(s, now) || (s.QuietLetterAttemptUtcTicks > 0 &&
                    now.ToUniversalTime().Ticks - s.QuietLetterAttemptUtcTicks < MinimumLetterInterval.Ticks)) return null;
                var owner = s.Character(s.PersonaId);
                var visible = owner.Memories.Where(n => VisibleMemory(n, null, now));
                var preference = visible.Where(IsInteractionPreference).OrderByDescending(n => n.UpdatedUtc).FirstOrDefault();
                var notes = visible.Where(n => (n.Kind == MemoryKind.Interest || n.Kind == MemoryKind.Shared) &&
                    !IsInteractionPreference(n) && !ContinueLater.IsMatch(n.Text) &&
                    !(n.Evidence ?? new string[0]).Any(ContinueLater.IsMatch) &&
                    n.UpdatedUtc.ToUniversalTime() >= now.ToUniversalTime().AddDays(-30) &&
                    (owner.Letters == null || !owner.Letters.Any(l => l.Receipt == "quiet:" + n.Id)));
                var basis = notes.OrderByDescending(n => n.Kind == MemoryKind.Shared).ThenByDescending(n => n.UpdatedUtc).FirstOrDefault();
                var topic = owner.OpenTopic;
                bool follow = !owner.PauseEmotionalContinuity && topic != null && !topic.Asked && now >= topic.FromUtc && now < topic.UntilUtc;
                s.QuietLetterAttemptUtcTicks = now.ToUniversalTime().Ticks;
                return new QuietLetterSeed { Model = model, NodeId = follow || basis == null ? null : basis.Id,
                    Text = follow ? topic.Quote + (topic.NewPlan == null ? "" : "\n后来改约：" + topic.NewPlan) :
                        basis == null ? null : basis.Text, TopicId = follow ? topic.Id : null,
                    Feeling = FeelingContext(owner, follow ? topic.Quote : basis == null ? "" : basis.Text, now, true),
                    InteractionPreference = preference == null ? null : preference.Text,
                    AttemptUtcTicks = s.QuietLetterAttemptUtcTicks,
                    ConversationRevision = s.ConversationRevision, Persona = new ReadingPersonaSnapshot {
                        Persona = owner.Snapshot(), Revision = s.PersonaRevision } };
            }, true, seed => seed != null);
        }

        private static bool CurrentSeed(CompanionState s, QuietLetterSeed seed)
        {
            return seed != null && SameReadingPersona(s, seed.Persona) && CurrentModel(s, seed.Model) &&
                s.QuietLetterAttemptUtcTicks == seed.AttemptUtcTicks && s.ConversationRevision == seed.ConversationRevision &&
                (seed.TopicId == null || s.Character(s.PersonaId).OpenTopic != null &&
                    s.Character(s.PersonaId).OpenTopic.Id == seed.TopicId && !s.Character(s.PersonaId).OpenTopic.Asked) &&
                (seed.NodeId == null || s.Character(s.PersonaId).Memories.Any(n =>
                    n.Id == seed.NodeId && n.Text == seed.Text && n.Binding == null));
        }

        internal bool IsQuietLetterCurrent(QuietLetterSeed seed) { return Access(s => CurrentSeed(s, seed)); }

        internal LetterDelivery DeliverLetter(ReadingPersonaSnapshot snapshot, string binding, ZhihuPost post,
            string text, string deliveryId, DateTime now, QuietLetterSeed seed = null, ReadingAccess access = null)
        {
            if (seed == null && (post == null || String.IsNullOrEmpty(binding) || !ZhihuOfficialClient.IsPostUrl(post.Url) ||
                deliveryId != ZhihuOfficialClient.PostKey(post.Url) || String.IsNullOrWhiteSpace(post.Title))) return LetterDelivery.Unavailable;
            if (seed != null && (binding != null || post != null || text == null || deliveryId != seed.Receipt(text))) return LetterDelivery.Unavailable;
            var delivered = Access(s => {
                if (!SameReadingPersona(s, snapshot) || !ReadingAccess.Allowed(access,Zhihu) || (seed != null ? !CurrentSeed(s, seed) : Zhihu.ReadingScope != binding))
                    return LetterDelivery.Unavailable;
                var owner = s.Character(s.PersonaId);
                if (owner.Letters == null) owner.Letters = new List<ChatLetter>();
                if (owner.Letters.Any(l => l.Receipt == deliveryId && l.Binding == binding && ReadingAccess.Allowed(l.ReadAccess,Zhihu))) return LetterDelivery.Existing;
                if (!BriefLetter(text) || !LetterDue(s, now)) return LetterDelivery.Withheld;
                if (seed != null && owner.Letters.Any(l => l.Binding == null && l.Body == text)) return LetterDelivery.Withheld;
                if (seed != null && seed.TopicId != null) {
                    if (now < owner.OpenTopic.FromUtc || now >= owner.OpenTopic.UntilUtc) return LetterDelivery.Withheld;
                    owner.OpenTopic.Asked = true;
                }
                string source = post == null ? (seed.NodeId == null ? PersonaLetterSource : QuietLetterSource) : "知乎娘来信 · " + Clip(post.Title, 100);
                if (seed != null && seed.TopicId != null) source = TopicLetterSource;
                var note = new MemoryNode { Id = Guid.NewGuid().ToString("N"), Text = text.Trim(), Kind = MemoryKind.Letter,
                    Source = source,
                    Url = post == null ? null : post.Url, Binding = binding, ReadAccess = access, Pinned = true, UpdatedUtc = now.ToUniversalTime() };
                owner.Memories.Add(note);
                s.LastLetterUtcTicks = now.ToUniversalTime().Ticks;
                owner.Letters.Add(new ChatLetter { Binding = binding, ReadAccess = access, Receipt = deliveryId, Title = post == null ? null : post.Title,
                    Body = note.Text, Unread = true, HasSegments = note.Text.Contains("\n"), Url = note.Url, MemoryId = note.Id, SentAtUtc = note.UpdatedUtc,
                    AfterRound = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2) });
                if (owner.Letters.Count > 256) owner.Letters.RemoveAt(0);
                return LetterDelivery.Added;
            }, true, result => result == LetterDelivery.Added);
            if (delivered == LetterDelivery.Added)
            {
                var callback = LetterDelivered;
                if (callback != null) callback(snapshot.Persona.Id);
            }
            return delivered;
        }

        private static void ClearChatLetters(StoredPersona owner)
        {
            if (owner.Letters == null) return;
            // Keep only delivery receipts, so recovery after an interrupted write
            // cannot bring a cleared chat message back.
            foreach (var letter in owner.Letters)
            { letter.Title = letter.Url = letter.Body = letter.MemoryId = null; letter.SentAtUtc = null; }
        }

        private ChatLetter FollowupLetter(StoredPersona owner, string scope)
        {
            if (owner.Letters == null) return null;
            long latest = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
            var letter = owner.Letters.LastOrDefault(l => l.AfterRound == latest && (l.Binding == null || l.Binding == scope) &&
                ReadingAccess.Allowed(l.ReadAccess,Zhihu,l.Binding != null) && l.Body != null);
            if (letter == null) return null;
            var node = owner.Memories.Find(n => n.Id == letter.MemoryId && VisibleMemory(n, scope, DateTime.UtcNow, Zhihu));
            // An edited or forgotten star must not reintroduce the old wording.
            return node != null && node.Text == Clip(letter.Body, MaxMemoryText) ? letter : null;
        }
    }
}
