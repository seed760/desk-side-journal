using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class ReplyExpression
    {
        private static readonly Regex Work = new Regex(@"原样|代码|[“「`]|帮我|教我|怎么|为什么|请写|顺便|分析|JSON|Markdown", RegexOptions.IgnoreCase);
        private static readonly Regex Tag = new Regex(@"(?:^|\r?\n)\[\[pet:([a-z-]{1,24})\]\][ \t]*$");
        private static readonly Dictionary<string,PetAction> gestures = new Dictionary<string,PetAction> {
            { "thanks", PetAction.Thanks }, { "think", PetAction.Think }, { "wave", PetAction.Wave },
            { "comfort", PetAction.Comfort }, { "dejected", PetAction.Dejected }, { "stomp", PetAction.Stomp }
        };

        internal static bool Allowed(string input)
        { return !String.IsNullOrWhiteSpace(input) && !Work.IsMatch(input); }

        internal static bool Supports(PetAction action) { return gestures.ContainsValue(action); }

        internal const string Instruction = "\n多数时候只要说话。结合这句话和前文，确实想做动作时，才在正文末尾另起一行选一个：" +
            "[[pet:thanks]] 感谢、[[pet:think]] 思考、[[pet:wave]] 打招呼、[[pet:comfort]] 想安慰对方、" +
            "[[pet:dejected]] 你自己有些沮丧、[[pet:stomp]] 你无聊得轻轻跺脚。";

        internal static PetAction? Extract(ref string reply)
        {
            var tag = Tag.Match(reply);
            if (!tag.Success || tag.Index == 0) return null;
            var body = reply.Substring(0, tag.Index);
            if (String.IsNullOrWhiteSpace(body) || body.Contains("```") || body.Contains("~~~")) return null;
            reply = body;
            PetAction action;
            return gestures.TryGetValue(tag.Groups[1].Value,out action) ? (PetAction?)action : null;
        }
    }

    public sealed partial class CompanionService
    {
        internal volatile bool MuteChatExpressions;
    }
}
