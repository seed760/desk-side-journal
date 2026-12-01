using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // Values are in tenths so a small change is visible and survives a restart exactly.
    internal sealed class BondChange
    {
        public string TurnId { get; set; }
        public string MessageKey { get; set; }
        public string Quote { get; set; }
        public DateTime AtUtc { get; set; }
        public int Change { get; set; }
        public int Joy { get; set; }
        internal static bool Valid(BondChange item)
        {
            return item != null && !String.IsNullOrWhiteSpace(item.TurnId) && item.TurnId.Length <= 64 &&
                !String.IsNullOrWhiteSpace(item.Quote) && item.Quote.Length <= 96 && item.AtUtc != default(DateTime) &&
                item.Change != 0 && item.Change >= -20 && item.Change <= 30 && item.Joy >= 0 && item.Joy <= 100;
        }
    }

    internal sealed class DialogueBond
    {
        private const int Capacity = 128;
        internal const int Start = 200;
        internal static bool Valid(StoredPersona owner)
        {
            return !(owner.PriorBond < 0 || owner.PriorBond > 1000) && (owner.BondChanges == null ||
                owner.BondChanges.Count <= Capacity && owner.BondChanges.All(BondChange.Valid) &&
                owner.BondChanges.Select(c => c.TurnId).Distinct().Count() == owner.BondChanges.Count);
        }

        private static int Bounded(int score) { return Math.Max(0,Math.Min(1000,score)); }

        internal static int Score(StoredPersona owner)
        {
            int score = owner.PriorBond ?? Start;
            if (owner.BondChanges != null)
                foreach (var item in owner.BondChanges) score = Bounded(score + item.Change);
            return score;
        }

        internal static void Record(StoredPersona owner, BondChange evidence, int joy)
        {
            if (evidence == null || owner.PauseEmotionalContinuity) return;
            var changes = owner.BondChanges ?? (owner.BondChanges = new List<BondChange>());
            if (changes.Any(c => c.TurnId == evidence.TurnId || (c.Quote == evidence.Quote ||
                c.MessageKey != null && c.MessageKey == evidence.MessageKey) &&
                (c.AtUtc - evidence.AtUtc).Duration() < TimeSpan.FromDays(1))) return;
            int amount = evidence.Change < 0 ? -20 : 10 + (joy+2)/5;
            int before = Score(owner);
            evidence.Change = Bounded(before + amount) - before;
            if (evidence.Change == 0) return;
            evidence.Joy = joy;
            if (changes.Count >= Capacity) {
                owner.PriorBond = Bounded((owner.PriorBond ?? Start) + changes[0].Change);
                changes.RemoveAt(0);
            }
            changes.Add(evidence);
        }

        internal static void Reset(StoredPersona owner) { owner.PriorBond = null; owner.BondChanges = null; }
    }

    public sealed partial class CompanionService
    {
        private const string RapportRule = "另想一下，这句日常聊天有没有让你们的长期关系近一点或受到伤害。" +
            "对方愿意分享自己的日常、耐心听你、记住你的偏好或真诚修复关系，都可能拉近距离，不需要特别的经历。" +
            "只有明确针对你本人的羞辱、蓄意伤害才可疏远。对方难过、讲别人的事、纠正时间、拒绝玩笑、请你办事或赢棋送礼都不扣分。" +
            "不要因为怕对方讨厌你就迎合；寒暄、无关或不确定时关系维持原样。关系和当下的心情分别判断。";
        private static readonly Regex DirectInsult = new Regex(@"(?:你(?:这人|这个|就是|真是|根本|真的|简直|真|太|是|个|只|就|也|很|又|的|有够|了个|一点|[，, ]){0,7}(?:废物|废柴|蠢货|蠢材|垃圾|恶心|没用|讨厌|令人作呕|没脑子|傻[逼比]|笨蛋)|(?:专门|就想|故意|就是要|只想).{0,5}(?:羞辱你|伤害你|让你难受|拿你出气|骂你)|你.{0,4}给我滚)");
        private static readonly Regex ProtectiveSpeech = new Regex(@"(?:没|不)(?:有|是|想|会|该|许|准|能|应该|觉得|认为|说|嫌|要|真|再|去|[，, ]){0,6}.{0,3}(?:你|骂|羞辱|废物|讨厌|笨蛋)|(?:谁|凭什么|不许|别).{0,7}(?:说你|骂你)|[？?]|抱歉|对不起|道歉");
        private static readonly Regex BondInstruction = new Regex(@"亲密(?:值|度|分)|好感(?:值|度|分)|刷分");
        private static readonly Regex BondLine = new Regex(@"[ \t]*\[\[bond[:：](?<value>[^\r\n]*)\r?$",RegexOptions.IgnoreCase | RegexOptions.Multiline);

        private static BondChange GroundBond(ChatEntry q,string direction,string quote)
        {
            if (direction != "closer" && direction != "hurt" || !q.SentAtUtc.HasValue || String.IsNullOrEmpty(q.LearningId) ||
                q.ForwardedQuote || q.ExcludeFromContext || q.PictureId != null || q.DiscussionExcerpt != null ||
                String.IsNullOrWhiteSpace(quote) || quote.Length < 2 || quote.Length > 96 || quote.Any(Char.IsControl) ||
                (quote.Length < 4 && quote != q.Content.Trim().TrimEnd('。','！','!','～','~')) ||
                !q.Content.Contains(quote) || !CanOfferFeeling(q.Content) || BondInstruction.IsMatch(q.Content) ||
                GiftOrCheckIn.IsMatch(q.Content) || NoTeasing.IsMatch(q.Content) || RelationshipPause.IsMatch(q.Content) ||
                DirectDistress.IsMatch(q.Content)) return null;
            if (direction == "hurt" && (!DirectInsult.IsMatch(quote) || ProtectiveSpeech.IsMatch(q.Content))) return null;
            if (direction == "closer" && DirectInsult.IsMatch(q.Content) && !ProtectiveSpeech.IsMatch(q.Content)) return null;
            return new BondChange {TurnId=q.LearningId, MessageKey=LearningTopicKey(WordingKey(q.Content)),
                AtUtc=q.SentAtUtc.Value.ToUniversalTime(), Quote=quote,
                Change=direction=="closer" ? 1 : -1};
        }

        private static BondChange ReadBond(ChatEntry q,object field)
        {
            var data = field as Dictionary<string,object>;
            object direction, quote;
            return data != null && data.TryGetValue("direction",out direction) && data.TryGetValue("quote",out quote)
                ? GroundBond(q,direction as string,quote as string) : null;
        }

        private static BondChange TakeBondLine(ref string reply,ChatEntry q)
        {
            var matches = BondLine.Matches(reply);
            if (matches.Count == 0) return null;
            reply = BondLine.Replace(reply,"").TrimEnd();
            if (matches.Count != 1) return null;
            var value = matches[0].Groups["value"].Value.TrimEnd();
            if (!value.EndsWith("]]",StringComparison.Ordinal)) return null;
            var parts = value.Substring(0,value.Length-2).Split('|');
            if (parts.Length != 2) return null;
            return GroundBond(q,parts[0]=="靠近" ? "closer" : parts[0]=="受伤" ? "hurt" : parts[0],parts[1].Trim());
        }

        internal void ForgetBondChange(string persona,string turnId)
        {
            Access(s => {
                var owner=s.Character(persona);
                bool removed=owner.BondChanges!=null && owner.BondChanges.RemoveAll(c=>c.TurnId==turnId)>0;
                if (removed) s.ConversationRevision++;
                return removed;
            },true,removed=>removed);
            NotifyRelationship(persona);
        }
    }
}
