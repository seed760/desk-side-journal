using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    // Keep only short-lived, reversible contributions. The existing latest feeling owns
    // the quoted evidence; this ledger needs only its fingerprint, never another transcript.
    internal sealed class AffectEvent
    {
        public DateTime AtUtc { get; set; }
        public string Id { get; set; }
        public string MessageKey { get; set; }
        public string First { get; set; }
        public string Second { get; set; }
        public string Strength { get; set; }
        public string Gift { get; set; }
    }

    internal enum GiftAffect { Cheer, Novelty, Rest, Foxtail, Flowers, Coffee }

    internal sealed class CharacterAffect
    {
        internal const int RestJoy = 52, RestEnergy = 50, RestCuriosity = 45, RestBoredom = 25, RestConcern = 12;
        internal bool Enabled, CanClear, HasActiveContribution;
        internal bool FeelsCloser, FeelingIsFading;
        internal DateTime? LatestContributionUtc;
        internal int Joy = RestJoy, Energy = RestEnergy, Curiosity = RestCuriosity, Boredom = RestBoredom, Concern = RestConcern;
        internal string First, Second, Status = "", LastChatReview;

        internal const string FeelingNames = "放心、雀跃、挂心、好奇、不好意思、得意、惋惜、意外、佩服、期待、欣慰、失落、开心、心疼、紧张、无奈、感动、释然、惦念、惊喜、委屈、害羞、感激、烦躁、沮丧、满足、困倦、无聊、兴奋、安心、犹豫、气恼、怅然、被逗乐、哭笑不得";
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(4);
        private const int MaxEvents = 32;

        // Rows are independent design values for joy, energy, curiosity, boredom and concern.
        // Opposite directions need not cancel on every axis: delight can coexist with concern.
        private static readonly Dictionary<string,int[]> Reactions = new Dictionary<string,int[]> {
            {"放心",new[]{7,-2,0,-2,-16}}, {"雀跃",new[]{15,13,4,-10,-2}}, {"挂心",new[]{-3,-1,3,-3,17}},
            {"好奇",new[]{3,6,18,-13,0}}, {"不好意思",new[]{3,4,2,-5,6}}, {"得意",new[]{13,8,1,-6,-2}},
            {"惋惜",new[]{-9,-4,1,-2,7}}, {"意外",new[]{1,9,13,-9,3}}, {"佩服",new[]{8,4,12,-8,0}},
            {"期待",new[]{7,8,14,-10,1}}, {"欣慰",new[]{12,1,0,-4,-9}}, {"失落",new[]{-13,-8,-3,2,5}},
            {"开心",new[]{14,6,2,-9,-3}}, {"心疼",new[]{-5,-2,0,-3,16}}, {"紧张",new[]{-5,10,1,-4,14}},
            {"无奈",new[]{-6,-7,-1,4,3}}, {"感动",new[]{12,1,4,-6,-3}}, {"释然",new[]{8,-2,0,-2,-15}},
            {"惦念",new[]{1,-1,4,-2,12}}, {"惊喜",new[]{14,10,12,-12,-2}}, {"委屈",new[]{-13,-4,0,1,8}},
            {"害羞",new[]{5,5,1,-4,4}}, {"感激",new[]{12,3,1,-5,-4}}, {"烦躁",new[]{-10,8,-4,6,5}},
            {"沮丧",new[]{-14,-11,-3,3,5}}, {"满足",new[]{13,-2,1,-10,-6}}, {"困倦",new[]{0,-16,-3,2,0}},
            {"无聊",new[]{-2,-7,-3,17,0}}, {"兴奋",new[]{11,16,10,-12,1}}, {"安心",new[]{8,-3,1,-3,-13}},
            {"犹豫",new[]{-1,-2,5,-1,8}}, {"气恼",new[]{-13,9,-3,-2,4}}, {"怅然",new[]{-9,-6,1,0,2}},
            {"被逗乐",new[]{14,8,2,-12,-3}}, {"哭笑不得",new[]{5,3,3,-7,2}}
        };

        private static readonly Dictionary<string,int[]> Gifts = new Dictionary<string,int[]> {
            {"cheer",new[]{7,2,0,-4,-2}}, {"novelty",new[]{3,2,6,-9,0}}, {"rest",new[]{3,5,0,-2,-6}},
            {"foxtail",new[]{0,0,0,-5,0}}, {"flowers",new[]{5,0,0,0,0}}, {"coffee",new[]{0,5,0,0,0}}
        };

        private enum FeelingFamily { Other, Glad, Concerned, Sad, Shy, Angry, Settled }

        private static FeelingFamily Family(string label)
        {
            switch (label) {
                case "雀跃": case "开心": case "欣慰": case "感激": case "感动": case "期待":
                case "满足": case "兴奋": case "得意": case "惊喜": case "被逗乐": return FeelingFamily.Glad;
                case "挂心": case "惦念": case "紧张": case "心疼": return FeelingFamily.Concerned;
                case "失落": case "委屈": case "惋惜": case "沮丧": case "怅然": return FeelingFamily.Sad;
                case "害羞": case "不好意思": return FeelingFamily.Shy;
                case "气恼": case "烦躁": return FeelingFamily.Angry;
                case "安心": case "释然": case "放心": return FeelingFamily.Settled;
                default: return FeelingFamily.Other;
            }
        }

        // Two feelings in one receipt share the same piece of evidence. The order still
        // affects the five levels, but does not make the smaller feeling disappear in speech.
        private static string MixedDisposition(string first, string second)
        {
            var a = Family(first);
            var b = Family(second);
            if (a > b) { var swap = a; a = b; b = swap; }
            if (a == FeelingFamily.Glad && b == FeelingFamily.Sad) return "高兴的那部分是真的，可惜的地方也还在。";
            if (a == FeelingFamily.Glad && b == FeelingFamily.Concerned) return "有件事让她高兴，心里也还悬着一点。";
            if (a == FeelingFamily.Glad && b == FeelingFamily.Shy) return "她心里高兴，真要说出口又有点不好意思。";
            if (a == FeelingFamily.Concerned && b == FeelingFamily.Sad) return "她替这件事难过，也还在惦记。";
            if (a == FeelingFamily.Sad && b == FeelingFamily.Angry) return "在意到有些生气，心里也难受。";
            if (a == FeelingFamily.Concerned && b == FeelingFamily.Settled) return "她松了口气，还有一点挂念。";
            return "";
        }

        // Only authored descriptions cross into the system message. The actual cause is
        // supplied in user context only where the topic and the original access both match.
        internal string PresentDisposition(bool related)
        {
            if (!Enabled) return "";
            if (related && First != null && Reactions.ContainsKey(First)) {
                bool mixed = Second != null && Second != First && Reactions.ContainsKey(Second);
                string note = "她当时的感受是" + First + (mixed ? "和" + Second : "") + "。";
                if (mixed) note += MixedDisposition(First,Second);
                if (FeelingIsFading) return note + "现在已经淡了。";
                return FeelsCloser ? note + "这次相处让她愿意稍微亲近一点。" : note;
            }
            if (!HasActiveContribution) return "";
            int[] changes = { Joy-RestJoy,Energy-RestEnergy,Curiosity-RestCuriosity,Boredom-RestBoredom,Concern-RestConcern };
            int strongest = 0;
            for (int i = 1; i < changes.Length; i++)
                if (Math.Abs(changes[i]) > Math.Abs(changes[strongest])) strongest = i;
            int change = changes[strongest];
            if (Math.Abs(change) < 3) return "";
            switch (strongest) {
                case 0: return change > 0 ? "她现在心情轻快些。" : "她现在心情有些低。";
                case 1: return change > 0 ? "她现在挺有精神。" : "她现在精神稍差。";
                case 2: return change > 0 ? "她现在好奇心多了一点。" : "她现在兴致稍淡。";
                case 3: return change > 0 ? "她现在有点百无聊赖。" : "她现在不怎么觉得无聊。";
                default: return change > 0 ? "她心里还有些挂念。" : "她现在放松了些。";
            }
        }

        private static double Weight(string strength)
        { return strength == "轻" ? .55 : strength == "强" ? 1.25 : 1; }

        private static AffectEvent FromFeeling(CharacterFeeling f)
        {
            return new AffectEvent { Id = f.TurnId, MessageKey = f.MessageKey, AtUtc = f.AtUtc,
                First = f.First, Second = f.Second, Strength = f.Strength };
        }

        private static IEnumerable<AffectEvent> RecordedEvents(StoredPersona owner)
        {
            // 0.17 saves only the last verified reaction. Read it immediately after upgrade;
            // it is transferred into the ledger on the next change, preserving its original age.
            if (owner.AffectEvents == null) {
                var f = owner.Feeling;
                if (f != null && !String.IsNullOrWhiteSpace(f.Quote) && f.AtUtc > owner.FeelingClearedUtc.GetValueOrDefault())
                    yield return FromFeeling(f);
                yield break;
            }
            foreach (var e in owner.AffectEvents)
                if (e != null) yield return e;
        }

        private static void Add(double[] totals, int[] shift, double weight)
        {
            for (int i = 0; i < totals.Length; i++) totals[i] += shift[i] * weight;
        }

        private static int Level(int baseline, double change)
        {
            // Each new contribution has less visible effect toward the limits.
            int space = change >= 0 ? 100 - baseline : baseline;
            return baseline + (int)Math.Round(Math.Sign(change) * space * (1 - Math.Exp(-Math.Abs(change) / space)));
        }

        internal static CharacterAffect At(StoredPersona owner, DateTime now)
        {
            now = now.ToUniversalTime();
            var result = new CharacterAffect { Enabled = !owner.PauseEmotionalContinuity };
            if (!result.Enabled) return result;
            var totals = new double[5];
            AffectEvent gift = null;
            foreach (var e in RecordedEvents(owner)) {
                int[] shift;
                if (e.AtUtc == default(DateTime) || e.AtUtc > now) continue;
                if (e.Gift != null) {
                    if (!Gifts.TryGetValue(e.Gift,out shift)) continue;
                }
                else if (e.First == null || !Reactions.TryGetValue(e.First,out shift)) continue;
                if (!result.LatestContributionUtc.HasValue || result.LatestContributionUtc.Value < e.AtUtc)
                    result.LatestContributionUtc = e.AtUtc;
                var elapsed = MoodClock.Age(owner,e.AtUtc,now);
                if (elapsed < TimeSpan.Zero || elapsed >= Lifetime) continue;
                result.HasActiveContribution = true;
                double age = elapsed.TotalMinutes;
                // A contribution reaches baseline at four effective hours.
                double fade = Math.Exp(-age / 100) * (1 - age / Lifetime.TotalMinutes);
                if (e.Gift != null) {
                    Add(totals,shift,fade);
                    if (gift == null || e.AtUtc > gift.AtUtc) gift = e;
                }
                else {
                    double weight = Weight(e.Strength)*fade;
                    Add(totals,shift,weight);
                    if (e.Second != null && e.Second != e.First && Reactions.TryGetValue(e.Second,out shift))
                        Add(totals,shift,weight*.45);
                }
            }
            result.Joy = Level(result.Joy,totals[0]);
            result.Energy = Level(result.Energy,totals[1]);
            result.Curiosity = Level(result.Curiosity,totals[2]);
            result.Boredom = Level(result.Boredom,totals[3]);
            result.Concern = Level(result.Concern,totals[4]);
            var current = owner.Feeling;
            if (current != null && current.First != null && Reactions.ContainsKey(current.First) &&
                !String.IsNullOrWhiteSpace(current.Quote) && MoodClock.Fresh(owner,current.AtUtc,now,TimeSpan.FromHours(2)) &&
                current.AtUtc > owner.FeelingClearedUtc.GetValueOrDefault()) {
                result.First = current.First;
                if (current.Second != null && current.Second != current.First && Reactions.ContainsKey(current.Second)) result.Second = current.Second;
                result.FeelingIsFading = !MoodClock.Fresh(owner,current.AtUtc,now,TimeSpan.FromMinutes(25));
                result.FeelsCloser = current.FeelsCloser && !result.FeelingIsFading;
            }
            result.Status = CompanionService.ExperienceStatus(owner,now);
            if (gift != null && MoodClock.Fresh(owner,gift.AtUtc,now,TimeSpan.FromHours(2))) {
                string note;
                switch (gift.Gift) {
                    case "foxtail": note = "玩了会儿你送的猫尾草，没那么无聊了。"; break;
                    case "flowers": note = "收到你送的花花，心情亮了一点。"; break;
                    case "coffee": note = "喝了你送的咖啡，精神好了一点。"; break;
                    case "novelty": note = "收到的小礼物添了点新鲜感。"; break;
                    case "rest": note = "收到的小礼物松快了一些。"; break;
                    default: note = "收到的小礼物添了点好心情。"; break;
                }
                result.Status += (result.Status.Length == 0 ? "" : "\n") + note;
            }
            result.CanClear = result.LatestContributionUtc.HasValue || result.Status.Length > 0;
            return result;
        }

        private static bool AddEvent(StoredPersona owner, AffectEvent entry, DateTime now)
        {
            if (owner.PauseEmotionalContinuity || !MoodClock.Fresh(owner,entry.AtUtc,now,Lifetime) ||
                entry.AtUtc <= owner.FeelingClearedUtc.GetValueOrDefault() ||
                entry.AtUtc <= owner.AffectTrimmedThroughUtc.GetValueOrDefault()) return false;
            var events = RecordedEvents(owner).Where(e => MoodClock.Fresh(owner,e.AtUtc,now,Lifetime)).OrderBy(e => e.AtUtc).ToList();
            if (events.Any(e => entry.Id != null && e.Id == entry.Id ||
                entry.MessageKey != null && e.MessageKey == entry.MessageKey)) return false;
            if (events.Count >= MaxEvents && entry.AtUtc <= events[events.Count-MaxEvents].AtUtc) return false;
            events.Add(entry);
            if (events.Count > MaxEvents) {
                events = events.OrderBy(e => e.AtUtc).ToList();
                owner.AffectTrimmedThroughUtc = events[events.Count-MaxEvents-1].AtUtc;
                events = events.Skip(events.Count-MaxEvents).ToList();
            }
            owner.AffectEvents = events;
            return true;
        }

        internal static bool Record(StoredPersona owner, CharacterFeeling f, DateTime now)
        { return AddEvent(owner,FromFeeling(f),now); }

        internal static bool RecordOwn(StoredPersona owner,string id,OwnSpeechFeeling feeling,DateTime now)
        {
            return feeling!=null && AddEvent(owner,new AffectEvent {Id=id,First=feeling.first,
                Strength=feeling.strength,AtUtc=now.ToUniversalTime()},now);
        }

        // The wallet records the mood change and consumes one owned gift together.
        internal static bool ApplyGift(StoredPersona owner, Guid receipt, GiftAffect effect, DateTime givenUtc, DateTime now)
        {
            if (receipt == Guid.Empty || !Enum.IsDefined(typeof(GiftAffect),effect)) return false;
            return AddEvent(owner,new AffectEvent { Id = "gift/" + receipt.ToString("N"),
                Gift = effect.ToString().ToLowerInvariant(), AtUtc = givenUtc.ToUniversalTime() },now.ToUniversalTime());
        }

        internal static void Retract(StoredPersona owner, DateTime now)
        {
            var recent = owner.Feeling;
            var events = RecordedEvents(owner).Where(e => MoodClock.Fresh(owner,e.AtUtc,now,Lifetime)).ToList();
            var target = recent == null ? events.Where(e => e.Gift == null).OrderByDescending(e => e.AtUtc).FirstOrDefault() :
                events.FirstOrDefault(e => e.Gift == null && e.AtUtc == recent.AtUtc);
            if (target != null) events.Remove(target);
            if (recent != null && owner.SharedMoments!=null)
                owner.SharedMoments.RemoveAll(m => m.Kind=="close" && m.AtUtc==recent.AtUtc && m.Detail==recent.Quote);
            owner.AffectEvents = events;
            owner.Feeling = null;
            owner.FeelingClearedUtc = now;
        }
    }
}
