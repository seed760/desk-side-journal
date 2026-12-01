using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class ChatReplyBubbles
    {
        internal const string Marker = "[[next]]";
        internal const int MaxParts = 10;
        private const string PartNumber = @"(?:10|[2-9两二三四五六七八九十])";
        private const string PartUnit = @"(?:条(?:消息)?|个气泡)";
        private static readonly Regex RequestsParts = new Regex(@"(?:连(?:续|着)?发|分(?:成|开)?\s*(?:" + PartNumber + @"|[几多])?\s*" + PartUnit +
            @"(?:说|发|回|聊)?|分开(?:发|回)|(?:发|回)(?:送)?\s*(?:" + PartNumber + @"|[几多])\s*(?:条(?:消息|给我)|个气泡))");
        private static readonly Regex DeclinesParts = new Regex(@"(?:不要|别|不用|无需|不想|禁止)(?:再|你)?(?:分|连)|(?:合[成并]|只(?:用|要|发|回))一条");
        private static readonly Regex Count = new Regex(@"(?<![0-9一二两三四五六七八九十])(" + PartNumber + @")\s*" + PartUnit);
        // Only a request about the ability itself warrants a canned demonstration.
        // A request containing a subject (a story, a task, another app) keeps the model's actual answer.
        private static readonly Regex DemoOnly = new Regex(@"^[\s，,。.!！?？你我能不能可否会以是否给请发回送复消息信息条句话说聊两二三四五六七八九十几多0-9分成开连续着把什么怎么试一试看下演示现在子到底那这样真的同时还来次个气泡吧呢嘛吗呀啊]+$");
        private static readonly Regex DeniesAbility = new Regex(@"(?:一次|每次|一回).{0,6}(?:只|仅).{0,5}一条|(?:不能|没法|无法|做不到|不支持|不会).{0,9}(?:连|分开|分条|多条|好几条)");
        private static readonly Regex ExactFormat = new Regex(@"原样|原封不动|逐字|逐行|照抄|照录|原格式|诗|代码|表格|逐句翻译|一字不改|JSON|Markdown", RegexOptions.IgnoreCase);
        private static readonly Regex Structured = new Regex(@"(?m)^(?:[ \t]*(?:`{3,}|~{3,}|[>#|]|[-*+]\s|\d+[.、)]\s*)| {4}|\t)|^\s*[{\[]|https?://|[`「」『』“”""]", RegexOptions.IgnoreCase);
        private static readonly Regex FenceOrMarker = new Regex(@"(?m)^ {0,3}(?:(?<fence>`{3,}|~{3,})[^\r\n]*\r?$|(?<marker>\[\[next\]\])[ \t]*)");
        private static readonly Regex BlankLine = new Regex(@"(?:\r\n|\n|\r(?!\n))(?:[^\S\r\n]*(?:\r\n|\n|\r(?!\n)))+");
        private static readonly Regex JournalPrefix = new Regex(@"\A(?:[ \t]*【手记·(?:本轮用户发送|用户发送|知乎娘回复)｜(?:北京时间 [0-9]{4}-(?:0[1-9]|1[0-2])-(?:0[1-9]|[12][0-9]|3[01]) (?:[01][0-9]|2[0-3]):[0-5][0-9]|时间未记录|发送时间待核实)】[ \t]*(?:\r\n|\n|\r|\z))+");
        private static readonly Regex DiscussesLabel = new Regex(@"【手记·|时间(?:戳|标签|标记|标注|格式)|手记.{0,6}(?:标记|标注|标签)|抄写|复述|照着念|复制.{0,8}(?:原文|行|标)|一字不差");
        private static readonly Regex InlineQuote = new Regex(@"“[^“”\r\n]*”|「[^「」\r\n]*」|『[^『』\r\n]*』|""[^""\r\n]*""");

        internal static bool Requested(string user)
        { return RequestsParts.IsMatch(user) && !DeclinesParts.IsMatch(user) && !ExactFormat.IsMatch(user) && !user.Contains(Marker); }

        private static List<string> MarkedParts(string text)
        {
            var parts = new List<string>();
            int start = 0; string fence = null;
            foreach (Match token in FenceOrMarker.Matches(text))
            {
                if (token.Groups["fence"].Success)
                {
                    string run = token.Groups["fence"].Value;
                    if (fence == null) fence = run;
                    else if (run.StartsWith(fence, StringComparison.Ordinal) && token.Value.Trim() == run) fence = null;
                }
                else if (fence == null)
                {
                    string part = text.Substring(start, token.Index - start).Trim('\r','\n');
                    if (!String.IsNullOrWhiteSpace(part)) parts.Add(part);
                    start = token.Index + token.Length;
                }
            }
            string last = text.Substring(start).Trim('\r','\n');
            if (!String.IsNullOrWhiteSpace(last)) parts.Add(last);
            return parts;
        }

        internal static string[] Parse(string reply, string user)
        {
            // Providers sometimes attach the next sentence directly to the leading marker.
            if (ExactFormat.IsMatch(user) || user.Contains(Marker)) return new[] { reply };
            var parts = reply.Contains(Marker) ? MarkedParts(reply) : new List<string> { reply };
            if (parts.Count == 0) throw new System.IO.InvalidDataException("模型只返回了分隔符，请再发一次。");
            bool single = DeclinesParts.IsMatch(user);
            if (!single) parts = parts.SelectMany(Paragraphs).ToList();
            if (reply.Contains("【手记·") && !DiscussesLabel.IsMatch(user))
                parts = parts.Select(p => JournalPrefix.Replace(p,"")).Where(p => !String.IsNullOrWhiteSpace(p)).ToList();
            if (parts.Count == 0) throw new System.IO.InvalidDataException("模型没有返回可显示的文字，请再发一次。");
            if (single) return new[] { String.Join("\n", parts) };
            bool requested = Requested(user);
            bool demo = requested && DemoOnly.IsMatch(user);
            int desired = MaxParts;
            var count = Count.Match(user);
            if (requested && count.Success) {
                string number = count.Groups[1].Value;
                if (!Int32.TryParse(number, out desired))
                    desired = number == "两" ? 2 : "一二三四五六七八九十".IndexOf(number, StringComparison.Ordinal) + 1;
            }
            if (demo && parts.Any(p => DeniesAbility.IsMatch(p))) return Demonstrate(count.Success ? desired : 2);
            if (parts.Count == 1 && requested && !Structured.IsMatch(parts[0]))
            {
                string body = parts[0];
                var boundaries = Regex.Matches(body, @"(?:\r?\n)+|[。！？!?；;]+|(?<=\.)\s+|(?<=\u2026)\s+").Cast<Match>().ToList();
                if (!boundaries.Any(m => m.Index + m.Length < body.Length))
                    boundaries = Regex.Matches(body, @"[，、]|(?<!\d),|,(?!\d)").Cast<Match>().ToList();
                parts.Clear();
                int start = 0;
                foreach (var match in boundaries)
                {
                    int end = match.Index + match.Length;
                    if (parts.Count + 1 >= desired || end == body.Length) break;
                    string part = body.Substring(start,end - start).Trim();
                    if (part.Length > 0) parts.Add(part);
                    start = end;
                }
                parts.Add(body.Substring(start).Trim());
                if (parts.Count == 1 && demo && body.Length <= 16)
                    return Demonstrate(count.Success ? desired : 2);
            }
            return LimitParts(parts, desired);
        }

        // Ordinary model replies also use an empty line to mark the next thought. Keep
        // single line breaks and formatted material intact, including on a later reread.
        private static IEnumerable<string> Paragraphs(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return new string[0];
            if (!BlankLine.IsMatch(text) || Structured.IsMatch(InlineQuote.Replace(text,"引文"))) return new[] { text };
            return BlankLine.Split(text).Where(p => !String.IsNullOrWhiteSpace(p)).Select(p => p.Trim());
        }

        private static string[] LimitParts(List<string> parts, int limit)
        {
            if (parts.Count <= limit) return parts.ToArray();
            return parts.Take(limit - 1).Concat(new[] { String.Join("\n",parts.Skip(limit - 1)) }).ToArray();
        }

        private static string[] Demonstrate(int count)
        {
            var parts = new List<string> { "嗯，看这里。", "这一条是单独发的。" };
            // The user specifically asked to see the count. Keep this demonstration
            // out of replies about an actual subject, even when that reply is short.
            for (int i = 3; i <= count; i++) parts.Add("第" + "一二三四五六七八九十"[i-1] + "条。");
            return parts.ToArray();
        }

        internal static void Store(ChatEntry entry, string[] parts)
        {
            entry.Content = String.Join("\n", parts);
            entry.BubbleBreaks = null;
            if (parts.Length == 1) return;
            entry.BubbleBreaks = new int[parts.Length - 1];
            int index = 0;
            for (int i = 0; i < entry.BubbleBreaks.Length; i++)
            {
                index += parts[i].Length;
                entry.BubbleBreaks[i] = index;
                index++;
            }
        }

        internal static string[] Read(ChatEntry entry, string originalQuestion = null)
        {
            var breaks = entry.BubbleBreaks;
            if (breaks == null || breaks.Length == 0)
            {
                if (originalQuestion != null && entry.ProfileRequestKey == null && entry.Sources == null &&
                    !ExactFormat.IsMatch(originalQuestion) && !DeclinesParts.IsMatch(originalQuestion) &&
                    !originalQuestion.Contains(Marker) && !entry.Content.Contains(Marker))
                    return LimitParts(Paragraphs(entry.Content).ToList(), MaxParts);
                return new[] { entry.Content };
            }
            if (breaks.Length >= MaxParts) return new[] { entry.Content };
            var parts = new List<string>(); int start = 0;
            foreach (int at in breaks)
            {
                if (at <= start || at >= entry.Content.Length - 1 || entry.Content[at] != '\n') return new[] { entry.Content };
                parts.Add(entry.Content.Substring(start, at - start));
                start = at + 1;
            }
            parts.Add(entry.Content.Substring(start));
            return parts.Where(p => !String.IsNullOrWhiteSpace(p)).ToArray();
        }
    }
}
