using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private sealed partial class ChatToolConversation
        {
            private static bool CanRecallAddress(string url)
            {
                if (!PublicWebsiteAddress.Allowed(url)) return false;
                var uri = new Uri(url);
                // One-time sign-in and signed download links do not belong in a later conversation.
                return !Regex.IsMatch(Uri.UnescapeDataString(uri.Query + "&" + uri.Fragment),
                    @"(?:^|[?&#])(?:access_token|refresh_token|id_token|token|code|password|api_key|signature|x-amz-signature)=",
                    RegexOptions.IgnoreCase);
            }

            private IEnumerable<KeyValuePair<ChatSource,ChatEntry>> PublicHistory()
            {
                for (int i = owner.Turns.Count - 2; i >= 0; i -= 2) {
                    var user = owner.Turns[i];
                    var answer = owner.Turns[i+1];
                    if (user.ExcludeFromContext || user.ForwardedQuote || user.DiscussionExcerpt != null) continue;
                    if (!answer.ExcludeFromContext && service.CanUseProfileEntry(answer, service.Zhihu.ReadingScope) &&
                        !service.HiddenReadingEvidence(owner,answer)) {
                        var actual = answer.BrowserVisits ?? answer.Sources;
                        if (actual != null)
                            foreach (var row in actual.AsEnumerable().Reverse())
                                if (row != null && row.Kind == "browser" && CanRecallAddress(row.Url))
                                    yield return new KeyValuePair<ChatSource,ChatEntry>(row,answer);
                    }
                    // A link explicitly pasted by the user is available even if the reply also drew on their account.
                    foreach (var url in IncomingLinkReceipt.SharedAddresses(user.Content)) {
                        if (!CanRecallAddress(url)) continue;
                        var uri = new Uri(url);
                        yield return new KeyValuePair<ChatSource,ChatEntry>(new ChatSource {Kind="user_link", Title=uri.DnsSafeHost, Url=uri.AbsoluteUri},null);
                    }
                }
            }

            private ChatEntry BrowserHistory(string query,int part)
            {
                var words = (query ?? "").Trim();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var rows = new List<object>();
                var dependencies = new HashSet<ChatEntry>();
                int matches = 0;
                const int pageSize = 12;
                foreach (var record in PublicHistory()) {
                    var row = record.Key;
                    var uri = new Uri(row.Url);
                    string host = uri.IdnHost;
                    if (uri.HostNameType == UriHostNameType.Dns) {
                        try { host = new IdnMapping().GetUnicode(host); } catch (ArgumentException) {}
                    }
                    if ((row.Title + " " + host + " " + row.Url).IndexOf(words,StringComparison.OrdinalIgnoreCase) < 0 ||
                        !seen.Add(uri.AbsoluteUri)) continue;
                    if (matches / pageSize == part-1) {
                        rows.Add(new { title=row.Title, host=host, url=row.Url, origin=row.Kind == "user_link" ? "用户贴过" : "浏览器打开过" });
                        if (record.Value!=null) dependencies.Add(record.Value);
                    }
                    matches++;
                }
                var receipt = Note(matches == 0 ? "在这个人设的聊天记录中没有找到相符的网址。可以只填站名的一部分，或留空查看。" : "从本地聊天记录找回的网址，可以用 open 访问。");
                foreach (var source in dependencies) {
                    receipt.ReadingScope = source.ReadingScope ?? receipt.ReadingScope;
                    receipt.ProfileWebOwner = source.ProfileWebOwner ?? receipt.ProfileWebOwner;
                    if (source.ProfilePermissions != null)
                        receipt.ProfilePermissions = (receipt.ProfilePermissions ?? new string[0]).Union(source.ProfilePermissions).ToArray();
                    if (source.MemoryIds != null)
                        receipt.MemoryIds = (receipt.MemoryIds ?? new List<string>()).Union(source.MemoryIds).ToList();
                }
                publicObservations[receipt] = new {history=rows, more=(long)part*pageSize < matches};
                return receipt;
            }
        }
    }
}
