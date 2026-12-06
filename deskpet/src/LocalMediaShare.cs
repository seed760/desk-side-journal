using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ZhihuPet
{
    // Sharing back a user's attachment is a local operation, even when an image is attached.
    internal sealed class LocalMediaShare
    {
        internal bool Link, Picture, UserPicture, AnyPicture;
        internal List<ChatSource> Sources = new List<ChatSource>();
        private static readonly Regex Address = new Regex(
            @"(?<![\w:/@%])(?:[a-z][a-z0-9+.\-]{1,20}://|javascript:|data:|shell:|mailto:|www\.)[^\s<>「」“”，。！？；、（）]+",RegexOptions.IgnoreCase);
        private const string Photo = @"(?:图片|照片|相片|图)";
        private const string Send = @"(?:发|传|贴|转)(?:送)?(?:回来|过来|给我|我|一下|一遍|一次|一份|回来看看)";
        private static readonly Regex LinkWord = new Regex(@"链接|网址|地址|URL",RegexOptions.IgnoreCase);
        private static readonly Regex Resend = new Regex(Send + @"|(?:重发|再发|发回|回发)|(?:发|传|给)(?:一?张|[这那]张)");
        private static readonly Regex UserPhoto = new Regex(
            @"(?:我(?:之前|刚才|刚刚|刚|上次)?(?:给你(?:发|传)?|(?:发|传)(?:过|来)?(?:给你)?|上传)(?:过|来)?的(?:[那这]张)?|[这那上]一?张我给你的|原)" + Photo);
        private static readonly Regex AnyPhoto = new Regex(
            @"(?:随便|任意|随手)(?:给我|帮我)?(?:发|传|来|挑|选|找)?(?:给我)?(?:一?张)?(?:你有的)?" + Photo +
            @"|^(?:你|请|可以|能不能|给我|帮我|麻烦你|再|\s)*(?:发|来|给)(?:给我)?(?:一张|张)(?:你有的)?" + Photo + @"(?:给我|看看|吧|吗|呗|呀|啦|\s|[。！？，?!])*$");
        private static readonly Regex Refusal = new Regex(@"(?:别|不要|不用|不许|无需|不需要)(?:再|给我|向我|帮我|把[这那]个)?(?:发|传|转|给|贴)|(?:不要|别)把");

        internal static LocalMediaShare Parse(string text, bool attached)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 4000) return null;
            var request = new LocalMediaShare();
            bool hasAddress = false;
            string words = Address.Replace(text, m => {
                hasAddress = true;
                string url = m.Value.TrimEnd('.',',','!',';',')',']','"','\'');
                bool local = ChatSource.IsLocalHtmlAddress(url);
                if (!local) {
                    var link = ChatMessageLink.Read(m.Value).FirstOrDefault(l => l.Start == 0);
                    if (link == null) return " ";
                    url = link.Url;
                }
                if (request.Sources.Any(s=>s.Url==url) || request.Sources.Count==3) return " ";
                var uri = new Uri(url);
                request.Sources.Add(new ChatSource { Kind=local ? "local-html" : "web", Url=url,
                    Title=local ? Uri.UnescapeDataString(uri.Segments.Last()) : uri.DnsSafeHost });
                return " ";
            }).Trim();
            if (hasAddress && !attached && Regex.IsMatch(words,@"网页上|页面[里上的]|链接[里中]|第二页|下一页|正文|配图|点开|翻页|打开.{0,10}(网页|链接|网址)|搜|查找|查一下|挑|提取|找.{0,20}(?:图片|照片|链接)")) return null;
            if (!Resend.IsMatch(words) || Refusal.IsMatch(words) ||
                Regex.IsMatch(words, @"[「」“”]|(?:他说|她说|引用|转述|示例|这句话)|发给(?:别人|他|她|朋友|同事)|(?:发|传)(?:了|一张|张)(?:图片|照片)(?:发)?给你")) return null;
            request.Link = hasAddress && LinkWord.IsMatch(words);
            request.AnyPicture = AnyPhoto.IsMatch(words);
            var clauses = Regex.Split(words, @"[，,。；;？！?!\n]+");
            request.UserPicture = clauses.Any(s=>UserPhoto.IsMatch(s) && Resend.IsMatch(s));
            request.Picture = request.UserPicture || request.AnyPicture || attached && clauses.Any(s=>Resend.IsMatch(s) && Regex.IsMatch(s,
                @"(?:把|将|附上的|上传的|这张|这幅|这个)" + Photo + @"|(?:发回|重发|再发)(?:这张)?" + Photo));
            return request.Link || request.Picture ? request : null;
        }
    }

    public sealed partial class CompanionService
    {
        private ChatEntry StoreLocalMediaShare(LocalMediaShare share, CompanionState atStart, ChatEntry question,
            ChatImageAttachment image, int accountRevision, CancellationToken token)
        {
            var reply = new ChatEntry {Role="assistant", ExcludeFromContext=true};
            Access(state => {
                token.ThrowIfCancellationRequested();
                if (state.ConversationRevision != atStart.ConversationRevision || state.PersonaId != atStart.PersonaId)
                    throw new OperationCanceledException("会话已发生变化，请再试一次。");
                var owner = state.Character(atStart.PersonaId);
                var parts = new List<string>();
                if (share.Picture) {
                    if (image == null && share.UserPicture) {
                        for (int i=owner.Turns.Count-2; i>=0; i-=2) {
                            var prior = owner.Turns[i];
                            var response = owner.Turns[i+1];
                            if (prior.Role!="user" || (prior.PictureId==null && !CanRelinkPicture(prior)) ||
                                !CanUseProfileEntry(response,Zhihu.ReadingScope) || HiddenReadingEvidence(owner,response)) continue;
                            if (ChatPicturePath(prior.PictureId)!=null) {
                                reply.PictureId = prior.PictureId;
                                reply.ReadingScope=response.ReadingScope; reply.ProfilePermissions=response.ProfilePermissions;
                                reply.ProfileWebOwner=response.ProfileWebOwner; reply.MemoryIds=response.MemoryIds;
                            }
                            break;
                        }
                    }
                    if (image != null || reply.PictureId != null) parts.Add("你发给我的那张图在这里。");
                    else if (share.AnyPicture) {
                        reply.Artwork="figure";
                        parts.Add(share.UserPicture ? "这份手记里没找到你发来的原图。我先发一张和看山的合照。" : "给你一张我和看山的合照。");
                    } else parts.Add("这份手记里没找到可以发回的原图。");
                }
                if (share.Link) {
                    if (share.Sources.Count != 0) {
                        reply.Sources = share.Sources;
                        parts.Add(share.Sources.Any(s=>s.Kind=="local-html") ? "本地网页的地址在下面，可以复制。" : "你贴的链接在下面。");
                    } else parts.Add("这个地址没法作为网页链接发回。");
                }
                if (reply.ReadingScope!=null || reply.ProfilePermissions!=null) CheckZhihuAccount(accountRevision,token);
                question.ExcludeFromContext=true; question.LearningReviewed=true;
                reply.Content=String.Join("", parts);
                AppendTurns(owner,question,reply);
                state.ConversationRevision++;
                return question;
            },true,cleanPictures:true,newPicture:image,sharePictureWith:image!=null && share.Picture ? reply : null);
            return reply;
        }
    }
}
