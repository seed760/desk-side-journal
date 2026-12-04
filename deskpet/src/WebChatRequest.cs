using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed class WebChatRequest
    {
        internal string Query, Question;
        internal bool Images, LinksOnly;
        private const string Polite = @"^(?:(?:嗯|好的?|那就|那|请问|请|麻烦你?|能不能|可不可以|可以|能否|能|你可以|帮我|给我|替我|我想让你|你)[，,\s]*)*";
        private const string Verb = @"(?:搜索|搜一搜|搜搜|搜|查询|查一查|查查|查找|找找|查|找)";
        private static readonly Regex Web = new Regex(Polite + @"(?:(?:去|到|在)?(?:网上|全网|网络上?|互联网上?|网页上?|联网|上网)\s*(?:帮我|给我|替我)?\s*(?:" + Verb +
            @"|看一看|看看)|(?:搜索|搜一搜|搜搜|搜)(?:全网|网页|网上)?|查一下|查一查)(?:一下子|一下|一查|一搜)?[\s：:]*");
        private const string ShareTail = @"(?:发给我|给我|发我|看看|吧|好吗|可以吗|吗|呢|呗)*$";
        private static readonly Regex Picture = new Regex(Polite + @"(?:(?:上网|联网|在网上|去网上)?(?:搜索|搜|找|发|给我看看|给我|我想看|我想要|来|想看)(?:给我|我|一下|一张|一幅|一些|几张|张|幅|关于|有关|看看)*\s*(?<subject>.+?)(?:的)?(?:图片|照片|相片|配图|图像|图)" + ShareTail + @"|(?:搜图|找图|图片搜索)[\s：:]*(?<subject>.+)$)");
        private static readonly Regex PreviousPicture = new Regex(Polite + @"(?:(?:有|有没有|发|来|看看|想看)(?:给我|我|张|一张|一幅|幅|个)?(?:它|它的|这个的|刚才那个的)?(?:照片|图片|图)|(?:照片|图片)呢)" + ShareTail);
        private static readonly Regex Link = new Regex(Polite + @"(?:把|发我|发|给我|找个|找|我想要|我想看|来个|求)(?:给我|我|一下|一个|个|有关|关于)*\s*(?<subject>.+?)(?:的)?(?:官网(?:地址|链接)?|资料链接|网页链接|链接|网址)" + ShareTail);
        private static readonly Regex PreviousLinks = new Regex(Polite + @"(?:把|给|发|附|来|再发|再给|我要|我想要)?(?:给我|我|一下|个|一个)?(?:刚才|上面|那个|它的|这个|对应的|刚说的|来源|原文|原帖|网页|的|这几条|这些|那几条|它们的)*(?:第(?<index>[一二三123])条的?)?(?:来源)?(?:链接|网址)(?:发给我|给我|发我|呢|吧|在哪里|在哪|也发一下|也给我|吗|可以吗)*$");
        private static readonly Regex Retry = new Regex(Polite + @"(?:再|重新|接着|继续)(?:帮我)?(?:搜索|搜|查)(?:一次|一遍|一下|一回|一搜|查|搜)?(?:看看|吧)?$");
        private static readonly Regex Continuation = new Regex(Polite + @"(?:再|重新|接着|继续)(?:帮我)?(?:搜索|搜|查)(?:一下|一次)?[\s：:]*");
        private static readonly Regex TopicTail = new Regex(@"[，,。；;\s]+(?:看看(?:有[无没]|有没有)|看看能不能|看看返回|给我(?:一个)?结论|能否调起|(?:并|然后)(?:告诉我|说明|比较|总结)|有(?:什么)?结论|附(?:上)?(?:链接|来源)|只要链接|要链接|告诉我(?:搜到了什么|结果)).*$");
        private static readonly Regex Sensitive = new Regex(@"https?://|\b(?:sk-|ghp_|Bearer\s)|api[ _-]?key|access[ _-]?secret|密码|验证码|密钥|口令|身份证|手机号|我(?:的)?(?:待办|日程|住址|地址|聊天|收藏|账号|学校|单位|公司|室友|朋友|位置|病历)|我们刚才|前面那段|根据(?:我们的|我的)|[\w.+-]+@[\w.-]+\.[a-z]+|(?<!\d)1[3-9]\d{9}(?!\d)|(?:\d[ -]?){15,}|[A-Za-z]:[\\/]|[\r\n]", RegexOptions.IgnoreCase);
        private static readonly Regex Declines = new Regex(@"(?:别|不许|不要|不用|无需|别再|不需要|不想让你)(?:再|去)?(?:搜|查|上网|联网|找图)");
        private static readonly Regex Fresh = new Regex(@"最新(?:版本|进展|消息|新闻|公告|动态)|(?:最近|今天|本周|这周|这几天).{0,18}(?:发布了什么|有哪些新闻|有什么新闻|有(?:什么|哪些)新(?:消息|闻|进展))");
        private static readonly Regex Fact = new Regex(@"(?:是谁|是什么|叫什么|有哪些|为什么|哪(?:部|年|个|一部)|什么时候(?:发布|上市|上映)|如何(?:形成|发明)|真的吗|是真的吗|有人说)");
        private static readonly char[] Punctuation = {' ', '？', '?', '。', '！', '!', '～'};

        internal static int LinkSelection(string text)
        {
            var match = PreviousLinks.Match((text ?? "").Trim().TrimEnd(Punctuation));
            if (!match.Success) return -1;
            string number = match.Groups["index"].Value;
            if (number.Length == 0) return 0;
            return Char.IsDigit(number[0]) ? number[0]-'0' : "一二三".IndexOf(number[0])+1;
        }
        internal static bool WantsLinks(string text) { return LinkSelection(text) >= 0; }

        // A quick text lookup should only own its own operation. Named sites and image requests
        // may also start with "联网搜"; these cues give the selected browser/image tool priority.
        internal static bool RequestsBrowser(string text)
        {
            return IncomingLinkReceipt.HasAddress(text) || Regex.IsMatch(text,
                @"浏览器|(?:这|那|上次的|之前的)(?:个)?(?:网站|站点)|(?:网站|页面)(?:里|上|中)|(?:打开|访问|点开).{0,20}(?:网页|网站|网址|链接)|(?:去|用|到).{1,36}(?:网站|站点|站里|站内).{0,12}(?:找|搜|挑|翻|看)");
        }

        internal static bool RequestsImages(string text)
        {
            return Regex.IsMatch(text,@"(?:搜|找|挑|选|发|给我|想看|来一张).{0,50}(?:图片|照片|相片|配图|图像|张图|的图|搜图|找图)|(?:搜|找|挑)图");
        }

        internal static WebChatRequest Parse(string input, List<ChatEntry> turns)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 800 || Declines.IsMatch(input)) return null;
            string text = input.Trim().TrimEnd(Punctuation);
            ChatEntry previous = turns == null ? null : turns.LastOrDefault();
            if (Retry.IsMatch(text)) return Create(previous == null ? "" : previous.WebQuery ?? "", previous != null && previous.WasImageSearch, false);
            if (PreviousPicture.IsMatch(text)) {
                string previousQuery = previous == null ? null : previous.WebQuery ?? previous.ZhihuSearchQuery;
                return Create(previousQuery ?? "",true,false);
            }
            var picture = Picture.Match(text);
            if (picture.Success) return Create(picture.Groups["subject"].Value, true, false);
            var link = Link.Match(text);
            if (link.Success && !WantsLinks(text)) return Create(link.Groups["subject"].Value +
                (text.Contains("官网") ? " 官网" : ""), false, true);
            var web = Web.Match(text);
            if (!web.Success) web = Continuation.Match(text);
            if (web.Success) {
                string topic=text.Substring(web.Length);
                // Generic "查一下" is also used for the pet's own agenda, weather and notebook.
                if (web.Value.Contains("查") && !web.Value.Contains("网") &&
                    Regex.IsMatch(topic,@"待办|日程|(?:今天|明天|本地|现在|这里|当地)的?天气|天气(?:预报)?$|聊天记录|手记|亲密度|来信|你的心情")) return null;
                return Create(topic, false, text.Contains("只要链接"));
            }
            if (Fresh.IsMatch(text)) {
                string topic = Regex.Replace(text, @"^(?:请问|请告诉我|告诉我|我想了解|我想知道|你知道|你能告诉我)[，,\s]*", "");
                bool asking = topic != text || input.TrimEnd().EndsWith("？") || input.TrimEnd().EndsWith("?") ||
                    Regex.IsMatch(topic, @"什么|哪|多少|目前|最新(?:版本|进展|消息|新闻|公告|动态)(?:吗|呢|如何|怎么样)?$");
                if (asking && IsPublicQuestion(topic)) return Create(topic, false, false);
            }
            return null;
        }

        internal static WebChatRequest Create(string query, bool images, bool linksOnly)
        {
            string question = query.Trim();
            query = TopicTail.Replace(question, "").Trim().Trim('：', ':', '“', '”', '「', '」', '『', '』');
            query = Regex.Replace(query, @"^(?:关于|一张|一幅|几张)\s*", "");
            // If a whole prompt or private material got pasted, ask for a topic rather than exporting it.
            if (query.Length > 180 || Sensitive.IsMatch(query) ||
                Regex.IsMatch(query, @"^(?:它|她|他|这个|那(?:个|些)|刚才的|链接|图片|照片|资料|一下|了吗|了没|吧|吗|么|呢)?$"))
                query = "";
            return new WebChatRequest { Query = query, Question = Sensitive.IsMatch(question) ? query : question, Images = images, LinksOnly = linksOnly };
        }

        private static bool IsPublicQuestion(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Length >= 3 && text.Length <= 100 && !Sensitive.IsMatch(text) && !Declines.IsMatch(text) &&
                !Regex.IsMatch(text, @"[你我咱她他]|这个|那个|这件|那件|这道|上条|对方|昨天聊|刚才|那篇|这篇|手记|待办|天气|来信|亲密度|心情|感情|转述|假设|假装|扮演|照抄|角色|(?:帮|替).{0,3}(?:写|画)|[【】{}\[\]「」“”]");
        }

        // A free-form model may request a lookup for an unfamiliar factual question.
        // The only outbound query is this turn's short public question, never model-generated text.
        private static string PublicQuestion(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length>160 || Sensitive.IsMatch(input) || Declines.IsMatch(input)) return null;
            string question=Regex.Replace(input.Trim(),
                @"^(?:(?:知乎娘|我想问(?:你|一下)?|想请教(?:你)?|我想知道|你知不知道|你知道|请问(?:一下)?|能不能告诉我|你能告诉我|告诉我)[，,\s]*)+","");
            return IsPublicQuestion(question) && (Fact.IsMatch(question) || Visual.IsMatch(question)) ? question : null;
        }
        internal static bool CanOfferLookup(string text) { return PublicQuestion(text)!=null; }

        private static readonly Regex Visual = new Regex(@"^(.{2,50}?)(?:长什么样(?:子)?|看起来是什么样(?:子)?)[？?。]?$");

        internal static string ImageLookupInstruction(string user)
        {
            return Visual.IsMatch(PublicQuestion(user) ?? "") ?
                "\n对方在问公开事物的外观，需要示图时可单独返回 [[image_search]]，桌宠会从公开图库附上一张照片和出处。" : "";
        }

        internal static string LookupInstruction(string user)
        {
            string instruction = "\n用户在问一个可以公开核实的事实。如果没有足够把握，可以在聊天正文里仅返回 [[web_search]]，桌宠会用这条公开问题查证再回答。";
            return instruction+ImageLookupInstruction(user);
        }
        internal static WebChatRequest RequestedByModel(string reply, string user)
        {
            string question=PublicQuestion(user);
            if (reply == null || question==null) return null;
            if (reply.Trim() == "[[web_search]]") return Create(question, false, false);
            var subject = Visual.Match(question);
            return reply.Trim() == "[[image_search]]" && subject.Success ? Create(subject.Groups[1].Value,true,false) : null;
        }
    }
}
