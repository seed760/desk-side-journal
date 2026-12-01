using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class ChatClock
    {
        // Match a whole request about the clock. Extra subjects, quoted text, other cities
        // and questions such as “现在几点开门” need the ordinary conversation route.
        private const string Lead = @"不是啦?|我是问|我?想(?:知道|问(?:一下|下|问)?)|我问的是|那么?|请问|请|麻烦|可以|能不能|能否|能|帮我|给我|你(?:现在)?(?:能不能|能否|能|可以)?(?:知道|知不知道|晓得|告诉我|看(?:得)?到|读(?:得)?到)|告诉我|查一下|你看看?|看看|说一下|报一下|一下";
        private const string Local = @"我们这边|我这边|我这里|我这儿|你这边|你那边|你那里|你那儿|这边|这里|现在|这会儿|此刻|当前|今天|今日|到底|准确|具体|已经|北京|东八区|是|的";
        private const string Field = @"(?:(?<clock>几点(?:钟|几分)?|几时|多少点|(?:什么)?时间(?:是多少|是几点|是什么)?|(?:现在|当前|此刻|这会儿)(?:已经)?是?(?:什么|啥)时候|报(?:个|一下)?时)|(?<date>几月(?:几号|几日)?|几号|几日|(?:什么)?日期(?:是多少|是什么)?)|(?<weekday>(?:星期|礼拜|周)几))";
        // Both “你知道现在几点” and “现在你能知道几点” ask for the same fact.
        private const string Opening = @"(?:(?>" + Lead + "|" + Local + @")[，,]*)*";
        private static readonly Regex Question = new Regex(@"\A" + Opening + Field +
            @"(?:[了呢吗]?(?:[，,、?？。和与及]|以及|还有)*(?:(?>" + Local + "))*" + Field + @")*(?:了|啦|啊|呀|呢|吗|嘛|吧|么)*[?？。！!～~]*\z");
        // Permit a completed setup update or instructions on how to answer as framing.
        // Consume entire clauses only; keep other requests, quotations and locations intact.
        private const string Setting = @"(?:这个|我的|本机|系统|软件|桌宠)?(?:设置|配置|接口|模型|网络|软件|程序|桌宠|时区)";
        private const string Change = @"(?:更改|修改|调整|更新|重启|重开|刷新|切换|换|改|调|打开|配置|设置)";
        private const string SetupUpdate = @"(?:我(?:这边)?|刚才|刚刚|刚)(?:刚才|刚刚|刚|已经|又|重新)?(?:把)?" +
            "(?:" + Change + @"(?:了|好|完|过)?(?:一下|下)?(?:了)?" + Setting + "|" + Setting + Change + @"(?:完|好|过|了一?下)?|" + Change + @"(?:完|好))了?";
        private const string StyleRequest = @"(?:你|请)?(?:(?:如实|照实|直接|老实|准确|认真)(?:地)?(?:回答|告诉我|说|报时)(?:一下)?(?:就(?:好|行|可以))?|(?:别|不要|不用|不必)(?:再|乱|瞎)?(?:猜(?:测)?|估计|推测|瞎蒙)(?:了)?)";
        private static readonly Regex Framing = new Regex(@"\A(?:(?:" + SetupUpdate + "|" + StyleRequest +
            @")(?:[\s，,。；;！!：:]+|(?=现在|此刻|这会儿|请问|请告诉我)))+");
        private static readonly Regex Afterword = new Regex(@"(?:[\s，,。；;！!？?]+" + StyleRequest + @")+[。！!？?\s]*\z");
        // “我刚写完报告，现在几点？” contains exactly one question. A distinct
        // request or question, reported speech or a location cannot be discarded as setup.
        private static readonly Regex SentenceBreak = new Regex(@"[\s，,。；;！!]+");
        private static readonly Regex FinishedAction = new Regex(@"\A(?:(?:我|我们)(?:刚刚|刚才|刚|已经|又|重新)?|刚刚|刚才|刚|已经|(?=[\u4e00-\u9fff]{1,3}(?:完|好)))" +
            @"[\u4e00-\u9fffA-Za-z0-9]{0,32}(?:完|好|了|过)[\u4e00-\u9fffA-Za-z0-9]{0,20}\z");
        private static readonly Regex OtherSubject = new Regex(@"几[时点分号日月]|多少|哪里|什么|为何|为什么|怎么|是不是|是否|能否|吗|请|帮|告诉|猜|想让|记得|解释|查[一看]|提醒|[说问讲念]|转发|发来|时差|时区|当地|那边|出差|旅游|旅行|(?:在|从|到|来|去|住|返回|回到|离开|飞往|抵达|到了|设为|改为|改成|调到|换到|换成)[\u4e00-\u9fff]");
        // A user may correct the previous clock reading before asking for a fresh one.
        // Strip only a completed restatement of a specific time, not a task or a quoted question.
        private static readonly Regex OldReading = new Regex(@"^(?:(?:你|我)说(?:刚才|刚刚|之前)|(?:刚才|刚刚|之前)(?:你|我)?(?:还)?(?:说)?)" +
            @"(?:是|才|都|已经)*(?:凌晨|早上|上午|中午|下午|傍晚|晚上)?(?:[一二两三四五六七八九十零〇\d]{1,3}点(?:半|[一二三四五六七八九十零〇\d]{1,3}分?)?|\d{1,2}[:：]\d{2})(?:钟|左右|了)?[，,。；;]");
        private static readonly Regex Address = new Regex(@"^(?:知知|知乎娘)[，,！!：:]+|[，,？?](?:知知|知乎娘)[?？!！。～~]*$");
        private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

        internal static string Answer(string input, DateTime stamp)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 160) return null;
            string text = Address.Replace(input.Trim(), "").Trim();
            text = Afterword.Replace(Framing.Replace(text,""),"");
            var match = MatchClock(text);
            if (!match.Success) {
                foreach (Match split in SentenceBreak.Matches(text)) {
                    string setup = text.Substring(0,split.Index);
                    if (!FinishedAction.IsMatch(setup) || OtherSubject.IsMatch(setup)) continue;
                    match = MatchClock(text.Substring(split.Index+split.Length));
                    if (match.Success) break;
                }
            }
            if (!match.Success) return null;
            DateTime now = BeijingTime.FromUtc(stamp);
            if (match.Groups["clock"].Success && (match.Groups["date"].Success || match.Groups["weekday"].Success))
                return "现在是北京时间 " + now.ToString("yyyy年M月d日，dddd，HH:mm", Chinese) + "。";
            if (match.Groups["clock"].Success) return "现在是北京时间 " + now.ToString("HH:mm", Chinese) + "。";
            if (match.Groups["date"].Success) return "今天是 " + now.ToString("yyyy年M月d日，dddd", Chinese) + "（北京时间）。";
            return "今天是" + now.ToString("dddd", Chinese) + "（北京时间）。";
        }

        private static Match MatchClock(string text)
        {
            string question = OldReading.Replace(Regex.Replace(text,@"\s+",""),"");
            if (question == "时间" || question == "日期") return Match.Empty;
            return Question.Match(question);
        }
    }

    internal sealed class LocalChatFacts
    {
        private readonly string clock;
        private readonly AgendaChat agenda;
        private static readonly Regex Separator = new Regex(@"[，,？?。；;！!\n]+|(?:顺便|顺带|再帮我|再查一下|并且|同时|另外|还有)");
        private static readonly Regex LeadingJoin = new Regex(@"^(?:顺便|顺带|再帮我|并且|同时|另外|还有|也帮我)");
        private static readonly Regex AnotherClause = new Regex(@"[，,？?。；;！!\n]\s*\S|顺便|顺带|并且|另外");
        private static readonly Regex DeclinesAgenda = new Regex(@"^(?:我)?(?:不是想让你|没(?:有)?让你|不想让你|不用|不要|别)(?:再|去|帮我|你)*(?:查|看|读|列)(?:一下|一眼|看|出)?(?:我(?:的)?|手记里的)?(?:待办(?:清单|内容|事项)?|日程)(?:了|啦|啊)?$");

        private LocalChatFacts(string clock, AgendaChat agenda)
        { this.clock = clock; this.agenda = agenda; }

        internal static LocalChatFacts Parse(string text, List<ChatEntry> history, DateTime stamp)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 220) return null;
            string clock = ChatClock.Answer(text, stamp);
            if (clock != null) return new LocalChatFacts(clock, null);

            // An explicit request for both facts can be answered locally in one turn.
            // A second, unrelated request must still reach normal chat in full.
            foreach (Match join in Separator.Matches(text)) {
                string left = text.Substring(0,join.Index).Trim();
                string right = LeadingJoin.Replace(text.Substring(join.Index+join.Length).Trim(),"").Trim();
                if (left.Length==0 || right.Length==0) continue;
                string other = right;
                clock = ChatClock.Answer(left,stamp);
                if (clock == null) { clock = ChatClock.Answer(right,stamp); other = left; }
                if (clock == null) continue;
                if (DeclinesAgenda.IsMatch(other)) return new LocalChatFacts(clock,null);
                if (AnotherClause.IsMatch(other.TrimEnd('？','?','。','！','!'))) return null;
                var second = AgendaChat.Parse(other,history);
                return second == null ? null : new LocalChatFacts(clock,second);
            }
            var query = AgendaChat.Parse(text,history);
            return query == null ? null : new LocalChatFacts(null,query);
        }

        internal bool AvailableWithoutModel(string directory)
        { return agenda == null || agenda.AvailableWithoutModel(directory); }

        internal ChatEntry Answer(string directory, DateTime stamp)
        {
            if (agenda == null) return new ChatEntry { Content = clock };
            var reply = agenda.Answer(directory,stamp);
            if (reply != null && clock != null) reply.Content = clock + "\n" + reply.Content;
            return reply;
        }
    }

    public sealed partial class CompanionService
    {
        internal bool IsLocalFactQuestion(string text)
        { return IsLocalFactQuestion(text,DateTime.UtcNow); }

        internal bool IsLocalFactQuestion(string text, DateTime nowUtc)
        {
            return Access(s => {
                var owner = s.Character(s.PersonaId);
                if (FollowsQuoteAnnouncement(owner,text,Zhihu.ReadingScope)) return false;
                if (PreviousChatTime.IsQuestion(text,owner,nowUtc)) return true;
                var facts = LocalChatFacts.Parse(text,owner.Turns,nowUtc);
                return facts != null && facts.AvailableWithoutModel(DataDirectory);
            });
        }
    }
}
