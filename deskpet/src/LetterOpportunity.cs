using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal enum LetterOpening { Quiet, Either }

    public sealed partial class CompanionService
    {
        // Voluntary speech uses the pet's existing awake clock. The curve only redistributes
        // opportunities inside its original range; reminders and Kanshan own separate clocks.
        internal static TimeSpan LetterInterval(double sample, CharacterAffect mood, int unanswered)
        {
            double activity = mood.Enabled ? (mood.Energy - CharacterAffect.RestEnergy) / 55.0 +
                (mood.Curiosity - CharacterAffect.RestCuriosity) / 75.0 + (mood.Joy - CharacterAffect.RestJoy) / 95.0 +
                (mood.Boredom - CharacterAffect.RestBoredom) / 180.0 - (mood.Concern - CharacterAffect.RestConcern) / 155.0 : 0;
            activity = Math.Max(-1.3, Math.Min(1.3, activity)) - Math.Min(3, unanswered) * .48;
            double position = Math.Pow(Math.Max(0, Math.Min(1, sample)), Math.Pow(2, activity));
            return TimeSpan.FromMinutes(10 + 35 * position);
        }

        private int UnansweredLetters(StoredPersona owner)
        {
            long round = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
            string scope = Zhihu.ReadingScope;
            return (owner.Letters ?? Enumerable.Empty<ChatLetter>()).Count(l => l.AfterRound == round && VisibleLetter(l,scope));
        }

        internal TimeSpan NextLetterInterval(DateTime now, double sample)
        {
            return Access(s => {
                var owner = s.Character(s.PersonaId);
                return LetterInterval(sample, CharacterAffect.At(owner, now), UnansweredLetters(owner));
            });
        }

        private static readonly Regex NeedQuiet = new Regex(@"(?:先|暂时|今天)?(?:别|不要|不用)(?:再)?(?:主动)?(?:找我|发来信|给我发消息|发消息给我|打扰我|联系我)|(?:我想|让我)(?:一个人)?(?:静[一静]*|安静一会|独处)|^(?:先)?(?:不用回了|别发了)[。！!\s]*$");
        private static readonly Regex Ending = new Regex(@"(?:^|[，,。\s])(?:那我先睡了|我去睡了|我先睡了|晚安|明天见|先聊到这[里儿]?)[啦啊吧呀了~～。.！!\s]*$");
        // Explicit app interactions can end a previous farewell. A background timer,
        // OS resume or an involuntary window becoming visible is not user input.
        private long lastDeskInputUtcTicks;
        internal void NoteDesktopInput(DateTime at)
        { System.Threading.Interlocked.Exchange(ref lastDeskInputUtcTicks, at.ToUniversalTime().Ticks); }

        private bool LeaveConversationQuiet(StoredPersona owner, DateTime now)
        { return ConversationPause(owner, now) != LetterOutcome.None; }

        private LetterOutcome ConversationPause(StoredPersona owner, DateTime now)
        {
            long activity = System.Threading.Interlocked.Read(ref lastDeskInputUtcTicks);
            if (activity > now.ToUniversalTime().Ticks) activity = 0;
            for (int i = owner.Turns.Count - 2; i >= 0; i -= 2) {
                var user = owner.Turns[i];
                var answer = owner.Turns[i+1];
                // Asking the clock or checking the agenda doesn't withdraw an earlier
                // request for quiet. Give the current exchange a little room as well.
                if (user.ForwardedQuote || user.ExcludeFromContext && answer.ExcludeFromContext) {
                    if (answer.SentAtUtc.HasValue && Fresh(answer.SentAtUtc.Value,now,TimeSpan.FromMinutes(2))) return LetterOutcome.RecentConversation;
                    if (user.SentAtUtc.HasValue && user.SentAtUtc.Value <= now)
                        activity = Math.Max(activity, user.SentAtUtc.Value.ToUniversalTime().Ticks);
                    continue;
                }
                return QuietAfter(user,answer,now,activity);
            }
            return LetterOutcome.None;
        }

        private static LetterOutcome QuietAfter(ChatEntry user, ChatEntry answer, DateTime now, long activity)
        {
            if (user.ExcludeFromContext || user.PictureId != null || user.DiscussionExcerpt != null ||
                !answer.SentAtUtc.HasValue || AttributedSpeech.IsMatch(user.Content)) return LetterOutcome.None;
            if (NeedQuiet.IsMatch(user.Content)) {
                bool active = user.Content.Contains("今天") ? BeijingTime.FromUtc(answer.SentAtUtc.Value).Date == BeijingTime.FromUtc(now).Date :
                    !Regex.IsMatch(user.Content, @"先|暂时|一会|静一静|独处") || Fresh(answer.SentAtUtc.Value, now, TimeSpan.FromHours(2));
                return active ? LetterOutcome.QuietRequest : LetterOutcome.None;
            }
            if (Fresh(answer.SentAtUtc.Value, now, TimeSpan.FromHours(3))) {
                if ((answer.Silent || Ending.IsMatch(user.Content)) && activity <= (user.SentAtUtc ?? answer.SentAtUtc.Value).ToUniversalTime().Ticks)
                    return LetterOutcome.RecentGoodbye;
                if (DropTopic.IsMatch(user.Content))
                    return LetterOutcome.LeaveSpace;
            }
            // A reply can finish immediately before the awake timer fires.
            return Fresh(answer.SentAtUtc.Value, now, TimeSpan.FromMinutes(2)) ? LetterOutcome.RecentConversation : LetterOutcome.None;
        }

        internal LetterOpening ChooseLetterOpening(DateTime now)
        { LetterOutcome reason; return ChooseLetterOpening(now,out reason); }

        internal LetterOpening ChooseLetterOpening(DateTime now,out LetterOutcome reason)
        {
            reason = LetterOutcome.RecentConversation;
            if (sendGate.CurrentCount == 0) return LetterOpening.Quiet;
            var why = LetterOutcome.None;
            var opening = Access(s => {
                var owner = s.Character(s.PersonaId);
                why = ConversationPause(owner,now);
                if (why != LetterOutcome.None) return LetterOpening.Quiet;
                if (!LetterDue(s, now)) { why = LetterOutcome.RecentLetter; return LetterOpening.Quiet; }
                return LetterOpening.Either;
            });
            reason = why;
            return opening;
        }

        internal object LetterSituation(string persona,DateTime now,QuietLetterSeed seed=null)
        {
            return Access(s=>{
                var p=s.Character(s.PersonaId);
                if (p.Id!=persona) throw new OperationCanceledException("人设已切换。");
                string scene=seed==null ? "" : seed.Recent!=null ? String.Join(" ",seed.Recent.Turns.Select(t=>t.user)) :
                    seed.Occasion!=null ? seed.Occasion.Cue : seed.Text;
                var originals=new Dictionary<string,string>(StringComparer.Ordinal);
                if (seed!=null && seed.Recent!=null) foreach (var turn in seed.Recent.Turns) {
                    if (turn.UserId!=null) originals[turn.UserId]=turn.user;
                    if (turn.AssistantId!=null) originals[turn.AssistantId]=turn.assistant;
                }
                var agreements=seed==null ? null : LetterAgreements(p,scene,now,visible:originals);
                if (seed!=null) seed.Agreements=agreements;
                return DescribeLetterSituation(p,now,agreements);
            });
        }

        private object DescribeLetterSituation(StoredPersona p,DateTime now,AgreementSelection agreements=null)
        {
                var mood=CharacterAffect.At(p,now);
                var relationship=new RelationshipJournal(p,new List<SharedMoment>());
                var last=p.Turns.LastOrDefault(t=>t.Role=="user" && !t.ForwardedQuote && t.SentAtUtc.HasValue && t.SentAtUtc.Value<=now);
                return new {relationship=relationship.Stage,rapport=relationship.Score/10m,agreements=agreements==null ? null : agreements.Text,
                    inner_diary=agreements==null ? null : agreements.InnerText,
                    mood=mood.Enabled ? new {愉快=mood.Joy,精力=mood.Energy,好奇=mood.Curiosity,无聊=mood.Boredom,牵挂=mood.Concern} : null,
                    letters_since_latest_exchange=UnansweredLetters(p),
                    minutes_since_user=last==null ? (long?)null : (long)(now-last.SentAtUtc.Value).TotalMinutes};
        }

        private static bool TopicReady(StoredPersona owner, DateTime now)
        {
            var topic = owner.OpenTopic;
            return !owner.PauseEmotionalContinuity && topic != null && !topic.Asked && now >= topic.FromUtc && now < topic.UntilUtc;
        }

        internal static string KnownBeforeInvitation(string quote)
        {
            var words = ContinueLater.Match(quote);
            if (!words.Success) return null;
            int start = quote.LastIndexOfAny(new[] {'。','，',',','；',';','！','!','\n'}, words.Index);
            return start < 0 ? null : quote.Substring(0, start).Trim();
        }

        internal static bool TakesOverInvitation(string wording, string topic)
        {
            if (Regex.IsMatch(wording, @"(?:你(?:现在|回头|有空)?(?:应该|得赶紧|记得|别忘|要抓紧)|(?:回头|现在|这下|接下来)(?:可|真|就|还是)?(?:该|得)(?:给|把|去|好好|赶紧))|" +
                @"(?:赶紧|抓紧)(?:去|给|把|告诉我)|(?:记得|别忘了?)(?:回来|告诉我|交给我)|(?:做好了没|弄完了没|什么时候才能|进度怎么样)")) return true;
            if (!Regex.IsMatch(topic, @"名字|命名|取名|起名|题名|叫什么")) return false;
            return Regex.IsMatch(wording, @"(?:我|要不|不如|干脆|可以|索性|就|叫它|叫作).{0,14}(?:取名|起名|命名|叫[做作它个“「『""：:]|就叫)|" +
                @"(?:给它|给.{1,6})(?:取|起)个.{0,5}名|(?:名字|名儿)(?:就|可以)?叫|(?:我|要不|不如|就).{0,8}叫.{1,12}(?:吧|挺好)");
        }

        // A recollection only uses unscoped material belonging to this persona. A deleted or
        // corrected memory retires its user turns; a post citation or a model reply supplies no evidence.
        internal static bool LetterMaterial(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && !PrivateDetails.IsMatch(text) && !DropTopic.IsMatch(text) &&
                !NeedQuiet.IsMatch(text) && !ContinueLater.IsMatch(text) &&
                !Regex.IsMatch(text, @"自杀|自残|家暴|性侵|病危|去世|葬礼|不要再提|不想提起|\[\[");
        }

        internal static HashSet<string> LetterKeywords(string text)
        {
            var words = Terms(text);
            words.ExceptWith(MemoryConnectives);
            return words;
        }

        private static readonly Regex ShortResult = new Regex(@"^(?:嗯[，, ]*)?(?:我)?(?:终于|顺利|总算)?(?:过了|通过了|没过|没通过|结束了|搞定了|拿到结果了)[啦啊呀了。！!～\s]*$");
        private static readonly Regex OtherPersonsResult = new Regex(@"(?:室友|同事|朋友|同学|同桌|[他她])(?:的)?(?:那[场个次])?(?:答辩|面试|汇报|考试|比赛)");
        private static readonly Regex InvitationSubjects = new Regex(@"答辩|面试|汇报|考试|比赛|演出|作业|评审");

        private static bool FinishedInvitation(StoredPersona owner, string input, bool sameTopic, bool withdrawalsOnly)
        {
            var topic = owner.OpenTopic;
            if (input.Contains("？") || input.Contains("?") || OtherSubject.IsMatch(input) || OtherPersonsResult.IsMatch(input) ||
                Regex.IsMatch(input, @"希望|要是|如果|还没(?:有)?(?:结束|搞定|解决|拿到结果)|不知道.{0,4}(?:过没过|通过)|没过(?:怎么|的话|之前)")) return false;
            if (withdrawalsOnly) {
                // A recent answer may inherit a Zhihu permission. The user's own explicit report
                // can withdraw an existing invitation without consulting that article or its replies.
                if (!sameTopic || !input.Contains("我") || ShortResult.IsMatch(input) || !FinishedTopic.IsMatch(input) ||
                    Regex.IsMatch(input, @"帖子|文章|原文|文中|评论|作者|题主|书里|主角|主人公|他人|别人|有人")) return false;
                var subjects = InvitationSubjects.Matches(topic.Quote).Cast<Match>().ToList();
                if (subjects.Count > 0) return subjects.Any(m => input.Contains(m.Value));
                var words = LetterKeywords(input);
                return LetterKeywords(topic.Quote).Count(words.Contains) >= 2;
            }
            if (!ShortResult.IsMatch(input)) return sameTopic && FinishedTopic.IsMatch(input);

            // A bare “过了！” has no subject. Resolve it only against the immediately preceding
            // conversation or an actual letter about this invitation, never an unrelated future plan.
            long round = Math.Max(owner.CompletedRounds, owner.Turns.Count / 2);
            var latest = (owner.Letters ?? Enumerable.Empty<ChatLetter>()).LastOrDefault(l => l.Body != null && l.AfterRound == round);
            if (latest != null) return latest.Receipt == "topic:" + topic.Id;
            if (owner.Turns.Count < 2) return false;
            var user = owner.Turns[owner.Turns.Count - 2];
            var answer = owner.Turns.Last();
            if (user.ForwardedQuote || user.ExcludeFromContext || answer.ExcludeFromContext || user.DiscussionExcerpt != null || user.PictureId != null ||
                answer.ReadingScope != null || answer.ProfilePermissions != null || AttributedSpeech.IsMatch(user.Content)) return false;
            if (user.Content.StartsWith(topic.Quote, StringComparison.Ordinal) || user.Content == topic.NewPlan) return true;
            return InvitationSubjects.Matches(topic.Quote)
                .Cast<Match>().Any(m => user.Content.Contains(m.Value) && !OtherPersonsResult.IsMatch(user.Content));
        }

        private static ChatEntry FeelingWitness(StoredPersona owner, DateTime now, bool invited = false)
        {
            var feeling = owner.Feeling;
            if (owner.PauseEmotionalContinuity || feeling == null || String.IsNullOrEmpty(feeling.TurnId) ||
                !MoodClock.Fresh(owner,feeling.AtUtc,now,TimeSpan.FromHours(2)) || !LetterMaterial(feeling.Quote)) return null;
            Guid turnId;
            if (!Guid.TryParseExact(feeling.TurnId, "N", out turnId)) return null;
            for (int i = owner.Turns.Count - 2; i >= 0; i -= 2) {
                var user = owner.Turns[i]; var reply = owner.Turns[i + 1];
                if (user.LearningId != feeling.TurnId) continue;
                return user.Role == "user" && !user.ForwardedQuote && !user.ExcludeFromContext && !reply.ExcludeFromContext && user.PictureId == null &&
                    user.DiscussionExcerpt == null && reply.ReadingScope == null && reply.ProfileRequestKey == null &&
                    reply.ProfilePermissions == null && (reply.Sources == null || reply.Sources.Count == 0) &&
                    (LetterMaterial(user.Content) || invited && owner.OpenTopic != null && user.Content.StartsWith(owner.OpenTopic.Quote, StringComparison.Ordinal)) &&
                    user.Content.Contains(feeling.Quote) ? user : null;
            }
            return null;
        }

        internal static bool SimilarLetter(string text, string previous)
        {
            var a = Terms(text); var b = Terms(previous);
            int shared = a.Count(b.Contains);
            return shared >= 4 && (double)shared / Math.Max(a.Count, b.Count) >= .76;
        }
    }
}
