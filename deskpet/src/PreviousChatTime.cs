using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // A question about the journal has a local source. Standalone letters live in
    // a different collection. Only a saved, visible pair can be a conversation round.
    internal static class PreviousChatTime
    {
        private const string People = @"(?:我们(?:俩|两个)?|咱们(?:俩)?|咱俩|我俩|我和你|你和我|我跟你|你跟我|我)";
        private const string Last = @"(?:上(?:一)?(?:次|回|轮)|最近一次|最后一次|前一次|上一条)";
        private const string Talk = @"(?:(?:(?:跟|和|找)[你我])?(?:聊(?:过天|了天|过|两句|天)?|说(?:过)?话|交谈|对话|联系)|找你|(?:给你)?发(?:给你|过)?(?:的)?(?:消息|信息))";
        private const string When = @"(?:什么时候|啥时候|哪(?:一)?天|几月几[号日]|几号|几点(?:钟|几分)?|几时|什么时间|时间)";
        private const string Gap = @"(?:多久|多长时间|多少(?:天|小时|分钟)|几(?:天|个小时|分钟))";
        private const string Subject = "(?:" + People + "|你(?=" + Last + "(?:跟我|和我)))?" + Last + People + "?";
        private static readonly Regex Lead = new Regex(@"\A(?:(?:嗯+|那么?|对了|知乎娘|知知|请问|我想(?:知道|问(?:一下)?)|我是问|我问的是|请告诉我|你(?:现在)?(?:还)?(?:能否|能不能|可不可以|能|可以)?(?:知道|知不知道|记得|记不记得|查到|查一下|看看|看到|告诉我)|还记得|告诉我)[，,。]*)+");
        private static readonly Regex Direct = new Regex(@"\A(?:" + Subject + "(?:" + Talk + @"(?:的时间|的)?(?:具体)?是?在?"
            + When + "|是?在?" + When + "(?:才|还|在)?" + Talk + ")|(?:现在)?(?:距(?:离)?|从)?" + Subject
            + Talk + @"(?:(?:距(?:离)?|到)现在)?(?:已经)?(?:有|过(?:去)?|隔)?了?" + Gap + "|" + People + @"(?:有|已经有|已经)?"
            + Gap + @"没(?:有)?" + Talk + "|(?:" + People + @"的?)?(?:发(?:给你)?的)?上(?:一)?条消息(?:是|在)?" + When + @"(?:发(?:给你)?)?)\z");
        private static readonly Regex Followup = new Regex(@"\A(?:当时|具体|到底|距(?:离)?现在|已经过去)?(?:隔了|过去|过了)?(?:是|在)?(?:"
            + When + "|" + Gap + @")\z");
        private static readonly Regex WantsGap = new Regex(Gap);

        private static string Wording(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 160) return "";
            string text = Regex.Replace(input.Trim(), @"\s+", "").TrimEnd('?', '？', '!', '！', '。', '~', '～');
            text = Lead.Replace(text, "");
            return Regex.Replace(text, @"(?:的|了|来着|呢|啊|呀|嘛|吗|么)+\z", "");
        }

        internal static bool IsQuestion(string input, StoredPersona owner, DateTime nowUtc)
        {
            string text = Wording(input);
            return QuotedMessageTime.Parse(input)!=null || Direct.IsMatch(text) || (Followup.IsMatch(text) && RecentQueryRound(owner,nowUtc).HasValue);
        }

        // The chat timeline starts a new group after five minutes or a Beijing date
        // change. A bare "具体几点" in that new group does not refer to yesterday's lookup.
        private static long? RecentQueryRound(StoredPersona owner, DateTime nowUtc)
        {
            var turns = owner.Turns;
            if (turns.Count < 2 || !turns[turns.Count-1].ConversationTimeRound.HasValue) return null;
            var sent = turns[turns.Count-2].SentAtUtc;
            if (!sent.HasValue) return null;
            var now = BeijingTime.FromUtc(nowUtc);
            var then = BeijingTime.FromUtc(sent.Value);
            return now.Date == then.Date && now >= then && now-then < TimeSpan.FromMinutes(5) ?
                turns[turns.Count-1].ConversationTimeRound : null;
        }

        internal static ChatEntry Answer(string input, StoredPersona owner, DateTime nowUtc, Func<ChatEntry,bool> visible,
            Func<ChatLetter,bool> visibleLetter = null)
        {
            var quoted = QuotedMessageTime.Parse(input);
            if (quoted!=null) return quoted.Find(owner,nowUtc,visible,visibleLetter);
            string text = Wording(input);
            var turns = owner.Turns;
            long end = Math.Max(owner.CompletedRounds, turns.Count / 2);
            long start = end - turns.Count / 2 + 1;
            long round = end;
            long? reference = RecentQueryRound(owner,nowUtc);
            // A literal request for the previous *message* includes a just-sent lookup.
            bool follow = reference.HasValue && !text.Contains("条消息");
            if (follow) round = reference.Value;
            ChatEntry user = null, answer = null;
            for (; round >= start && round <= end; round--) {
                int i = (int)(round-start)*2;
                if (visible(turns[i+1])) { user = turns[i]; answer = turns[i+1]; break; }
                if (follow) break;
            }
            // A follow-up sticks to its original round, even after a restart or a
            // permission change. Never silently substitute another person's data.
            if (user == null)
                return new ChatEntry { ConversationTimeRound=0, Content="这份手记里还查不到你问的那一轮聊天时间。" };
            var receipt = new ChatEntry { ConversationTimeRound=round, ReadingScope=answer.ReadingScope,
                ProfilePermissions=answer.ProfilePermissions, ProfileWebOwner=answer.ProfileWebOwner, MemoryIds=answer.MemoryIds };
            DateTime now = BeijingTime.FromUtc(nowUtc);
            DateTime? sent = user.SentAtUtc.HasValue ? (DateTime?)BeijingTime.FromUtc(user.SentAtUtc.Value) : null;
            DateTime? replied = !answer.Silent && answer.SentAtUtc.HasValue ? (DateTime?)BeijingTime.FromUtc(answer.SentAtUtc.Value) : null;
            if (!sent.HasValue || sent > now) {
                receipt.Content = !sent.HasValue ? "上一轮没留下你的发送时间。" : "手记里那一轮的时间比现在还晚，我没法确认是几点。";
                if (!sent.HasValue && replied.HasValue && replied <= now)
                    receipt.Content += "能查到我回复那条消息是北京时间 " + Format(replied.Value) + "。";
                return receipt;
            }
            receipt.Content = "上次你发消息是北京时间 " + Format(sent.Value) + "。";
            if (WantsGap.IsMatch(text))
                receipt.Content += "到你这次发消息，" + Elapsed(now - sent.Value) + "。";
            else if (replied.HasValue && replied >= sent && replied <= now && Format(sent.Value) != Format(replied.Value))
                receipt.Content += "我回复你时是 " + Format(replied.Value) + "。";
            return receipt;
        }

        private static string Format(DateTime time)
        { return time.ToString("yyyy年M月d日 HH:mm", CultureInfo.InvariantCulture); }

        private static string Elapsed(TimeSpan delta)
        {
            if (delta.TotalMinutes < 1) return "还不到 1 分钟";
            return ("隔了 " + (delta.Days > 0 ? delta.Days+" 天 " : "") +
                (delta.Hours > 0 ? delta.Hours+" 小时 " : "") +
                (delta.Minutes > 0 ? delta.Minutes+" 分钟" : "")).TrimEnd();
        }
    }
}
