using System;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class IncomingLinkReceipt
    {
        // Match the user's question after masking pasted addresses. Checking receipt never opens a URL.
        private static readonly Regex Address = new Regex(
            @"(?:https?://|www\.|(?:www\.|zhuanlan\.)?zhihu\.com/)[^\s<>「」“”，。！？；、（）]+",
            RegexOptions.IgnoreCase);
        private const string Link = @"(?:这(?:个|条|篇|次的)?|那(?:个|条)?|一个|一条|原帖的?|知乎(?:原帖)?的?)?(?:链接|网址|URL)";
        private const string Sender = @"(?:我(?:就|现在|这次)?(?:直接)?(?:给你(?:发|贴)?|发给你|贴给你|把" + Link + @"(?:发给你|给你|贴给你))|我(?:发|贴)(?:的|了)|直接给你)";
        private const string Visible = @"(?:你那边|你)?(?:现在)?(?:能不能|能否|有没有|是否|能|可以|可不可以)?(?:看(?:得?到|得?见)|收(?:得?到|到了?)|读(?:得?到|到了?)|打开)";
        private const string Ending = @"(?:了|到)?(?:没有|吗|么|嘛|吧|没)?$";
        private static readonly Regex AddressQuestion = new Regex("^" + Visible + Ending);
        private static readonly Regex OwnSetupExplanation = new Regex(
            @"^(?:不是你的问题)?(?:是)?我(?:的|这边的)?(?:通道|接口|程序|设置)(?:没(?:有)?(?:写|配|接|弄)好|出(?:了)?(?:点)?问题)(?=(?:这次|这回|现在)我)");
        private static readonly Regex ReceiptQuestion = new Regex(
            @"^(?:这次|这回|现在)?(?:那|我问下)?(?:"
            + @"(?:" + Sender + @")?" + Link + @"(?:了|啦|哦)?(?:你|现在)?" + Visible
            + @"|" + Sender + @"(?:了|啦|哦)?" + Visible
            + @"|(?:你|你那边)?(?:能不能|能否|有没有|是否|能|可以|可不可以)?(?:看到|看见|收到|打开)(?:了)?(?:我(?:这次)?(?:发|贴)(?:给你)?的|这(?:个|条))" + Link
            + @")" + Ending, RegexOptions.IgnoreCase);

        internal static bool HasAddress(string text) { return !String.IsNullOrEmpty(text) && Address.IsMatch(text); }

        internal static System.Collections.Generic.IEnumerable<string> SharedAddresses(string text)
        {
            foreach (Match match in Address.Matches(text ?? "")) {
                string value = match.Value;
                if (!value.Contains("://")) value = "https://" + value;
                foreach (var link in ChatMessageLink.Read(value))
                    if (link.Start == 0) yield return link.Url;
            }
        }

        internal static ChatEntry Answer(string text, bool canBrowse = false)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 4000) return null;
            int received = 0;
            string question = Address.Replace(text, m => {
                string value = m.Value.TrimEnd('.', ',', ';', '!', '?', ')', ']', '"', '\'');
                Uri uri;
                if (!value.Contains("://")) value = "https://" + value;
                if (Uri.TryCreate(value,UriKind.Absolute,out uri) && uri.Host.Length != 0 &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)) received++;
                return " ";
            });
            question = Regex.Replace(question, @"[\s,，.。?!？！:：；;、]+", "");
            question = OwnSetupExplanation.Replace(question, "");
            if (!ReceiptQuestion.IsMatch(question) && !(received > 0 && AddressQuestion.IsMatch(question))) return null;
            if (canBrowse && received > 0 && (question.Contains("打开") || question.Contains("读") ||
                (AddressQuestion.IsMatch(question) && question.Contains("看")))) return null;
            return new ChatEntry { Role = "assistant", Content = received > 0
                ? "看到你贴的网址了。页面正文我还没读到。"
                : "这条消息里还没看到网址。把链接粘贴过来，或者在知乎页面点「和知乎娘聊聊这篇帖子」把帖子带过来就好。" };
        }
    }
}
