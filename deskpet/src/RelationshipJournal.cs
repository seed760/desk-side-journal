using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // A dated page belongs to one persona. Its memory ID links later corrections to the original evidence.
    internal sealed class SharedMoment
    {
        public string Kind { get; set; }
        public string Detail { get; set; }
        public string MemoryId { get; set; }
        public DateTime AtUtc { get; set; }
        internal string Key { get { return Kind+"-"+AtUtc.ToUniversalTime().ToString("yyyyMMddHHmmssfff",System.Globalization.CultureInfo.InvariantCulture); } }
        internal static bool Valid(SharedMoment m)
        {
            return m!=null && (m.Kind=="chess" || m.Kind=="name" || m.Kind=="shared" || m.Kind=="close") &&
                !String.IsNullOrWhiteSpace(m.Detail) && m.Detail.Length<=160 && m.AtUtc!=default(DateTime);
        }
        internal string Title {
            get {
                switch (Kind) {
                    case "chess": return "一起下完一盘三子棋";
                    case "name": return "你告诉她该怎么称呼你";
                    case "shared": return "你提起一起做过的事";
                    default: return "这句话让她觉得亲近";
                }
            }
        }
    }

    internal sealed class RelationshipJournal
    {
        internal readonly List<SharedMoment> Pages;
        internal readonly int Level;
        internal readonly int Score;
        internal readonly List<BondChange> Changes;
        internal string Stage { get { return Level == 2 ? "默契" : Level == 1 ? "熟悉" : "初识"; } }
        internal int Days { get; private set; }
        internal RelationshipJournal(StoredPersona owner, List<SharedMoment> moments)
        {
            Pages = moments.OrderByDescending(m => m.AtUtc).ToList();
            Days = Pages.Select(m => BeijingTime.FromUtc(m.AtUtc).Date).Distinct().Count();
            Score = DialogueBond.Score(owner);
            Changes = (owner.BondChanges ?? new List<BondChange>()).AsEnumerable().Reverse().ToList();
            Level = Score >= 700 ? 2 : Score >= 400 ? 1 : 0;
        }
    }

    public sealed partial class CompanionService
    {
        internal event Action<string> RelationshipChanged;
        private void NotifyRelationship(string owner)
        {
            var callback=RelationshipChanged;
            if (callback!=null) callback(owner);
        }
        private static readonly Regex NameGiven = new Regex(@"^(?:(?:以后|今后)[，, ]*)?(?:你(?:以后|可以)?|请)?(?:叫我|喊我|称呼我)(?!(?:帮|去|来|做|写|拿|交|吃|喝|醒|起床|回|发|[今明后]天|[早中晚]上))(?<name>[\p{L}\p{N}·]{1,12}?)(?:就好|就行|吧|就可以)?[。！!～~]?$");
        private static readonly Regex ChessTalk = new Regex(@"三子棋|井字棋|棋[盘局子]|下棋|这盘|那盘|棋输了|输棋|赢棋|[左右][上下]角.{0,5}(?:漏|堵|落|连)");
        private static readonly Regex NoTeasing = new Regex(@"(?:别|不要|不用|我不喜欢你|我不想让你).{0,4}(?:逗我|拿我开玩笑|开玩笑|笑话我|调侃我|打趣我)|(?:我(?:现在|这会儿|今天|这次)?|^)(?:不想|不喜欢)(?:再|被|你再?|跟你|和你|让人|别人|被人){0,2}(?:开玩笑|被?打趣|被?调侃)");
        private static readonly Regex RelationshipPause = new Regex(@"难受|难过|委屈|好烦|有点烦|很烦|不开心|不高兴|别逗|别闹|说正事|认真点|严肃点");
        private static readonly Regex GiftOrCheckIn = new Regex(@"签到|打卡|刷(?:分|好感|亲密)|送(?:你|给你|了你|了个|份|个).{0,5}(?:礼物|礼品)|(?:金币|礼物).{0,6}(?:兑换|送给|购买)");

        private static List<SharedMoment> RelationshipPages(StoredPersona owner)
        {
            if (owner.SharedMoments != null) return owner.SharedMoments;
            owner.SharedMoments = new List<SharedMoment>();
            if (owner.PauseEmotionalContinuity) return owner.SharedMoments;
            // Older saves have at most one verified board. Import only journal entries
            // backed by an attributable, still visible user turn and its local memory.
            if (owner.LastGame != null && owner.LastGame.AtUtc != default(DateTime)) AddChessMoment(owner,owner.LastGame);
            if (owner.Turns != null) for (int i=1; i<owner.Turns.Count; i+=2)
                AddChatMoment(owner,owner.Turns[i-1],owner.Turns[i],null);
            return owner.SharedMoments;
        }

        private static void AddChessMoment(StoredPersona owner, ChessExperience game)
        {
            if (String.IsNullOrEmpty(game.Result) || String.IsNullOrEmpty(game.LastMove)) return;
            string detail = game.Result + "，" + game.LastMove + "。" +
                (String.IsNullOrEmpty(game.Line) ? "" : "连线经过" + game.Line + "。");
            SaveMoment(owner,"chess",detail,game.AtUtc,null);
        }

        private static void AddChatMoment(StoredPersona owner, ChatEntry question, ChatEntry answer, CharacterFeeling close)
        {
            if (!question.SentAtUtc.HasValue || question.Role!="user" || answer.Role!="assistant" || answer.Silent ||
                question.ForwardedQuote || question.ExcludeFromContext || answer.ExcludeFromContext || question.PictureId!=null ||
                question.DiscussionExcerpt!=null || answer.ReadingScope!=null || answer.ProfilePermissions!=null || answer.Sources!=null) return;
            string words = (question.Content ?? "").Trim();
            if (words.Length < 3 || words.Length > 300 || AttributedSpeech.IsMatch(words) || QuestionOrHypothesis.IsMatch(words) ||
                PrivateDetails.IsMatch(words) || CorrectFeeling.IsMatch(words) || DropTopic.IsMatch(words) || GiftOrCheckIn.IsMatch(words) ||
                NoTeasing.IsMatch(words) || DirectDistress.IsMatch(words) || RelationshipPause.IsMatch(words)) return;
            var source = owner.Memories == null ? null : owner.Memories.FirstOrDefault(n => question.MemoryIds != null && question.MemoryIds.Contains(n.Id) &&
                n.Kind == MemoryKind.Shared && n.Binding == null && n.ReadAccess == null && n.Text == words.TrimEnd('。','！','!'));
            string kind = source!=null && NameGiven.IsMatch(words) ? "name" : source != null && SharedStatement.IsMatch(words) ? "shared" : null;
            if (kind != null) SaveMoment(owner,kind,words,question.SentAtUtc.Value,source == null ? null : source.Id);
            else if (close != null && close.FeelsCloser && close.TurnId == question.LearningId && close.AtUtc == question.SentAtUtc &&
                close.Quote != null && close.Quote.Length >= 6 && words.Contains(close.Quote) &&
                Regex.IsMatch(close.First,@"^(感动|开心|被逗乐|感激|欣慰|安心|雀跃|不好意思|害羞|满足|惊喜|期待)$"))
                SaveMoment(owner,"close",close.Quote,close.AtUtc,source == null ? null : source.Id);
        }

        private static string WordingKey(string text)
        { return Regex.Replace(text.Normalize(NormalizationForm.FormKC),@"[\p{P}\p{Z}\s]","").ToUpperInvariant(); }

        private static void SaveMoment(StoredPersona owner,string kind,string detail,DateTime utc,string memoryId)
        {
            if (owner.PauseEmotionalContinuity || utc == default(DateTime)) return;
            var pages = RelationshipPages(owner);
            detail = Clip(detail,160);
            string key = WordingKey(detail);
            var name=kind=="name" ? NameGiven.Match(detail) : null;
            if (pages.Any(m => WordingKey(m.Detail)==key || name!=null && name.Success && m.Kind=="name" &&
                String.Equals(NameGiven.Match(m.Detail).Groups["name"].Value,name.Groups["name"].Value,StringComparison.OrdinalIgnoreCase))) return;
            DateTime day = BeijingTime.FromUtc(utc).Date;
            var today = pages.Where(m => BeijingTime.FromUtc(m.AtUtc).Date==day).ToList();
            if (today.Count>=2 || today.Any(m => m.Kind==kind)) return;
            if (pages.Count>=48) {
                // Retain the very first moments and one dated example of each kind.
                var anchor = new HashSet<SharedMoment>(pages.OrderBy(m => m.AtUtc).Take(6));
                anchor.UnionWith(pages.GroupBy(m => m.Kind).Select(g => g.OrderBy(m => m.AtUtc).First()));
                pages.Remove(pages.Where(m => !anchor.Contains(m)).OrderBy(m => m.AtUtc).First());
            }
            pages.Add(new SharedMoment {Kind=kind, Detail=detail, AtUtc=utc.ToUniversalTime(), MemoryId=memoryId});
        }

        internal RelationshipJournal RelationshipFor(string persona)
        { return Access(s => { var owner = s.Character(persona); return new RelationshipJournal(owner,RelationshipPages(owner)); }); }

        internal void ClearRelationship(string persona)
        {
            Access(s => {
                var owner=s.Character(persona);
                foreach (var turn in owner.Turns.Where(t => t.RelationshipKey!=null)) turn.ExcludeFromContext=true;
                owner.SharedMoments = new List<SharedMoment>();
                DialogueBond.Reset(owner);
                s.ConversationRevision++;
                return true;
            },true);
        }

        internal void ForgetSharedMoment(string persona, SharedMoment entry)
        {
            Access(s => {
                var owner = s.Character(persona);
                bool removed = RelationshipPages(owner).RemoveAll(m => m.Kind==entry.Kind && m.AtUtc==entry.AtUtc && m.Detail==entry.Detail) > 0;
                if (removed) {
                    foreach (var turn in owner.Turns.Where(t => t.RelationshipKey==entry.Key)) turn.ExcludeFromContext=true;
                    s.ConversationRevision++;
                }
                return removed;
            },true,removed => removed);
        }

        private static SharedMoment RelatedMoment(StoredPersona owner,string input)
        {
            if (owner.PauseEmotionalContinuity || String.IsNullOrWhiteSpace(input) || PracticalSpeech.IsMatch(input) ||
                ConcreteRequest.IsMatch(input) || DirectDistress.IsMatch(input) || ConversationalPause.IsMatch(input) ||
                CorrectFeeling.IsMatch(input) || DropTopic.IsMatch(input) || PrivateDetails.IsMatch(input) || AttributedSpeech.IsMatch(input) ||
                RelationshipPause.IsMatch(input) || NoTeasing.IsMatch(input)) return null;
            bool chess = ChessTalk.IsMatch(input);
            var words = Terms(input);
            words.ExceptWith(MemoryConnectives);
            var moments = RelationshipPages(owner).OrderByDescending(m => m.AtUtc);
            foreach (var m in moments) {
                if (m.Kind=="chess" ? chess : Terms(m.Detail).Where(words.Contains).Take(2).Count()==2) return m;
            }
            return null;
        }

        private static bool HasTeasingBoundary(StoredPersona owner, string input)
        {
            bool chess = ChessTalk.IsMatch(input);
            return owner.Memories != null && owner.Memories.Any(n => n.Binding==null && n.ReadAccess==null &&
                IsInteractionPreference(n) && NoTeasing.IsMatch(n.Text) && (!ChessTalk.IsMatch(n.Text) || chess));
        }

        private static string RelationshipGuidance(StoredPersona owner, RelationshipJournal state, string input, out SharedMoment source)
        {
            source = null;
            if (state.Level == 0) return "";
            source = RelatedMoment(owner,input);
            if (source == null) return "";
            return state.Level == 1 ? "\n【相处手记 · 熟悉】这件事你们有过交集。可以少一点重新介绍，顺着他这次的话接。" :
                "\n【相处手记 · 默契】对方自己提起了熟悉的事。若他主动打趣，可以轻轻接住。需要认真听就照他这次的意思。只用说过的称呼和玩笑。";
        }
    }
}
