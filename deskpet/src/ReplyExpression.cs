using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class ReplyExpression
    {
        private static readonly Regex Tag = new Regex(@"(?:^|\r?\n)\[\[(pet-*):([a-z-]{1,24})\]\][ \t]*$");
        private static readonly Regex Fence = new Regex(@"(?m)^ {0,3}(`{3,}|~{3,})([^\r\n]*)");
        private static readonly Dictionary<string,PetAction> gestures = new Dictionary<string,PetAction> {
            { "thanks", PetAction.Thanks }, { "think", PetAction.Think }, { "wave", PetAction.Wave },
            { "comfort", PetAction.Comfort }, { "dejected", PetAction.Dejected }, { "stomp", PetAction.Stomp }
        };

        internal static bool Supports(PetAction action) { return gestures.ContainsValue(action); }

        private const string Instruction = "\n结合眼下的对话、人设和感受，想做动作就为整条回复选一个，也可以只说话。把选中的标记写在回复文字最后单独一行；若以 JSON 作答，放在 reply 字段末尾：" +
            "[[pet:thanks]] 感谢、[[pet:think]] 思考、[[pet:wave]] 打招呼、[[pet:comfort]] 想安慰对方、" +
            "[[pet:dejected]] 你自己有些沮丧、[[pet:stomp]] 你无聊得轻轻跺脚。";

        // A literal example from the user can be echoed, even at the end of formatted output.
        internal static string TagName(string input)
        {
            string name="pet";
            while (input!=null && input.Contains("[["+name+":")) name+="-";
            return name;
        }

        internal static string Guide(string tagName) { return Instruction.Replace("[[pet:","[["+tagName+":"); }

        internal static string WithPictureCaption(string words,string tagName)
        {
            if (String.IsNullOrWhiteSpace(words)) return "给你。";
            var tag=Tag.Match(words);
            return tag.Success && tag.Index==0 && tag.Groups[1].Value==tagName ? "给你。\n"+words : words;
        }

        internal static PetAction? Extract(ref string reply,string tagName="pet")
        {
            var tag = Tag.Match(reply);
            if (!tag.Success || tag.Groups[1].Value!=tagName) return null;
            var body = reply.Substring(0, tag.Index);
            if (String.IsNullOrWhiteSpace(body)) throw new System.IO.InvalidDataException("这次只收到动作标记，没有收到回复文字。");
            string open=null;
            foreach (Match fence in Fence.Matches(body)) {
                var run=fence.Groups[1].Value;
                if (open==null) open=run;
                else if (run.StartsWith(open,StringComparison.Ordinal) && String.IsNullOrWhiteSpace(fence.Groups[2].Value)) open=null;
            }
            if (open!=null) return null;
            reply = body;
            PetAction action;
            return gestures.TryGetValue(tag.Groups[2].Value,out action) ? (PetAction?)action : null;
        }
    }

    public sealed partial class CompanionService
    {
        internal volatile bool MuteChatExpressions;
    }
}
