using System;
using System.Collections.Generic;
using System.Linq;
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
        internal DesktopOccasion Occasion;
        internal RecentLetterConversation Recent;
        internal string NodeId, Text, InteractionPreference, TopicId, Feeling, WitnessId, Evidence, VoiceTexture, RecentNotes;
        internal long ConversationRevision, AttemptUtcTicks;

        internal string Receipt
        {
            get { return Recent != null ? Recent.Receipt : Occasion != null ? Occasion.Key : TopicId != null ? "topic:" + TopicId : NodeId != null ? "quiet:" + NodeId : "moment:" + WitnessId; }
        }
    }

    internal enum LetterDelivery { Unavailable, Withheld, Existing, Added }

    public sealed partial class CompanionService
    {
        internal event Action<string> LetterDelivered;

        private bool VisibleLetter(ChatLetter letter, string scope)
        {
            return !String.IsNullOrEmpty(letter.Body) && (letter.Binding == null || letter.Binding == scope) &&
                ReadingAccess.Allowed(letter.ReadAccess,Zhihu,letter.Binding != null);
        }

        internal int CountUnreadLetters(bool markRead)
        {
            int found = Access(s => {
                var letters = s.Character(s.PersonaId).Letters;
                if (letters == null) return 0;
                string scope = Zhihu.ReadingScope;
                var unread = letters.Where(l => l.Unread && VisibleLetter(l,scope)).ToList();
                if (markRead) foreach (var letter in unread) letter.Unread = false;
                return unread.Count;
            }, markRead, count => count != 0);
            return markRead ? 0 : found;
        }
        private const string QuietLetterSource = "知乎娘来信 · 聊天里的小事";
        private const string PersonaLetterSource = "知乎娘来信 · 随想";
        private const string TopicLetterSource = "知乎娘来信 · 约好回头聊的事";
        private const string OccasionLetterSource = "知乎娘来信 · 桌边见闻";
        internal const int MaxLetterLength = 48;
        private const int MaxLetterBodyLength = ChatReplyBubbles.MaxParts * (MaxLetterLength + 1) - 1;
        internal static readonly TimeSpan MinimumLetterInterval = TimeSpan.FromMinutes(10);

        internal static string[] LetterSegments(string text)
        {
            return (text ?? "").Replace("\r\n", "\n").Split('\n').Select(s => s.Trim()).ToArray();
        }

        internal static bool BriefLetter(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > MaxLetterBodyLength) return false;
            var parts = LetterSegments(text);
            return parts.Length <= ChatReplyBubbles.MaxParts && parts.All(part => part.Length > 0 && part.Length <= MaxLetterLength &&
                !Regex.IsMatch(part, @"[\r\n<>\[\]{}]|https?://|www\.|^(?:主题[：:]|亲爱的主人|尊敬的|知乎娘来信[：:]|推荐理由[：:])", RegexOptions.IgnoreCase) &&
                Regex.Split(part, @"[。！？!?]+").Count(phrase => !String.IsNullOrWhiteSpace(phrase)) <= 2);
        }

        internal static string LetterDraft(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw) || raw.Length > MaxLetterBodyLength * 2) return null;
            string body = String.Join("\n", raw.Replace("\r", "").Split('\n')
                .Select(line => line.Trim()).Where(line => line.Length > 0 && line != ChatReplyBubbles.Marker));
            if (body.Trim('「','」','“','”','『','』','(',')','（','）','。','！','!','.') == "沉默") return null;
            if (BriefLetter(body)) return body;
            // Preserve the wording if a model put two short messages on one long line.
            // Do not cut up a single sentence or invent an ending for an oversized draft.
            if (body.Length > MaxLetterBodyLength) return null;
            body = String.Join("\n", Regex.Split(body, @"(?<=[。！？!?])(?![。！？!?」』”])|\n")
                .Select(part => part.Trim()).Where(part => part.Length > 0));
            return BriefLetter(body) ? body : null;
        }

        private static bool ValidLetters(StoredPersona owner)
        {
            if (owner.OccasionAttempts != null && (owner.OccasionAttempts.Count > 256 ||
                owner.OccasionAttempts.Any(a => a == null || a.Key == null || !(DesktopOccasion.Receipt.IsMatch(a.Key) || RecentLetterConversation.ValidReceipt(a.Key)) || a.AtUtc == default(DateTime)))) return false;
            return owner.Letters == null || owner.Letters.Count <= 256 && owner.Letters.All(ValidLetter);
        }

        private static bool ValidLetter(ChatLetter letter)
        {
            if (letter == null || letter.AfterRound < 0 || String.IsNullOrEmpty(letter.Receipt)) return false;
            if (letter.Binding == null) {
                bool local = DesktopOccasion.Receipt.IsMatch(letter.Receipt) && !letter.Receipt.StartsWith("occasion:profile:");
                return (local || RecentLetterConversation.ValidReceipt(letter.Receipt) || Regex.IsMatch(letter.Receipt,@"\A(?:(?:quiet|topic|moment):[0-9a-f]{32}|aside:[0-9a-f]{64})\z")) &&
                    letter.Title == null && letter.Url == null && (letter.Body == null || BriefLetter(letter.Body));
            }
            if (letter.Binding.Length == 0) return false;
            if (letter.Body == null) return true; // A cleared letter retains its deduplication receipt.
            if (RecentLetterConversation.ValidReceipt(letter.Receipt)) return letter.Url==null && letter.Title==null &&
                letter.ReadAccess!=null && letter.ReadAccess.PublicReading && BriefLetter(letter.Body);
            if (letter.Body.Length > 600 || String.IsNullOrWhiteSpace(letter.Title)) return false;
            if (letter.Receipt == ZhihuOfficialClient.PostKey(letter.Url)) return true;
            return letter.ReadAccess != null && ZhihuOfficialClient.IsChatSourceUrl(letter.Url) &&
                letter.Receipt == DesktopOccasion.ProfileKey(letter.Binding,letter.Url);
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
                    var letters = (owner.Letters ?? new List<ChatLetter>()).Where(l => VisibleLetter(l,scope)).OrderBy(l => l.AfterRound).ToList();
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
                                    ReadingScope = answer.ReadingScope, Sources = n == parts.Length - 1 ? answer.Sources : null,
                                    PictureId = n == parts.Length - 1 ? answer.PictureId : null,
                                    ZhihuRead = n == parts.Length - 1 ? answer.ZhihuRead : null,
                                    Artwork = n == parts.Length - 1 ? answer.Artwork : null });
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

        internal QuietLetterSeed ReserveQuietLetter(DateTime now, List<DesktopOccasion> occasions = null, double variety = 0)
        { LetterOutcome reason; return ReserveQuietLetter(now,occasions,variety,out reason); }

        internal QuietLetterSeed ReserveQuietLetter(DateTime now, List<DesktopOccasion> occasions, double variety, out LetterOutcome reason, bool newTopic = false)
        {
            var why = LetterOutcome.None;
            var reserved = Access(s => {
                var model = ConfiguredModel(s);
                if (model == null) { why=LetterOutcome.NoModel; return null; }
                if (!LetterDue(s, now) || (s.QuietLetterAttemptUtcTicks > 0 &&
                    now.ToUniversalTime().Ticks - s.QuietLetterAttemptUtcTicks < MinimumLetterInterval.Ticks)) { why=LetterOutcome.RecentLetter; return null; }
                var owner = s.Character(s.PersonaId);
                why=ConversationPause(owner,now);
                if (why!=LetterOutcome.None) return null;
                var visible = owner.Memories.Where(n => VisibleMemory(n, null, now));
                var preference = visible.Where(n => IsInteractionPreference(n) && !PrivateDetails.IsMatch(n.Text))
                    .OrderByDescending(n => n.UpdatedUtc).FirstOrDefault();
                var letters = owner.Letters ?? new List<ChatLetter>();
                var topic = owner.OpenTopic;
                bool follow = !newTopic && TopicReady(owner, now);
                var witness = newTopic ? null : FeelingWitness(owner, now, follow);
                string quote = witness == null ? null : owner.Feeling.Quote;
                var sent = new HashSet<string>(letters.Where(l => l.Binding == null).Select(l => l.Receipt));
                var notes = visible.Where(n => (n.Kind == MemoryKind.Interest || n.Kind == MemoryKind.Shared) &&
                    !IsInteractionPreference(n) && LetterMaterial(n.Text) && (n.Evidence ?? new string[0]).All(LetterMaterial) &&
                    n.UpdatedUtc.ToUniversalTime() >= now.ToUniversalTime().AddDays(-30) &&
                    (!newTopic || n.UpdatedUtc.ToUniversalTime() < now.ToUniversalTime()-RecentLetterConversation.Window) &&
                    !sent.Contains("quiet:" + n.Id) && !owner.Turns.Any(t => t.Role == "user" && t.MemoryIds != null &&
                        t.MemoryIds.Contains(n.Id) && sent.Contains("moment:" + t.LearningId)));
                // Prefer the particular detail that is still on her mind over another unrelated, newer star.
                var basis = notes.OrderByDescending(n => quote != null && witness.MemoryIds != null && witness.MemoryIds.Contains(n.Id))
                    .ThenByDescending(n => n.Kind == MemoryKind.Shared).ThenByDescending(n => n.UpdatedUtc).FirstOrDefault();
                bool revisit = !follow && witness != null && !sent.Contains("moment:" + witness.LearningId) &&
                    !(witness.MemoryIds ?? new List<string>()).Any(id => sent.Contains("quiet:" + id)) &&
                    (basis == null || witness.MemoryIds == null || !witness.MemoryIds.Contains(basis.Id));
                bool useNode = !follow && !revisit && basis != null;
                string text = follow ? topic.Quote + (topic.NewPlan == null ? "" : "\n后来改约：" + topic.NewPlan) :
                    revisit ? quote : useNode ? basis.Text : null;
                DesktopOccasion occasion = null;
                if (occasions != null && !follow && !revisit && (text == null || variety >= .5 && letters.Count != 0)) {
                    var attempted = owner.OccasionAttempts ?? new List<OccasionAttempt>();
                    var available = occasions.Where(o => !letters.Any(l => l.Receipt == o.Key || o.Post != null &&
                        l.Binding == o.Binding && l.Receipt == ZhihuOfficialClient.PostKey(o.Post.Url)) &&
                        !attempted.Any(a => a.Key == o.Key && now-a.AtUtc < TimeSpan.FromDays(1))).GroupBy(o => o.Kind).ToList();
                    if (available.Count != 0) {
                        // If half the draw was reserved for a personal memory, spread the
                        // remaining half across all available desktop source types.
                        double categoryDraw = text == null ? variety : (variety - .5) * 2;
                        int index = Math.Min(available.Count-1,(int)(Math.Max(0,categoryDraw)*available.Count));
                        occasion = available[index].First();
                        text = null; useNode = false;
                        owner.OccasionAttempts = attempted.Where(a => now-a.AtUtc < TimeSpan.FromDays(1)).OrderByDescending(a=>a.AtUtc).Take(255).ToList();
                        owner.OccasionAttempts.Add(new OccasionAttempt {Key=occasion.Key,AtUtc=now});
                    }
                }
                if (text == null && occasion == null) { why=LetterOutcome.NoMaterial; return null; }
                bool relatedFeeling = quote != null && text != null && (revisit || useNode && witness.MemoryIds != null &&
                    witness.MemoryIds.Contains(basis.Id) || follow && topic.Quote.Contains(quote));
                string evidence = revisit || relatedFeeling ? quote : useNode && basis.Evidence != null ?
                    basis.Evidence.LastOrDefault() : null;
                var mood = CharacterAffect.At(owner, now);
                s.QuietLetterAttemptUtcTicks = now.ToUniversalTime().Ticks;
                return new QuietLetterSeed { Model = model, NodeId = useNode ? basis.Id : null, Text = text, Occasion = occasion,
                    TopicId = follow ? topic.Id : null, WitnessId = revisit ? witness.LearningId : null,
                    Evidence = evidence == null ? null : Clip(evidence, 96),
                    Feeling = relatedFeeling ? FeelingContext(owner, text, now, true) : null,
                    VoiceTexture = mood.PresentDisposition(relatedFeeling),
                    RecentNotes = String.Join("、", letters.Where(l => l.Binding == null && l.Body != null &&
                        l.SentAtUtc >= now.ToUniversalTime().AddDays(-2) && l.SentAtUtc <= now.ToUniversalTime())
                        .Reverse().Take(2).Select(l => ConversationVoice.EndsWithQuestion(l.Body) ? "问了问题" :
                            l.HasSegments ? "分开说了几句" : "留了一句话")),
                    InteractionPreference = preference == null ? null : preference.Text,
                    AttemptUtcTicks = s.QuietLetterAttemptUtcTicks,
                    ConversationRevision = s.ConversationRevision, Persona = new ReadingPersonaSnapshot {
                        Persona = owner.Snapshot(), Revision = s.PersonaRevision } };
            }, true, seed => seed != null);
            reason = why;
            return reserved;
        }

        private bool CurrentSeed(CompanionState s, QuietLetterSeed seed)
        {
            return seed != null && (seed.Recent != null || seed.Occasion != null || seed.TopicId != null || seed.NodeId != null || seed.WitnessId != null) &&
                SameReadingPersona(s, seed.Persona) && CurrentModel(s, seed.Model) &&
                (seed.Recent == null ? s.QuietLetterAttemptUtcTicks == seed.AttemptUtcTicks :
                    (s.Character(s.PersonaId).OccasionAttempts ?? new List<OccasionAttempt>())
                    .Any(a=>a.Key==seed.Receipt && a.AtUtc.Ticks==seed.AttemptUtcTicks)) && s.ConversationRevision == seed.ConversationRevision &&
                (seed.Recent == null || seed.Recent.Binding == null || seed.Recent.Binding == Zhihu.ReadingScope) &&
                (seed.TopicId == null || s.Character(s.PersonaId).OpenTopic != null &&
                    s.Character(s.PersonaId).OpenTopic.Id == seed.TopicId && !s.Character(s.PersonaId).OpenTopic.Asked) &&
                (seed.WitnessId == null || s.Character(s.PersonaId).Feeling != null &&
                    s.Character(s.PersonaId).Feeling.TurnId == seed.WitnessId && s.Character(s.PersonaId).Feeling.Quote == seed.Text) &&
                (seed.NodeId == null || s.Character(s.PersonaId).Memories.Any(n =>
                    n.Id == seed.NodeId && n.Text == seed.Text && n.Binding == null));
        }

        internal bool IsQuietLetterCurrent(QuietLetterSeed seed) { return Access(s => CurrentSeed(s, seed)); }

        internal LetterDelivery DeliverLetter(ReadingPersonaSnapshot snapshot, string binding, ZhihuPost post,
            string text, string deliveryId, DateTime now, QuietLetterSeed seed = null, ReadingAccess access = null, bool autonomousPost = false)
        {
            if (seed == null && (post == null || String.IsNullOrEmpty(binding) || !ZhihuOfficialClient.IsPostUrl(post.Url) ||
                deliveryId != ZhihuOfficialClient.PostKey(post.Url) || String.IsNullOrWhiteSpace(post.Title))) return LetterDelivery.Unavailable;
            if (seed != null && (binding != null || post != null || text == null || deliveryId != seed.Receipt)) return LetterDelivery.Unavailable;
            var occasion = seed == null ? null : seed.Occasion;
            if (occasion != null) { binding = occasion.Binding; post = occasion.Post; access = occasion.Access; }
            if (seed!=null && seed.Recent!=null && seed.Recent.Binding!=null) {
                binding=seed.Recent.Binding; access=new ReadingAccess {PublicReading=true,Sources=new string[0]};
            }
            var delivered = Access(s => {
                if (!SameReadingPersona(s, snapshot) || !ReadingAccess.Allowed(access,Zhihu) || (seed != null ? !CurrentSeed(s, seed) : Zhihu.ReadingScope != binding))
                    return LetterDelivery.Unavailable;
                if (occasion != null && !CurrentOccasion(occasion,now)) return LetterDelivery.Unavailable;
                var owner = s.Character(s.PersonaId);
                if (owner.Letters == null) owner.Letters = new List<ChatLetter>();
                if (owner.Letters.Any(l => l.Receipt == deliveryId && l.Binding == binding && ReadingAccess.Allowed(l.ReadAccess,Zhihu))) return LetterDelivery.Existing;
                if (post != null && owner.Letters.Any(l => l.Binding == binding &&
                    (l.Url == post.Url || l.Receipt == DesktopOccasion.ProfileKey(binding,post.Url) ||
                    l.Receipt == ZhihuOfficialClient.PostKey(post.Url)) && ReadingAccess.Allowed(l.ReadAccess,Zhihu))) return LetterDelivery.Existing;
                if (!BriefLetter(text) || !LetterDue(s, now)) return LetterDelivery.Withheld;
                if ((autonomousPost || seed != null) && (sendGate.CurrentCount == 0 || LeaveConversationQuiet(owner, now)))
                    return LetterDelivery.Withheld;
                if (seed != null && seed.Recent != null && !seed.Recent.IsFresh(now)) return LetterDelivery.Withheld;
                if (seed != null && owner.Letters.Any(l => l.Binding == null && l.Body != null &&
                    (l.Body == text || l.SentAtUtc >= now.ToUniversalTime().AddDays(-2) && SimilarLetter(text, l.Body))))
                    return LetterDelivery.Withheld;
                if (seed != null && seed.WitnessId != null && FeelingWitness(owner, now) == null) return LetterDelivery.Withheld;
                if (seed != null && seed.TopicId != null) {
                    if (now < owner.OpenTopic.FromUtc || now >= owner.OpenTopic.UntilUtc || TakesOverInvitation(text,seed.Text))
                        return LetterDelivery.Withheld;
                    owner.OpenTopic.Asked = true;
                }
                string source = post == null ? QuietLetterSource : "知乎娘来信 · " + Clip(post.Title, 100);
                if (occasion != null) source = OccasionLetterSource;
                if (seed != null && seed.TopicId != null) source = TopicLetterSource;
                var note = new MemoryNode { Id = Guid.NewGuid().ToString("N"), Text = occasion != null && post == null ? occasion.Memory : Clip(text.Trim(), MaxMemoryText), Kind = MemoryKind.Letter,
                    Source = source,
                    Url = post == null ? null : post.Url, Binding = binding, ReadAccess = access, Pinned = true, UpdatedUtc = now.ToUniversalTime() };
                owner.Memories.Add(note);
                s.LastLetterUtcTicks = now.ToUniversalTime().Ticks;
                owner.Letters.Add(new ChatLetter { Binding = binding, ReadAccess = access, Receipt = deliveryId, Title = post == null ? null : post.Title,
                    Body = text.Trim(), Unread = true, HasSegments = text.Contains("\n"), Url = note.Url, MemoryId = note.Id, SentAtUtc = note.UpdatedUtc,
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
            var letter = owner.Letters.LastOrDefault(l => l.AfterRound == latest && VisibleLetter(l,scope));
            if (letter == null) return null;
            // Personal task text and weather locations are rendered only on the device.
            if (letter.Binding == null && DesktopOccasion.Receipt.IsMatch(letter.Receipt)) return null;
            var node = owner.Memories.Find(n => n.Id == letter.MemoryId && VisibleMemory(n, scope, DateTime.UtcNow, Zhihu));
            // An edited or forgotten star must not reintroduce the old wording.
            return node != null && node.Text == Clip(letter.Body, MaxMemoryText) ? letter : null;
        }
    }
}
