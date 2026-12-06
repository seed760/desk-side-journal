using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    // Positions refer to the saved message. Rendering a link never adds a verified source to it.
    internal sealed class ChatMessageLink
    {
        internal int Start, Length;
        internal string Label, Url;

        private static readonly Regex Prefix = new Regex(
            @"(?:\[(?<label>[^\[\]\r\n]{1,200})\]\([ \t]*|(?<![a-z0-9_:/@%]))(?<angle><)?(?<url>https?://|www\.)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex MarkdownEnd = new Regex(@"\G(?:[ \t]+(?:""[^""\r\n]*""|'[^'\r\n]*'))?[ \t]*\)");

        internal static IEnumerable<ChatMessageLink> Read(string text)
        {
            if (String.IsNullOrEmpty(text)) yield break;
            for (Match hit = Prefix.Match(text); hit.Success; )
            {
                int start = hit.Groups["url"].Index;
                bool markdown = hit.Groups["label"].Success, angle = hit.Groups["angle"].Success;
                int end = start, depth = 0, brackets = 0;
                for (; end < text.Length; end++) {
                    char ch = text[end];
                    if (Char.IsWhiteSpace(ch) || Char.IsControl(ch) || "<>\"`".IndexOf(ch) >= 0) break;
                    if (!markdown && !angle && "，。！？；、：‘’“”「」『』【】（）《》…".IndexOf(ch) >= 0) break;
                    if (ch == '(') depth++;
                    if (ch == ')' && depth-- == 0) break;
                    if (ch == '[') brackets++;
                    if (ch == ']' && brackets-- == 0) break;
                }
                int next = end;
                if (angle) {
                    if (next == text.Length || text[next] != '>') { hit = Prefix.Match(text,end); continue; }
                    next++;
                }
                if (markdown) {
                    var closing = MarkdownEnd.Match(text, next);
                    if (!closing.Success) { hit = Prefix.Match(text,end); continue; }
                    next += closing.Length;
                }
                if (!angle && !markdown) {
                    while (end > start && ".,;!?'".IndexOf(text[end - 1]) >= 0) end--;
                    next = end;
                }
                string original = text.Substring(start, end - start);
                string url = original.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + original : original;
                if (PublicWebsiteAddress.Allowed(url)) {
                    url = ZhihuOutboundLink.Destination(url);
                    if (url != null)
                        yield return new ChatMessageLink { Start = hit.Index, Length = next - hit.Index, Url = url,
                            Label = markdown ? hit.Groups["label"].Value : original };
                }
                hit = Prefix.Match(text, Math.Max(next, hit.Index + hit.Length));
            }
        }
    }
}
