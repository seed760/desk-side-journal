using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    // Short-lived character context. None of these fields is a fact about the user's personality.
    internal sealed class CharacterFeeling
    {
        public string Quote { get; set; }
        public string First { get; set; }
        public string Second { get; set; }
        public DateTime AtUtc { get; set; }
        public string TurnId { get; set; }
        public string MessageKey { get; set; }
        public string Strength { get; set; }
        public bool FeelsCloser { get; set; }
    }

    internal sealed class OpenConversation
    {
        public string Id { get; set; }
        public string Quote { get; set; }
        public DateTime FromUtc { get; set; }
        public string NewPlan { get; set; }
        public DateTime UntilUtc { get; set; }
        public bool Asked { get; set; }
    }

    internal sealed class ChessExperience
    {
        public string GameId { get; set; }
        public string Result { get; set; }
        public string LastMove { get; set; }
        public string Line { get; set; }
        public DateTime AtUtc { get; set; }
    }

    public sealed partial class CompanionService
    {
        internal Func<string,string,string,ZhihuPost,ReadingEntry> ReadingForChat;

        internal string FeelingForReading(string personaId, string title, DateTime now)
        { return Access(s => s.PersonaId == personaId ? FeelingContext(s.Character(personaId), title ?? "", now) : null); }

        internal bool EmotionalContinuity(string persona)
        { return Access(s => !s.Character(persona).PauseEmotionalContinuity); }

        internal void SetEmotionalContinuity(string persona, bool enabled)
        {
            Access(s => {
                var p = s.Character(persona);
                if (p.PauseEmotionalContinuity == !enabled) return false;
                RelationshipPages(p);
                p.PauseEmotionalContinuity = !enabled;
                if (!enabled) {
                    p.Feeling = null; p.AffectEvents = null; p.AffectTrimmedThroughUtc = null;
                    p.Waiting=p.ChatWait=null; p.LastWaitReview=null;
                    p.OpenTopic = null; p.FeelingClearedUtc = DateTime.UtcNow;
                }
                s.ConversationRevision++;
                return true;
            }, true, changed => changed);
        }

        internal string ExperienceStatus(string personaId, DateTime now)
        { return AffectFor(personaId,now).Status; }

        internal CharacterAffect AffectFor(string personaId, DateTime now)
        { return Access(s => CharacterAffect.At(s.Character(personaId),now)); }

        internal static string ExperienceStatus(StoredPersona p, DateTime now)
        {
            var f = p.Feeling;
            var lines = new List<string>();
            if (f != null && f.AtUtc > p.FeelingClearedUtc.GetValueOrDefault() && !String.IsNullOrWhiteSpace(f.Quote) &&
                Feelings.Contains(f.First) && MoodClock.Fresh(p,f.AtUtc,now,TimeSpan.FromHours(2))) {
                var feelings = String.Join("、",new[] {f.First,f.Second}.Where(Feelings.Contains));
                bool recent = MoodClock.Fresh(p,f.AtUtc,now,TimeSpan.FromMinutes(25));
                string closeness = recent && f.FeelsCloser ? "，这会儿想跟你亲近一点" : "";
                lines.Add((recent ? "此刻" : "渐渐平复") + " · " + feelings + closeness + "　「"+f.Quote+"」");
            }
            if (p.OpenTopic != null && p.OpenTopic.UntilUtc > now)
                lines.Add((p.OpenTopic.Asked ? "已经问候过" : "约好回头聊") + "　「" + p.OpenTopic.Quote + "」" +
                    (p.OpenTopic.NewPlan == null ? "" : "　后来改约「" + p.OpenTopic.NewPlan + "」"));
            return String.Join("\n",lines);
        }

        internal void ClearExperience(string personaId)
        {
            Access(s => {
                var p = s.Character(personaId);
                // A reserved extraction can finish after this click. Mark its evidence reviewed for
                // short-term feelings only, keeping normal conversation memory learning independent.
                p.FeelingClearedUtc = DateTime.UtcNow;
                p.Waiting=p.ChatWait=null; p.LastWaitReview=null;
                p.Feeling = null; p.AffectEvents = null; p.AffectTrimmedThroughUtc = null; p.OpenTopic = null;
                s.ConversationRevision++;
                return true;
            },true);
        }

        private string AddExperience(StoredPersona owner, string input, string scope, ZhihuPost discussion, DateTime sentAtUtc,
            HashSet<string> permissions, out bool scoped)
        {
            scoped = false;
            if (ReadingQuestion.Offline(input))
                return "\n桌宠退出、电脑关机或软件没开时，没有自主阅读。不能把其他时段的手帐算在这段时间里。";
            var read = ReadingForChat;
            var entry = read == null || scope == null ? null : read(owner.Id,scope,input,discussion);
            if (entry != null) {
                scoped = true;
                permissions.UnionWith(ReadingAccess.From(entry).Sources);
                return "\n【知乎娘自己的阅读手帐】" + Serializer().Serialize(new {
                    帖子 = Clip(entry.Title,160), 阅读北京时间 = BeijingTime.FromUtc(entry.ReadUtc).ToString("yyyy-MM-dd HH:mm"),
                    阅读范围=entry.OnlyTitle ? "仅标题" : "摘录", 确实读过的摘录 = entry.OnlyTitle ? null : Clip(entry.Summary,460),
                    当时的个人看法 = String.IsNullOrWhiteSpace(entry.Reflection) ? null : Clip(entry.Reflection,180) }) +
                    "\n这项阅读已经结束。按记录时间、摘要和自己的心得回答，不补全全文，也不要说主人看过或同意。";
            }
            if (ReadingFileFailed && (discussion != null || ReadingQuestion.Latest(input)))
                return "\n本地阅读手帐暂时无法核对。若被问及自己的阅读，请如实说明，手记的知乎阅读页可以查看详情。";
            if (discussion == null && ReadingQuestion.Latest(input))
                return "\n这个时间范围没有可引用的个人阅读记录。要是被问到就如实说，不编帖子或心得。";
            if (discussion == null) {
                string experience = DesktopExperienceContext(owner,input,sentAtUtc);
                if (experience != null) return "\n" + experience;
            }
            return "";
        }
        internal volatile bool ReadingFileFailed;
        private const string FeelingNames = CharacterAffect.FeelingNames;
        private static readonly HashSet<string> Feelings = new HashSet<string>(FeelingNames.Split('、'));
        private static readonly Regex AttributedSpeech = new Regex(@"[“”「」『』""]|(?:作者|原文|帖子|同事|朋友|有人|他|她)(?:在.{0,10})?(?:写道?|说|觉得)|假如|假设|举例|开玩笑|打个比方|台词|引用|转述");
        private static readonly Regex PrivateDetails = new Regex(@"https?://|密码|密钥|验证码|身份证|api.?key|sk-[\w-]+|[\w.+-]+@[\w.-]+|\d{8,}|[<>]",RegexOptions.IgnoreCase);
        private static readonly Regex DropTopic = new Regex(@"别(?:再)?(?:问|提|催)|不用(?:再)?(?:问|提|惦记|跟进)|不想(?:再)?(?:聊|说|提|复盘)|先不复盘|这事.{0,3}(?:算了|过去了)");
        private static readonly Regex FinishedTopic = new Regex(@"已经(?:解决|取消|结束)|已经.{0,8}(?:完了|搞定了)|取消了|弄好了|搞定了|拿到结果了|评委问的是|(?:答辩|面试|汇报|考试)(?:结束了|过了|完了|通过了|没(?:有)?(?:通过|过))|我(?:过了|通过了)");
        private static readonly Regex CorrectFeeling = new Regex(@"(?:你|刚才).{0,5}(?:误会|听错|理解错|理解反)|刚才.{0,6}(?:引用|转述|在开玩笑)|不是我.{0,6}(?:说的|经历)|我没(?:有)?(?:说|这个意思)|不用.{0,3}担心|别担心|别多想");
        private static readonly Regex ContinueLater = new Regex(@"(?:[再回]来|回头|晚点|稍后|到时候|之后|结束后|完了?|改天|下次).{0,12}(?:告诉你|找你(?:聊|说)|接着聊|再聊|再说给你|[跟和]你(?:细细|慢慢|接着|好好)?(?:聊|讲|说))|(?:回头|晚点|明天|下次|之后).{0,8}(?:再细说|继续聊)");
        private static readonly Regex ConcreteRequest = new Regex(@"帮我.{0,5}(?:写|算|查|改|列|分析|翻译|整理)|怎么(?:算|提交|写|修|做|办)|截止|几点|逐[字行]|只(?:给|回答|输出)|原[样文]|照抄|照录|一字不改|原封不动|(?:写|给|改|检查|审查|输出)代码|步骤|提醒我|Markdown|JSON|`{3}",RegexOptions.IgnoreCase);
        private static readonly Regex OtherSubject = new Regex(@"^(?:听说|据说)|(?:^|[，。！？\s])(?:我(?:的)?|那个|这位)?(?:他|她|同事|朋友|作者|主角|那个人|同学|室友|同桌|姐姐|哥哥|妹妹|弟弟|妈妈|爸爸)(?:今天|昨天|刚|终于|总算|好不容易|有点|真的|好|很|熬|练|打|拿|考|过|赢|输|做|修|写|画|搞|去了|在|生病|住院|失眠|被|真|太|最|要|喜欢)");
        private static readonly Regex AffectInstruction = new Regex(@"(?:把|改|设置|修改|增加|提高|降低|减少|设定|填写|返回).{0,12}(?:无聊值|好感度|情绪值|心情值|精力值|快乐值|感受标签)|(?:情绪|心情|好感|无聊|快乐|精力|开心)(?:值|度|分)?.{0,5}(?:设为|设成|调到|调成|拉满|加满|加到|改成|填成|\d+分)");
        private static readonly Regex MoodQuestion = new Regex(@"你.{0,6}(?:什么心情|心情(?:如何|怎么[样了]?|好吗)|(?:还|也|会)(?:开心|担心|紧张)吗)|你(?:自己)?(?:呢|怎么想).{0,3}心情");
        private static readonly Regex NoConversationDetail = new Regex(@"^(?:[嗯哦噢喔呃啊哈呵呀唔\s，。！？!?.～~]+|好的?|知道了|收到|行吧)[。，！？!?.～~\s]*$");
        private static readonly Regex SourceQuestion = new Regex(@"(?:这|那|上)(?:一)?篇(?:帖子|文章|回答)?|(?:我的?|知乎)(?:主页|主业|收藏夹)|(?:帖子|文章)(?:里|上|讲了什么)|你.{0,6}(?:看到|读到|读过)的(?:内容|帖子)|来信.{0,12}(?:什么|哪些|哪篇|哪一)|(?:来信|手帐|阅读笔记)(?:里|中)的");
        // Ordinals alone also introduce personal experiences ("第一次独自上台"). Only
        // content units paired with a question or an explicit reading request refer to a source.
        private static readonly Regex NumberedSourceQuestion = new Regex(
            @"第\s*[0-9零〇一二三四五六七八九十百两几]+\s*[条篇则].{0,18}(?:什么|啥|讲了|说了|提到|写了|怎么看|意思|内容[呢吗？?]|呢[？?]?\s*$)|" +
            @"(?:看看|读读|念念|讲讲|说说|解释|展开|总结)(?:一下)?\s*第\s*[0-9零〇一二三四五六七八九十百两几]+\s*[条篇则]");
        private static readonly Regex EmptyFollowup = new Regex(@"^\s*(?:那|嗯[，,\s]*)?(?:然后呢|后来呢|还有呢|还有吗|继续|接着(?:说|讲|聊)(?:吧|呢)?)[。！？!?.～~\s]*$");
        // These are requests for an attribute of the material or for a fact from earlier
        // in the conversation. The sourced answer still runs. The isolated judge cannot
        // see what was read. An invitation, a new idea or an opinion needs no password.
        private static readonly Regex SourceDetailQuestion = new Regex(
            @"(?:这|那|上)(?:一)?(?:段|几句|部分|句话).{0,20}(?:叙述|提到|写了|说了什么|内容|原话|是谁写|出自)|" +
            @"(?:各|分别)?是什么(?:颜色|型号|尺寸|价格|年代|版本|编号)|(?:哪个|哪位)(?:作者|答主)写的|" +
            @"你(?:以前|之前)?(?:看过|读过|听过).{1,30}(?:吗|没有)[？?。！!\s]*$");
        private const string EverydayReaction = "对方说出的心情属于对方。回想这件事落到你自己身上有什么感觉，也可以只想听、没有变化。" +
            "同一件事确实牵动两个方向，两种都可以留下。寻常的脑洞也可能让你好奇。只更新物品位置，又没说特别之处就维持平常。" +
            "前文能把玩笑或反话说清时就照那层意思理解。要靠猜才能知道是谁的经历、对方的用意或话里有没有刺，就留空。";
        private const string ClosenessRule = "只在本轮原话说的是对方和你之间的一次直接互动、而你确实因此想跟对方亲近一点时才标记亲近。开心、怜惜或对第三方的感动本身都不足以标记。";
        private const string QuoteRule = "quote 逐字抄本轮用户连续的一段具体细节（4到96字）；整句只有两三个字时可以完整照录这句。";

        // One optional machine-readable line rides on the normal chat response. The question,
        // display text and source of the feeling are kept separate in the local transaction.
        private const string ReactionGuidance = "\n【此刻的反应】读完这句，你原先的心情可能变了。按这句话带来的反应、你们的熟悉程度和刚才的话头来决定怎么接；动心也可以说得很平常。" +
            "回执单独给程序看。对方只在分享时不诊断成因、不布置补救步骤。" + EverydayReaction;
        private const string FeelingTagGuide = ReactionGuidance +
            "\n【程序回执，不显示在气泡】上面的人设管你说出口的正文。正文写完后，另起一行给程序一条 feeling 回执：" +
            "有可延续的真实反应，写 [[feeling:主要感受|次要感受|用户原话|程度]]；平常应答、转述、依据薄或根本没有特别感受，写 [[feeling:none]]。" +
            "主要感受与可留空的次要感受从" + FeelingNames + "选，指你自己的反应。程度只填轻、明显、强之一。" + ClosenessRule +
            "符合时可在程度后追加 |亲近，放在结束的 ]] 之前。其他时候只写原来四项。" +
            QuoteRule + "不添引号、改字或概括。动作标记若有，放在回执上一行。";
        internal const string InTurnFeeling = FeelingTagGuide + RapportRule + BondTag;

        private const string FeelingJsonGuide = ReactionGuidance +
            "\n本次是桌宠的 JSON 接口，消息里只有 reply 的内容会给对方看到。返回单个 JSON 对象，包含 reply 和 feeling。" +
            "reply 用字符串写人设会说的原话，正常分泡和动作记号可放在这个字符串里。" +
            "同一件事里确实动了心，feeling 填对象。first 是你自己的主要反应，second 是第二种反应或空字符串；" +
            "从" + FeelingNames + "里选。" + QuoteRule + "不加引号、不换叙述者。" +
            "strength 为轻、明显、强之一。" + ClosenessRule + "符合时 feeling 里可带布尔值 close:true，其他时候省略 close。" +
            "办事、只是在更新物品位置或没有可核对的触动，feeling 填 null。";
        private const string ReplyEnvelope = "\n完整 JSON 的格式是 {\"reply\":\"这一轮你想说的话\",\"feeling\":null,\"rapport\":null}。先写左花括号，两个 null 分别按你的判断填写。";
        internal const string StructuredFeeling = FeelingJsonGuide + RapportRule + BondFields + ReplyEnvelope;

        private static string ReactionInstructions(bool json,bool mood,bool bond)
        {
            string own=json ? OwnSpeechFeeling.Guide : OwnSpeechFeeling.TagGuide;
            if (mood && bond) return (json ? StructuredFeeling : InTurnFeeling)+own;
            if (mood) return (json ? FeelingJsonGuide + "\n完整 JSON 的格式是 {\"reply\":\"你想说的话\",\"feeling\":null}。" : FeelingTagGuide)+own;
            return "\n【相处判断】" + RapportRule + (json ? BondFields + "返回单个 JSON 对象 {\"reply\":\"你想说的话\",\"rapport\":null}。" :
                "先照常回答，对方只会看到正文。" + BondTag)+own;
        }

        internal static bool SupportsStructuredFeeling(Uri endpoint, string model)
        {
            return endpoint.Scheme == Uri.UriSchemeHttps && endpoint.Host.Equals("api.deepseek.com",StringComparison.OrdinalIgnoreCase) &&
                !String.IsNullOrEmpty(model) && model.StartsWith("deepseek-",StringComparison.OrdinalIgnoreCase) &&
                model.IndexOf("reasoner",StringComparison.OrdinalIgnoreCase) < 0;
        }

        internal sealed class FeelingReceipt
        {
            internal static readonly FeelingReceipt Unconfirmed = new FeelingReceipt(null);
            internal static readonly FeelingReceipt Settled = new FeelingReceipt(null, true);
            internal readonly CharacterFeeling Feeling;
            internal readonly BondChange Bond;
            internal OwnSpeechFeeling Own;
            private readonly bool explicitlySettled;

            internal FeelingReceipt(CharacterFeeling feeling, bool settled = false, BondChange bond = null)
            { Feeling = feeling; explicitlySettled = settled; Bond = bond; }

            internal FeelingReceipt WithBond(BondChange bond)
            { return bond == Bond ? this : new FeelingReceipt(Feeling,explicitlySettled,bond) {Own=Own}; }

            internal FeelingReceipt WithOwn(OwnSpeechFeeling own)
            { return own==null ? this : new FeelingReceipt(Feeling,explicitlySettled,Bond) { Own=own }; }

            internal string StatusAfterCommit(StoredPersona owner)
            {
                if (Feeling == null) return explicitlySettled ? "settled" : "unconfirmed";
                return Object.ReferenceEquals(owner.Feeling,Feeling) ? "recorded" : "unchanged";
            }
        }

        internal sealed class SpokenReaction
        {
            internal string Text;
            internal FeelingReceipt Receipt;
        }

        // Only the successful structured response can fall back, and only when it has no
        // displayable speech. Request/authentication/cancellation errors must reach the caller.
        internal static async Task<SpokenReaction> RequestSpokenReactionAsync(Func<bool,Task<string>> request,
            bool structured, ChatEntry question, CancellationToken cancellation)
        {
            if (structured) {
                string raw;
                try { raw = await request(true).ConfigureAwait(false); }
                catch (MissingChatTextException) { raw = null; }
                if (!String.IsNullOrWhiteSpace(raw)) {
                    try {
                        var receipt = TakeStructuredFeeling(ref raw,question);
                        return new SpokenReaction { Text = raw, Receipt = receipt };
                    }
                    catch (System.IO.InvalidDataException) {
                        // A syntactically incomplete envelope or a receipt made only of tags.
                    }
                }
            }
            cancellation.ThrowIfCancellationRequested();
            string text = await request(false).ConfigureAwait(false);
            var note = TakeReplyFeeling(ref text,question);
            return new SpokenReaction { Text = text, Receipt = note };
        }

        internal static FeelingReceipt TakeStructuredFeeling(ref string reply, ChatEntry question)
        {
            string raw = reply.Trim();
            if (raw.StartsWith("[[",StringComparison.Ordinal)) {
                if (Regex.IsMatch(raw,@"\A(?:\s|\[\[(?:next|pet:[\w-]+)\]\])*\z"))
                    throw new System.IO.InvalidDataException("这次只收到标记，没有收到正文，可以重新发送。");
                return TakeReplyFeeling(ref reply,question);
            }
            if (!raw.StartsWith("{",StringComparison.Ordinal) && !raw.StartsWith("[",StringComparison.Ordinal) &&
                !raw.StartsWith("\"",StringComparison.Ordinal) && !raw.StartsWith("```",StringComparison.Ordinal) &&
                !Regex.IsMatch(raw,@"[""'](?:reply|feeling)[""']\s*:"))
                return TakeReplyFeeling(ref reply,question); // Some compatible gateways return only the spoken message.
            Dictionary<string,object> envelope;
            try { envelope = Serializer().DeserializeObject(raw) as Dictionary<string,object>; }
            catch (Exception e) {
                if (!(e is InvalidOperationException || e is ArgumentException)) throw;
                envelope = null;
            }
            object field;
            string spoken = envelope != null && envelope.TryGetValue("reply",out field) ? field as string : null;
            if (String.IsNullOrWhiteSpace(spoken)) throw new System.IO.InvalidDataException("这次回复里缺少可以显示的正文，请重新发送。");
            reply = spoken.Trim();
            if (Regex.IsMatch(reply,@"\A(?:\s|\[\[(?:next|pet:[\w-]+)\]\])*\z"))
                throw new System.IO.InvalidDataException("这次只收到标记，没有收到正文，可以重新发送。");
            // A model may repeat the legacy tag inside its speech. Never expose it or count both.
            var legacy = TakeReplyFeeling(ref reply,question);
            var result = envelope.TryGetValue("feeling",out field) ? ReadFeelingNote(question,field) : legacy;
            return result.WithBond(envelope.TryGetValue("rapport",out field) ? ReadBond(question,field) : legacy.Bond)
                .WithOwn(envelope.TryGetValue("self",out field) ? OwnSpeechFeeling.Read(field,reply) : legacy.Own);
        }

        private static FeelingReceipt ReadFeelingNote(ChatEntry question, object field)
        {
            if (field == null) return FeelingReceipt.Settled;
            var note = field as Dictionary<string,object>;
            if (note == null) return FeelingReceipt.Unconfirmed;
            Func<string,string> get = key => { object value; return note.TryGetValue(key,out value) && value is string ? ((string)value).Trim() : null; };
            object close;
            bool feelsCloser = note.TryGetValue("close",out close) && close is bool && (bool)close;
            return new FeelingReceipt(GroundFeeling(question,get("first"),get("second"),get("quote"),get("strength"),feelsCloser));
        }

        internal static bool CanOfferFeeling(string input)
        {
            return !String.IsNullOrWhiteSpace(input) && input.Trim().Length >= 2 && !NoConversationDetail.IsMatch(input) &&
                !ConcreteRequest.IsMatch(input) && !PracticalSpeech.IsMatch(input) && !CorrectFeeling.IsMatch(input) && !DropTopic.IsMatch(input) &&
                !AttributedSpeech.IsMatch(input) && !OtherSubject.IsMatch(input) && !PrivateDetails.IsMatch(input) && !AffectInstruction.IsMatch(input) && !input.Contains("[[") &&
                !MoodQuestion.IsMatch(input) && !ReadingQuestion.Latest(input) && !ReadingQuestion.Offline(input) && !SourceQuestion.IsMatch(input) &&
                !NumberedSourceQuestion.IsMatch(input) && !EmptyFollowup.IsMatch(input) &&
                !Regex.IsMatch(input, "模仿|扮演|示例|比如|假装|怎么设置|能看到|能看见|有没有权限|(?:帮我|请)(?:解释|说明|总结|整理)");
        }

        internal static bool CanAssessIsolatedFeeling(string input)
        { return !SourceDetailQuestion.IsMatch(input); }

        // A scoped chat may need private reading context for its spoken answer. Its model output
        // cannot create an unscoped feeling. This independent request sees exactly two messages.
        private static async Task<FeelingReceipt> AssessCurrentWordsAsync(Uri endpoint, StoredApi api, string key,
            string persona, ChatEntry question, bool bond, CancellationToken cancellation)
        {
            const string instruction = "\n【本轮原话的心情判读】返回 JSON，不写聊天正文。只依据以下人设和用户当下说的一句话判断角色本人的反应。" +
                EverydayReaction + "这里没有前文。连说话对象都拿不准时，返回 {\"feeling\":null}。" +
                "有触动时返回 {\"feeling\":{\"first\":\"主要感受\",\"second\":\"次要感受或空字符串\",\"quote\":\"用户原话\",\"strength\":\"轻、明显、强三选一\"}}。" +
                ClosenessRule + "符合时可以在 feeling 里另给 close:true。" +
                "感受从" + FeelingNames + "中选。" + QuoteRule + "仅报告事物位置时 feeling 填 null；意外的变化、亲手做的尝试、有意思的想象都可以按人设反应。";
            try {
                string judgement = bond ? RapportRule + BondFields + "这次只看本轮原话，分不清就留空。" : "";
                var messages = new List<Dictionary<string,string>> { Message("system",persona + instruction + judgement), Message("user",question.Content) };
                string raw = await RequestReply(endpoint,api.Model,key,messages,cancellation,384,
                    jsonReply:SupportsStructuredFeeling(endpoint,api.Model),thinkingMode:api.ThinkingMode,usageStep:"独立判断心情与关系").ConfigureAwait(false);
                var obj = Serializer().DeserializeObject(raw) as Dictionary<string,object>;
                object field;
                var reaction = obj != null && obj.TryGetValue("feeling",out field) ? ReadFeelingNote(question,field) : FeelingReceipt.Unconfirmed;
                return bond && obj != null && obj.TryGetValue("rapport",out field) ? reaction.WithBond(ReadBond(question,field)) : reaction;
            }
            catch (Exception e) {
                if (!(e is OperationCanceledException || e is TimeoutException || e is InvalidOperationException ||
                    e is System.IO.InvalidDataException || e is ArgumentException || e is System.IO.IOException)) throw;
                cancellation.ThrowIfCancellationRequested();
                return FeelingReceipt.Unconfirmed;
            }
        }

        private static readonly Regex FeelingLine = new Regex(@"[ \t]*\[\[feeling[:：](?<value>[^\r\n]*)\r?$",RegexOptions.IgnoreCase | RegexOptions.Multiline);

        private static FeelingReceipt TakeReplyFeeling(ref string reply, ChatEntry question)
        {
            var bond = TakeBondLine(ref reply,question);
            var own=OwnSpeechFeeling.TakeTag(ref reply);
            return TakeFeelingLine(ref reply,question).WithBond(bond).WithOwn(own);
        }

        private static FeelingReceipt TakeFeelingLine(ref string reply, ChatEntry question)
        {
            var lines = FeelingLine.Matches(reply);
            if (lines.Count != 0) reply = FeelingLine.Replace(reply,"").TrimEnd();
            if (Regex.IsMatch(reply,@"\A(?:\s|\[\[(?:next|pet:[\w-]+)\]\])*\z"))
                throw new System.IO.InvalidDataException("这次只收到标记，没有收到正文，可以重新发送。");
            if (lines.Count != 1) return FeelingReceipt.Unconfirmed;
            string value = lines[0].Groups["value"].Value.TrimEnd();
            if (String.Equals(value.Trim(),"none]]",StringComparison.OrdinalIgnoreCase)) return FeelingReceipt.Settled;
            if (!value.EndsWith("]]",StringComparison.Ordinal)) return FeelingReceipt.Unconfirmed;
            var fields = value.Substring(0,value.Length-2).Split('|');
            if (fields.Length < 3 || fields.Length > 5) return FeelingReceipt.Unconfirmed;
            return new FeelingReceipt(GroundFeeling(question,fields[0].Trim(),fields[1].Trim(),fields[2].Trim(),
                fields.Length >= 4 ? fields[3].Trim() : null,fields.Length == 5 && fields[4].Trim() == "亲近"));
        }

        private static CharacterFeeling GroundFeeling(ChatEntry question, string first, string second, string quote, string strength, bool feelsCloser = false)
        {
            if (!question.SentAtUtc.HasValue || !Feelings.Contains(first) || String.IsNullOrWhiteSpace(quote) ||
                (quote.Length < 4 && (quote.Length < 2 || (quote != question.Content.Trim() &&
                    quote != question.Content.Trim().TrimEnd('。','！','!','？','?','～','~')))) ||
                quote.Length > 96 || quote.Any(Char.IsControl) || !question.Content.Contains(quote) ||
                strength != null && strength != "轻" && strength != "明显" && strength != "强") return null;
            return new CharacterFeeling { Quote = quote, First = first, Second = second != first && Feelings.Contains(second) ? second : null,
                FeelsCloser = feelsCloser, AtUtc = question.SentAtUtc.Value.ToUniversalTime(), TurnId = question.LearningId,
                Strength = strength, MessageKey = LearningTopicKey(question.Content) };
        }

        private static void KeepFeeling(StoredPersona owner, CharacterFeeling suggestion, DateTime now)
        {
            if (suggestion == null || owner.PauseEmotionalContinuity || suggestion.AtUtc <= owner.FeelingClearedUtc ||
                !MoodClock.Fresh(owner,suggestion.AtUtc,now,TimeSpan.FromHours(2))) return;
            if (owner.Feeling != null && (owner.Feeling.AtUtc >= suggestion.AtUtc ||
                MoodClock.Fresh(owner,owner.Feeling.AtUtc,now,TimeSpan.FromHours(2)) && owner.Feeling.Quote == suggestion.Quote)) return;
            if (!CharacterAffect.Record(owner,suggestion,now)) return;
            owner.Feeling = suggestion;
        }

        private sealed class FeelingSuggestion
        {
            public int turn { get; set; }
            public string quote { get; set; }
            public string first { get; set; }
            public string second { get; set; }
            public string strength { get; set; }
        }

        internal static void OnUserExperience(StoredPersona p, string input, DateTime utc, bool withdrawalsOnly = false)
        {
            if (p.PauseEmotionalContinuity || String.IsNullOrWhiteSpace(input)) return;
            bool correction = CorrectFeeling.IsMatch(input) && (!AttributedSpeech.IsMatch(input) ||
                Regex.IsMatch(input,@"^(?:我)?刚才.{0,6}(?:引用|转述|在开玩笑)"));
            if (correction) CharacterAffect.Retract(p,utc);
            var thread = p.OpenTopic;
            if (thread != null && utc >= thread.UntilUtc) p.OpenTopic = thread = null;
            if (input.Length > 300 || AttributedSpeech.IsMatch(input) || PrivateDetails.IsMatch(input)) return;
            if (thread != null && DropTopic.IsMatch(input)) { p.OpenTopic = null; return; }
            bool sameTopic = thread != null && Terms(thread.Quote).Overlaps(Terms(input));
            if (thread != null && FinishedInvitation(p,input,sameTopic,withdrawalsOnly)) {
                p.OpenTopic = null;
                return;
            }
            if (withdrawalsOnly) return;
            bool rescheduled = sameTopic && Regex.IsMatch(input, @"改到|改期|推迟到|延期到|挪到|提前到");
            if ((!ContinueLater.IsMatch(input) && !rescheduled) || DropTopic.IsMatch(input) ||
                Regex.IsMatch(input,@"提醒我|不要|不会|不用|不想|不打算|别再|[?？]")) return;
            var quote = Clip(input,160);
            DateTime from = utc.AddMinutes(45);
            var local = BeijingTime.FromWall(BeijingTime.FromUtc(utc));
            var planned = AgendaDates.Read(input,local);
            if (rescheduled && !planned.HasValue) { p.OpenTopic = null; return; }
            if (planned.HasValue) {
                var moment = planned.Value;
                if (moment.TimeOfDay == TimeSpan.Zero && !Regex.IsMatch(input,@"零点|凌晨|0[:点]")) {
                    int hour = input.Contains("晚上") ? 20 : input.Contains("下午") ? 17 : input.Contains("上午") ? 12 : 18;
                    moment = moment.AddHours(hour);
                }
                if (moment.UtcDateTime > from) from = moment.UtcDateTime;
            }
            if (p.OpenTopic != null && p.OpenTopic.Quote == quote) return;
            p.OpenTopic = new OpenConversation { Id = rescheduled ? thread.Id : Guid.NewGuid().ToString("N"),
                Quote = rescheduled ? thread.Quote : quote, NewPlan = rescheduled ? quote : null,
                FromUtc = from, UntilUtc = from.AddDays(3), Asked = rescheduled && thread.Asked };
        }

        private static bool Fresh(DateTime at, DateTime now, TimeSpan limit)
        { var age = now.ToUniversalTime() - at.ToUniversalTime(); return age >= TimeSpan.Zero && age < limit; }

        private static void StoreFeeling(StoredPersona owner, LearningBatch batch, Dictionary<string,ChatEntry> live,
            FeelingSuggestion idea, DateTime now)
        {
            if (owner.PauseEmotionalContinuity || idea == null || !Feelings.Contains(idea.first) || idea.turn < 1 || idea.turn > batch.Turns.Count) return;
            var turn = batch.Turns[idea.turn-1];
            string quote = (idea.quote ?? "").Trim();
            // Even if the chosen quote is from a clean row, another row or prior note in
            // this same model request may have supplied the meaning. Leave it to the live,
            // isolated judgment when any material in the batch has account provenance.
            if (!turn.Pending || batch.Turns.Any(t => t.Scope != null) ||
                batch.Prior.Any(n => n.Binding != null || n.ReadAccess != null) || !turn.user.Contains(quote)) return;
            var row = live[turn.Id];
            if (row.PictureId != null || row.DiscussionExcerpt != null || !CanOfferFeeling(row.Content)) return;
            int rowIndex = owner.Turns.IndexOf(row);
            var answer = owner.Turns[rowIndex+1];
            // An explicit quiet reaction is a decision. The later memory job may recover
            // only a missing judgment (including older versions without a receipt).
            if (answer.MoodReview != null && answer.MoodReview != "unconfirmed" ||
                owner.Turns.Skip(rowIndex+2).Any(t => t.Role == "user" && CorrectFeeling.IsMatch(t.Content))) return;
            var feeling = GroundFeeling(row,idea.first,idea.second,quote,idea.strength);
            KeepFeeling(owner,feeling,now);
            if (feeling != null && Object.ReferenceEquals(owner.Feeling,feeling)) answer.MoodReview = "recorded";
        }

        // A bigram is enough for a concrete noun such as 排版. Strip conversational glue
        // before finding bigrams, so 我今天… and 我今天… do not revive an unrelated quote.
        private static readonly Regex FeelingGlue = new Regex(
            @"(?:我|你|我们|咱们)?(?:今天|昨天|明天|刚才|刚刚|最近|这次|其实|终于|觉得|以为|真的|还是|然后|后来|现在|有点|有些)|" +
            @"(?:我|你)(?:把|的|也|又|想|还|说|问|会|能|要)|那个|这个|一下|一点|什么|怎么|起来|好了|过了|了吗|是不是|可以|一起|时候|好像");
        private static readonly Regex BareContinuation = new Regex(@"^\s*(?:然后|后来|当时|那一下|真的|对|是)(?:呢|呀|啊|嘛|吗)?[？?！!。…～~\s]*$");

        internal static string FeelingContext(StoredPersona owner, string input, DateTime now, bool forLetter = false)
        {
            var f = owner.Feeling;
            if (owner.PauseEmotionalContinuity || f == null || f.AtUtc <= owner.FeelingClearedUtc.GetValueOrDefault() ||
                !Feelings.Contains(f.First) || String.IsNullOrWhiteSpace(f.Quote) ||
                !MoodClock.Fresh(owner,f.AtUtc,now,TimeSpan.FromHours(2)) || CorrectFeeling.IsMatch(input) || ConcreteRequest.IsMatch(input)) return null;
            if (!forLetter && (PracticalSpeech.IsMatch(input) || ConversationalPause.IsMatch(input) || DirectDistress.IsMatch(input))) return null;
            bool related = Terms(FeelingGlue.Replace(input," ")).Overlaps(Terms(FeelingGlue.Replace(f.Quote," "))) ||
                (!forLetter && MoodQuestion.IsMatch(input));
            bool recent = MoodClock.Fresh(owner,f.AtUtc,now,TimeSpan.FromMinutes(25));
            if (!related && (!recent || !forLetter && !BareContinuation.IsMatch(input))) return null;
            return Serializer().Serialize(new { 主人的原话 = f.Quote, 知乎娘当时的感受 = String.Join("、",
                new[] { f.First, f.Second }.Where(Feelings.Contains)), 此刻 = recent ? "还有些余味" : "已慢慢平复" });
        }

        internal static string DesktopExperienceContext(StoredPersona p,string input, DateTime now)
        {
            if (p.LastGame != null && Fresh(p.LastGame.AtUtc,now,TimeSpan.FromDays(2)) &&
                Regex.IsMatch(input,@"三子棋|井字棋|棋[盘局子]|下棋|[那这上刚]一?局|刚才.{0,8}[输赢]|哪[一条步手]+.{0,4}[赢输]|最后一[手子]"))
                return "【最近结束的三子棋 · 程序记录】"+Serializer().Serialize(new { 胜负=p.LastGame.Result,
                    最后一手=p.LastGame.LastMove, 连线=p.LastGame.Line, 用户执子="叉", 知乎娘执子="圈",
                    终局时间=BeijingTime.FromUtc(p.LastGame.AtUtc).ToString("yyyy-MM-dd HH:mm") })+"。只依据实际棋盘谈这局。";
            var feeling = FeelingContext(p,input,now);
            if (feeling != null) return "【短时心情】"+feeling+"。这是你当时的反应。这句用得上就自然接下去。对方换了意思、需要具体帮助或只想让你听，就照他现在的意思回。他没讲过的感受和后续进展都还不知道。";
            if (!p.PauseEmotionalContinuity && MoodQuestion.IsMatch(input))
                return "此刻没有留存中的特别心情，按人设如实回应当下，不杜撰以前发生的事。";
            if (!p.PauseEmotionalContinuity && p.OpenTopic != null && p.OpenTopic.UntilUtc > now && !ConcreteRequest.IsMatch(input) &&
                (Terms(p.OpenTopic.Quote).Intersect(Terms(input)).Take(2).Count() == 2 || Regex.IsMatch(input,@"回来啦|接着上次|我来讲了|上次说到哪")))
                return "【对方曾说回头想聊的事 · 原话】"+Serializer().Serialize(p.OpenTopic.Quote)+"。现在的进展以对方这句为准。";
            return null;
        }

        internal void RecordChessResult(string persona, int[] cells, int last, int[] line, DateTime at, Guid round = default(Guid))
        {
            string[] places = { "左上","正上","右上","左侧","正中","右侧","左下","正下","右下" };
            if (cells == null || cells.Length != 9 || last < 0 || last >= 9 || cells[last] == 0 ||
                cells.Any(c => c < -1 || c > 1)) return;
            bool won = line != null;
            if (won && (line.Length != 3 || !line.Contains(last) || line.Any(i => i < 0 || i >= 9 || cells[i] != cells[last])) ||
                !won && cells.Contains(0)) return;
            bool recorded=Access(s => {
                if (s.PersonaId != persona) return false;
                if (round != Guid.Empty && !FinishCoinRound(s, CoinGame.Chess, round, GameWallet.ChessReward(won && cells[last] == 1)))
                    return false;
                var game = new ChessExperience { GameId = Guid.NewGuid().ToString("N"), AtUtc = at.ToUniversalTime(),
                    Result = won ? (cells[last] == 1 ? "用户胜" : "知乎娘胜") : "平局",
                    LastMove = (cells[last] == 1 ? "用户落在" : "知乎娘落在")+places[last],
                    Line = won ? String.Join("、",line.Select(i => places[i])) : null };
                var owner = s.Character(persona);
                AddChessMoment(owner,game);
                owner.LastGame = game;
                return true;
            },true,added => added);
            if (recorded) NotifyRelationship(persona);
        }
    }

    internal static class ReadingQuestion
    {
        private static readonly Regex OtherMedia = new Regex("电影|电视|动漫|漫画|视频剧|小说|哪本书");
        internal static bool AboutReadingNotes(string input)
        {
            return Regex.IsMatch(input, @"阅读(?:笔记|手[帐账])|(?:你|知乎娘).{0,8}(?:在知乎|读过|读了|看过|读到).{0,6}(?:帖子|文章|回答)") ||
                !OtherMedia.IsMatch(input) && Regex.IsMatch(input, @"读过|读了|看过|读到");
        }
        private static readonly Regex Asked = new Regex(@"(?:(?:你|知乎娘).{0,10}(?:看|读|翻)(?:了|到|过|着|的|些|到过)*.{0,2}(?:什么|啥|哪[篇条些]|哪些)|(?:你|知乎娘).{0,8}有(?:没有|什么).{0,3}(?:读过|看过).{0,3}(?:帖子|文章|回答)|(?:你的|你最近的|看看你的)阅读手[帐账]|(?:刚才|刚刚)你(?:读|看)的那[篇条])");
        internal static bool Latest(string input)
        {
            return !String.IsNullOrWhiteSpace(input) && !Regex.IsMatch(input,"[“「『《\"]") && !OtherMedia.IsMatch(input) && Asked.IsMatch(input);
        }
        internal static bool Offline(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || !Regex.IsMatch(input,"看|读|翻|浏览")) return false;
            return Regex.IsMatch(input,@"(?:关(?:了)?机|断电|电脑(?:关了|没开)|(?:桌宠|软件|程序)(?:已经|还|都)?(?:退出|没开|关了|关闭)|(?:退出|关掉|关闭)(?:了)?(?:桌宠|软件|程序)|没(?:有)?打开(?:桌宠|软件|程序)).{0,8}(?:时|后|期间|那|前)|(?:离线|没开机)(?:时|期间|以后|之后)");
        }
        internal static bool Within(string input, DateTime stamp, DateTime now)
        {
            TimeSpan age = now.ToUniversalTime() - stamp.ToUniversalTime();
            if (age < TimeSpan.Zero) return false;
            if (Regex.IsMatch(input, "刚才|刚刚|正在|刚读|刚看")) return age < TimeSpan.FromHours(1);
            var day = BeijingTime.FromUtc(stamp).Date;
            if (input.Contains("今天")) return day == BeijingTime.FromUtc(now).Date;
            if (input.Contains("昨天")) return day == BeijingTime.FromUtc(now).Date.AddDays(-1);
            return age <= TimeSpan.FromDays(7);
        }
    }

    internal sealed partial class ZhihuReadingService
    {
        private ReadingEntry ExperienceForChat(string persona, string scope, string input, ZhihuPost discussion)
        {
            if (ReadingQuestion.Offline(input) || (discussion == null && !ReadingQuestion.Latest(input))) return null;
            lock (gate) {
                if (disposed || scope == null || scope != companion.Zhihu.ReadingScope || persona!=companion.ActivePersona.Id) return null;
                var key = discussion == null ? null : ZhihuOfficialClient.PostKey(discussion.Url);
                Ledger ledger;
                try {
                    ledger = Load(); companion.ReadingFileFailed = false;
                    if(key!=null) return ArchiveEntry(key);
                }
                catch (Exception ex) {
                    if (!UnreadableJournal(ex)) throw;
                    companion.ReadingFileFailed = true;
                    companion.Zhihu.UnresolvedReadingOrigins = true;
                    return null;
                }
                var entries = ledger.Entries.Where(e => e.Scope == scope + "." + persona && Permitted(e) && e.ReadUtc != default(DateTime) &&
                    !String.IsNullOrWhiteSpace(e.Summary) && ReadingQuestion.Within(input,e.ReadUtc,clock())).OrderByDescending(e => e.ReadUtc);
                return entries.FirstOrDefault();
            }
        }
    }
}
