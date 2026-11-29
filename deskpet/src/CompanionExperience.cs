using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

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
                p.PauseEmotionalContinuity = !enabled;
                if (!enabled) {
                    p.Feeling = null; p.OpenTopic = null; p.FeelingClearedUtc = DateTime.UtcNow;
                }
                s.ConversationRevision++;
                return true;
            }, true, changed => changed);
        }

        internal string ExperienceStatus(string personaId, DateTime now)
        {
            return Access(s => {
                var p = s.Character(personaId);
                var f = p.Feeling;
                var lines = new List<string>();
                if (f != null && !String.IsNullOrWhiteSpace(f.Quote) && Fresh(f.AtUtc,now,TimeSpan.FromHours(2))) {
                    var feelings = String.Join("、",new[] {f.First,f.Second}.Where(Feelings.Contains));
                    lines.Add((Fresh(f.AtUtc,now,TimeSpan.FromMinutes(25)) ? "此刻" : "渐渐平复") + " · " + feelings + "　「"+f.Quote+"」");
                }
                if (p.OpenTopic != null && p.OpenTopic.UntilUtc > now)
                    lines.Add((p.OpenTopic.Asked ? "已经问候过" : "约好回头聊") + "　「" + p.OpenTopic.Quote + "」" +
                        (p.OpenTopic.NewPlan == null ? "" : "　后来改约「" + p.OpenTopic.NewPlan + "」"));
                return String.Join("\n",lines);
            });
        }

        internal void ClearExperience(string personaId)
        {
            Access(s => {
                var p = s.Character(personaId);
                // A reserved extraction can finish after this click. Mark its evidence reviewed for
                // short-term feelings only, keeping normal conversation memory learning independent.
                p.FeelingClearedUtc = DateTime.UtcNow;
                p.Feeling = null; p.OpenTopic = null;
                s.ConversationRevision++;
                return true;
            },true);
        }

        private string AddExperience(StoredPersona owner, string input, string scope, ZhihuPost discussion,
            HashSet<string> permissions, out bool scoped)
        {
            scoped = false;
            if (ReadingQuestion.Offline(input))
                return "\n桌宠退出、电脑关机或软件没开时，没有自主阅读。不能把其他时段的手帐算在这段时间里。";
            var read = ReadingForChat;
            var entry = read == null || scope == null ? null : read(owner.Id,scope,input,discussion);
            if (entry != null) {
                scoped = true;
                if (entry.ProfileSource != null) permissions.Add(entry.ProfileSource);
                if (entry.ActivitySource != null) permissions.Add(entry.ActivitySource);
                return "\n【知乎娘自己的阅读手帐】" + Serializer().Serialize(new {
                    帖子 = Clip(entry.Title,160), 阅读本地时间 = entry.ReadUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                    确实读过的摘录 = Clip(entry.Summary,460),
                    当时的个人看法 = String.IsNullOrWhiteSpace(entry.Reflection) ? null : Clip(entry.Reflection,180) }) +
                    "\n这项阅读已经结束。按记录时间、摘要和自己的心得回答，不补全全文，也不要说主人看过或同意。";
            }
            if (ReadingFileFailed && (discussion != null || ReadingQuestion.Latest(input)))
                return "\n本地阅读手帐暂时无法核对。若被问及自己的阅读，请如实说明，手记的知乎阅读页可以查看详情。";
            if (discussion == null && ReadingQuestion.Latest(input))
                return "\n这个时间范围没有可引用的个人阅读记录。要是被问到就如实说，不编帖子或心得。";
            if (discussion == null) {
                string experience = DesktopExperienceContext(owner,input,DateTime.UtcNow);
                if (experience != null) return "\n" + experience;
            }
            return "";
        }
        internal volatile bool ReadingFileFailed;
        private const string FeelingNames = "放心、雀跃、挂心、好奇、不好意思、得意、惋惜、意外、佩服、期待、欣慰、失落、开心、心疼、紧张、无奈";
        private static readonly HashSet<string> Feelings = new HashSet<string>(FeelingNames.Split('、'));
        private static readonly Regex AttributedSpeech = new Regex(@"[“”「」『』""]|(?:作者|原文|帖子|同事|朋友|有人|他|她)(?:在.{0,10})?(?:写道?|说|觉得)|假如|假设|举例|开玩笑|打个比方|台词|引用|转述");
        private static readonly Regex PrivateDetails = new Regex(@"https?://|密码|密钥|验证码|身份证|api.?key|sk-[\w-]+|[\w.+-]+@[\w.-]+|\d{8,}|[<>]",RegexOptions.IgnoreCase);
        private static readonly Regex DropTopic = new Regex(@"别(?:再)?(?:问|提|催)|不用(?:再)?(?:问|提|惦记|跟进)|不想(?:再)?(?:聊|说|提|复盘)|先不复盘|这事.{0,3}(?:算了|过去了)");
        private static readonly Regex FinishedTopic = new Regex(@"已经(?:解决|取消|结束)|已经.{0,8}(?:完了|搞定了)|取消了|弄好了|搞定了|拿到结果了|评委问的是|(?:答辩|面试|汇报|考试)(?:结束了|过了|完了|通过了)|我(?:过了|通过了)");
        private static readonly Regex CorrectFeeling = new Regex(@"(?:你|刚才).{0,5}(?:误会|听错|理解错|理解反)|刚才.{0,6}(?:引用|转述|在开玩笑)|不是我.{0,6}(?:说的|经历)|我没(?:有)?(?:说|这个意思)|不用.{0,3}担心|别担心|别多想");
        private static readonly Regex ContinueLater = new Regex(@"(?:[再回]来|回头|晚点|稍后|到时候|之后|结束后|完了?|改天|下次).{0,12}(?:告诉你|找你(?:聊|说)|接着聊|再聊|再说给你|[跟和]你(?:细细|慢慢|接着|好好)?(?:聊|讲|说))|(?:回头|晚点|明天|下次|之后).{0,8}(?:再细说|继续聊)");
        private static readonly Regex ConcreteRequest = new Regex(@"帮我.{0,5}(?:写|算|查|改|列|分析|翻译|整理)|怎么(?:算|提交|写|修|做|办)|截止|几点|逐[字行]|只(?:给|回答|输出)|原[样文]|照抄|照录|一字不改|原封不动|(?:写|给|改|检查|审查|输出)代码|步骤|提醒我|Markdown|JSON|`{3}",RegexOptions.IgnoreCase);
        private static readonly Regex OwnExperience = new Regex(@"我|咱|终于|总算|熬了|练了|搞砸了|好不容易|(?:今天|刚刚|刚才|突然|有点|真的|好|好像).{0,4}(?:累|难过|难受|开心|委屈|紧张|心疼|失落|兴奋|沮丧)|你(?:挑|选|做|写|画|说)的|多亏你|谢谢你");
        private static readonly Regex OtherSubject = new Regex(@"^(?:听说|据说)|(?:^|[，。！？\s])(?:他|她|同事|朋友|作者|主角|那个人|那个同学)(?:今天|昨天|刚|终于|总算|好不容易|有点|真的|好|很|熬|练|打|拿|考|过|赢|输|做|修|写|画|搞|去了|在)");
        private static readonly Regex MoodQuestion = new Regex(@"你.{0,6}(?:什么心情|心情(?:如何|怎么[样了]?|好吗)|(?:还|也|会)(?:开心|担心|紧张)吗)|你(?:自己)?(?:呢|怎么想).{0,3}心情");

        // One optional machine-readable line rides on the normal chat response. The question,
        // display text and source of the feeling are kept separate in the local transaction.
        internal const string InTurnFeeling = "\n【此刻的反应】先用这个角色本人会说出口的话回答。对方若亲自经历了一件事，" +
            "挑真正触动你的那个细节，让你的第一反应落在它上面；平常心就平常说。有自己的看法可以直接讲，" +
            "省去对用户心理的分析、通用安慰和汇报心情的旁白。遵循已选人设及本轮要求。" +
            "若这次反应值得在下一句延续，可在正常正文后独占一行写 [[feeling:感受|次要感受|用户原话]]。" +
            "感受可选" + FeelingNames + "，次要感受可留空。原话须逐字取自用户这句的一个具体细节（4到96字）。" +
            "这记录的是你自己的感受。要办事、在谈别人、依据不足或只是平常一声应答时省略记录。动作标记若有，各占一行。";

        internal static bool CanOfferFeeling(string input)
        {
            return !String.IsNullOrWhiteSpace(input) && input.Length <= 360 && OwnExperience.IsMatch(input) &&
                !ConcreteRequest.IsMatch(input) && !CorrectFeeling.IsMatch(input) && !DropTopic.IsMatch(input) &&
                !AttributedSpeech.IsMatch(input) && !OtherSubject.IsMatch(input) && !PrivateDetails.IsMatch(input) && !input.Contains("[[") &&
                !Regex.IsMatch(input, "模仿|扮演|示例|比如|假装|怎么设置|能看到|能看见|有没有权限");
        }

        private static readonly Regex FeelingLine = new Regex(@"[ \t]*\[\[feeling[:：](?<value>[^\r\n]*)\r?$",RegexOptions.IgnoreCase | RegexOptions.Multiline);

        private static CharacterFeeling TakeReplyFeeling(ref string reply, ChatEntry question)
        {
            var lines = FeelingLine.Matches(reply);
            if (lines.Count == 0) return null;
            reply = FeelingLine.Replace(reply,"").TrimEnd();
            if (Regex.IsMatch(reply,@"\A(?:\s|\[\[(?:next|pet:[\w-]+)\]\])*\z"))
                throw new System.IO.InvalidDataException("这次只收到标记，没有收到正文，可以重新发送。");
            if (lines.Count != 1) return null;
            string value = lines[0].Groups["value"].Value.TrimEnd();
            if (!value.EndsWith("]]",StringComparison.Ordinal)) return null;
            var fields = value.Substring(0,value.Length-2).Split('|');
            if (fields.Length != 3) return null;
            return GroundFeeling(question,fields[0].Trim(),fields[1].Trim(),fields[2].Trim());
        }

        private static CharacterFeeling GroundFeeling(ChatEntry question, string first, string second, string quote)
        {
            if (!question.SentAtUtc.HasValue || !Feelings.Contains(first) || String.IsNullOrWhiteSpace(quote) ||
                quote.Length < 4 || quote.Length > 96 || quote.Any(Char.IsControl) || !question.Content.Contains(quote)) return null;
            return new CharacterFeeling { Quote = quote, First = first, Second = second != first && Feelings.Contains(second) ? second : null,
                AtUtc = question.SentAtUtc.Value.ToUniversalTime(), TurnId = question.LearningId };
        }

        private static void KeepFeeling(StoredPersona owner, CharacterFeeling suggestion, DateTime now)
        {
            if (suggestion == null || owner.PauseEmotionalContinuity || suggestion.AtUtc <= owner.FeelingClearedUtc ||
                !Fresh(suggestion.AtUtc,now,TimeSpan.FromHours(2))) return;
            if (owner.Feeling != null && (owner.Feeling.AtUtc >= suggestion.AtUtc || owner.Feeling.Quote == suggestion.Quote)) return;
            owner.Feeling = suggestion;
        }

        private sealed class FeelingSuggestion
        {
            public int turn { get; set; }
            public string quote { get; set; }
            public string first { get; set; }
            public string second { get; set; }
        }

        internal static void OnUserExperience(StoredPersona p, string input, DateTime utc)
        {
            if (p.PauseEmotionalContinuity || String.IsNullOrWhiteSpace(input)) return;
            if (p.Feeling != null && (CorrectFeeling.IsMatch(input) || !Fresh(p.Feeling.AtUtc,utc,TimeSpan.FromHours(2))))
                p.Feeling = null;
            var thread = p.OpenTopic;
            if (thread != null && utc >= thread.UntilUtc) p.OpenTopic = thread = null;
            if (input.Length > 300 || AttributedSpeech.IsMatch(input) || PrivateDetails.IsMatch(input)) return;
            if (thread != null && DropTopic.IsMatch(input)) { p.OpenTopic = null; return; }
            bool sameTopic = thread != null && Terms(thread.Quote).Overlaps(Terms(input));
            if (thread != null && FinishedTopic.IsMatch(input) && (sameTopic ||
                thread.Asked && Regex.IsMatch(input, @"^(?:嗯[，, ]*)?(?:我(?:过了|通过了)|拿到结果了)[。！!～]*$"))) {
                p.OpenTopic = null;
                return;
            }
            bool rescheduled = sameTopic && Regex.IsMatch(input, @"改到|改期|推迟到|延期到|挪到|提前到");
            if ((!ContinueLater.IsMatch(input) && !rescheduled) || DropTopic.IsMatch(input) ||
                Regex.IsMatch(input,@"提醒我|不要|不会|不用|不想|不打算|别再|[?？]")) return;
            var quote = Clip(input,160);
            DateTime from = utc.AddMinutes(45);
            var local = new DateTimeOffset(utc.ToUniversalTime()).ToLocalTime();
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
            if (!turn.Pending || turn.Scope != null || quote.Length < 4 || quote.Length > 96 || quote.Any(Char.IsControl) ||
                !turn.user.Contains(quote) || AttributedSpeech.IsMatch(turn.user) || OtherSubject.IsMatch(turn.user) || PrivateDetails.IsMatch(turn.user) ||
                CorrectFeeling.IsMatch(turn.user) || DropTopic.IsMatch(turn.user) || ConcreteRequest.IsMatch(turn.user)) return;
            var row = live[turn.Id];
            if (owner.Turns.Skip(owner.Turns.IndexOf(row)+1).Any(t => t.Role == "user" && CorrectFeeling.IsMatch(t.Content))) return;
            KeepFeeling(owner,GroundFeeling(row,idea.first,idea.second,quote),now);
        }

        internal static string FeelingContext(StoredPersona owner, string input, DateTime now, bool forLetter = false)
        {
            var f = owner.Feeling;
            if (owner.PauseEmotionalContinuity || f == null || !Feelings.Contains(f.First) || String.IsNullOrWhiteSpace(f.Quote) ||
                !Fresh(f.AtUtc,now,TimeSpan.FromHours(2)) || CorrectFeeling.IsMatch(input) || ConcreteRequest.IsMatch(input)) return null;
            bool related = Terms(input).Overlaps(Terms(f.Quote)) || (!forLetter && MoodQuestion.IsMatch(input));
            bool recent = Fresh(f.AtUtc,now,TimeSpan.FromMinutes(25));
            if (!related && (!recent || !forLetter && !Regex.IsMatch(input,@"然后|当时|后来|其实|对呀|真的|那一下|是啊|对啊"))) return null;
            return Serializer().Serialize(new { 主人的原话 = f.Quote, 知乎娘当时的感受 = String.Join("、",
                new[] { f.First, f.Second }.Where(Feelings.Contains)), 此刻 = recent ? "还有些余味" : "已慢慢平复" });
        }

        internal static string DesktopExperienceContext(StoredPersona p,string input, DateTime now)
        {
            if (p.LastGame != null && Fresh(p.LastGame.AtUtc,now,TimeSpan.FromDays(2)) &&
                Regex.IsMatch(input,@"三子棋|井字棋|棋[盘局子]|下棋|[那这上刚]一?局|刚才.{0,8}[输赢]|哪[一条步手]+.{0,4}[赢输]|最后一[手子]"))
                return "【最近结束的三子棋 · 程序记录】"+Serializer().Serialize(new { 胜负=p.LastGame.Result,
                    最后一手=p.LastGame.LastMove, 连线=p.LastGame.Line, 用户执子="叉", 知乎娘执子="圈",
                    终局时间=p.LastGame.AtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") })+"。只依据实际棋盘谈这局。";
            var feeling = FeelingContext(p,input,now);
            if (feeling != null) return "【短时心情】"+feeling+"。这是你对那件事的反应。让它自然影响口气，先接住对方此刻说的话。";
            if (!p.PauseEmotionalContinuity && MoodQuestion.IsMatch(input))
                return "此刻没有留存中的特别心情，按人设如实回应当下，不杜撰以前发生的事。";
            if (!p.PauseEmotionalContinuity && p.OpenTopic != null && p.OpenTopic.UntilUtc > now && !ConcreteRequest.IsMatch(input) &&
                (Terms(p.OpenTopic.Quote).Intersect(Terms(input)).Take(2).Count() == 2 || Regex.IsMatch(input,@"回来啦|接着上次|我来讲了|上次说到哪")))
                return "【对方曾说回头想聊的事 · 原话】"+Serializer().Serialize(p.OpenTopic.Quote)+"。现在的进展以对方这句为准。";
            return null;
        }

        internal void RecordChessResult(string persona, int[] cells, int last, int[] line, DateTime at)
        {
            string[] places = { "左上","正上","右上","左侧","正中","右侧","左下","正下","右下" };
            if (cells == null || cells.Length != 9 || last < 0 || last >= 9 || cells[last] == 0 ||
                cells.Any(c => c < -1 || c > 1)) return;
            bool won = line != null;
            if (won && (line.Length != 3 || !line.Contains(last) || line.Any(i => i < 0 || i >= 9 || cells[i] != cells[last])) ||
                !won && cells.Contains(0)) return;
            Access(s => {
                if (s.PersonaId != persona) return false;
                var game = new ChessExperience { GameId = Guid.NewGuid().ToString("N"), AtUtc = at.ToUniversalTime(),
                    Result = won ? (cells[last] == 1 ? "用户胜" : "知乎娘胜") : "平局",
                    LastMove = (cells[last] == 1 ? "用户落在" : "知乎娘落在")+places[last],
                    Line = won ? String.Join("、",line.Select(i => places[i])) : null };
                s.Character(persona).LastGame = game;
                return true;
            },true,added => added);
        }
    }

    internal static class ReadingQuestion
    {
        private static readonly Regex Asked = new Regex(@"(?:(?:你|知乎娘).{0,10}(?:看|读|翻)(?:了|到|过|着|的|些|到过)*.{0,2}(?:什么|啥|哪[篇条些]|哪些)|(?:你|知乎娘).{0,8}有(?:没有|什么).{0,3}(?:读过|看过).{0,3}(?:帖子|文章|回答)|(?:你的|你最近的|看看你的)阅读手[帐账]|(?:刚才|刚刚)你(?:读|看)的那[篇条])");
        internal static bool Latest(string input)
        {
            return !String.IsNullOrWhiteSpace(input) && !Regex.IsMatch(input,"[“「『《\"]|电影|电视|动漫|漫画|视频剧|小说|哪本书") && Asked.IsMatch(input);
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
            var day = stamp.ToLocalTime().Date;
            if (input.Contains("今天")) return day == now.ToLocalTime().Date;
            if (input.Contains("昨天")) return day == now.ToLocalTime().Date.AddDays(-1);
            return age <= TimeSpan.FromDays(7);
        }
    }

    internal sealed partial class ZhihuReadingService
    {
        private ReadingEntry ExperienceForChat(string persona, string scope, string input, ZhihuPost discussion)
        {
            if (ReadingQuestion.Offline(input) || (discussion == null && !ReadingQuestion.Latest(input))) return null;
            lock (gate) {
                if (disposed || scope == null || scope != companion.Zhihu.ReadingScope) return null;
                var key = discussion == null ? null : ZhihuOfficialClient.PostKey(discussion.Url);
                Ledger ledger;
                try { ledger = Load(); companion.ReadingFileFailed = false; }
                catch (Exception ex) {
                    if (!UnreadableJournal(ex)) throw;
                    companion.ReadingFileFailed = true;
                    companion.Zhihu.UnresolvedReadingOrigins = true;
                    return null;
                }
                var entries = ledger.Entries.Where(e => e.Scope == scope + "." + persona && Permitted(e) && e.ReadUtc != default(DateTime) &&
                    !String.IsNullOrWhiteSpace(e.Summary) && (key == null ? ReadingQuestion.Within(input,e.ReadUtc,clock()) :
                        ZhihuOfficialClient.PostKey(e.Url) == key)).OrderByDescending(e => e.ReadUtc);
                return entries.FirstOrDefault();
            }
        }
    }
}
