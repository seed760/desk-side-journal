using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace ZhihuPet
{
    public sealed partial class ChatSource
    {
        public string Kind { get; set; }
        public string ThumbnailUrl { get; set; }
        public string ImageCredit { get; set; }
        public string Excerpt { get; set; }

        internal bool HasUsableLink
        {
            get {
                if (Kind == "browser") return PublicWebsiteSession.AllowedAddress(Url);
                if (Kind == "web") return IsPublicWebUrl(Url);
                if (Kind == "local-html") return IsLocalHtmlAddress(Url);
                return String.IsNullOrEmpty(Kind) && ZhihuOfficialClient.IsChatSourceUrl(Url);
            }
        }

        // A local source is a copyable address only. Never resolve, read or launch the user's file.
        internal static bool IsLocalHtmlAddress(string value)
        {
            if (String.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
                !Regex.IsMatch(value, @"^file:///[a-z]:/", RegexOptions.IgnoreCase) ||
                value.Any(c => Char.IsWhiteSpace(c) || Char.IsControl(c) || c == '\\')) return false;
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || !uri.IsFile || uri.IsUnc || uri.Host.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
            string path = Uri.UnescapeDataString(value.Substring("file:///C:/".Length));
            return !path.Any(c => Char.IsControl(c) || "\\:?#%\"<>|*".Contains(c)) &&
                !path.Split('/').Any(s => s.Length == 0 || s == "." || s == "..") &&
                (path.EndsWith(".html",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm",StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsPublicWebUrl(string value)
        {
            if (String.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
                !value.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ||
                value.Any(c => Char.IsWhiteSpace(c) || Char.IsControl(c) || c == '\\')) return false;
            Uri uri;
            if (!Uri.TryCreate(value,UriKind.Absolute,out uri) || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback) return false;
            var host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
            if (!host.Contains('.')) return false;
            string suffix = host.Substring(host.LastIndexOf('.')+1);
            return !new[] {"localhost","local","internal","lan","localdomain","home","arpa","invalid","test","onion"}.Contains(suffix);
        }

        internal static bool IsThumbnail(string value)
        {
            if (!IsPublicWebUrl(value)) return false;
            var uri = new Uri(value);
            if (uri.Host == "api.openverse.org")
                return uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
                    Regex.IsMatch(uri.AbsolutePath, @"\A/v1/images/[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}/thumb/\z");
            return (uri.Host == "upload.wikimedia.org" || uri.Host == "thumb.wikimedia.org") &&
                uri.AbsolutePath.StartsWith("/wikipedia/commons/",StringComparison.Ordinal);
        }
    }

    internal static class AssistantMedia
    {
        private static readonly Regex PortraitRequest = new Regex(
            @"\A(?:知乎娘[，, ]*)?(?:(?:你)?(?:可以|能不能|能|可不可以)|我想|请|麻烦|给我|让我|帮我|\s)*" +
            @"(?:发给我|发我|发|给我|分享|看看|看一下|看一看|看)(?:一?[张幅个]|一下|张|点|给我|\s)*" +
            @"(?<subject>你(?:自己)?(?:和(?:刘)?看山)?|知乎娘(?:和(?:刘)?看山)?|(?:刘)?看山(?:和你)?|)" +
            @"(?:的)?(?:一?[张幅])?(?<photo>自拍(?:照)?|合照|头像|照片|图(?:片)?|立绘)(?:给我|看看|吧|吗|呗|呀|啦|好不好|\s)*[。？！?!~～]*\z");

        internal static ChatEntry LocalPhoto(string userText)
        {
            string text = (userText ?? "").Trim();
            if (text.Length > 90) return null;
            var match = PortraitRequest.Match(text);
            if (!match.Success) return null;
            bool dog = match.Groups["subject"].Value.Contains("看山");
            bool selfie = match.Groups["photo"].Value.StartsWith("自拍",StringComparison.Ordinal);
            if (match.Groups["subject"].Length == 0 && !selfie) return null;
            bool head = !dog && match.Groups["photo"].Value == "头像";
            return new ChatEntry { Role = "assistant", Artwork = head ? "portrait" : "figure",
                Content = head ? "这张是我的头像。" : "这张是我和看山的合照。" };
        }

        private const int MaxBytes = 4 * 1024 * 1024;
        private static readonly HttpClient Photos = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
        });

        internal static Task<ChatImageAttachment> FetchPictureAsync(List<ChatSource> sources, CancellationToken token)
        { return FetchPictureAsync(sources, token, Photos); }

        internal static async Task<ChatImageAttachment> FetchPictureAsync(List<ChatSource> sources, CancellationToken token, HttpClient http)
        {
            token.ThrowIfCancellationRequested();
            var source = ChatSource.Displayed(sources).FirstOrDefault(s => s.Kind == "web" && ChatSource.IsThumbnail(s.ThumbnailUrl));
            if (source == null) return null;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Get, source.ThumbnailUrl)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
                request.Headers.UserAgent.ParseAdd("ZhihuDeskPet/" + ReleaseInfo.Version);
                try {
                    using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false)) {
                        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes) return null;
                        var type = response.Content.Headers.ContentType;
                        if (type == null || !(type.MediaType == "image/png" || type.MediaType == "image/jpeg")) return null;
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (deadline.Token.Register(stream.Dispose))
                        using (var bytes = new MemoryStream()) {
                            byte[] block = new byte[16384];
                            int n;
                            while ((n = await stream.ReadAsync(block, 0, block.Length, deadline.Token).ConfigureAwait(false)) > 0) {
                                if (bytes.Length + n > MaxBytes) return null;
                                bytes.Write(block, 0, n);
                            }
                            deadline.Token.ThrowIfCancellationRequested();
                            bytes.Position = 0;
                            return ChatImageAttachment.Load(bytes,source.Title,8000000);
                        }
                    }
                }
                catch (Exception ex) {
                    token.ThrowIfCancellationRequested();
                    if (!(ex is OperationCanceledException || ex is HttpRequestException || ex is IOException ||
                        ex is InvalidDataException || ex is FileFormatException || ex is NotSupportedException ||
                        ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)) throw;
                    return null;
                }
            }
        }
    }
}
