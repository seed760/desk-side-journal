using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private static readonly Regex DirectDistress = new Regex(@"(?:我|我家|我妈|我爸|我们).{0,16}(?:去世|病危|抢救|急诊|住院|确诊|出车祸|撑不住|活不下去|不想活|想死|想伤害自己|很害怕|好害怕|惊恐|崩溃|丢了工作|失业|失恋)|(?:我|我这边).{0,8}(?<!不)(?:好难受|很难过|很委屈|挺难过)|我(?:只想|想让你|就是想)(?:听我说|找人听)|陪我待一会");
        private static readonly Regex ConversationalPause = new Regex(@"给我一点空间|我想(?:自己)?(?:静一静|静静|待会儿|待一会)|让我(?:静静|一个人待|说完)|先不(?:聊|说|问)|(?:先|请)?(?:别|不要|不用)(?:再)?(?:问|说|安慰|劝|开玩笑)|不需要安慰|晚安|先走了|回头见");
        private static readonly Regex PracticalSpeech = new Regex(@"[0-9零一二三四五六七八九十两]+(?:点|时|分|秒|分钟|小时).{0,12}(?:多久|多长|多少|提前|延后|相差)|(?:换算|计算|翻译|复述|检查错误|校对|排查|列出|说明原理)|(?:多少钱|是什么(?:意思|原理)|怎么(?:样才|用|选)|区别在哪|为什么会|有什么区别)|(?:只|仅)(?:用|需|列|发|回)(?:一|结论|答案)|严格按|代码块|固定格式|帮忙.{0,4}(?:算|写|做|改)");

        // These exclusions keep optional personal material out of tasks, quotations and
        // sensitive exchanges. They never decide how the user feels or choose a voice.
        private static string ConversationColour(StoredPersona owner, string input, List<MemoryNode> notes, bool sharedMaterial,
            DateTime now, IList<string> recentVisible)
        {
            if (owner.PauseEmotionalContinuity || sharedMaterial || String.IsNullOrWhiteSpace(input) ||
                ConcreteRequest.IsMatch(input) || PracticalSpeech.IsMatch(input) || AttributedSpeech.IsMatch(input) ||
                PrivateDetails.IsMatch(input) || CorrectFeeling.IsMatch(input) || DropTopic.IsMatch(input) ||
                ConversationalPause.IsMatch(input) || DirectDistress.IsMatch(input)) return "";

            bool related = FeelingContext(owner,input,now) != null;
            string disposition = CharacterAffect.At(owner,now).PresentDisposition(related);
            string guidance = disposition.Length == 0 ? "" : "\n【知乎娘自己此刻的心境】" + disposition +
                " 这只是你自己的余味。跟对方这次想聊的事合拍才自然流露，可以完全不提。";
            guidance += ConversationVoice.VaryRecentDelivery(recentVisible,input);
            int memory = RelevantChatMemory(input,notes,owner.Turns);
            if (memory >= 0)
                guidance += "\n本地记忆的第" + (memory+1) + "条可能和眼前的事有关。对方愿意接着聊、你也确实想起那件事时才提。";
            if (Regex.IsMatch(input, @"你(?:来|快|再|也)?(?:看|瞧)|给你(?:看|瞧)|看一眼|看一下"))
                guidance += "\n【文字分享】只收到了文字。物件照他的原称呼说，颜色、位置和人物动作只认聊天里说过的细节。";
            return guidance;
        }

        private static int RelevantChatMemory(string input, List<MemoryNode> notes, List<ChatEntry> turns)
        {
            if (notes.Count == 0) return -1;
            var current = Terms(input);
            current.ExceptWith(MemoryConnectives);
            // Prefer a fresh connection. A recently offered memory should not become a catchphrase.
            var recent = new HashSet<string>((turns ?? new List<ChatEntry>()).AsEnumerable().Reverse().Take(4)
                .Where(t => t.MemoryIds != null).SelectMany(t => t.MemoryIds));
            return notes.FindIndex(n => n != null && !String.IsNullOrEmpty(n.Text) && n.Binding == null && n.ReadAccess == null &&
                (n.Kind == MemoryKind.Interest || n.Kind == MemoryKind.Shared) && !IsInteractionPreference(n) &&
                !recent.Contains(n.Id) && Terms(n.Text + " " + n.Topic).Where(current.Contains).Take(2).Count() == 2);
        }
        private static readonly string[] MemoryConnectives = ("我今 今天 天我 我昨 昨天 昨晚 天的 我的 我们 这个 那个 刚才 刚刚 我刚 当时 然后 时候 我有 有点 好像 其实 真的 真是 现在 自己 也是 上次 用户 喜欢 一直 觉得 好多 总算 终于 之前 一起 那天 今日 对了 还有 事情 我很 我想 想起 特别").Split(' ');
    }
}
