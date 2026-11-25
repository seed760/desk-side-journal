using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class ServiceTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Check failed: " + message);
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private sealed class LocalApi : IDisposable
    {
        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public string Status = "200 OK";
        public string Body;
        public Action BeforeReply;
        public string Url { get; private set; }
        public string LastRequest { get; private set; }
        public string RequestHeaders { get; private set; }

        public LocalApi()
        {
            listener.Start();
            Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v1";
            Body = "{\"choices\":[{\"message\":{\"content\":\"我记得你的练习。\",\"reasoning_content\":\"private-analysis\"}}]}";
        }

        public Task AcceptOne()
        {
            return Task.Run((Action)delegate {
                using (TcpClient connection = listener.AcceptTcpClient())
                using (NetworkStream stream = connection.GetStream())
                using (var header = new MemoryStream())
                {
                    stream.ReadTimeout = 5000;
                    int b;
                    for (int marker = 0; marker < 4;)
                    {
                        b = stream.ReadByte();
                        if (b < 0) throw new EndOfStreamException();
                        header.WriteByte((byte)b);
                        marker = b == "\r\n\r\n"[marker] ? marker + 1 : b == '\r' ? 1 : 0;
                        if (header.Length > 16384) throw new InvalidDataException();
                    }
                    RequestHeaders = Encoding.ASCII.GetString(header.ToArray());
                    string length = RequestHeaders.Split(new[] { "\r\n" }, StringSplitOptions.None)
                        .First(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                    if (RequestHeaders.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                        Write(stream, "HTTP/1.1 100 Continue\r\n\r\n");
                    byte[] body = new byte[int.Parse(length.Substring(length.IndexOf(':') + 1).Trim())];
                    for (int pos = 0; pos < body.Length;)
                    {
                        int count = stream.Read(body, pos, body.Length - pos);
                        if (count < 1) throw new EndOfStreamException();
                        pos += count;
                    }
                    LastRequest = Encoding.UTF8.GetString(body);
                    if (BeforeReply != null) BeforeReply();
                    byte[] payload = Encoding.UTF8.GetBytes(Body);
                    Write(stream, "HTTP/1.1 " + Status + "\r\nContent-Type: application/json; charset=utf-8\r\n" +
                        "Connection: close\r\nContent-Length: " + payload.Length + "\r\n\r\n");
                    stream.Write(payload, 0, payload.Length);
                }
            });
        }

        private static void Write(Stream stream, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }
        public void Dispose() { listener.Stop(); }
    }

    private static string Send(LocalApi api, CompanionService service, string input)
    {
        Task server = api.AcceptOne();
        try { return service.SendAsync(input, CancellationToken.None).GetAwaiter().GetResult(); }
        finally { Check(server.Wait(5000), "loopback server completed"); }
    }

    private static string Probe(LocalApi api, CompanionService service, string id, string key)
    {
        Task server = api.AcceptOne();
        try { return service.TestConnectionAsync(id, api.Url, "draft-model", key, CancellationToken.None).GetAwaiter().GetResult(); }
        finally { Check(server.Wait(5000), "probe replied"); }
    }

    private static void WithCreateDenied(string directory, Action exercise)
    {
        Directory.CreateDirectory(directory);
        DirectorySecurity original = Directory.GetAccessControl(directory);
        DirectorySecurity denied = Directory.GetAccessControl(directory);
        denied.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,
            FileSystemRights.CreateFiles, AccessControlType.Deny));
        Directory.SetAccessControl(directory, denied);
        try { exercise(); }
        finally { Directory.SetAccessControl(directory, original); }
    }

    private static void StorageRecovery(string root)
    {
        string original = Path.Combine(root, "original");
        string alternate = Path.Combine(root, "recovery");
        string originalFile = Path.Combine(original, "companion.json");
        var first = new CompanionService("原始性格", original, alternate);
        var parallel = new CompanionService("另一人设", original, alternate);
        using (var api = new LocalApi())
        {
            var local = first.SaveProfile(null, "测试接口", api.Url, "local", "dummy-recovery-key", true);
            Send(api, first, "昨天的学习计划");
            byte[] before = File.ReadAllBytes(originalFile);
            WithCreateDenied(original, delegate {
                var newId = first.SaveProfile(null, "DeepSeek", "https://api.deepseek.com", "deepseek-flash", "dummy-deepseek", true);
                Check(first.UsingRecoveryDirectory && first.ChatDataDirectory == alternate && parallel.ActiveProfile.Id == newId,
                    "existing and concurrent instances adopt the recovery commit");
            });
            Check(File.ReadAllBytes(originalFile).SequenceEqual(before), "readable source database preserved byte for byte");
            var restarted = new CompanionService("新默认，不得覆盖", original, alternate);
            Check(restarted.UsingRecoveryDirectory && restarted.ActiveProfile.Name == "DeepSeek" && restarted.ActiveProfile.HasKey
                && restarted.ActivePersona.Prompt == "原始性格" && restarted.History[0].Content == "昨天的学习计划",
                "activated profile, secret, persona and history survive a restart with the primary writable again");
            Probe(api, restarted, local, null);
            Check(api.RequestHeaders.Contains("Bearer dummy-recovery-key") && !api.LastRequest.Contains("学习计划"),
                "migrated DPAPI key can authenticate without transmitting history");
            string current = Path.Combine(alternate, "companion.json");
            byte[] committed = File.ReadAllBytes(current);
            WithCreateDenied(alternate, delegate {
                Expect<IOException>(() => restarted.SaveProfile(null, "不能保存", api.Url, "local", "", true));
            });
            Check(File.ReadAllBytes(current).SequenceEqual(committed) && restarted.Profiles.Count == 4 &&
                restarted.ActiveProfile.Name == "DeepSeek", "failed save cannot partially create or activate a profile");
        }

        string firstRun = Path.Combine(root, "first-run");
        string firstRecovery = Path.Combine(root, "first-run-recovery");
        WithCreateDenied(firstRun, delegate {
            var clean = new CompanionService("新人物", firstRun, firstRecovery);
            Check(clean.UsingRecoveryDirectory && clean.ActivePersona.Prompt == "新人物", "initial write denied, first run recovers");
        });
        var reopened = new CompanionService("changed", firstRun, firstRecovery);
        Check(reopened.UsingRecoveryDirectory && reopened.ActivePersona.Prompt == "新人物", "first-run choice persists");

        string readOnly = Path.Combine(root, "read-only-file");
        var ro = new CompanionService("文件只读", readOnly, Path.Combine(root, "read-only-file-recovery"));
        string file = Path.Combine(readOnly, "companion.json");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            ro.SavePersona(null, "新人物", "新性格");
            Check(ro.Personas.Count == 2 && ro.UsingRecoveryDirectory && Directory.GetFiles(readOnly, "*.tmp").Length == 0,
                "read-only destination recovers and cleans a successfully created temporary");
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
    }

    private static void Run(string dir)
    {
        var service = new CompanionService("角色甲的提示词", dir);
        string first = service.ActivePersona.Id;
        Check(service.ActiveProfile.Model == "deepseek-flash" && !service.ActiveProfile.HasKey, "DeepSeek preset");
        Expect<InvalidOperationException>(() => service.SendAsync("测试", CancellationToken.None).GetAwaiter().GetResult());
        Expect<ArgumentException>(() => service.SaveProfile(null, "不安全地址", "http://example.com/v1", "x", ""));
        Expect<ArgumentException>(() => service.SaveProfile(null, "含凭据地址", "https://user@example.com/v1", "x", ""));
        string second = service.SavePersona(null, "角色乙", "角色乙的提示词");
        using (var api = new LocalApi())
        {
            string profile = service.SaveProfile(null, "本地测试", api.Url, "local-model", "test-local-key", true);
            Check(service.ActiveProfile.HasKey, "encrypted key saved");
            string file = Path.Combine(dir, "companion.json");
            Check(!File.ReadAllText(file).Contains("test-local-key"), "no plaintext key on disk");
            Expect<ArgumentException>(() => service.SaveProfile(profile, "changed", "https://example.org/v1", "m", null));
            Check(service.ActiveProfile.BaseUrl == api.Url, "rejected edit not persisted");
            Check(Probe(api, service, profile, null) == "我记得你的练习。" && service.History.Count == 0 &&
                api.LastRequest.Contains("draft-model") && !api.LastRequest.Contains("角色甲") &&
                api.RequestHeaders.Contains("Bearer test-local-key") && service.ActiveProfile.Model == "local-model",
                "unsaved model probe uses the correct key without altering profile or memory");
            Expect<ArgumentException>(() => service.TestConnectionAsync(profile, "https://example.net", "m", null,
                CancellationToken.None).GetAwaiter().GetResult());
            foreach (var code in new[] { "401 Unauthorized", "402 Payment Required" })
            {
                api.Status = code;
                try { Probe(api, service, null, "dummy-draft-key"); throw new Exception("Expected probe failure"); }
                catch (InvalidOperationException ex)
                {
                    Check(ex.Message.Contains(code.Substring(0, 3)) && ex.Message.Contains(code.StartsWith("401") ? "密钥" : "余额"),
                        "actionable authentication or billing response");
                }
            }
            api.Status = "200 OK";
            Check(Send(api, service, "第一次练习") == "我记得你的练习。", "answer text without reasoning");
            Check(api.RequestHeaders.Contains("POST /v1/chat/completions ") &&
                api.RequestHeaders.Contains("Bearer test-local-key"), "path and authentication");
            var json = new JavaScriptSerializer();
            var request = json.Deserialize<Dictionary<string,object>>(api.LastRequest);
            Check(request.Count == 3 && (string)request["model"] == "local-model" &&
                !(bool)request["stream"], "Zhihu documented fields only");
            Check(api.LastRequest.Contains("角色甲的提示词"), "source persona used");
            var restarted = new CompanionService("另一个初始提示词", dir);
            Check(restarted.History.Count == 2 && restarted.ActivePersona.Prompt == "角色甲的提示词", "restart history + persona");
            service.SelectPersona(second);
            Check(service.History.Count == 0 && restarted.ActivePersona.Id == second, "persona isolation and shared atomic state");
            Send(api, service, "乙的提问");
            Check(!api.LastRequest.Contains("第一次练习") && api.LastRequest.Contains("角色乙的提示词"), "request persona isolation");
            service.SelectPersona(first);
            Send(api, service, "我刚才说了什么？");
            Check(api.LastRequest.Contains("第一次练习"), "recent user message recalled after restart");
            service.SaveProfile(profile, "本地测试", api.Url + "/chat/completions", "local-model", "");
            Check(!service.ActiveProfile.HasKey, "key explicitly removed");

            for (int i = 0; i < 13; i++) Send(api, service, "第" + i + "轮");
            Send(api, service, "检验上限");
            var limited = json.Deserialize<Dictionary<string,object>>(api.LastRequest);
            Check(((System.Collections.ICollection)limited["messages"]).Count == 26 && !api.LastRequest.Contains("第一次练习"),
                "12 recent complete pairs");
            Check(!api.RequestHeaders.Contains("Bearer") && api.RequestHeaders.Contains("POST /v1/chat/completions "),
                "keyless loopback + complete URL");
            int before = service.History.Count;
            api.Status = "401 Unauthorized";
            Expect<InvalidOperationException>(() => Send(api, service, "失败不应写入"));
            api.Status = "200 OK";
            api.Body = "{}";
            Expect<InvalidDataException>(() => Send(api, service, "错误格式"));
            Check(service.History.Count == before, "no partial chat writes");
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"不应回流\"}}]}";
            api.BeforeReply = restarted.ClearHistory;
            Expect<OperationCanceledException>(() => Send(api, service, "清理途中"));
            Check(service.History.Count == 0, "in-flight reply cannot restore erased history");
            service.SelectPersona(second);
            Check(service.History.Count == 2, "clear targets only selected persona");
            service.DeletePersona(first);
            service.DeleteProfile(profile);
            Check(service.ActiveProfile.Name == CompanionService.DeepSeekName && service.Personas.Count == 1, "delete and fallback");
            Expect<InvalidOperationException>(() => service.DeletePersona(second));
            File.WriteAllText(file, "{invalid-json");
            Expect<InvalidDataException>(() => new CompanionService("default", dir));
            Check(File.ReadAllText(file) == "{invalid-json", "corrupt state preserved");
        }
    }

    private static string Say(CompanionService service, string text)
    { return service.SendAsync(text, CancellationToken.None).GetAwaiter().GetResult(); }

    private static void LongTermMemory(string dir)
    {
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "companion.json");
        File.WriteAllText(path, "{\"Version\":1,\"ApiId\":\"deepseek\",\"PersonaId\":\"default\",\"DeepSeekDefaultsApplied\":true," +
            "\"Apis\":[{\"Id\":\"deepseek\",\"Name\":\"Test\",\"Model\":\"local\",\"BaseUrl\":\"https://api.deepseek.com\"}]," +
            "\"Characters\":[{\"Id\":\"default\",\"Name\":\"小鱼\",\"Prompt\":\"小鱼最爱画星星，这是核心身份。\",\"Turns\":[]}]}");
        var site = new ZhihuOfficialClient((url, key, token) => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}"));
        var account = new ZhihuAccountService(dir, site);
        var service = new CompanionService("不能换成这个", dir, account);
        string id = service.ActivePersona.Id;
        var identity = service.GetMemoryNodes(id).Single();
        Check(identity.Text == service.ActivePersona.Prompt && identity.Pinned && identity.Strength == 1 &&
            identity.Kind == MemoryKind.Identity, "unmodified pre-memory profiles expose their real, protected identity");
        Expect<InvalidOperationException>(() => service.DeleteMemory(id, identity.Id));
        Expect<InvalidOperationException>(() => service.SetMemoryPinned(id, identity.Id, false));
        Expect<InvalidOperationException>(() => service.EditMemory(id, identity.Id, "冒名者"));
        string remembered = Say(service, "请记住：我喜欢画水彩。");
        Say(service, "记住：我喜欢画水彩。");
        var note = service.GetMemoryNodes(id).Single(n => n.Kind == MemoryKind.Interest);
        Check(remembered.Contains("记住了") && note.Pinned && note.Text == "我喜欢画水彩", "local remember works without a model and deduplicates");
        Say(service, "更正：水彩改为油画");
        Check(service.GetMemoryNodes(id).Single(n => n.Id == note.Id).Text == "我喜欢画油画", "correct a phrase in a pinned fact");
        service.ClearHistory();
        var restarted = new CompanionService("不同身份", dir, account);
        Check(restarted.GetMemoryNodes(id).Count == 2 && restarted.History.Count == 0, "restart and transcript clearing preserve durable memory");
        using (var api = new LocalApi())
        {
            service.SaveProfile(null, "loopback", api.Url, "local-model", "", true);
            Send(api, restarted, "我喜欢什么？");
            Check(api.LastRequest.Contains("我喜欢画油画") && !api.LastRequest.Contains("水彩") &&
                api.LastRequest.Contains(identity.Text) && api.LastRequest.Contains("【桌宠本地记忆】"), "real chat recalls current fact with full persona");
            Say(service, "忘掉油画这件事");
            Send(api, service, "你还记得我的兴趣吗？");
            Check(!api.LastRequest.Contains("油画") && !api.LastRequest.Contains("水彩"), "forget excludes deleted fact and turns that consumed it");
            Send(api, service, "我特别喜欢下象棋。");
            Send(api, service, "今天我们一起完成了拼图。");
            Send(api, service, "我喜欢钓鱼吗？");
            var nodes = service.GetMemoryNodes(id);
            Check(nodes.Any(n => n.Kind == MemoryKind.Interest && n.Text.Contains("象棋") && !n.Pinned) &&
                nodes.Any(n => n.Kind == MemoryKind.Shared && n.Text.Contains("拼图")) && nodes.Count == 3,
                "ordinary chat captures stated preferences and shared milestones but no inferred interest from a question");
            Send(api, service, "我最近对琥珀感兴趣，明天要加班。");
            Check(service.GetMemoryNodes(id).Any(n => n.Text == "我最近对琥珀感兴趣") &&
                !service.GetMemoryNodes(id).Any(n => n.Text.Contains("加班")), "extract just the deliberate interest from a mixed message");
            Say(service, "记住：我叫阿鹤");
            service.ClearHistory();
            Send(api, service, "我叫什么？");
            Check(api.LastRequest.Contains("我叫阿鹤"), "explicit owner name survives the chat window and is recalled on a direct name question");
            api.Status = "500 Internal Server Error";
            Expect<InvalidOperationException>(() => Send(api, service, "我喜欢冲浪"));
            Check(!service.GetMemoryNodes(id).Any(n => n.Text.Contains("冲浪")), "failed turns do not create orphan memories");
            api.Status = "200 OK";

            var owner = service.GetReadingPersona();
            string other = service.SavePersona(null, "另一个角色", "独立身份乙");
            service.SelectPersona(other);
            Send(api, service, "你还记得我的兴趣吗？");
            Check(service.GetMemoryNodes(other).Count == 1 && api.LastRequest.Contains("独立身份乙") && !api.LastRequest.Contains("象棋") &&
                !api.LastRequest.Contains(identity.Text), "new persona neither sees nor recalls the old persona");
            service.SelectPersona(id);
            Check(!service.IsReadingPersonaCurrent(owner), "round-trip persona switch invalidates pending reads");
            service.SavePersona(id, "更新的人设", "大鱼最爱写故事，这是核心身份。");
            Check(service.GetMemoryNodes(id)[0].Text == service.ActivePersona.Prompt, "identity follows intentional edits immediately");
            service.ClearHistory();
            account.ConnectAsync("memory-test-account", CancellationToken.None).GetAwaiter().GetResult();
            string scope = account.ReadingScope;
            var post = new ZhihuPost { Url = "https://www.zhihu.com/question/13/answer/42?track=one", Title = "蝴蝶访花" };
            Check(!service.RecordPostMemory(owner, MemoryKind.Reading, post, "旧观察", scope), "stale owner cannot commit a post");
            owner = service.GetReadingPersona();
            Check(service.RecordPostMemory(owner, MemoryKind.Reading, post, "读到的蝴蝶观察摘要", scope) &&
                service.RecordPostMemory(owner, MemoryKind.Letter, post, "今天给你写下了蝴蝶访花的一封信", scope), "reading and a delivered letter have separate records");
            post.Url = "https://www.zhihu.com/answer/42?track=two";
            Check(!service.RecordPostMemory(owner, MemoryKind.Letter, post, "重复曝光", scope) &&
                service.GetMemoryNodes(id).Count(n => n.Kind == MemoryKind.Letter) == 1, "canonical provenance deduplicates by article and kind");
            Send(api, service, "你之前写给我的来信是关于什么的？");
            Check(api.LastRequest.Contains("蝴蝶访花") && api.LastRequest.Contains("大鱼最爱") && !api.LastRequest.Contains("小鱼最爱"), "letter and updated identity reach real request");
            account.ConnectAsync("other-memory-account", CancellationToken.None).GetAwaiter().GetResult();
            Check(!service.RecordPostMemory(owner, MemoryKind.Reading, post, "过期的摘要", scope) &&
                !service.GetMemoryNodes(id).Any(n => CompanionService.IsPostMemory(n.Kind)), "previous account's posts are inaccessible on rebind");
            Send(api, service, "你之前写给我的来信是关于什么的？");
            Check(!api.LastRequest.Contains("蝴蝶访花"), "previous binding is excluded from recall and recently grounded conversation");

            for (int i = 0; i < 6; i++) Say(service, "记住：我喜欢星点编号" + i);
            service.ClearHistory();
            Send(api, service, "我平时喜欢什么？");
            Check(api.LastRequest.Split(new[] { "星点编号" }, StringSplitOptions.None).Length - 1 == CompanionService.MaxRecall,
                "request contains a bounded set of relevant notes");

            // Age one ordinary note directly in an isolated fixture instead of waiting for the wall clock.
            var state = CompanionService.ReadState(path);
            var unpinned = state.Character(id).Memories.Single(n => n.Text.Contains("象棋"));
            unpinned.UpdatedUtc = DateTime.UtcNow.AddDays(-45);
            var pinned = state.Character(id).Memories.First(n => n.Pinned);
            pinned.UpdatedUtc = DateTime.UtcNow.AddYears(-10);
            var json = new JavaScriptSerializer();
            File.WriteAllText(path, json.Serialize(state), Encoding.UTF8);
            var fading = restarted.GetMemoryNodes(id).Single(n => n.Id == unpinned.Id);
            Check(fading.Strength > .49 && fading.Strength < .51, "midlife strength is visible and reproducible across restarts");
            unpinned.UpdatedUtc = DateTime.UtcNow.AddDays(-91);
            File.WriteAllText(path, json.Serialize(state), Encoding.UTF8);
            service.ClearHistory(); // Any subsequent write compacts expired ordinary nodes.
            var compacted = CompanionService.ReadState(path).Character(id).Memories;
            Check(compacted.All(n => n.Id != unpinned.Id) && compacted.Any(n => n.Id == pinned.Id), "expired ordinary memories are collected, pinned ones persist");
        }
    }

    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ZhihuDeskPet-service-tests-" + Guid.NewGuid().ToString("N"));
        try { Run(dir); StorageRecovery(dir); LongTermMemory(Path.Combine(dir, "durable"));
            Console.WriteLine("ServiceTests passed (storage recovery, profiles, DPAPI, loopback, durable memory, recall, decay, binding and persona isolation)."); }
        catch (Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
                Console.Error.WriteLine(current.GetType().Name + ": " + current.Message);
            Environment.ExitCode = 1;
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
