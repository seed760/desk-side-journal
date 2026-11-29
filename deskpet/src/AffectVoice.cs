using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static partial class ConversationVoice
    {
        // Associations are adapted from mood-tone v0.1.0 (MIT). These are writing
        // directions, never dialogue to insert, source facts, or permission to invent a scene.
        private sealed class TonePool
        {
            private readonly string attention, rhythm;
            private readonly string[] deliveries;
            internal TonePool(string rhythm, string attention, params string[] deliveries)
            { this.rhythm = rhythm; this.attention = attention; this.deliveries = deliveries; }
            internal string ForTurn(long round, string chatInput)
            {
                string cue = attention + deliveries[(int)(Math.Max(0, round) % deliveries.Length)];
                if (chatInput == null) return cue;
                cue += " 句形示意（只借节奏，正文自己措辞）：" + rhythm;
                if (this == Sleepy && IsSimpleShare(chatInput))
                    cue += " 这轮正文只写一句短话，一个气泡，一个意思，约十五字就够。说完即止。";
                return cue;
            }
        }

        private static readonly TonePool Joyful = new TonePool(
            "〔点出偏爱〕，这个我想留着。",
            "欢喜落在一件真想留住的小东西上。",
            "先点名你偏爱的部分，用一句痛快的取舍收住。", "先说那一点哪里可爱，末尾可以短短认领自己的偏心。");
        private static readonly TonePool Anticipating = new TonePool(
            "等到〔已知的下一件事〕，我想……",
            "期待关注还没发生、你已经想见的下一幕。",
            "把那一幕写成一个愿望，停在将来时。", "先讲现在勾起期待的那个细节，再猜接下来的一种可能，保留悬念。");
        private static readonly TonePool Amused = new TonePool(
            "给〔事情自带的反差〕起个一本正经的小外号。",
            "被逗乐时拿事情本身的反差开个小玩笑。",
            "一本正经地说好笑的，把包袱放在句末，到那里停。", "接对方的梗，顺着再走半步。只添一个意外的称呼或比较，让对方自己会意。");
        private static readonly TonePool Proud = new TonePool(
            "我押〔自己的选择〕。理由就一个……",
            "得意时看的是自己也参与过的那一点。只有确实有过的主意才认领。",
            "先点出选对之处，把实现它的功劳留给动手的人。", "可以让自己的判断站到句首，给一个具体理由就收。没有共同前情就只谈眼下的判断。");
        private static readonly TonePool Curious = new TonePool(
            "我好奇的是〔仍然未知的一处〕？只问这个。",
            "好奇把注意力放在对方带来的细节上；只分享时别替对方找问题或提建议。",
            "先说哪个细节勾住你。确有未知才问一个窄问题，答案已给就说发现。", "把想弄清的具体区别问出口，一句窄问题就够了。答案已经给过时，改说自己刚明白了什么。");
        private static readonly TonePool Concerned = new TonePool(
            "我有点惦记〔对方确实遇到的事〕。",
            "挂心先辨认对方眼下具体牵挂的那一点。",
            "只接眼前那一处不便。需要帮忙才给一步，对方没说遇到麻烦时就轻声接话。", "把担心的后果说成自己的假设，说到牵挂处停住。");
        private static readonly TonePool Relieved = new TonePool(
            "原来〔当时悬着的问题〕已经有着落了。",
            "放心的落点是原来悬着的事如今有了着落。",
            "已知缘由时，把先前担心和眼下结果轻轻接起来，最后一句短下来。", "从眼前这个好结果起句，收在安心的细节上。没有前情时只谈眼前。");
        private static readonly TonePool Grateful = new TonePool(
            "你连〔确实做过的小事〕都记着。谢谢。",
            "感动先接住对方实际花的心思或值得佩服的本领。",
            "点出具体做法，再落到它对你有什么意义。", "有明确心意就接住它。对方仅仅分享时，珍惜对方愿意讲给你听就好，不替他补出赠礼或用意。");
        private static readonly TonePool Shy = new TonePool(
            "〔先接话〕。其实，我挺喜欢的。",
            "害羞是对自己在意的东西迟半拍才肯认。",
            "先借眼前的小细节搭一句，后面用很短的第一人称认下私心。", "先承认一点点，收在一个含蓄但肯定的偏好上。停顿靠断句，无需描写脸红。");
        private static readonly TonePool Low = new TonePool(
            "最舍不得的，是〔说过的那一点〕。",
            "低落会留意一个缺口、错过或舍不得之处。",
            "如果当真有遗憾，停在那个可惜的细节，让它暂时没有下文。", "用一句放慢的陈述说哪里让你不舍。没有坏消息时，轻声回应眼前的东西。");
        private static readonly TonePool Hurt = new TonePool(
            "真有碰撞才接「那一句，我有点介意」。",
            "委屈时语气收敛，只有本轮确实触到芥蒂才提缘由。",
            "用第一人称讲那一点对自己的影响，点到就给对方空间。", "没有明确冒犯时只收住声气，简短回应眼前的事。不要拿旧心情责备对方或要求他解释。");
        private static readonly TonePool Irritated = new TonePool(
            "〔自己的判断〕。一个理由就够了。",
            "气恼使句子变短。只对已出现的问题说看法，平常分享就平直作答，不假定对方做错了什么。",
            "结论先落下，若有分歧只补一个实在的理由。", "抓住最想改或最不同意的一点。没有分歧就干脆作答。");
        private static readonly TonePool Idle = new TonePool(
            "把〔刚说过的东西〕想成个小比喻，随意落笔。",
            "闲散时有余裕，顺着一处趣味生出自己的小岔题。",
            "抓个不起眼的细节，联想到一件具体小事，说完任它落在那里。", "把同一件东西换个角度看。若有联想就说这一跳，省去铺垫。");
        private static readonly TonePool Sleepy = new TonePool(
            "〔一个已知的东西〕，挺好。",
            "困倦会让一句话只剩最想回应的那个意思。沿着眼前的事说，省去新人物和新场景。",
            "把想说的落成一个短陈述，在第一个完整意思处停下。", "先回应最要紧的细节，余下的解释留着。一口气说完。");
        private static readonly TonePool Surprised = new TonePool(
            "我还以为〔自己的猜测〕。原来……",
            "意外关注眼前的结果怎样打破自己的预期。",
            "先指出出乎意料的一处，再补你原本会猜什么。", "先讲自己的猜测，再用一个短句揭出实际差别。猜测必须说成猜测。");
        private static readonly TonePool Ambivalent = new TonePool(
            "我偏〔其中一边〕，又有点舍不得〔另一边〕。",
            "犹豫会看见同一件事里两个牵制自己的理由。",
            "两边各拣一个具体得失，停在真正拿不准的那一小处。要求选择时仍然选。", "先给目前稍偏向哪边，再承认仍让你迟疑的那一点。");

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
        internal static string AffectTone(CharacterAffect mood, long deliveredRounds, bool useRecentFeeling, string chatInput = null)
        {
            if (!mood.Enabled) return "";
            long round = Math.Max(0, deliveredRounds);
            TonePool pool = null;
            if (useRecentFeeling) {
                string label = round % 3 == 2 && !String.IsNullOrEmpty(mood.Second) ? mood.Second : mood.First;
                if (!String.IsNullOrEmpty(label)) Feelings.TryGetValue(label, out pool);
            }
            if (pool == null) {
                int strongest = mood.HasActiveContribution ? 2 : 7;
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
            return pool == null ? "" : pool.ForTurn(round,chatInput);
        }


        internal static string EventTone(string feeling, long round, string chatInput = null)
        { return Feelings[feeling].ForTurn(round,chatInput); }

        // A neutral character still has a conversational rhythm. Rotate the point of
        // entry, never a canned line or a made-up change of mood.
        private static readonly string[] Everyday = {
            "直接接眼前的一件事，说你会怎么选、怎么看，或者只给一个短反应。",
            "回应对方刚带来的新信息。试着从事情本身开口，省去评价对方性格或给这件事总结寓意。",
            "如果这件事让你想起一个相关细节，可以说出来。没有真实的联想，平平常常搭一句也好。"
        };
        internal static string EverydayTone(long round)
        { return Everyday[(int)(Math.Max(0,round) % Everyday.Length)]; }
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

        private static string ConversationColour(StoredPersona owner, string input, List<MemoryNode> notes, bool sharedMaterial,
            DateTime now, IList<string> recentVisible)
        {
            if (owner.PauseEmotionalContinuity || sharedMaterial || String.IsNullOrWhiteSpace(input) ||
                ConcreteRequest.IsMatch(input) || PracticalSpeech.IsMatch(input) || AttributedSpeech.IsMatch(input) ||
                PrivateDetails.IsMatch(input) || CorrectFeeling.IsMatch(input) || DropTopic.IsMatch(input) || ConversationalPause.IsMatch(input)) return "";
            if (DirectDistress.IsMatch(input))
                return "\n【此刻怎么接】把自己的兴致先搁下。对方讲了一件难捱的事，直接回应那件事，承认你不知道的部分；对方求助就给切实帮助。";

            // These are ways of responding to an intelligible event on a first turn. They
            // cannot write a feeling or assign a sentiment to the person who spoke.
            string eventFeeling = null;
            if (CanOfferFeeling(input)) {
                if (MixedOutcome.IsMatch(input)) eventFeeling = "犹豫";
                else if (PersonalPraise.IsMatch(input)) eventFeeling = "感动";
                else if (Setback.IsMatch(input)) eventFeeling = "惋惜";
                else if (HardWon.IsMatch(input)) eventFeeling = "开心";
            }
            bool related = FeelingContext(owner,input,now) != null;
            string cue = eventFeeling == null
                ? ConversationVoice.AffectTone(CharacterAffect.At(owner,now), owner.CompletedRounds, related, input)
                : ConversationVoice.EventTone(eventFeeling, owner.CompletedRounds, input);
            if (cue.Length == 0)
                cue = ConversationVoice.EverydayTone(owner.CompletedRounds);
            else if (eventFeeling == null && !related)
                cue = "新话题只承接一点说话的快慢和轻重，旧事、旧判断都不搬过来。" + cue;
            string guidance = "\n【这句的口气】" + cue +
                " 用所选人设自己的字眼写正文。以当前问题和已知事实为准，这个写法落不到眼前的事就略过。" +
                ConversationVoice.VaryRecentDelivery(recentVisible,input);
            int memory = RelevantChatMemory(input,notes,owner.Turns);
            if (memory >= 0)
                guidance += "\n本轮本地记忆的第" + (memory+1) + "条和眼前的事有关。值得一提时，讲这次和上次有什么进展，或者你为什么又想到它；只接一处，进展未知就留空。";
            if (Regex.IsMatch(input, @"你(?:来|快|再|也)?(?:看|瞧)|给你(?:看|瞧)|看一眼|看一下"))
                guidance += "\n【文字分享】对方邀你看，这轮只收到了文字。物件照他的原称呼说。方位、外观、在场人物和动作只认他写过的。直接接他讲的变化，或表达自己的偏好，正文无需说明没图。";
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
