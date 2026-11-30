using System;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class ReplyExpression
    {
        private static readonly Regex Casual = new Regex(@"^(?:[啊呀，。\s]*)(?:谢谢(?:你|啦|哇)?|多亏你了|辛苦啦|你好可爱|你真棒|你真厉害|喜欢你选的|你挑的.{1,12}好看|你在想什么|你在发呆吗)[^？?]{0,22}[？?！!~～。]?$");
        private static readonly Regex Work = new Regex(@"原样|代码|[“「`]|帮我|教我|怎么|为什么|请写|顺便|分析|JSON|Markdown", RegexOptions.IgnoreCase);
        private static readonly Regex Tag = new Regex(@"(?:^|\r?\n)\[\[pet:([a-z-]{1,24})\]\][ \t]*$");

        internal static bool Allowed(string input)
        { return input != null && !Work.IsMatch(input) && Casual.IsMatch(input); }

        internal const string Instruction = "\n默认只说话。如果你听懂了前后文，也确实想做个动作，可以在正文后另起一行写 [[pet:thanks]]（感谢）或 [[pet:think]]（想事情）。对方可能在说反话或转述，先弄清是谁对谁说。";

        internal static PetAction? Extract(ref string reply)
        {
            var tag = Tag.Match(reply);
            if (!tag.Success || tag.Index == 0) return null;
            var body = reply.Substring(0, tag.Index);
            if (String.IsNullOrWhiteSpace(body) || body.Contains("```") || body.Contains("~~~")) return null;
            reply = body;
            switch (tag.Groups[1].Value)
            {
                case "thanks": return PetAction.Thanks;
                case "think": return PetAction.Think;
                default: return null;
            }
        }
    }

    public sealed partial class CompanionService
    {
        internal volatile bool MuteChatExpressions;
    }
}
