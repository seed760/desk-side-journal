using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // A quoted lookup can reach further back than the model's recent replay.
    internal sealed class QuotedMessageTime
    {
        private static readonly Regex Quote = new Regex(@"“(?<body>[^“”]+)”|「(?<body>[^「」]+)」|『(?<body>[^『』]+)』|""(?<body>[^""]+)""|‘(?<body>[^‘’]+)’");
        private const string Lead = @"(?:(?:好[的吧]?|嗯|那|请问|请|你现在|你能不能|你可以|麻烦你|帮我|帮忙|能不能|能|可以|你|我想知道|告诉我|看一下|查一下|查查|查下|查|看看|对一下|核对一下|一下|现在)[，,。]*)*?";
        private const string Words = @"(?:我|你|知乎娘|我们|之前|当时|上次|刚才|说过|说的|说|发给你|发给我|发过|发的|发|写的|这条|这句|那条|那句|这段|那段|话|消息|信息|的|具体)*";
        private const string Time = @"(?:几点(?:钟|几分)?|什么时候|啥时候|几时|哪一天|哪天|什么时间|(?:发送|发出|发言)时间)";
        private static readonly Regex Request = new Regex(@"\A" + Lead + Words + @"(?:是|是在|在)?" + Time +
            @"(?:发给我|发给你|发出来|发出|发送|发|说|写)?(?:的|了|来着|吗|呢|啊|呀)*\z", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        private static readonly Regex Speaker = new Regex(@"(?<who>我|你|知乎娘)(?:之前|刚才|上次|当时)?(?:说|发|写)");
        private readonly string needle, sender;

        private QuotedMessageTime(string text, string role) { needle = Normalize(text); sender = role; }

        internal static QuotedMessageTime Parse(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 4000) return null;
            var quotes = Quote.Matches(input);
            if (quotes.Count != 1) return null;
            var quote = quotes[0];
            string frame = Regex.Replace(input.Remove(quote.Index,quote.Length),@"\s+", "")
                .Trim('，',',','。','：',':','?','？','!','！');
            if (frame.Length > 100) return null;
            try { if (!Request.IsMatch(frame)) return null; }
            catch (RegexMatchTimeoutException) { return null; }
            string words = quote.Groups["body"].Value;
            if (String.IsNullOrWhiteSpace(words)) return null;
            var speaker = Speaker.Match(frame);
            return new QuotedMessageTime(words,!speaker.Success ? null : speaker.Groups["who"].Value == "我" ? "user" : "assistant");
        }

        private static string Normalize(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            return Regex.Replace(value.Normalize(NormalizationForm.FormKC),@"\s+","").TrimEnd('。','！','!','？','?');
        }

        private int Match(IEnumerable<string> texts)
        {
            if (needle.Length == 0) return 0;
            int rank = 0;
            foreach (string text in texts) {
                string value = Normalize(text);
                if (value == needle) return 2;
                if (needle.Length >= 8 && value.Contains(needle)) rank = 1;
            }
            return rank;
        }

        private sealed class Hit
        {
            internal int Rank;
            internal string Role;
            internal DateTime? When;
            internal ChatEntry Access;
        }

        internal ChatEntry Find(StoredPersona owner, DateTime nowUtc, Func<ChatEntry,bool> visible, Func<ChatLetter,bool> visibleLetter)
        {
            var hits = new List<Hit>();
            for (int i=0; i+1<owner.Turns.Count; i+=2) {
                var question=owner.Turns[i]; var reply=owner.Turns[i+1];
                // The journal also displays older local task/clock answers. A lookup only
                // discloses the time; keep memory commands and repeated quote queries out.
                if (!visible(reply) || reply.ConversationTimeRound.HasValue || Parse(question.Content)!=null ||
                    (question.ExcludeFromContext && ChatMemoryCommand.Parse(question.Content)!=null)) continue;
                if (sender!="assistant") {
                    string text = question.Content ?? "";
                    if (text.StartsWith("［图片］ ",StringComparison.Ordinal)) text=text.Substring(5);
                    Add(hits,"user",question.SentAtUtc,reply,new[]{question.Content,text});
                }
                if (sender=="user" || reply.Silent) continue;
                var words = ChatReplyBubbles.Read(reply).Concat(new[]{reply.Content});
                if (reply.Sources!=null) words = words.Concat(ChatSource.Displayed(reply.Sources).SelectMany(s=>new[]{s.Title,s.Url}));
                Add(hits,"assistant",reply.SentAtUtc,reply,words);
            }
            if (sender!="user" && owner.Letters!=null && visibleLetter!=null)
                foreach (var letter in owner.Letters.Where(visibleLetter)) {
                    var words = new[]{letter.Body,letter.Title,letter.Url}.AsEnumerable();
                    if (letter.HasSegments) words=words.Concat(CompanionService.LetterSegments(letter.Body));
                    Add(hits,"letter",letter.SentAtUtc,new ChatEntry { ReadingScope=letter.Binding,
                        ProfilePermissions=letter.ReadAccess==null ? null : letter.ReadAccess.Sources,
                        ProfileWebOwner=letter.ReadAccess==null ? null : letter.ReadAccess.WebOwner,
                        MemoryIds=letter.MemoryId==null ? null : new List<string>{letter.MemoryId} },words);
                }
            if (hits.Count == 0) return new ChatEntry {Content="在这本手记还保留的可见消息里，没找到这句原话。你可以再贴长一点，带图的消息也可以贴配文。"};
            int bestRank=hits.Max(h=>h.Rank);
            var best = hits.Where(h=>h.Rank==bestRank).ToList();
            if (best.Count!=1) return new ChatEntry {Content="手记里有多条消息对得上这段话。能告诉我是你说的还是我说的，或者再贴一小段前后文吗？"};
            var hit=best[0];
            string content;
            if (!hit.When.HasValue) content="找到了这条消息。旧手记没留下它的发送时间。";
            else {
                DateTime at = BeijingTime.FromUtc(hit.When.Value);
                string who = hit.Role=="user" ? "你发这条消息" : hit.Role=="assistant" ? "我发这条回复" : "我发这封来信";
                content=at>BeijingTime.FromUtc(nowUtc) ? "找到了这条消息，但记录的时间比现在还晚，我没法确认。" :
                    who+"的时间是北京时间 "+at.ToString("yyyy年M月d日 HH:mm",CultureInfo.InvariantCulture)+"。";
            }
            return new ChatEntry {Content=content,ReadingScope=hit.Access.ReadingScope,ProfilePermissions=hit.Access.ProfilePermissions,
                ProfileWebOwner=hit.Access.ProfileWebOwner,MemoryIds=hit.Access.MemoryIds};
        }

        private void Add(List<Hit> hits, string role, DateTime? when, ChatEntry access, IEnumerable<string> words)
        {
            int rank=Match(words);
            if (rank>0) hits.Add(new Hit {Rank=rank, Role=role, When=when, Access=access});
        }
    }
}
