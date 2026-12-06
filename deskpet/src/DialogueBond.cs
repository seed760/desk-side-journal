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
        internal bool WaitingEvidence { get { return TurnId!=null && TurnId.StartsWith("wait/",StringComparison.Ordinal); } }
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

        internal static BondChange PreviousDialogueChange(StoredPersona owner)
        {
            var turns = owner.Turns;
            if (owner.BondChanges == null || turns == null || turns.Count < 2) return null;
            var user = turns[turns.Count - 2];
            var answer = turns[turns.Count - 1];
            if (user.Role != "user" || answer.Role != "assistant" || user.ExcludeFromContext || answer.ExcludeFromContext ||
                user.ForwardedQuote || user.DiscussionExcerpt != null || user.PictureId != null ||
                answer.ReadingScope != null || answer.ProfilePermissions != null || answer.Sources != null) return null;
            return owner.BondChanges.LastOrDefault(c => c.TurnId == user.LearningId);
        }

        internal static void Record(StoredPersona owner, BondChange evidence, int joy)
        {
            if (evidence == null || owner.PauseEmotionalContinuity) return;
            if (evidence.Change == 0) {
                var mistaken = PreviousDialogueChange(owner);
                if (mistaken != null) owner.BondChanges.Remove(mistaken);
                return;
            }
            var changes = owner.BondChanges ?? (owner.BondChanges = new List<BondChange>());
            if (changes.Any(c => c.TurnId == evidence.TurnId)) return;
            // A repeated send in the same exchange is common. The same words in a later
            // conversation (or with a different meaning) are fresh relationship evidence.
            var latest=changes.LastOrDefault();
            var previous=owner.Turns==null ? null : owner.Turns.LastOrDefault(t=>t.Role=="user");
            if (latest!=null && previous!=null && previous.LearningId==latest.TurnId &&
                latest.MessageKey!=null && latest.MessageKey==evidence.MessageKey &&
                Math.Sign(latest.Change)==Math.Sign(evidence.Change) &&
                (latest.AtUtc-evidence.AtUtc).Duration()<TimeSpan.FromMinutes(5)) return;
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
        private const string RapportRule = "另想一下，接完这句话，你以后还愿不愿意把在意的事交给这个人？用你的人设、能看到的前情和对方这句原话分别判断关系和心情。" +
            "记得你随口说过的偏好、坦诚分享或认真修复失约，都可能让你靠近。已有承诺被轻描淡写地推开、你说过的边界再次被忽视，也可能让你往后退，即使对方说得很客气。" +
            "一句短答可以有前因，也可以只是对方忙。对方说自己难过、合理拒绝、纠正你、在打趣或转述别人的话，先看清它落在谁身上。高兴、生气和关系变化是两件事。" +
            "只凭当前给你的事实。心里没有变化、证据不够就留空。不用讨好，也别为了让数值变化而找理由。游戏结果、礼物交易和要求改分本身不改变关系。";
        private const string BondQuote = "当前消息在96字以内、只有一行，可直接用 @本句 指向整条消息，手记会自动引用这句原文。较长的消息请逐字摘取其中一段，至多96字。";
        private const string BondTag = "关系有变化时，另起一行给程序 [[bond:靠近|@本句]] 或 [[bond:受伤|@本句]]；没有变化就省略该行。" + BondQuote;
        private const string BondFields = "顶层 rapport 取 null，或 {\"direction\":\"closer\",\"quote\":\"@本句\"}。觉得疏远时 direction 用 hurt。" + BondQuote;
        private static string PriorBondContext(StoredPersona owner, bool json)
        {
            var entry = DialogueBond.PreviousDialogueChange(owner);
            if (entry == null) return "";
            return "\n上一轮你判断关系" + (entry.Change > 0 ? "靠近" : "疏远") +
                "，当时引用的原话是" + Serializer().Serialize(entry.Quote) +
                "。如果上一笔的事实前提被本轮澄清推翻了，比如你把别人的台词误当成了对你说的话，可以撤回上一笔。" +
                (json ? "这时 rapport.direction 用 withdraw，quote 引用当前澄清。" : "这时用 [[bond:撤回上次|@本句]] 或引用当前澄清的原话。") +
                "对方纠正其他细节时，照常判断当前这句话。真有过的失约或伤害要保留；对方事后道歉、补救，你愿意再次相信他，就把今天的靠近另记一笔。";
        }
        private static readonly Regex BondLine = new Regex(@"[ \t]*\[\[bond[:：](?<value>[^\r\n]*)\r?$",RegexOptions.IgnoreCase | RegexOptions.Multiline);

        private static BondChange GroundBond(ChatEntry q,string direction,string quote)
        {
            if (quote == "@本句") quote = (q.Content ?? "").Trim();
            if (direction != "closer" && direction != "hurt" && direction != "withdraw" || q.Role!="user" || !q.SentAtUtc.HasValue || String.IsNullOrEmpty(q.LearningId) ||
                q.ForwardedQuote || q.ExcludeFromContext || q.PictureId != null || q.DiscussionExcerpt != null ||
                String.IsNullOrWhiteSpace(q.Content) || String.IsNullOrWhiteSpace(quote) || quote.Length > 96 ||
                quote.Any(Char.IsControl) || !q.Content.Contains(quote) ||
                PrivateDetails.IsMatch(q.Content) || q.Content.Contains("[[")) return null;
            string whole=q.Content.Trim();
            if (!quote.Any(Char.IsLetterOrDigit) && quote!=whole) return null;
            return new BondChange {TurnId=q.LearningId, MessageKey=LearningTopicKey(WordingKey(q.Content)),
                AtUtc=q.SentAtUtc.Value.ToUniversalTime(), Quote=quote,
                Change=direction=="closer" ? 1 : direction=="hurt" ? -1 : 0};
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
            string direction = parts[0]=="靠近" ? "closer" : parts[0]=="受伤" ? "hurt" : parts[0]=="撤回上次" ? "withdraw" : parts[0];
            return GroundBond(q,direction,parts[1].Trim());
        }

        internal void ForgetBondChange(string persona,string turnId)
        {
            Access(s => {
                var owner=s.Character(persona);
                bool removed=owner.BondChanges!=null && owner.BondChanges.RemoveAll(c=>c.TurnId==turnId)>0;
                if (removed) {
                    AwardFeelingMilestones(s,owner,DateTime.UtcNow);
                    s.ConversationRevision++;
                }
                return removed;
            },true,removed=>removed);
            NotifyRelationship(persona);
        }
    }
}
