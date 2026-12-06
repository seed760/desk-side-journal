using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed class ChatLetter
    {
        public string DiaryMessageId { get; set; }
        public string[] WaitEvidenceIds { get; set; }
        public bool DiaryConsidered { get; set; }
        public bool DiaryForgotten { get; set; }
        public string Binding { get; set; }
        public ReadingAccess ReadAccess { get; set; }
        public string Receipt { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
        public ChatSource Reference { get; set; }
        public ChatSource Enclosure { get; set; }
        public string PictureId { get; set; }
        public string Artwork { get; set; }
        public bool DiaryMarked { get; set; }
        public string DiaryReviewTarget { get; set; }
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
        internal bool OwnThought;
        internal WaitingAssessment WaitingDecision;
        internal AgreementSelection Agreements;
        internal LetterMaterialReceipt Media;
        internal long ConversationRevision, AttemptUtcTicks;

        internal string Receipt
        {
            get { return WaitingDecision!=null ? "wait:"+WaitingDecision.Id : OwnThought ? "thought:"+AttemptUtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture) : Recent != null ? Recent.Receipt : Occasion != null ? Occasion.Key : TopicId != null ? "topic:" + TopicId : NodeId != null ? "quiet:" + NodeId : "moment:" + WitnessId; }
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
        private const string OpportunityLetterSource = "知乎娘来信 · 主动开口";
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
            return owner.Letters == null || owner.Letters.All(ValidLetter);
        }

        private static bool ValidLetter(ChatLetter letter)
        {
            if (letter == null || letter.AfterRound < 0 || String.IsNullOrEmpty(letter.Receipt)) return false;
            if (letter.Reference!=null && !letter.Reference.HasUsableLink || letter.Enclosure!=null && !letter.Enclosure.HasUsableLink ||
                letter.PictureId!=null && !IsPictureId(letter.PictureId) || letter.Artwork!=null && letter.Artwork!="portrait" && letter.Artwork!="figure") return false;
            if (letter.Binding!=null && letter.ReadAccess!=null && (RecentLetterConversation.ValidReceipt(letter.Receipt) ||
                Regex.IsMatch(letter.Receipt,@"\Athought:[0-9]{1,19}\z"))) return letter.Url==null && letter.Title==null && (letter.Body==null || BriefLetter(letter.Body));
            if (Regex.IsMatch(letter.Receipt,@"\Await:[0-9a-f]{32}\z"))
                return letter.Url==null && letter.Title==null && (letter.Body==null || BriefLetter(letter.Body));
            if (letter.Binding == null) {
                bool local = DesktopOccasion.Receipt.IsMatch(letter.Receipt) && !letter.Receipt.StartsWith("occasion:profile:");
                return (local || letter.Receipt==FirstMeetingReceipt || RecentLetterConversation.ValidReceipt(letter.Receipt) || Regex.IsMatch(letter.Receipt,@"\A(?:(?:quiet|topic|moment):[0-9a-f]{32}|aside:[0-9a-f]{64}|thought:[0-9]{1,19})\z")) &&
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
                            var link=LetterLink(letter);
                            for (int n = 0; n < parts.Length; n++)
                                messages.Add(new ChatEntry { Role = "letter", Content = parts[n], ReadingScope = letter.Binding, DiaryMessageId=letter.DiaryMessageId,
                                    SentAtUtc = letter.SentAtUtc, Sources = n + 1 < parts.Length || link == null ? null : new List<ChatSource> {link},
                                    PictureId=n+1==parts.Length ? letter.PictureId : null, Artwork=n+1==parts.Length ? letter.Artwork : null });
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
                                messages.Add(new ChatEntry { Role = answer.Role, Content = parts[n], SentAtUtc = answer.SentAtUtc, DiaryMessageId=answer.DiaryMessageId,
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
            var choices=ReserveLetterChoices(now,occasions,newTopic,out reason);
            if (choices==null) return null;
            var personal=choices.FirstOrDefault(s=>s.Occasion==null);
            var desk=choices.Where(s=>s.Occasion!=null).GroupBy(s=>s.Occasion.Kind).Select(g=>g.First()).ToArray();
            if (desk.Length==0 || personal!=null && (personal.TopicId!=null || personal.WitnessId!=null || variety<.5)) return personal;
            double draw=personal==null ? variety : (variety-.5)*2;
            var chosen=desk[Math.Min(desk.Length-1,(int)(Math.Max(0,draw)*desk.Length))];
            return MarkOccasionAttempt(chosen,now) ? chosen : null;
        }

        private List<QuietLetterSeed> ReserveLetterChoices(DateTime now,List<DesktopOccasion> occasions,bool newTopic,out LetterOutcome reason)
        {
            var why=LetterOutcome.None;
            var choices=Access(s=>{
                var model=ConfiguredModel(s);
                if (model==null) { why=LetterOutcome.NoModel; return null; }
                if (!LetterDue(s,now) || s.QuietLetterAttemptUtcTicks>0 && now.ToUniversalTime().Ticks-s.QuietLetterAttemptUtcTicks<MinimumLetterInterval.Ticks)
                    { why=LetterOutcome.RecentLetter; return null; }
                var owner=s.Character(s.PersonaId);
                why=ConversationPause(owner,now);
                if (why!=LetterOutcome.None) return null;
                var visible=owner.Memories.Where(n=>NotebookAccessAllowed(n,null,null)).ToList();
                var preference=visible.Where(n=>IsInteractionPreference(n) && !PrivateDetails.IsMatch(n.Text)).OrderByDescending(n=>n.UpdatedUtc).FirstOrDefault();
                var letters=owner.Letters ?? new List<ChatLetter>();
                // Clearing the journal preserves delivery IDs even when the body is gone.
                var sent=new HashSet<string>(letters.Where(l=>l.Binding==null).Select(l=>l.Receipt));
                var topic=owner.OpenTopic;
                bool follow=!newTopic && TopicReady(owner,now);
                var witness=newTopic ? null : FeelingWitness(owner,now,follow);
                string quote=witness==null ? null : owner.Feeling.Quote;
                var notes=visible.Where(n=>(n.Kind==MemoryKind.Interest || n.Kind==MemoryKind.Shared) && !IsInteractionPreference(n) &&
                    LetterMaterial(n.Text) && (n.Evidence ?? new string[0]).All(LetterMaterial) && n.UpdatedUtc.ToUniversalTime()>=now.ToUniversalTime().AddDays(-30) &&
                    (!newTopic || n.UpdatedUtc.ToUniversalTime()<now.ToUniversalTime()-RecentLetterConversation.Window) &&
                    !sent.Contains("quiet:"+n.Id) && !owner.Turns.Any(t=>t.Role=="user" && t.MemoryIds!=null && t.MemoryIds.Contains(n.Id) && sent.Contains("moment:"+t.LearningId)))
                    .OrderByDescending(n=>witness!=null && witness.MemoryIds!=null && witness.MemoryIds.Contains(n.Id))
                    .ThenByDescending(n=>n.Kind==MemoryKind.Shared).ThenByDescending(n=>n.UpdatedUtc).Take(3).ToList();
                var pool=new List<QuietLetterSeed>();
                if (follow) pool.Add(new QuietLetterSeed{TopicId=topic.Id,Text=topic.Quote+(topic.NewPlan==null ? "" : "\n后来改约："+topic.NewPlan)});
                if (witness!=null && !sent.Contains("moment:"+witness.LearningId) &&
                    !(witness.MemoryIds ?? new List<string>()).Any(id=>sent.Contains("quiet:"+id) || notes.Any(n=>n.Id==id)))
                    pool.Add(new QuietLetterSeed{WitnessId=witness.LearningId,Text=quote,Evidence=quote});
                pool.AddRange(notes.Select(n=>new QuietLetterSeed{NodeId=n.Id,Text=n.Text,Evidence=(n.Evidence ?? new string[0]).LastOrDefault()}));
                if (occasions!=null) {
                    var attempted=owner.OccasionAttempts ?? new List<OccasionAttempt>();
                    var available=occasions.Where(o=>!letters.Any(l=>l.Receipt==o.Key || o.Post!=null && l.Binding==o.Binding && l.Receipt==ZhihuOfficialClient.PostKey(o.Post.Url)) &&
                        !attempted.Any(a=>a.Key==o.Key && now-a.AtUtc<TimeSpan.FromDays(1)));
                    var desktop=available.Where(o=>o.Kind!="profile").GroupBy(o=>o.Kind).SelectMany(group=>group.Take(2));
                    var profile=available.Where(o=>o.Kind=="profile").GroupBy(o=>o.Access.Sources.First()).Select(group=>group.First());
                    pool.AddRange(desktop.Concat(profile).Select(o=>new QuietLetterSeed{Occasion=o}));
                }
                if (pool.Count==0) { why=LetterOutcome.NoMaterial; return null; }
                var mood=CharacterAffect.At(owner,now);
                var persona=new ReadingPersonaSnapshot{Persona=owner.Snapshot(),Revision=s.PersonaRevision};
                var shape=String.Join("、",letters.Where(l=>l.Binding==null && l.ReadAccess==null && !l.DiaryForgotten && l.Body!=null && l.SentAtUtc>=now.ToUniversalTime().AddDays(-2) && l.SentAtUtc<=now.ToUniversalTime())
                    .Reverse().Take(2).Select(l=>ConversationVoice.EndsWithQuestion(l.Body) ? "问了问题" : l.HasSegments ? "分开说了几句" : "留了一句话"));
                s.QuietLetterAttemptUtcTicks=now.ToUniversalTime().Ticks;
                foreach (var seed in pool) {
                    bool related=quote!=null && (seed.WitnessId!=null || seed.NodeId!=null && witness.MemoryIds!=null && witness.MemoryIds.Contains(seed.NodeId) ||
                        seed.TopicId!=null && topic.Quote.Contains(quote));
                    if (related) { seed.Evidence=quote; seed.Feeling=FeelingContext(owner,seed.Text,now,true); }
                    if (seed.Evidence!=null) seed.Evidence=Clip(seed.Evidence,96);
                    seed.Model=model; seed.Persona=persona; seed.ConversationRevision=s.ConversationRevision;
                    seed.AttemptUtcTicks=s.QuietLetterAttemptUtcTicks; seed.InteractionPreference=preference==null ? null : preference.Text;
                    seed.VoiceTexture=mood.PresentDisposition(related); seed.RecentNotes=shape;
                }
                return pool;
            },true,pool=>pool!=null);
            reason=why;
            return choices;
        }

        internal bool MarkOccasionAttempt(QuietLetterSeed seed,DateTime now)
        {
            return Access(s=>{
                if (!CurrentSeed(s,seed)) return false;
                var p=s.Character(s.PersonaId);
                p.OccasionAttempts=(p.OccasionAttempts ?? new List<OccasionAttempt>()).Where(a=>now-a.AtUtc<TimeSpan.FromDays(1) && a.Key!=seed.Receipt)
                    .OrderByDescending(a=>a.AtUtc).Take(255).ToList();
                p.OccasionAttempts.Add(new OccasionAttempt{Key=seed.Receipt,AtUtc=now});
                return true;
            },true,changed=>changed);
        }

        internal void ReleaseLetterChoice(QuietLetterSeed seed)
        {
            Access(s=>{
                if (s.QuietLetterAttemptUtcTicks!=seed.AttemptUtcTicks) return false;
                s.QuietLetterAttemptUtcTicks=0;
                var p=s.Characters.Find(x=>x.Id==seed.Persona.Persona.Id);
                if (p!=null && p.OccasionAttempts!=null && seed.Occasion!=null)
                    p.OccasionAttempts.RemoveAll(a=>a.Key==seed.Receipt && a.AtUtc.Ticks/TimeSpan.TicksPerMillisecond==seed.AttemptUtcTicks/TimeSpan.TicksPerMillisecond);
                return true;
            },true,changed=>changed);
        }

        private bool CurrentSeed(CompanionState s, QuietLetterSeed seed)
        {
            if (seed!=null && seed.Media!=null && (sendGate.CurrentCount==0 || s.ConversationRevision!=seed.ConversationRevision ||
                seed.Media.AccountRevision!=Zhihu.Revision || !seed.Media.Current(DesktopPreferences.Read(DataDirectory)) ||
                !CanUseProfileEntry(seed.Media.Receipt,Zhihu.ReadingScope) ||
                !CurrentAgreements(s.Character(s.PersonaId),seed.Agreements,DateTime.UtcNow))) return false;
            if (seed!=null && seed.WaitingDecision!=null) return WaitingCurrent(s,seed.WaitingDecision);
            return seed != null && (seed.OwnThought || seed.Recent != null || seed.Occasion != null || seed.TopicId != null || seed.NodeId != null || seed.WitnessId != null) &&
                SameReadingPersona(s, seed.Persona) && CurrentModel(s, seed.Model) && CurrentAgreements(s.Character(s.PersonaId),seed.Agreements,DateTime.UtcNow) &&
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

        internal bool CanShowDeliveredLetter(ReadingShare share)
        {
            if (share.DeliveredMessageId==null || share.Visit==null) return false;
            var seed=share.Seed;
            if (seed!=null && (seed.Media!=null && !seed.Media.Current(DesktopPreferences.Read(DataDirectory)) ||
                seed.WaitingDecision!=null && !seed.WaitingDecision.WeatherAccess.Current)) return false;
            return Access(s=>{
                if (!SameReadingPersona(s,share.Visit.Persona)) return false;
                // Committing a follow-up settles the old wait and starts a new one. Its
                // later bubbles belong to the saved letter, not the expired draft.
                ChatLetter letter;
                return WaitingWords(s.Character(s.PersonaId),share.DeliveredMessageId,out letter)==share.Text && letter!=null;
            });
        }

        internal LetterDelivery DeliverLetter(ReadingPersonaSnapshot snapshot, string binding, ZhihuPost post,
            string text, string deliveryId, DateTime now, QuietLetterSeed seed = null, ReadingAccess access = null, bool autonomousPost = false,
            QuietLetterSeed selectionStamp = null, OwnSpeechFeeling selfFeeling = null, Action<string> onCommitted = null)
        {
            if (seed == null && (post == null || String.IsNullOrEmpty(binding) || !ZhihuOfficialClient.IsPostUrl(post.Url) ||
                deliveryId != ZhihuOfficialClient.PostKey(post.Url) || String.IsNullOrWhiteSpace(post.Title))) return LetterDelivery.Unavailable;
            if (seed != null && (binding != null || post != null || text == null || deliveryId != seed.Receipt)) return LetterDelivery.Unavailable;
            var occasion = seed == null ? null : seed.Occasion;
            if (occasion != null) { binding = occasion.Binding; post = occasion.Post; access = occasion.Access; }
            if (seed!=null && seed.Recent!=null && seed.Recent.Binding!=null) {
                binding=seed.Recent.Binding; access=new ReadingAccess {PublicReading=true,Sources=new string[0]};
            }
            var media=seed==null ? null : seed.Media;
            ChatLetter storedLetter=null;
            var delivered = Access(s => {
                if (seed!=null && seed.WaitingDecision!=null) {
                    binding=seed.WaitingDecision.Binding; access=seed.WaitingDecision.Access;
                }
                var origins=new HashSet<string>();
                if (seed!=null && seed.WaitingDecision!=null) origins.UnionWith(seed.WaitingDecision.Evidence);
                CarryLetterAgreements(seed==null ? null : seed.Agreements,origins,ref binding,ref access);
                CarryLetterAgreements(selectionStamp==null ? null : selectionStamp.Agreements,origins,ref binding,ref access);
                if (media!=null) {
                    var receipt=media.Receipt;
                    origins.UnionWith(receipt.ConversationSourceIds??new List<string>());
                    origins.UnionWith(receipt.MemoryIds??new List<string>());
                    origins.UnionWith(receipt.DiaryPageIds??new List<string>());
                    if (media.Scoped) {
                        binding=receipt.ReadingScope??binding??Zhihu.ReadingScope;
                        var scopes=(access==null ? new string[0] : access.Sources??new string[0]).Concat(receipt.ProfilePermissions??new string[0]).Distinct().ToArray();
                        access=new ReadingAccess {Sources=scopes,PublicReading=scopes.Length==0,WebOwner=receipt.ProfileWebOwner??(access==null ? null : access.WebOwner)};
                    }
                }
                if (!SameReadingPersona(s, snapshot) || !ReadingAccess.Allowed(access,Zhihu) ||
                    selectionStamp!=null && !CurrentSeed(s,selectionStamp) || (seed != null ? !CurrentSeed(s, seed) : Zhihu.ReadingScope != binding))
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
                if (seed != null && owner.Letters.Any(l => l.Binding == null && !l.DiaryForgotten && VisibleLetter(l,null) &&
                    (l.Body == text || l.SentAtUtc >= now.ToUniversalTime().AddDays(-2) && SimilarLetter(text, l.Body))))
                    return LetterDelivery.Withheld;
                if (seed != null && seed.WitnessId != null && FeelingWitness(owner, now) == null) return LetterDelivery.Withheld;
                if (seed != null && seed.TopicId != null) {
                    if (now < owner.OpenTopic.FromUtc || now >= owner.OpenTopic.UntilUtc || TakesOverInvitation(text,seed.Text))
                        return LetterDelivery.Withheld;
                    owner.OpenTopic.Asked = true;
                }
                string source = post == null ? QuietLetterSource : "知乎娘来信 · " + Clip(post.Title, 100);
                if (seed!=null && seed.OwnThought) source=PersonaLetterSource;
                if (occasion != null) source = OccasionLetterSource;
                if (seed != null && seed.TopicId != null) source = TopicLetterSource;
                if (media!=null) source=OpportunityLetterSource;
                var note = new MemoryNode { Id = Guid.NewGuid().ToString("N"), Text = occasion != null && post == null ? occasion.Memory : Clip(text.Trim(), MaxMemoryText), Kind = MemoryKind.Letter,
                    Source = source,
                    Url = post == null ? null : post.Url, Binding = binding, ReadAccess = access, UpdatedUtc = now.ToUniversalTime() };
                owner.Memories.Add(note);
                s.LastLetterUtcTicks = now.ToUniversalTime().Ticks;
                if (seed!=null && seed.WaitingDecision!=null) ApplyWaiting(owner,seed.WaitingDecision,now);
                var deliveredLetter=new ChatLetter { DiaryMessageId=NewDiaryId("l"), Binding = binding, ReadAccess = access, Receipt = deliveryId, Title = post == null ? null : post.Title,
                    WaitEvidenceIds=origins.Count==0 ? null : origins.ToArray(),
                    Body = text.Trim(), Unread = true, HasSegments = text.Contains("\n"), Url = note.Url, MemoryId = note.Id, SentAtUtc = note.UpdatedUtc,
                    AfterRound = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2) };
                owner.Letters.Add(deliveredLetter);
                storedLetter=deliveredLetter;
                if (media!=null) {
                    deliveredLetter.Enclosure=media.Enclosure; deliveredLetter.Reference=media.Reference;
                    deliveredLetter.Artwork=media.Receipt.Artwork;
                    deliveredLetter.DiaryMarked=media.Receipt.DiaryMarked;
                    deliveredLetter.DiaryReviewTarget=media.Receipt.DiaryReviewTarget;
                    note.Url=media.Reference==null ? null : media.Reference.Url;
                }
                if (seed!=null) RememberCatalogUse(owner,seed.Agreements);
                if (selectionStamp!=null) RememberCatalogUse(owner,selectionStamp.Agreements);
                RememberOwnSpeech(owner,deliveredLetter.DiaryMessageId,selfFeeling,text,now);
                AwardFeelingMilestones(s,owner,now);
                return LetterDelivery.Added;
            }, true, result => result == LetterDelivery.Added,newPicture:media==null ? null : media.Picture,letterForPicture:()=>storedLetter);
            if (delivered == LetterDelivery.Added)
            {
                if (onCommitted!=null) onCommitted(storedLetter.DiaryMessageId);
                NotifyRelationship(snapshot.Persona.Id);
                var callback = LetterDelivered;
                if (callback != null) callback(snapshot.Persona.Id);
            }
            return delivered;
        }

        private static void ClearChatLetters(StoredPersona owner)
        {
            owner.Waiting=owner.ChatWait=null; owner.LastWaitReview=null;
            if (owner.Letters == null) return;
            // Keep only delivery receipts, so recovery after an interrupted write
            // cannot bring a cleared chat message back.
            foreach (var letter in owner.Letters)
            { letter.Title = letter.Url = letter.Body = letter.MemoryId = letter.PictureId = letter.Artwork = null;
                letter.Reference=letter.Enclosure=null; letter.SentAtUtc = null; letter.WaitEvidenceIds=null; }
        }

        private ChatLetter FollowupLetter(StoredPersona owner, string scope)
        {
            if (owner.Letters == null) return null;
            long latest = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
            var letter = owner.Letters.LastOrDefault(l => !l.DiaryForgotten && l.AfterRound == latest && VisibleLetter(l,scope));
            if (letter == null) return null;
            // Personal task text and weather locations are rendered only on the device.
            if (letter.Binding == null && DesktopOccasion.Receipt.IsMatch(letter.Receipt)) return null;
            var node = NotebookNotes(owner).FirstOrDefault(n => n.Id == letter.MemoryId && NotebookAccessAllowed(n,scope,Zhihu));
            // An edited or forgotten star must not reintroduce the old wording.
            return node != null && node.Text == Clip(letter.Body, MaxMemoryText) ? letter : null;
        }
    }
}
