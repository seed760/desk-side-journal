using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    internal sealed class ChatLetter
    {
        public string Binding { get; set; }
        public string Receipt { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
        public string Body { get; set; }
        public string MemoryId { get; set; }
        public long AfterRound { get; set; }
    }

    public sealed partial class CompanionService
    {
        internal event Action<string> LetterDelivered;

        private static bool ValidLetters(StoredPersona owner)
        {
            return owner.Letters == null || (owner.Letters.Count <= 256 && owner.Letters.All(l =>
                l != null && l.AfterRound >= 0 && !String.IsNullOrEmpty(l.Binding) && !String.IsNullOrEmpty(l.Receipt) &&
                (l.Body == null || (l.Body.Length <= 600 && !String.IsNullOrWhiteSpace(l.Title) &&
                    ZhihuOfficialClient.IsPostUrl(l.Url) && l.Receipt == ZhihuOfficialClient.PostKey(l.Url)))));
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
                        l.Binding == scope && !String.IsNullOrEmpty(l.Body)).OrderBy(l => l.AfterRound).ToList();
                    long completed = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
                    int index = 0;
                    for (int i = 0; i <= owner.Turns.Count; i += 2)
                    {
                        long round = completed - (owner.Turns.Count - i) / 2;
                        while (index < letters.Count && letters[index].AfterRound <= round)
                        {
                            var letter = letters[index++];
                            messages.Add(new ChatEntry { Role = "letter", Content = letter.Body, ReadingScope = scope,
                                Sources = new List<ChatSource> { new ChatSource { Title = letter.Title, Url = letter.Url } } });
                        }
                        if (i < owner.Turns.Count)
                        { messages.Add(owner.Turns[i]); messages.Add(owner.Turns[i+1]); }
                    }
                    return messages;
                });
            }
        }

        internal bool DeliverReadingLetter(ReadingPersonaSnapshot snapshot, string binding, ZhihuPost post,
            string text, string deliveryId)
        {
            if (post == null || String.IsNullOrEmpty(binding) || !ZhihuOfficialClient.IsPostUrl(post.Url) ||
                deliveryId != ZhihuOfficialClient.PostKey(post.Url) || String.IsNullOrWhiteSpace(text) ||
                text.Length > 600 || String.IsNullOrWhiteSpace(post.Title)) return false;
            int delivered = Access(s => {
                if (!SameReadingPersona(s, snapshot) || Zhihu.ReadingScope != binding) return -1;
                var owner = s.Character(s.PersonaId);
                if (owner.Letters == null) owner.Letters = new List<ChatLetter>();
                if (owner.Letters.Any(item => item.Receipt == deliveryId && item.Binding == binding)) return 0;
                var note = owner.Memories.FirstOrDefault(n => n.Kind == MemoryKind.Letter &&
                    n.Binding == binding && ZhihuOfficialClient.PostKey(n.Url) == deliveryId);
                if (note == null)
                {
                    note = new MemoryNode { Id = Guid.NewGuid().ToString("N"), Text = Clip(text.Trim(), MaxMemoryText),
                        Kind = MemoryKind.Letter, Source = "知乎娘来信 · " + Clip(post.Title, 100), Url = post.Url,
                        Binding = binding, Pinned = true, UpdatedUtc = DateTime.UtcNow };
                    owner.Memories.Add(note);
                }
                owner.Letters.Add(new ChatLetter { Binding = binding, Receipt = deliveryId, Title = post.Title,
                    Body = text.Trim(), Url = post.Url, MemoryId = note.Id,
                    AfterRound = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2) });
                if (owner.Letters.Count > 256) owner.Letters.RemoveAt(0);
                return 1;
            }, true, result => result == 1);
            if (delivered == 1)
            {
                var callback = LetterDelivered;
                if (callback != null) callback(snapshot.Persona.Id);
            }
            return delivered >= 0;
        }

        private static void ClearChatLetters(StoredPersona owner)
        {
            if (owner.Letters == null) return;
            // Keep only delivery receipts, so recovery after an interrupted write
            // cannot bring a cleared chat message back.
            foreach (var letter in owner.Letters)
            { letter.Title = letter.Url = letter.Body = letter.MemoryId = null; }
        }

        private static ChatLetter FollowupLetter(StoredPersona owner, string scope)
        {
            if (scope == null || owner.Letters == null) return null;
            long latest = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
            var letter = owner.Letters.LastOrDefault(l => l.AfterRound == latest && l.Binding == scope && l.Body != null);
            if (letter == null) return null;
            var node = owner.Memories.Find(n => n.Id == letter.MemoryId && VisibleMemory(n, scope, DateTime.UtcNow));
            // An edited or forgotten star must not reintroduce the old wording.
            return node != null && node.Text == Clip(letter.Body, MaxMemoryText) ? letter : null;
        }
    }
}
