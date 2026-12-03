using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal enum LetterOutcome
    {
        None, QuietRequest, RecentGoodbye, RecentConversation, RecentLetter, FewReplies, LowEnergy,
        NoMaterial, NoModel, Declined, UnusableDraft, Changed, Delivered, Unavailable, LeaveSpace
    }

    internal sealed class LetterCheck
    {
        public DateTime AtUtc { get; set; }
        public LetterOutcome Outcome { get; set; }

        internal static string Describe(LetterOutcome value)
        {
            switch (value) {
                case LetterOutcome.QuietRequest: return "你说过想安静，这次给你留了空间。";
                case LetterOutcome.RecentGoodbye: return "你刚说过要休息或结束聊天，暂缓了来信。";
                case LetterOutcome.RecentConversation: return "你们刚在交谈，先让当前对话说完。";
                case LetterOutcome.LeaveSpace: return "按上一轮对话的收尾，这次留一点空间。";
                case LetterOutcome.RecentLetter: return "距上次寄信或尝试写信还近。";
                case LetterOutcome.FewReplies: return "前面有几封信还没接话，这次先缓一缓。";
                case LetterOutcome.LowEnergy: return "这次按她当时的精力略过了。";
                case LetterOutcome.NoMaterial: return "没有找到合适的新话题。";
                case LetterOutcome.NoModel: return "聊天模型还没配置好，没能写信。";
                case LetterOutcome.Declined: return "有话题，但她这次选择了沉默。";
                case LetterOutcome.UnusableDraft: return "有了草稿，内容未通过寄出前的检查。";
                case LetterOutcome.Changed: return "准备寄出时条件已经改变，或这封已经寄过。";
                case LetterOutcome.Delivered: return "已经寄出，信在手记的聊天页。";
                case LetterOutcome.Unavailable: return "准备来信时遇到错误，这次没能寄出。";
                default: return "";
            }
        }
    }

    public sealed partial class CompanionService
    {
        internal volatile string LetterTimerPause;
        private static readonly Regex AsksAboutLetters = new Regex(
            @"(?:为什么|怎么|咋|为啥|是不是|多久|什么时候|一直|今天|从来|都没|不怎么|不太|没有|不再).{0,18}(?:主动.{0,5}(?:找|说|聊|发|开口|联系)|来信|给我(?:写信|寄信|发(?:消息|信息)))|(?:主动(?:来信|消息|找我|发消息)|来信).{0,8}(?:怎么|多久|什么时候|为什么|没发|不发)");

        internal void RecordLetterCheck(string personaId, DateTime when, LetterOutcome outcome)
        {
            if (outcome == LetterOutcome.None) return;
            Access(s => {
                var p = s.Characters.FirstOrDefault(c => c.Id == personaId);
                if (p == null || s.PersonaId != personaId || p.LastLetterCheck != null && p.LastLetterCheck.AtUtc > when) return false;
                p.LastLetterCheck = new LetterCheck { AtUtc = when, Outcome = outcome };
                return true;
            }, true, changed => changed);
        }

        internal string LastLetterSummary(string personaId)
        {
            return Access(s => {
                var p = s.Characters.FirstOrDefault(c => c.Id == personaId);
                var check = p == null ? null : p.LastLetterCheck;
                string reason = check == null ? "" : LetterCheck.Describe(check.Outcome);
                string pause = LetterTimerPause ?? "";
                var prefs = DesktopPreferences.Read(DataDirectory);
                if (prefs != null && prefs.MuteLetters) pause = "主动来信已关闭。";
                else if (prefs!=null && !prefs.ModelInitiative) pause = "用量设置中的主动来信已关闭。";
                return pause + (check == null || check.AtUtc == default(DateTime) || reason.Length == 0
                    ? "这份人设还没有记录到来信机会。"
                    : "上一次机会在北京时间 " + BeijingTime.FromUtc(check.AtUtc).ToString("M月d日 HH:mm",CultureInfo.InvariantCulture) + "。" + reason);
            });
        }

        internal string LetterStatusForChat(string input, string personaId)
        {
            if (String.IsNullOrWhiteSpace(input) || !AsksAboutLetters.IsMatch(input)) return "";
            return "\n【来信记录】" + LastLetterSummary(personaId) +
                "这是程序能核实的最近一次机会，只能说明这一次。没有记录就直说还不知道。别猜用户在睡觉，也别替她编一个没有寄信的原因。";
        }
    }
}
