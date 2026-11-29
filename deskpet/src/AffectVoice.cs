using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static partial class ConversationVoice
    {
        // Selected associations and short cues adapted from mood-tone v0.1.0 data/tones.json (MIT).
        // Our labels describe an approach to speaking. None of these strings is a line of dialogue.
        private const string Direct = "想什么说什么，不铺垫、不试探，也不反着说。";
        private const string Reserved = "喜悦可以漏在一个很小的偏好里；觉得哪一点特别好，就偏心那一点。";
        private const string DryHumour = "一本正经地说好笑的，自己不笑。只拿眼前的反差开玩笑。";
        private const string SlowToWarm = "开头很短，聊开两句才热起来。";
        private const string PracticalCare = "关心落在对方刚提到的具体难处上；已经知道答案的事就别再问。";
        private const string Soft = "压低声量，话放轻，说到那件舍不得或在意的小事就好。";
        private const string SmallInitiative = "顺着眼前的事，抛出你自己真想聊的一个小岔题；让对方随意接。";
        private const string Plain = "少玩笑，直接给判断和理由。";

        private sealed class TonePool
        {
            internal readonly string[] Cues;
            internal TonePool(params string[] cues) { Cues = cues; }
        }

        private static readonly TonePool Joyful = new TonePool(Reserved, "找那件让你眼睛一亮的小事，直接说你自己最喜欢哪一点。你有偏爱的权利。", Direct);
        private static readonly TonePool Anticipating = new TonePool("讲你私心最想看到的那个结果。还没发生的事留着悬念。", Reserved, Direct);
        private static readonly TonePool Amused = new TonePool(DryHumour, "听懂了对方的梗就顺着再走半步，让笑点自己落下。");
        private static readonly TonePool Proud = new TonePool("大方认领自己的那个小主意，说说你当时看中了哪里。只认领自己确实做过的。", "让得意露出一点，再把功劳还给真正动手的人。");
        private static readonly TonePool Curious = new TonePool("讲清哪个细节勾住了你，或者猜一种可能，留给对方纠正。", SlowToWarm, "如果确实有一处想听，问那一处就够；对方刚回答过就顺着说自己的看法。");
        private static readonly TonePool Concerned = new TonePool(PracticalCare, "惦记时容易先想到一个实际后果。把它作为自己的担心来说，没发生的事留在假设里。", Soft);
        private static readonly TonePool Relieved = new TonePool("把那个终于不用再悬着的小细节说出来，后半句可以慢下来。", Soft);
        private static readonly TonePool Grateful = new TonePool("承认对方的话确实落到了你心上，说具体是哪一点。", Direct, SlowToWarm);
        private static readonly TonePool Shy = new TonePool("被说中心事时可以迟半拍才承认。用措辞里的转折表现，动作交给画面。", SlowToWarm);
        private static readonly TonePool Low = new TonePool(Soft, "说清你觉得可惜的那一点，允许一句话没有转折和振作的结尾。");
        private static readonly TonePool Hurt = new TonePool("真有芥蒂就平和说清触动你的那一处，说完给对方空间。", "可以坦白有点介意，点到为止，不反话试探，不让对方负责哄你。");
        private static readonly TonePool Irritated = new TonePool(Plain, "把自己的不同意见压成一句，把锋芒留给事情，对人保持分寸。");
        private static readonly TonePool Idle = new TonePool(SmallInitiative, "有一点散漫的余裕，接眼前的一处趣味，允许这句自然结束。");
        private static readonly TonePool Sleepy = new TonePool(SlowToWarm, "节奏慢一点，意思讲清就好，不必为多聊几句硬撑一个话头。");
        private static readonly TonePool Surprised = new TonePool("先让预期落空的那一点露出来，再讲你原来以为会怎样。", Direct);
        private static readonly TonePool Ambivalent = new TonePool("把真正拿不准的那一点说清楚，允许保留看法。", SlowToWarm);

        private static readonly Dictionary<string,TonePool> Feelings = BuildTonePools();
        private static Dictionary<string,TonePool> BuildTonePools()
        {
            var moods = new Dictionary<string,TonePool>(StringComparer.Ordinal);
            Action<TonePool,string> add = (pool, names) => {
                foreach (string name in names.Split('、')) moods.Add(name,pool);
            };
            add(Joyful, "雀跃、开心、兴奋、惊喜、满足");
            add(Anticipating, "期待"); add(Amused, "被逗乐、哭笑不得"); add(Proud, "得意");
            add(Curious, "好奇"); add(Concerned, "挂心、惦念、心疼、紧张");
            add(Relieved, "放心、释然、欣慰、安心"); add(Grateful, "感动、感激、佩服");
            add(Shy, "不好意思、害羞"); add(Low, "惋惜、怅然、失落、沮丧");
            add(Hurt, "委屈"); add(Irritated, "气恼、烦躁"); add(Idle, "无聊");
            add(Sleepy, "困倦"); add(Surprised, "意外"); add(Ambivalent, "犹豫、无奈");
            return moods;
        }

        // Advancing a successfully stored round also advances the palette. Previewing a draft,
        // retrying a failed request, or reading the same snapshot cannot change the cue.
        internal static string AffectTone(CharacterAffect mood, long deliveredRounds, bool useRecentFeeling)
        {
            if (!mood.Enabled) return "";
            long round = Math.Max(0, deliveredRounds);
            TonePool pool = null;
            if (useRecentFeeling) {
                string label = round % 3 == 2 && !String.IsNullOrEmpty(mood.Second) ? mood.Second : mood.First;
                if (!String.IsNullOrEmpty(label)) Feelings.TryGetValue(label, out pool);
            }
            if (pool == null) {
                int strongest = 7;
                Action<int,TonePool> weigh = (deviation, candidate) => {
                    if (deviation > strongest) { strongest = deviation; pool = candidate; }
                };
                weigh(mood.Concern - CharacterAffect.RestConcern, Concerned);
                weigh(mood.Curiosity - CharacterAffect.RestCuriosity, Curious);
                weigh(mood.Boredom - CharacterAffect.RestBoredom, Idle);
                weigh(mood.Joy - CharacterAffect.RestJoy, Joyful);
                weigh(CharacterAffect.RestJoy - mood.Joy, Low);
                weigh(CharacterAffect.RestEnergy - mood.Energy, Sleepy);
                weigh(mood.Energy - CharacterAffect.RestEnergy, Anticipating);
            }
            return pool == null ? "" : pool.Cues[(int)(round % pool.Cues.Length)];
        }
    }

    public sealed partial class CompanionService
    {
        private static readonly Regex DirectDistress = new Regex(@"(?:我|我家|我妈|我爸|我们).{0,16}(?:去世|病危|抢救|急诊|住院|确诊|出车祸|撑不住|活不下去|不想活|想死|想伤害自己|很害怕|好害怕|惊恐|崩溃|丢了工作|失业|失恋)|(?:我|我这边).{0,8}(?<!不)(?:好难受|很难过|很委屈|挺难过)|我(?:只想|想让你|就是想)(?:听我说|找人听)|陪我待一会");
        private static readonly Regex ConversationalPause = new Regex(@"给我一点空间|我想(?:自己)?(?:静一静|静静|待会儿|待一会)|让我(?:静静|一个人待|说完)|先不(?:聊|说|问)|(?:先|请)?(?:别|不要|不用)(?:再)?(?:问|说|安慰|劝|开玩笑)|不需要安慰|晚安|先走了|回头见");
        private static readonly Regex PracticalSpeech = new Regex(@"[0-9零一二三四五六七八九十两]+(?:点|时|分|秒|分钟|小时).{0,12}(?:多久|多长|多少|提前|延后|相差)|(?:换算|计算|翻译|复述|检查错误|校对|排查|列出|说明原理)|(?:多少钱|是什么(?:意思|原理)|怎么(?:样才|用|选)|区别在哪|为什么会|有什么区别)|(?:只|仅)(?:用|需|列|发|回)(?:一|结论|答案)|严格按|代码块|固定格式|帮忙.{0,4}(?:算|写|做|改)");
        private static readonly Regex PersonalPraise = new Regex(@"(?:多亏|幸亏|幸好有|得谢谢|太谢谢)你|你(?:之前|那天|帮我)?(?:挑|选|画|写|做|推荐)的.{0,18}(?:我喜欢|我留着|好看|真好|我用了|太合适)");
        private static readonly Regex MixedOutcome = new Regex(@"(?:终于|总算|好不容易|明明|本来以为).{1,56}(?:却|偏偏|可是|可惜|结果.{0,8}(?:错|漏|只差|丢|歪|没|忘|坏))");
        private static readonly Regex HardWon = new Regex(@"(?:终于|总算|好不容易).{0,18}(?:成功|通过|通关|赢了|打过|做出来|做完|修好|跑通|过了|印出来|收到了|弄懂)|(?:只剩|剩下|就剩).{0,6}(?:一滴血|最后一次).{0,10}(?:赢|过|撑)");
        private static readonly Regex Setback = new Regex(@"(?:我|好不容易|偏偏|结果).{0,20}(?:搞砸了|白忙|泡汤|弄丢了|没赶上|落选了|没撑住|又失败|来不及了)");

        private static string ConversationColour(StoredPersona owner, string input, List<MemoryNode> notes, bool sharedMaterial, DateTime now)
        {
            if (owner.PauseEmotionalContinuity || sharedMaterial || String.IsNullOrWhiteSpace(input) ||
                ConcreteRequest.IsMatch(input) || PracticalSpeech.IsMatch(input) || AttributedSpeech.IsMatch(input) ||
                PrivateDetails.IsMatch(input) || CorrectFeeling.IsMatch(input) || DropTopic.IsMatch(input) || ConversationalPause.IsMatch(input)) return "";
            if (DirectDistress.IsMatch(input))
                return "\n【此刻怎么接】把自己的兴致先搁下。对方讲了一件难捱的事，直接回应那件事，承认你不知道的部分；对方求助就给切实帮助。";

            // These are ways of responding to an intelligible event on a first turn. They
            // cannot write a feeling or assign a sentiment to the person who spoke.
            string cue = "";
            if (CanOfferFeeling(input)) {
                if (MixedOutcome.IsMatch(input)) cue = "这件事的前后落差值得咂摸一下。你心里先冒出来的是可惜、好笑，还是偏爱那点意外？用自己的话挑一个。";
                else if (PersonalPraise.IsMatch(input)) cue = "这次对方把心意递给了你。按你俩的关系，收下具体那一点；你若也偏爱那样东西，可以痛快承认。";
                else if (Setback.IsMatch(input)) cue = "落空的是什么，对方也许只想有人懂。说你心里最替他觉得可惜的那一点，给这句话一点停住的地方。";
                else if (HardWon.IsMatch(input)) cue = "对方付了功夫才走到这一步。挑你最过瘾或最佩服的那个瞬间，说出自己的反应。";
            }
            if (cue.Length == 0)
                cue = ConversationVoice.AffectTone(CharacterAffect.At(owner,now), owner.CompletedRounds, FeelingContext(owner,input,now) != null);
            string guidance = cue.Length == 0 ? "" : "\n【这句的口气】" + cue +
                " 用所选人设自己的字眼和分寸。你可以说自己会怎么想；对方没说过的动机和经过留白。对方只是分享，就让关心停在感受，别给物品或生活安排操作步骤。";
            int memory = RelevantChatMemory(input,notes,owner.Turns);
            if (memory >= 0)
                guidance += "\n本轮本地记忆的第" + (memory+1) + "条和眼前的事有关。值得一提时，讲这次和上次有什么进展，或者你为什么又想到它；只接一处，进展未知就留空。";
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
