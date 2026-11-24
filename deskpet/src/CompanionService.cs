using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    public class ApiProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public bool HasKey { get; set; }
    }

    public class PersonaProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Prompt { get; set; }
    }

    public sealed class ChatEntry
    {
        public string Role { get; set; }
        public string Content { get; set; }
    }

    internal sealed class StoredApi
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public string ProtectedKey { get; set; }

        public ApiProfile Snapshot()
        {
            return new ApiProfile { Id = Id, Name = Name, BaseUrl = BaseUrl,
                Model = Model, HasKey = !String.IsNullOrEmpty(ProtectedKey) };
        }
    }

    internal sealed class StoredPersona : PersonaProfile
    {
        public List<ChatEntry> Turns { get; set; }

        public PersonaProfile Snapshot()
        {
            return new PersonaProfile { Id = Id, Name = Name, Prompt = Prompt };
        }
    }

    internal sealed class CompanionState
    {
        public int Version { get; set; }
        public string ApiId { get; set; }
        public string PersonaId { get; set; }
        public long ConversationRevision { get; set; }
        public List<StoredApi> Apis { get; set; }
        public List<StoredPersona> Characters { get; set; }

        public StoredApi Api(string id)
        {
            StoredApi api = Apis.Find(item => item.Id == id);
            if (api == null) throw new ArgumentException("找不到这份接口配置，请重新选择。");
            return api;
        }

        public StoredPersona Character(string id)
        {
            StoredPersona persona = Characters.Find(item => item.Id == id);
            if (persona == null) throw new ArgumentException("找不到这份人设，请重新选择。");
            return persona;
        }
    }

    public sealed class CompanionService
    {
        private const int MaxLocalMessages = 160;
        private const int MaxLocalCharacters = 100000;
        internal const int MaxContextRounds = 12;
        internal const int MaxContextCharacters = 12000;
        private const string CapabilityNote = "\n\n【应用提供的上下文】这是桌宠的文字聊天窗口。用户可以在应用里使用待办、专注计时和三子棋。本次只提供以下聊天记录，未提供桌面或棋局状态、外部社区检索结果或收藏夹内容。仅在有依据时提及过往对话，不声称已经查看或操作未提供的内容。";
        private static readonly HttpClient Client = CreateClient();
        private readonly SemaphoreSlim sendGate = new SemaphoreSlim(1, 1);
        private readonly string statePath;
        private readonly string mutexName;
        private readonly string defaultPersona;

        public string DataDirectory { get; private set; }

        public CompanionService(string defaultPersonaMarkdown, string dataDirectory = null)
        {
            defaultPersona = Required(defaultPersonaMarkdown, "默认人设", 16000);
            DataDirectory = Path.GetFullPath(dataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZhihuDeskPet"));
            Directory.CreateDirectory(DataDirectory);
            statePath = Path.Combine(DataDirectory, "companion.json");
            using (SHA256 sha = SHA256.Create())
                mutexName = "Local\\ZhihuDeskPet.Config." + BitConverter.ToString(
                    sha.ComputeHash(Encoding.UTF8.GetBytes(statePath.ToUpperInvariant()))).Replace("-", "");
            Access(state => state.Version);
        }

        public List<ApiProfile> Profiles { get { return Access(s => s.Apis.Select(a => a.Snapshot()).ToList()); } }
        public List<PersonaProfile> Personas { get { return Access(s => s.Characters.Select(p => p.Snapshot()).ToList()); } }
        public ApiProfile ActiveProfile { get { return Access(s => s.Api(s.ApiId).Snapshot()); } }
        public PersonaProfile ActivePersona { get { return Access(s => s.Character(s.PersonaId).Snapshot()); } }
        public List<ChatEntry> History { get { return Access(s => s.Character(s.PersonaId).Turns); } }

        public string SaveProfile(string id, string name, string baseUrl, string model, string apiKey)
        {
            name = Required(name, "接口名称", 64);
            model = Required(model, "模型名", 160);
            Uri endpoint = ParseEndpoint(baseUrl);
            return Access(s => {
                StoredApi api;
                if (id == null)
                {
                    if (s.Apis.Count >= 24) throw new InvalidOperationException("最多可保存 24 份接口配置。");
                    api = new StoredApi { Id = Guid.NewGuid().ToString("N") };
                    s.Apis.Add(api);
                }
                else
                {
                    api = s.Api(id);
                    if (apiKey == null && !String.IsNullOrEmpty(api.ProtectedKey)
                        && Uri.Compare(endpoint, ParseEndpoint(api.BaseUrl), UriComponents.SchemeAndServer,
                            UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) != 0)
                        throw new ArgumentException("服务地址已更换，请重新填写新服务的密钥，或明确清除原密钥。");
                }
                if (apiKey != null) api.ProtectedKey = ProtectKey(apiKey);
                api.Name = name;
                api.Model = model;
                api.BaseUrl = endpoint.AbsoluteUri.TrimEnd('/');
                if (api.Id == s.ApiId) s.ConversationRevision++;
                return api.Id;
            }, true);
        }

        public string SavePersona(string id, string name, string prompt)
        {
            name = Required(name, "人设名称", 64);
            prompt = Required(prompt, "人设内容", 16000);
            return Access(s => {
                StoredPersona persona;
                if (id == null)
                {
                    if (s.Characters.Count >= 24) throw new InvalidOperationException("最多可保存 24 份人设。");
                    persona = new StoredPersona { Id = Guid.NewGuid().ToString("N"), Turns = new List<ChatEntry>() };
                    s.Characters.Add(persona);
                }
                else persona = s.Character(id);
                persona.Name = name;
                persona.Prompt = prompt;
                if (persona.Id == s.PersonaId) s.ConversationRevision++;
                return persona.Id;
            }, true);
        }

        public void SelectProfile(string id)
        {
            Access(s => {
                if (s.ApiId != id) s.ConversationRevision++;
                s.ApiId = s.Api(id).Id;
                return true;
            }, true);
        }

        public void SelectPersona(string id)
        {
            Access(s => {
                if (s.PersonaId != id) s.ConversationRevision++;
                s.PersonaId = s.Character(id).Id;
                return true;
            }, true);
        }

        public void DeleteProfile(string id)
        {
            Access(s => {
                if (s.Apis.Count < 2) throw new InvalidOperationException("请至少保留一份接口配置。");
                s.Apis.Remove(s.Api(id));
                if (s.ApiId == id) { s.ApiId = s.Apis[0].Id; s.ConversationRevision++; }
                return true;
            }, true);
        }

        public void DeletePersona(string id)
        {
            Access(s => {
                if (s.Characters.Count < 2) throw new InvalidOperationException("请至少保留一份人设。");
                s.Characters.Remove(s.Character(id));
                if (s.PersonaId == id) { s.PersonaId = s.Characters[0].Id; s.ConversationRevision++; }
                return true;
            }, true);
        }

        public void ClearHistory()
        {
            Access(s => {
                s.Character(s.PersonaId).Turns.Clear();
                s.ConversationRevision++;
                return true;
            }, true);
        }

        public async Task<string> SendAsync(string message, CancellationToken cancellation)
        {
            string userText = Required(message, "消息", 4000);
            if (!await sendGate.WaitAsync(0, cancellation).ConfigureAwait(false))
                throw new InvalidOperationException("上一条消息还在等回复。");
            try
            {
                CompanionState atStart = Access(s => s);
                StoredApi api = atStart.Api(atStart.ApiId);
                StoredPersona persona = atStart.Character(atStart.PersonaId);
                Uri endpoint = CompletionEndpoint(api.BaseUrl);
                string key = UnprotectKey(api.ProtectedKey);
                if (!IsLocal(endpoint) && String.IsNullOrEmpty(key))
                    throw new InvalidOperationException("请先在设置中填写当前接口的 API Key。使用知乎直答时请填写 Access Secret。");
                string answer = await RequestReply(endpoint, api.Model, key,
                    Context(persona, userText), cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                Access(s => {
                    cancellation.ThrowIfCancellationRequested();
                    if (s.ConversationRevision != atStart.ConversationRevision)
                        throw new OperationCanceledException("会话已发生变化，这条回复已取消。");
                    List<ChatEntry> history = s.Character(atStart.PersonaId).Turns;
                    history.Add(new ChatEntry { Role = "user", Content = userText });
                    history.Add(new ChatEntry { Role = "assistant", Content = answer });
                    int count = history.Sum(entry => entry.Content.Length);
                    while (history.Count > MaxLocalMessages || count > MaxLocalCharacters)
                    {
                        count -= history[0].Content.Length + history[1].Content.Length;
                        history.RemoveRange(0, 2);
                    }
                    s.ConversationRevision++;
                    return true;
                }, true);
                return answer;
            }
            finally { sendGate.Release(); }
        }

        private static List<Dictionary<string, string>> Context(StoredPersona persona, string input)
        {
            var messages = new List<Dictionary<string, string>>();
            messages.Add(Message("system", persona.Prompt + CapabilityNote));
            List<ChatEntry> history = persona.Turns;
            var pairs = new Stack<KeyValuePair<string,string>>();
            int remaining = MaxContextCharacters;
            for (int i = history.Count - 2; i >= 0 && pairs.Count < MaxContextRounds; i -= 2)
            {
                string question = history[i].Content;
                string reply = history[i + 1].Content;
                if (question.Length + reply.Length > remaining)
                {
                    if (pairs.Count != 0) break;
                    if (question.Length >= remaining)
                    {
                        question = Clip(question, Math.Max(2, remaining / 2));
                        reply = Clip(reply, Math.Max(2, remaining - question.Length));
                    }
                    else reply = Clip(reply, remaining - question.Length);
                }
                pairs.Push(new KeyValuePair<string,string>(question, reply));
                remaining -= question.Length + reply.Length;
            }
            foreach (var pair in pairs)
            {
                messages.Add(Message("user", pair.Key));
                messages.Add(Message("assistant", pair.Value));
            }
            messages.Add(Message("user", input));
            return messages;
        }

        private static Dictionary<string,string> Message(string role, string content)
        {
            return new Dictionary<string,string> { { "role", role }, { "content", content } };
        }

        private static string Clip(string text, int max)
        {
            if (max <= 0) return String.Empty;
            if (text.Length <= max) return text;
            if (max == 1) return "…";
            int length = max - 1;
            if (length > 0 && Char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length) + "…";
        }

        private static HttpClient CreateClient()
        {
            // Windows Framework apps built with the inbox compiler may otherwise negotiate TLS 1.0.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 2 * 1024 * 1024
            };
        }

        private static async Task<string> RequestReply(Uri endpoint, string model, string key,
            List<Dictionary<string,string>> messages, CancellationToken cancellation)
        {
            string json = Serializer().Serialize(new { model = model, messages = messages, stream = false });
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                if (!String.IsNullOrEmpty(key)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                if (endpoint.Host.Equals("developer.zhihu.com", StringComparison.OrdinalIgnoreCase))
                    request.Headers.Add("X-Request-Timestamp", ((long)(DateTime.UtcNow -
                        new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds).ToString(CultureInfo.InvariantCulture));
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    using (HttpResponseMessage response = await Client.SendAsync(request, cancellation).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode) throw StatusError((int)response.StatusCode);
                        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return ReadAnswer(text);
                    }
                }
                catch (TaskCanceledException)
                {
                    cancellation.ThrowIfCancellationRequested();
                    throw new TimeoutException("模型在 90 秒内没有返回，请稍后重试。");
                }
                catch (HttpRequestException)
                {
                    throw new InvalidOperationException("未能连接模型服务或响应过大，请检查网络和接口地址。");
                }
            }
        }

        private sealed class Reply
        {
            public Choice[] choices { get; set; }
        }
        private sealed class Choice
        {
            public ReplyMessage message { get; set; }
        }
        private sealed class ReplyMessage
        {
            public string content { get; set; }
        }

        private static string ReadAnswer(string text)
        {
            Reply parsed;
            try { parsed = Serializer().Deserialize<Reply>(text); }
            catch (ArgumentException) { parsed = null; }
            catch (InvalidOperationException) { parsed = null; }
            string answer = parsed == null || parsed.choices == null || parsed.choices.Length == 0 ||
                parsed.choices[0] == null || parsed.choices[0].message == null ? null : parsed.choices[0].message.content;
            if (String.IsNullOrWhiteSpace(answer))
                throw new InvalidDataException("服务没有返回有效的聊天文本，请确认接口兼容 Chat Completions。");
            if (answer.Length > 64000) throw new InvalidDataException("回复过长，请把问题拆小后重试。");
            return answer.Trim();
        }

        private static Exception StatusError(int status)
        {
            string advice;
            switch (status)
            {
                case 401: case 403: advice = "请检查密钥、接口权限和系统时间。"; break;
                case 400: case 404: advice = "请检查接口地址与模型名称。"; break;
                case 429: advice = "请求频率或额度已达上限，请稍后重试或切换接口。"; break;
                default: advice = "请稍后重试，或到设置中检查接口。"; break;
            }
            return new InvalidOperationException("模型服务返回 HTTP " + status.ToString(CultureInfo.InvariantCulture) + "。" + advice);
        }

        private static Uri ParseEndpoint(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(Required(address, "接口地址", 2048), UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && IsLocal(uri)))
                || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new ArgumentException("接口地址请填写 HTTPS 的 API 基址，或本机 HTTP 地址。请勿包含账号、查询参数或片段。");
            return uri;
        }

        private static bool IsLocal(Uri endpoint)
        {
            if (String.Equals(endpoint.Host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress address;
            return IPAddress.TryParse(endpoint.DnsSafeHost, out address) && IPAddress.IsLoopback(address);
        }

        private static Uri CompletionEndpoint(string address)
        {
            Uri uri = ParseEndpoint(address);
            string url = uri.AbsoluteUri.TrimEnd('/');
            return new Uri(url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ?
                url : url + "/chat/completions");
        }

        private static string Required(string value, string label, int maximum)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException(label + "不能为空。");
            value = value.Trim();
            if (value.Length > maximum) throw new ArgumentException(label + "最多 " + maximum + " 个字符。");
            return value;
        }

        private static string ProtectKey(string key)
        {
            key = key.Trim();
            if (key.Length == 0) return null;
            if (key.Length > 8192 || key.Any(c => c < 33 || c > 126))
                throw new ArgumentException("密钥格式无效，请检查是否包含空格、换行或非英文字符。");
            byte[] plain = Encoding.UTF8.GetBytes(key);
            try { return Convert.ToBase64String(ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        private static string UnprotectKey(string encrypted)
        {
            if (String.IsNullOrEmpty(encrypted)) return null;
            try
            {
                byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
                try { return Encoding.UTF8.GetString(plain); }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            catch (FormatException) { throw new InvalidDataException("保存的密钥格式异常，请到设置中重新填写。"); }
            catch (CryptographicException) { throw new InvalidOperationException("本机账户无法解密此密钥，请到设置中重新填写。"); }
        }

        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024, RecursionLimit = 32 };
        }

        private T Access<T>(Func<CompanionState, T> action, bool persist = false)
        {
            // Keep short read/modify/write transactions atomic, also across two app processes.
            using (var mutex = new Mutex(false, mutexName))
            {
                bool locked;
                try { locked = mutex.WaitOne(TimeSpan.FromSeconds(4)); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) throw new IOException("桌宠数据正在被另一个窗口使用，请再试一次。");
                try
                {
                    bool exists = File.Exists(statePath);
                    CompanionState state = exists ? ReadState() : InitialState();
                    T result = action(state);
                    if (persist || !exists) Persist(state);
                    return result;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private CompanionState InitialState()
        {
            return new CompanionState {
                Version = 1, ApiId = "zhihu", PersonaId = "default",
                Apis = new List<StoredApi> { new StoredApi { Id = "zhihu", Name = "知乎直答",
                    BaseUrl = "https://developer.zhihu.com/v1", Model = "zhida-fast-1p5" } },
                Characters = new List<StoredPersona> { new StoredPersona { Id = "default", Name = "知乎娘",
                    Prompt = defaultPersona, Turns = new List<ChatEntry>() } }
            };
        }

        private CompanionState ReadState()
        {
            string json = File.ReadAllText(statePath, Encoding.UTF8);
            CompanionState state;
            try { state = Serializer().Deserialize<CompanionState>(json); }
            catch (ArgumentException) { state = null; }
            catch (InvalidOperationException) { state = null; }
            if (state == null || state.Version != 1 || state.Apis == null || state.Characters == null
                || !state.Apis.Any(a => a != null && a.Id == state.ApiId)
                || !state.Characters.Any(p => p != null && p.Id == state.PersonaId)
                || state.Apis.Any(a => a == null || String.IsNullOrWhiteSpace(a.Id))
                || state.Characters.Any(p => p == null || p.Turns == null || p.Turns.Count % 2 != 0 ||
                    p.Turns.Where((turn, index) => turn == null || String.IsNullOrEmpty(turn.Content)
                        || turn.Role != (index % 2 == 0 ? "user" : "assistant")).Any()))
                throw new InvalidDataException("桌宠本地数据格式异常，已保留原文件：" + statePath);
            return state;
        }

        private void Persist(CompanionState state)
        {
            string temporary = statePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] json = Encoding.UTF8.GetBytes(Serializer().Serialize(state));
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(json, 0, json.Length);
                    output.Flush(true);
                }
                if (File.Exists(statePath)) File.Replace(temporary, statePath, null);
                else File.Move(temporary, statePath);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
