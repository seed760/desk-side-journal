using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed class ReplyExposure
    {
        internal string Owner, FullText;
        internal DateTime SentAt;
        internal int[] Lengths;

        internal int[] For(StoredPersona owner, string scope)
        {
            var last = owner.Turns.LastOrDefault();
            if (owner.Id != Owner || last == null || !last.SentAtUtc.HasValue || last.Content != FullText ||
                (last.ReadingScope != null && last.ReadingScope != scope) ||
                last.SentAtUtc.Value.Ticks / TimeSpan.TicksPerMillisecond != SentAt.Ticks / TimeSpan.TicksPerMillisecond)
                return null;
            return Lengths;
        }

        internal static string Visible(ChatEntry reply, int[] lengths)
        {
            if (lengths == null) return reply.Content;
            var parts = ChatReplyBubbles.Read(reply);
            if (lengths.Length != parts.Length) return reply.Content;
            for (int i = 0; i < parts.Length; i++)
            {
                if (lengths[i] == -1) continue;
                string compact = String.Join(" ", parts[i].Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                parts[i] = lengths[i] <= 0 ? "" : compact.Substring(0, Math.Min(lengths[i], compact.Length));
            }
            return String.Join("\n", parts.Where(p => p.Length != 0));
        }

        internal static string BeforeNextInput(List<ChatEntry> turns, int questionIndex, int[] currentView = null)
        {
            int next = questionIndex + 2;
            var reply=turns[questionIndex+1];
            return Visible(reply,(next<turns.Count ? turns[next].PreviousVisibleLengths : currentView)??reply.DiaryShown);
        }

        private static readonly Regex ShortAck = new Regex(@"^(?:嗯{1,3}|好(?:的|吧|哒)?|噢|哦|收到)[。！!~～\s]*$");
        private static readonly Regex Goodbye = new Regex(@"(?:^|[\s，。！!、,~～])(?:那|好啦|先)?(?:晚安|再见|回头见|明天见|我去睡了|我先睡了)[啊啦呀哦呢吧~～。！!，,\s]*$");

        internal static bool Closing(StoredPersona owner, string input, DateTime now, int[] shown, string scope)
        {
            if (!ShortAck.IsMatch(input) || owner.Turns.Count < 2) return false;
            var previous = owner.Turns[owner.Turns.Count - 2];
            var last = owner.Turns.Last();
            if (last.Silent || previous.ExcludeFromContext || last.ExcludeFromContext || last.Sources != null || last.ProfilePermissions != null ||
                (last.ReadingScope != null && last.ReadingScope != scope) || !last.SentAtUtc.HasValue ||
                (owner.Letters != null && owner.Letters.Any(l => (l.Binding == null || l.Binding == scope) && l.SentAtUtc > last.SentAtUtc.Value)))
                return false;
            var age = now.ToUniversalTime() - last.SentAtUtc.Value.ToUniversalTime();
            return age >= TimeSpan.Zero && age <= TimeSpan.FromMinutes(30) &&
                Goodbye.IsMatch(previous.Content) && Goodbye.IsMatch(Visible(last, shown));
        }
    }

    public partial class CompanionService
    {
        internal bool IsClosingAcknowledgment(string text)
        {
            return Access(s => ReplyExposure.Closing(s.Character(s.PersonaId), text, DateTime.UtcNow, null, Zhihu.ReadingScope));
        }
    }
}
