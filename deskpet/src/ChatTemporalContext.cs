using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // One foreground request. Times are attached only to turns actually replayed.
    internal sealed class ChatTemporalContext
    {
        private readonly DateTime now;
        private readonly DateTime sentAt;
        private DateTime? previous;
        private bool previousAwake, awake, napCorrection, askingAboutLetters;
        private bool reviewOrdinaryReply, reportedDuration;

        internal ChatTemporalContext(DateTime sentAtUtc) { sentAt = sentAtUtc; now = BeijingTime.FromUtc(sentAtUtc); }

        internal string Stamp(DateTime? utc)
        {
            if (!utc.HasValue) return "时间未记录";
            var local = BeijingTime.FromUtc(utc.Value);
            return local > now ? "发送时间待核实" : "北京时间 " + local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        internal string Label(string speaker, DateTime? utc, string body)
        { return "【手记·" + speaker + "｜" + Stamp(utc) + "】\n" + body; }

        internal string Current(string body) { return Label("本轮用户发送",sentAt,body); }

        private static readonly Regex Awake = new Regex(@"(?:^|[，,。！!？?\s]|[啦了呀])(?:我(?:自己)?)?(?:刚刚|早就|已经|刚|早|才)?(?:睡醒了|醒来?了|起床了)(?:[呀啊啦哦呢吧，,。！!\s]|$)");
        private static readonly Regex NapCorrection = new Regex(@"(?:这是|那是|那叫|我说的是|我说的只是|我是说|只是|就是)\s*(?:午睡|午觉)");
        private static readonly Regex AsksAboutSleep = new Regex(@"晚安|哄.{0,3}睡|叫.{0,3}睡|(?:想|要|得|该|打算|准备|继续|接着|能不能|可以|再).{0,4}(?:睡|躺)|睡多久|睡.{0,6}(?:够吗|多久|正常吗|合适)|困得|又困|助眠|作息建议");
        private static readonly Regex DeclinesSleepAdvice = new Regex(@"(?:不是(?:让|要)|不(?:要|用|想)|别).{0,7}(?:晚安|催.{0,3}睡|睡(?:觉)?吧|去睡|再睡)");
        private static readonly Regex UnsupportedSleep = new Regex(@"还睁着眼|(?:你|怎么|居然|竟然|是不是)还(?:在睡|没睡|没醒|醒着)|你(?:现在|这会儿)?(?:在午睡|在睡觉|在熬夜)|你.{0,6}(?:还在|又在)熬夜|以为你(?:还)?在熬夜|(?:去|继续|接着|快)睡(?:觉)?吧|睡吧睡吧|(?:快|赶紧|早点)去睡|那(?:你)?睡吧|怎么.{0,3}还不睡");
        private const string Duration = @"[零一二两三四五六七八九十\d半]+个?(?:小时|钟头|分钟)";
        private static readonly Regex PersonalDuration = new Regex(@"(?:我(?:刚才)?|^)睡(?:了|足|够|满)?(?:差不多|大约|大概|快)?\s*" + Duration);
        private static readonly Regex AssumedDuration = new Regex(@"睡(?:得|的|了)?(?:还|也|才|只有|就)?(?:挺短|太短|这么短|这么久|这么长|" + Duration + @")|睡着又醒|压根没(?:睡|沉)");

        internal void NoteHistory(ChatEntry user, ChatEntry answer, bool latest)
        {
            DateTime? stamp = user.SentAtUtc.HasValue ? (DateTime?)BeijingTime.FromUtc(user.SentAtUtc.Value) : null;
            bool known = stamp.HasValue && stamp.Value <= now;
            if (!latest || !known) return;
            previous = stamp.Value;
            if (!user.ForwardedQuote && user.PictureId == null && user.DiscussionExcerpt == null &&
                answer.ReadingScope == null && answer.ProfilePermissions == null && answer.Sources == null &&
                now - stamp.Value <= TimeSpan.FromMinutes(30) && DirectStatement(user.Content))
                previousAwake = Awake.IsMatch(user.Content) && !AsksAboutSleep.IsMatch(user.Content);
        }

        private static bool DirectStatement(string input)
        {
            return !String.IsNullOrWhiteSpace(input) && !Regex.IsMatch(input,
                @"[“”「」『』""‘’`]|(?:问|说|转发)[：:]|(?:同事|朋友|他|她|别人|作者)(?:说|问)|举例|假如|假设|如果|翻译|转述|台词|原样|照抄|逐字|写(?:一段|故事|小说)|扮演");
        }

        internal string Describe(string input, bool personalChat, string letterStatus)
        {
            bool direct = personalChat && DirectStatement(input);
            reviewOrdinaryReply = direct && (!AsksAboutSleep.IsMatch(input) || DeclinesSleepAdvice.IsMatch(input));
            askingAboutLetters = !String.IsNullOrEmpty(letterStatus);
            awake = reviewOrdinaryReply && Awake.IsMatch(input);
            napCorrection = reviewOrdinaryReply && NapCorrection.IsMatch(input);
            reportedDuration = reviewOrdinaryReply && PersonalDuration.IsMatch(input);
            string period = now.Hour < 5 ? "凌晨" : now.Hour < 8 ? "早晨" : now.Hour < 11 ? "上午" :
                now.Hour < 13 ? "中午" : now.Hour < 18 ? "下午" : now.Hour < 22 ? "晚上" : "夜间";
            string text = "\n北京时段：" + period + "。这条消息刚从桌宠聊天框发来，对方此刻在和你互动。";
            text += "手记在每条原话前标明谁发的、何时发的。查某句话，用同一条的手记标记。回复直接从你想说的话开始；仅当用户要求抄写或讨论标记时才展示标记。正文里自述的时间、截图和帖子里的时间都属于内容。回放只含最近一部分；缺原话或缺时间就说查不到。";
            if (previous.HasValue)
                text += "上次输入距现在" + ((long)(now-previous.Value).TotalMinutes).ToString(CultureInfo.InvariantCulture) + "分钟。";
            text += "旧聊天、待办写的是当时的事。相隔多久只说明两次发消息的间隔，对方在这期间做过什么、睡过多久，要听他自己说。";
            if (awake || (previousAwake && napCorrection))
                text += "对方已经亲口说自己醒了，按醒来后继续聊天来接。";
            if (napCorrection)
                text += "这次他纠正的是先前那场午睡。";
            return text + letterStatus;
        }

        // The ordinary reply is free-form. Give one specific contradiction a second
        // pass; do not rewrite requests for advice, goodnights, quotations or stories.
        internal bool Contradicts(string reply)
        {
            if (!reviewOrdinaryReply || String.IsNullOrEmpty(reply)) return false;
            if (!(askingAboutLetters || awake || napCorrection)) return false;
            if (UnsupportedSleep.IsMatch(reply)) return true;
            return !reportedDuration && (awake || napCorrection) && AssumedDuration.IsMatch(reply);
        }

        internal const string RetryInstruction = "\n重答最后一条消息。前一稿把用户当下的清醒状态、聊天的间隔或午睡的性质说错了。" +
            "按上面的时间和对方这次说的话接下去，略去对作息、睡了多久和为什么没睡的猜测。只给对方会看到的正文。";

        internal string IfStillContradictory(string userFacingLetterSummary)
        {
            if (napCorrection) return "嗯，午睡。我刚把这件事听岔了。";
            if (awake) return "嗯，你已经醒了。刚才是我把你的意思听岔了。";
            return userFacingLetterSummary;
        }
    }
}
