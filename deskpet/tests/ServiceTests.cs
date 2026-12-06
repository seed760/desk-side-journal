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

    private static void TransientStorageLock(string root)
    {
        string path = Path.Combine(root, "interrupted-replace.json");
        File.WriteAllText(path, "first");
        Task write;
        bool unchanged;
        using (var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            write = Task.Factory.StartNew(() => CompanionService.Persist(path, Encoding.UTF8.GetBytes("second")),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            bool started = SpinWait.SpinUntil(() => write.IsCompleted || Directory.GetFiles(root, "interrupted-replace.json.*.tmp").Length == 1, 3000);
            Thread.Sleep(35);
            unchanged = started && !write.IsCompleted && File.ReadAllText(path) == "first";
        }
        write.GetAwaiter().GetResult();
        Check(unchanged, "A brief read without delete sharing must leave the old data intact");
        Check(File.ReadAllText(path) == "second", "A short Windows file lock must not lose the persisted update");
    }

    private sealed class LocalApi : IDisposable
    {
        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public string Status = "200 OK";
        public string Body;
        public Func<string,string> Respond;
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
                    string request = Encoding.UTF8.GetString(body);
                    LastRequest = request;
                    if (BeforeReply != null) BeforeReply();
                    byte[] payload = Encoding.UTF8.GetBytes(Respond == null ? Body : Respond(request));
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

    private static void ImageChat(string dir)
    {
        var service = new CompanionService("测试图片对话", dir);
        string path = Path.Combine(dir, "private-file-name.jpeg");
        string database = Path.Combine(dir, "companion.json");
        using (var bitmap = new System.Drawing.Bitmap(3000, 400))
        {
            bitmap.SetPixel(2, 3, System.Drawing.Color.Red);
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Jpeg);
        }
        var image = ChatImageAttachment.Load(path);
        File.Delete(path);
        Check(image.Thumbnail.PixelWidth == 96 && image.Thumbnail.IsFrozen && image.Mime == "image/jpeg", "Attachment is decoded, previewed and released");
        using (var encoded = new MemoryStream(image.Bytes))
        using (var decoded = new System.Drawing.Bitmap(encoded))
            Check(decoded.Width == 2560 && Math.Abs(decoded.Height - 341) <= 1, "Large attachments keep aspect ratio and fit upload budget");
        var metadata = new System.Windows.Media.Imaging.BitmapMetadata("jpg");
        const string cameraOwner = "test-camera-owner";
        metadata.SetQuery("/app1/ifd/{ushort=315}", cameraOwner);
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var exif = new System.Windows.Media.Imaging.JpegBitmapEncoder();
        exif.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image.Thumbnail, null, metadata, null));
        using (var file = File.Create(path)) exif.Save(file);
        var sanitized = ChatImageAttachment.Load(path);
        Check(sanitized.Thumbnail.PixelHeight > sanitized.Thumbnail.PixelWidth &&
            !Encoding.ASCII.GetString(sanitized.Bytes).Contains(cameraOwner), "Phone orientation applied to pixels and EXIF author stripped");
        File.WriteAllText(path, "not an image");
        Expect<NotSupportedException>(() => ChatImageAttachment.Load(path));
        using (var api = new LocalApi())
        {
            service.SaveProfile(null, "看图测试", api.Url, "visual-test", "", true);
            var ct = CancellationToken.None;
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"那片红色。\\n[[pet:wave]]\"}}]}";
            var server = api.AcceptOne();
            var greeting=service.SendTurnAsync("",ct,DateTime.UtcNow,image).GetAwaiter().GetResult();
            Check(server.Wait(5000), "Image request completed");
            Check(api.LastRequest.Contains("[[pet:wave]]") && greeting.Expression==PetAction.Wave && greeting.Content=="那片红色。",
                "Image-only chat has the same optional gesture as text chat");
            var request = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(api.LastRequest);
            var messages = (System.Collections.IList)request["messages"];
            var user = (Dictionary<string, object>)messages[messages.Count - 1];
            var parts = (System.Collections.IList)user["content"];
            var text = (Dictionary<string, object>)parts[0];
            var picture = (Dictionary<string, object>)parts[1];
            Check((string)user["role"] == "user" && (string)text["type"] == "text" && ((string)text["text"]).StartsWith("【手记·用户发送｜北京时间 ") &&
                ((string)text["text"]).EndsWith("\n"+ChatImageAttachment.DefaultQuestion) &&
                (string)picture["type"] == "image_url" && (string)((Dictionary<string,object>)picture["image_url"])["url"] == image.DataUrl(),
                "Only the final question carries Chat Completions text and image_url parts");
            string stored = File.ReadAllText(database);
            Check(!api.LastRequest.Contains(image.FileName) && !stored.Contains(image.FileName) && !stored.Contains(Convert.ToBase64String(image.Bytes)) &&
                service.History.First().Content == "［图片］", "Local JSON keeps the marker without embedding the image bytes or original filename");
            string firstId = service.History.First().PictureId;
            var reopened = new CompanionService("另一窗口", dir);
            Check(File.ReadAllBytes(reopened.ChatPicturePath(reopened.History.First().PictureId)).SequenceEqual(image.Bytes) &&
                reopened.ChatPicturePath("../companion.json") == null, "Sanitized pixels survive restart inside the media folder");
            api.Status = "422 Unprocessable Entity";
            server = api.AcceptOne();
            try
            {
                service.SendAsync("记住：随图发送", ct, DateTime.UtcNow, image).GetAwaiter().GetResult();
                throw new Exception("Expected image-compatibility feedback");
            }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("支持图片输入") && ex.Message.Contains("422"), "Actionable unsupported-model feedback"); }
            Check(server.Wait(5000) && service.History.Count == 2, "A rejected image creates no partial message or local memory command");
            api.Status = "200 OK";
            server = api.AcceptOne();
            service.SendAsync("记住：随图发送", ct, DateTime.UtcNow, image).GetAwaiter().GetResult();
            Check(server.Wait(5000) && api.LastRequest.Contains("随图发送") && service.History[2].Content == "［图片］ 记住：随图发送",
                "A retry keeps the caption with the image and uses the visual model");
            Send(api, service, "再聊两句");
            Check(!api.LastRequest.Contains("image_url") && !api.LastRequest.Contains("base64"), "Later text turns never retransmit attachments");
            string firstPersona = service.ActivePersona.Id;
            string other = service.SavePersona(null, "同桌", "喜欢铅笔画。");
            service.SelectPersona(other);
            Check(service.History.Count == 0, "Picture messages remain in the sending persona's history");
            server = api.AcceptOne();
            service.SendAsync("另一份相册", ct, DateTime.UtcNow, image).GetAwaiter().GetResult();
            Check(server.Wait(5000), "The second persona can send her own picture");
            string secondPicture = service.ChatPicturePath(service.History.First().PictureId);
            service.SelectPersona(firstPersona);
            service.ClearHistory();
            Check(service.ChatPicturePath(firstId) == null && File.Exists(secondPicture),
                "Clearing one history deletes only that persona's local photo files.");
            service.DeletePersona(other);
            Check(!File.Exists(secondPicture), "Deleting a persona also deletes her local pictures.");
        }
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
                Check(first.Zhihu.BrowserDataDirectory == alternate,
                    "Profile reads and the visible reading window share the adopted browser login directory");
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
            DateTime beforeSend = DateTime.UtcNow;
            DateTime beforeReply = DateTime.MinValue;
            api.BeforeReply = () => beforeReply = DateTime.UtcNow;
            Check(Send(api, service, "第一次练习") == "我记得你的练习。", "answer text without reasoning");
            api.BeforeReply = null;
            Check(api.RequestHeaders.Contains("POST /v1/chat/completions ") &&
                api.RequestHeaders.Contains("Bearer test-local-key"), "path and authentication");
            var json = new JavaScriptSerializer();
            var request = json.Deserialize<Dictionary<string,object>>(api.LastRequest);
            Check(request.Count == 4 && request.ContainsKey("tools") && (string)request["model"] == "local-model" &&
                !(bool)request["stream"], "An OpenAI-compatible local model receives the three chat fields plus callable tools");
            Check(api.LastRequest.Contains("角色甲的提示词"), "source persona used");
            string beijingTime = BeijingTime.FromUtc(service.History.First().SentAtUtc.Value)
                .ToString("yyyy年M月d日 dddd HH:mm", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
            Check(api.LastRequest.Contains("当前北京时间（UTC+8）" + beijingTime),
                "The real outgoing chat request uses the Beijing calendar, weekday and minute of this user turn");
            var restarted = new CompanionService("另一个初始提示词", dir);
            Check(restarted.History.Count == 2 && restarted.ActivePersona.Prompt == "角色甲的提示词", "restart history + persona");
            var turns = restarted.Transcript;
            // JavaScriptSerializer stores UTC dates to milliseconds.
            Check(turns.All(t => t.SentAtUtc.HasValue && t.SentAtUtc.Value.Kind == DateTimeKind.Utc) &&
                turns[0].SentAtUtc > beforeSend.AddMilliseconds(-1) && turns[0].SentAtUtc <= beforeReply &&
                turns[1].SentAtUtc > beforeReply.AddMilliseconds(-1) && turns[1].SentAtUtc <= DateTime.UtcNow,
                "restart retains actual send and reply times on the two sides of the model request");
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
            Check(((System.Collections.ICollection)limited["messages"]).Count > 26 && api.LastRequest.Contains("第一次练习"),
                "A small request retains early originals beyond the former twelve-pair window.");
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
            "\"Characters\":[{\"Id\":\"default\",\"Name\":\"小鱼\",\"Prompt\":\"小鱼最爱画星星，这是核心身份。\"," +
            "\"Turns\":[{\"Role\":\"user\",\"Content\":\"早上好\"},{\"Role\":\"assistant\",\"Content\":\"早。\"}]}]}");
        var site = new ZhihuOfficialClient((url, key, token) => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}"));
        var account = new ZhihuAccountService(dir, site);
        var service = new CompanionService("不能换成这个", dir, account);
        string id = service.ActivePersona.Id;
        var identity = service.GetMemoryNodes(id).Single();
        Check(identity.Text == service.ActivePersona.Prompt && identity.Pinned && identity.Strength == 1 &&
            identity.Kind == MemoryKind.Identity, "unmodified pre-memory profiles expose their real, protected identity");
        Expect<InvalidOperationException>(() => service.DeleteMemory(id, identity.Id));
        Expect<InvalidOperationException>(() => service.EditMemory(id, identity.Id, "冒名者"));
        string remembered = Say(service, "请记住：我喜欢画水彩。");
        Say(service, "记住：我喜欢画水彩。");
        var transcript = service.Transcript;
        Check(transcript.Count == 6 && transcript.Take(2).All(t => !t.SentAtUtc.HasValue) &&
            transcript.Skip(2).All(t => t.SentAtUtc.HasValue && t.SentAtUtc.Value.Kind == DateTimeKind.Utc),
            "adding timestamped local commands keeps legacy turns undated, including after saving");
        var note = service.GetMemoryNodes(id).Single(n => n.Kind == MemoryKind.Interest);
        Check(remembered.Contains("记住了") && !note.Pinned && !note.NotebookScore.HasValue && note.Text == "我喜欢画水彩",
            "local remember deduplicates and preserves the original for grading");
        Say(service, "更正：水彩改为油画");
        Check(service.GetMemoryNodes(id).Single(n => n.Id == note.Id).Text == "我喜欢画油画", "correct a phrase in a saved fact");
        service.ClearHistory();
        var restarted = new CompanionService("不同身份", dir, account);
        Check(restarted.GetMemoryNodes(id).Count == 2 && restarted.History.Count == 0, "restart and transcript clearing preserve durable memory");
        var json = new JavaScriptSerializer();
        Action<Func<MemoryNode,bool>,int> gradeFixture = (matches, score) => {
            var fixture=CompanionService.ReadState(path);
            foreach (var n in fixture.Character(id).Memories.Where(matches)) {
                n.NotebookScore=score; n.NotebookScoreReason="这条经历对我有意义。";
            }
            File.WriteAllText(path,json.Serialize(fixture),Encoding.UTF8);
        };
        using (var api = new LocalApi())
        {
            service.SaveProfile(null, "loopback", api.Url, "local-model", "", true);
            gradeFixture(n=>n.Id==note.Id,76);
            Send(api, restarted, "我喜欢什么？");
            Check(api.LastRequest.Contains("我喜欢画油画") && !api.LastRequest.Contains("水彩") &&
                api.LastRequest.Contains(identity.Text), "real chat recalls a model-graded current fact with the full persona");
            Say(service, "忘掉油画这件事");
            Send(api, service, "你还记得我的兴趣吗？");
            Check(!api.LastRequest.Contains("油画") && !api.LastRequest.Contains("水彩"), "forget excludes deleted fact and turns that consumed it");
            Send(api, service, "我特别喜欢下象棋。");
            Send(api, service, "今天我们一起完成了拼图。");
            Send(api, service, "我喜欢钓鱼吗？");
            var nodes = service.GetMemoryNodes(id);
            Check(nodes.Count==1 && service.GetDiaryWork(id,12).Sources.Any(e=>e.Text.Contains("下象棋")),
                "ordinary chat remains real diary material; keywords do not create a permanent preference");
            Send(api, service, "我最近对琥珀感兴趣，明天要加班。");
            Check(!service.GetMemoryNodes(id).Any(n => n.Text.Contains("琥珀")) &&
                service.GetDiaryWork(id,12).Sources.Any(e=>e.Text.Contains("琥珀") && e.Text.Contains("加班")), "the writer receives the whole mixed message");
            Say(service, "记住：我叫阿鹤");
            service.ClearHistory();
            gradeFixture(n=>n.Text=="我叫阿鹤",86);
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
            Check(!api.LastRequest.Contains("蝴蝶访花") && api.LastRequest.Contains("大鱼最爱") && !api.LastRequest.Contains("小鱼最爱"), "an old post star does not float automatically with a persona update");
            account.ConnectAsync("other-memory-account", CancellationToken.None).GetAwaiter().GetResult();
            Check(!service.RecordPostMemory(owner, MemoryKind.Reading, post, "过期的摘要", scope) &&
                !service.GetMemoryNodes(id).Any(n => CompanionService.IsPostMemory(n.Kind)), "previous account's posts are inaccessible on rebind");
            Send(api, service, "你之前写给我的来信是关于什么的？");
            Check(!api.LastRequest.Contains("蝴蝶访花"), "previous binding is excluded from recall and recently grounded conversation");

            for (int i = 0; i < 6; i++) Say(service, "记住：我喜欢星点编号" + i);
            service.ClearHistory();
            gradeFixture(n=>n.Text.StartsWith("我喜欢星点编号"),90);
            Send(api, service, "我平时喜欢什么？");
            int offered=Enumerable.Range(0,6).Count(i=>api.LastRequest.Contains("星点编号"+i));
            Check(offered==6,"The short directory has room for all six short notebook entries.");

            // Simulate an old program having pinned a ten-year-old item, next to an already graded note.
            var state = CompanionService.ReadState(path);
            var unpinned = new MemoryNode{Id=Guid.NewGuid().ToString("N"),Kind=MemoryKind.Interest,
                Source="主人在聊天中提起",Text="我特别喜欢下象棋",NotebookScore=51,NotebookScoreReason="我想等下次接着听。"};
            state.Character(id).Memories.Add(unpinned);
            unpinned.UpdatedUtc = DateTime.UtcNow.AddDays(-45);
            var pinned = state.Character(id).Memories.First(n => n.Text.StartsWith("我喜欢星点编号"));
            pinned.Pinned=true;
            pinned.UpdatedUtc = DateTime.UtcNow.AddYears(-10);
            File.WriteAllText(path, json.Serialize(state), Encoding.UTF8);
            var fading = restarted.GetMemoryNodes(id).Single(n => n.Id == unpinned.Id);
            Check(fading.Strength == .51 && fading.NotebookScoreReason==unpinned.NotebookScoreReason, "The model's score and reason survive elapsed time.");
            unpinned.UpdatedUtc = DateTime.UtcNow.AddDays(-91);
            File.WriteAllText(path, json.Serialize(state), Encoding.UTF8);
            service.ClearHistory();
            var compacted = CompanionService.ReadState(path).Character(id).Memories;
            Check(compacted.Any(n=>n.Id==unpinned.Id && n.NotebookScore==51) &&
                compacted.Any(n=>n.Id==pinned.Id && !n.Pinned && !n.NotebookScore.HasValue && n.Text==pinned.Text),
                "The former pin returns to pending; an unrelated score and both originals survive.");
        }
    }

    private static string WrapModel(object result)
    {
        var json = new JavaScriptSerializer();
        return json.Serialize(new { choices = new[] { new { message = new { content = json.Serialize(result) } } } });
    }

    private static void ResetLearningTime(string dir)
    {
        string path = Path.Combine(dir, "companion.json");
        var state = CompanionService.ReadState(path); state.LearningRetryTicks = 0;
        File.WriteAllText(path, new JavaScriptSerializer().Serialize(state), Encoding.UTF8);
    }

    private static void Experiences(string dir)
    {
        var pet = new CompanionService("桌边的伙伴", dir);
        var id = pet.ActivePersona.Id;
        string path = Path.Combine(dir, "companion.json");
        Func<StoredPersona> read = () => CompanionService.ReadState(path).Character(id);
        const string quote = "我终于把排版修好了，测试还得慢慢改。";
        const string reply = "{\"choices\":[{\"message\":{\"content\":\"我听着。\"}}]}";
        using (var api = new LocalApi()) {
            pet.SaveProfile(null, "情境回环", api.Url, "trial", "", true);
            string before = pet.ExperienceStatus(id, DateTime.UtcNow);
            api.Body = reply;
            Send(api, pet, quote);
            api.Body = WrapModel(new { notes = new object[0], feeling = new { turn=1, quote=quote, first="欣慰", second="挂心" } });
            var completed = api.AcceptOne();
            Check(pet.LearnPendingMemoriesAsync(CancellationToken.None).Result == 0 && completed.Wait(5000), "feeling extraction shares a memory request");
            var p = read();
            Check(before == "" && p.Feeling != null && p.Feeling.Quote == quote && p.Feeling.Second == "挂心" &&
                p.Turns.Last().MoodReview == "recorded" && !p.Memories.Any(n => n.Text.Contains("欣慰")),
                "missing live metadata can be recovered by a grounded learning batch and its receipt becomes recorded");
            pet = new CompanionService("default", dir);
            api.Body = reply;
            Send(api, pet, "后来排版又试了一遍。");
            Check(api.LastRequest.Contains("【短时心情】") && api.LastRequest.Contains("欣慰、挂心"), "a relevant later turn sees both persisted feelings");
            Send(api, pet, "帮我算下九点到十点有多久。");
            Check(!api.LastRequest.Contains("【短时心情】") && CompanionService.FeelingContext(p,"后来排版又试了一遍",p.Feeling.AtUtc.AddHours(2.5)) == null,
                "a practical request or expired feeling leaves the new prompt free of mood");
            Send(api, pet, "刚才是在引用别人。");
            Check(read().Feeling == null, "correction retires previous character reaction");
            Send(api, pet, "明天下午答辩完再来跟你聊评委的问题。");
            var topic = read().OpenTopic;
            Check(topic != null && topic.FromUtc > DateTime.UtcNow && !topic.Asked, "future invitation has an earliest time");
            Send(api, pet, "答辩改到后天下午了。");
            var later = read().OpenTopic;
            Check(later != null && later.Id == topic.Id && later.FromUtc > topic.FromUtc && !later.Asked &&
                later.Quote == topic.Quote && later.NewPlan.Contains("后天"), "reschedule preserves the invitation and moves its earliest time");
            var early = pet.ReserveQuietLetter(topic.FromUtc);
            Check(early == null || early.TopicId == null, "old date cannot prompt an early follow-up");
            DateTime due = later.FromUtc.AddMinutes(1);
            var missed = pet.ReserveQuietLetter(due);
            var delivered = pet.ReserveQuietLetter(due.AddMinutes(12));
            Check(missed.TopicId == topic.Id && !read().OpenTopic.Asked && delivered.TopicId == topic.Id && !pet.IsQuietLetterCurrent(missed),
                "silent and superseded attempts do not consume a topic");
            const string note = "答辩那段，想说的时候我在。";
            Check(pet.DeliverLetter(delivered.Persona,null,null,note,delivered.Receipt,due.AddMinutes(12),delivered) == LetterDelivery.Added &&
                read().OpenTopic.Asked, "only an actual delivery consumes the one follow-up");
            var afterDelivery = pet.ReserveQuietLetter(due.AddMinutes(24));
            Check(afterDelivery == null || afterDelivery.TopicId == null,"A delivered invitation cannot be used twice");
            Send(api,pet,"电脑弄好了。");
            Check(read().OpenTopic != null, "finishing an unrelated task cannot close the agreed topic");
            Send(api,pet,"答辩过了。");
            Check(read().OpenTopic == null, "volunteered result closes the agreed topic");
            Send(api,pet,"明天三点提醒我去取书。");
            Check(read().OpenTopic == null, "a timed reminder does not create an emotional follow-up");
            pet.RecordChessResult(id,new[] {1,1,1,0,-1,0,0,-1,0},2,new[] {0,1,2},DateTime.UtcNow);
            Send(api,pet,"刚才那局棋最后一手落在哪里？");
            Check(api.LastRequest.Contains("最近结束的三子棋") && api.LastRequest.Contains("用户落在右上") && api.LastRequest.Contains("左上、正上、右上"), "chat uses recorded board, last square and winner");
            pet.SetEmotionalContinuity(id,false);
            Send(api,pet,"明天答辩完再来跟你聊。");
            Check(!new CompanionService("default",dir).EmotionalContinuity(id) && read().OpenTopic == null, "per-persona opt-out survives restart and skips new commitments");
            pet.SetEmotionalContinuity(id,true);
            Send(api,pet,"明天答辩完再来跟你聊。");
            pet.ClearExperience(id);
            Check(read().OpenTopic == null && read().Feeling == null && read().LastGame != null, "clearing a feeling and pending topic preserves actual game facts");
        }
    }

    private static void ImmediateFeeling(string dir)
    {
        const string input = "我改了三晚上，今天终于让第一张封面印出来了。";
        const string detail = "终于让第一张封面印出来了";
        const string spoken = "第一张，想多看它一眼。";
        var pet = new CompanionService("说话很轻，对封面的颜色有自己的眼光。",dir);
        var id = pet.ActivePersona.Id;
        Func<StoredPersona> read = () => CompanionService.ReadState(Path.Combine(dir,"companion.json")).Character(id);
        Check(CompanionService.CanOfferFeeling("今天真的好累。") && !CompanionService.CanOfferFeeling("他终于把封面印好了。") &&
            !CompanionService.CanOfferFeeling("作者说我终于打过了。"), "an implied first person can share how today feels, another person's success stays theirs");
        var json = new JavaScriptSerializer();
        Func<string,string> response = line => json.Serialize(new {choices=new[] {new {message=new {content=line}}}});
        using (var api = new LocalApi()) {
            pet.SaveProfile(null,"当面反应",api.Url,"trial","",true);
            api.Body = response(spoken + "\n[[feeling:雀跃|心疼|" + detail + "|强]]");
            Check(Send(api,pet,input) == spoken && api.LastRequest.Contains("【此刻的反应】") &&
                !pet.Transcript.Any(m => m.Content.Contains("[[feeling:")), "one first-turn request delivers speech, hides the receipt");
            var state = read();
            Check(state.Feeling != null && state.Feeling.Quote == detail && state.Feeling.Second == "心疼" &&
                state.Feeling.TurnId == state.Turns[0].LearningId && state.Turns.Count == 2 && !state.Memories.Any(n => n.Text.Contains("雀跃")),
                "the immediate feeling is linked to the successful turn before background learning, separate from stars");
            var affect = pet.AffectFor(id,DateTime.UtcNow);
            Check(state.Feeling.Strength == "强" && state.AffectEvents.Count == 1 &&
                affect.Joy > CharacterAffect.RestJoy && affect.Concern > CharacterAffect.RestConcern &&
                affect.Status.Contains(detail), "same chat transaction applies one grounded affect event");
            api.Body = WrapModel(new {notes=new object[0],feeling=new {turn=1,quote="我改了三晚上",first="失落"}});
            var worker = api.AcceptOne();
            Check(pet.LearnPendingMemoriesAsync(CancellationToken.None).Result == 0 && worker.Wait(5000) && read().Feeling.First == "雀跃",
                "a late second opinion about the same turn cannot replace the live reaction");
            Check(read().AffectEvents.Count == 1, "background extraction cannot add the immediate reaction twice");
            api.Body = response("封面印出来那下，还有点高兴。");
            Send(api,pet,"你现在是什么心情？");
            Check(api.LastRequest.Contains("【短时心情】") && api.LastRequest.Contains("雀跃、心疼") &&
                !api.LastRequest.Contains("【此刻的反应】"), "directly asking the pet about her mood recalls its real source");
            api.Body = response("嗯。\n[[feeling:心疼||随便杜撰的经历]]");
            Check(Send(api,pet,"我昨天在街口看到了树影。") == "嗯。" && read().Feeling.Quote == detail,
                "unverifiable source is stripped from chat and never replaces the stored feeling");
            api.Body = response("嗯。\n[[feeling:不合规范的标签]]");
            Check(Send(api,pet,"我今天在街口看到了另一棵树。") == "嗯。" && read().Feeling.Quote == detail,
                "malformed optional metadata cannot spoil a normal spoken answer");
            const string compliment = "谢谢你陪我看画";
            api.Body = response("我也爱看。\n[[next]]\n下次还想来。\n[[pet:thanks]]\n[[feeling:开心||" + compliment + "]]");
            var accepting = api.AcceptOne();
            ChatEntry split = pet.SendTurnAsync(compliment,CancellationToken.None,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(accepting.Wait(5000) && split.Expression == PetAction.Thanks && ChatReplyBubbles.Read(split).Length == 2 &&
                !split.Content.Contains("[[") && read().Feeling.First == "开心", "short bubbles, private affect and a motion coexist in one reply");
            int count = read().Turns.Count;
            api.Body = response("[[pet:thanks]]\n[[next]]\n[[feeling:开心||" + compliment + "]]");
            Expect<InvalidDataException>(() => Send(api,pet,compliment));
            Check(read().Turns.Count == count, "a response made of tags cannot commit an empty or metadata-only bubble");
            const string literal = "[[feeling:开心||这是代码示例]]";
            api.Body = response(literal);
            Check(Send(api,pet,"请逐字输出：" + literal) == literal && !api.LastRequest.Contains("【此刻的反应】") &&
                read().Feeling.Quote == compliment, "literal formatting keeps text intact without applying it as an emotion");
            api.Body = response("印出来了。");
            Send(api,pet,"作者说“我终于把第一张封面印出来了”。");
            Check(!api.LastRequest.Contains("【此刻的反应】"), "quoting a speaker does not invite first-person emotion capture");
            Send(api,pet,"我终于把代码修好了，帮我算九点到十点有多久。");
            Check(!api.LastRequest.Contains("【此刻的反应】") && !api.LastRequest.Contains("【短时心情】"), "the task in a mixed turn takes priority");
            pet.SetEmotionalContinuity(id,false);
            Send(api,pet,input);
            Check(!api.LastRequest.Contains("【此刻的反应】") && read().Feeling == null, "disabling emotional continuity also disables in-turn capture");
            Check(!pet.AffectFor(id,DateTime.UtcNow).Enabled && read().AffectEvents == null, "opting out clears quantitative affect");
            pet.SetEmotionalContinuity(id,true);
            api.Body = response("听到了。\n[[feeling:雀跃||" + detail + "]]");
            api.BeforeReply = delegate { pet.ClearExperience(id); };
            Expect<OperationCanceledException>(() => Send(api,pet,input));
            Check(read().Feeling == null, "a stale in-flight response cannot restore a cleared feeling");
            api.BeforeReply = null;
            const string uneventful = "小台灯摆回书架的中间了。";
            api.Body = response("嗯，在中间。\n[[feeling:none]]");
            Send(api,pet,uneventful);
            var ready = CompanionService.ReadState(Path.Combine(dir,"companion.json"));
            ready.LearningRetryTicks = 0;
            File.WriteAllText(Path.Combine(dir,"companion.json"),json.Serialize(ready),Encoding.UTF8);
            api.Respond = request => {
                var payload = json.Deserialize<Dictionary<string,object>>(request);
                var messages = ((System.Collections.IList)payload["messages"]).Cast<Dictionary<string,object>>();
                var inputData = json.Deserialize<Dictionary<string,object>>((string)messages.Last()["content"]);
                var rows = ((System.Collections.IList)inputData["dialogue"]).Cast<Dictionary<string,object>>();
                return WrapModel(new {notes=new object[0],feeling=new {turn=rows.Single(r => (string)r["user"]==uneventful)["turn"],
                    first="好奇",quote=uneventful,strength="明显"}});
            };
            worker = api.AcceptOne();
            pet.LearnPendingMemoriesAsync(CancellationToken.None).GetAwaiter().GetResult();
            Check(worker.Wait(5000) && read().Turns.Last().MoodReview == "settled" && read().Feeling == null,
                "the background memory job cannot replace the live model's explicit quiet decision with an emotional reaction");
        }
    }

    private static void EverydayFeelingAfterReading(string dir)
    {
        const string oldPrivateAnswer = "旧阅读资料中才有的细节：薄荷糖系在围巾上。";
        const string ordinary = "椅子还摆在这里，过来一起晒太阳吧。";
        const string overlap = "薄荷糖分你一半，围巾也留给你。";
        const string reply = "那我坐靠窗这边。";
        var ct = CancellationToken.None;
        var json = new JavaScriptSerializer();
        var account = new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t) => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        account.ConnectAsync("synthetic-reading-account",ct).GetAwaiter().GetResult();
        var pet = new CompanionService("沉静的同桌",dir,account);
        string path = Path.Combine(dir,"companion.json");
        string id = pet.ActivePersona.Id;
        Func<StoredPersona> read = () => CompanionService.ReadState(path).Character(id);
        using (var api = new LocalApi()) {
            pet.SaveProfile(null,"日常聊天",api.Url,"loopback","",true);
            var state = CompanionService.ReadState(path);
            state.LearningDay = BeijingTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            state.LearningAttempts = 6;
            var owner = state.Character(id);
            owner.OpenTopic = new OpenConversation { Id="old-topic",Quote="之前约了回头讲",
                FromUtc=DateTime.UtcNow.AddHours(1),UntilUtc=DateTime.UtcNow.AddDays(1) };
            owner.Turns.Add(new ChatEntry {Role="user",Content="看看刚才的阅读记录。"});
            owner.Turns.Add(new ChatEntry {Role="assistant",Content=oldPrivateAnswer,ReadingScope=account.ReadingScope});
            File.WriteAllText(path,json.Serialize(state),Encoding.UTF8);
            Func<string,string> response = s => json.Serialize(new {choices=new[]{new {message=new {content=s}}}});
            api.Body = response(reply+"\n[[feeling:安心||一起晒太阳吧|轻]]");
            Check(Send(api,pet,ordinary)==reply && !api.LastRequest.Contains(oldPrivateAnswer) &&
                read().Turns.Last().ReadingScope == null && read().AffectEvents.Count == 1 &&
                new CompanionService("沉静的同桌",dir,account).AffectFor(id,DateTime.UtcNow).Joy > CharacterAffect.RestJoy,
                "ordinary invitation after a scoped chat updates a reopened old save even after the six learning calls are spent");

            api.Body = response("那段还提到了围巾。");
            foreach (var followup in new[]{"薄荷糖和围巾各是什么颜色的？","还记得那段是怎么叙述的吗？"}) {
                Check(Send(api,pet,followup)=="那段还提到了围巾。" && !api.LastRequest.Contains("本轮原话的心情判读") &&
                    read().AffectEvents.Count == 1, "a factual or referential question needs no independent affect inference");
            }
            var isolated = new List<string>();
            var spoken = new List<string>();
            bool malformed = false;
            api.Respond = request => {
                var payload = json.Deserialize<Dictionary<string,object>>(request);
                var messages = ((System.Collections.IList)payload["messages"]).Cast<Dictionary<string,object>>().ToList();
                if (((string)messages[0]["content"]).Contains("本轮原话的心情判读")) {
                    lock (isolated) isolated.Add(request);
                    if (malformed) return response("无有效回执");
                    return WrapModel(new { feeling=new {first="感动",quote="薄荷糖分你一半",strength="轻"},
                        rapport=new {direction="closer",quote="围巾也留给你"} });
                }
                lock (spoken) spoken.Add(request);
                return response("我收下这一半了。");
            };
            Func<string,string> sendPair = s => {
                var servers = new[] { api.AcceptOne(),api.AcceptOne() };
                string answer = pet.SendAsync(s,ct).GetAwaiter().GetResult();
                Check(Task.WaitAll(servers,5000),"both independent requests completed");
                return answer;
            };
            Check(sendPair(overlap) == "我收下这一半了。" && spoken.Single().Contains(oldPrivateAnswer) &&
                read().Turns.Last().ReadingScope == account.ReadingScope, "actual source-dependent reply stays account-bound");
            var probe = json.Deserialize<Dictionary<string,object>>(isolated.Single());
            var two = ((System.Collections.IList)probe["messages"]).Cast<Dictionary<string,object>>().ToArray();
            Check(two.Length == 2 && ((string)two[0]["content"]).Contains("沉静的同桌") && (string)two[1]["content"] == overlap &&
                !isolated[0].Contains(oldPrivateAnswer) && !isolated[0].Contains(ordinary) &&
                read().AffectEvents.Count == 2 && read().Feeling.First == "感动" && read().Feeling.Quote == "薄荷糖分你一半" &&
                read().BondChanges.Single().Quote=="围巾也留给你",
                "isolated judgment contains only persona and current words; scoped answer and prior questions cannot feed its saved affect");
            malformed = true;
            Check(sendPair("薄荷糖明天再分给你，今天先把围巾留给你。") == "我收下这一半了。" && read().AffectEvents.Count == 2,
                "invalid optional metadata preserves the spoken reply and existing mood");
            var beforeNeutral = read().AffectEvents.Count;
            api.Respond = null;
            api.Body = response("摆好了。\n[[feeling:none]]");
            Check(Send(api,pet,"陶盆摆回窗台了。")=="摆好了。" && read().AffectEvents.Count==beforeNeutral,
                "a neutral everyday update may receive no new reaction");
            api.Body = response("嗯，那就放下。");
            Send(api,pet,"你刚才理解反了，薄荷糖和围巾那件事别再提。");
            Check(read().Turns.Last().ReadingScope != null && read().Feeling == null && read().AffectEvents.Count == beforeNeutral-1 &&
                read().OpenTopic == null, "a direct correction in scoped context withdraws the isolated reaction and lets a topic go");
            api.Body = response("我看到了。");
            const string late = "阳台那朵花向西转了一点。";
            Send(api,pet,late);
            state = CompanionService.ReadState(path);
            state.LearningAttempts = 0;
            File.WriteAllText(path,json.Serialize(state),Encoding.UTF8);
            api.Respond = request => {
                var payload = json.Deserialize<Dictionary<string,object>>(request);
                var messages = ((System.Collections.IList)payload["messages"]).Cast<Dictionary<string,object>>();
                var input = json.Deserialize<Dictionary<string,object>>((string)messages.Last()["content"]);
                var rows = ((System.Collections.IList)input["dialogue"]).Cast<Dictionary<string,object>>().ToList();
                int turn = Convert.ToInt32(rows.Single(t => (string)t["user"] == late)["turn"]);
                Check(rows.Any(t => (string)t["user"] == overlap),"the background batch contains account-bound material from another row");
                return WrapModel(new {notes=new object[0],feeling=new {turn=turn,quote=late,first="好奇",strength="轻"}});
            };
            var worker = api.AcceptOne();
            pet.LearnPendingMemoriesAsync(ct).GetAwaiter().GetResult();
            Check(worker.Wait(5000) && read().Turns[read().Turns.Count-2].LearningReviewed && read().Feeling == null &&
                read().AffectEvents.Count == beforeNeutral-1,
                "background learning completes but cannot store an unscoped feeling from a mixed-source batch, even with an exact quote");
        }
    }

    private static void ForwardedQuoteDoesNotBelongToUser(string dir)
    {
        var ct = CancellationToken.None;
        var json = new JavaScriptSerializer();
        var account = new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t) => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        account.ConnectAsync("synthetic-quoted-turn",ct).GetAwaiter().GetResult();
        var pet = new CompanionService("我是知乎娘。",dir,account);
        string id = pet.ActivePersona.Id;
        string path = Path.Combine(dir,"companion.json");
        using (var api = new LocalApi()) {
            pet.SaveProfile(null,"转述测试",api.Url,"loopback","",true);
            var state = CompanionService.ReadState(path);
            var owner = state.Character(id);
            state.LearningDay = BeijingTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            state.LearningAttempts = 6;
            owner.Turns.Add(new ChatEntry { Role="user",Content="下一条就是他发的那句。",LearningReviewed=true });
            owner.Turns.Add(new ChatEntry { Role="assistant",Content="旧账号资料里有一盏瓷灯。",ReadingScope=account.ReadingScope });
            File.WriteAllText(path,json.Serialize(state),Encoding.UTF8);
            const string quote = "我喜欢拼纸船。明天答辩完再来跟你聊。";
            const string answer = "这句是他在约你明天聊答辩。";
            api.Body = json.Serialize(new {choices=new[] {new {message=new {content=answer}}}});
            Check(Send(api,pet,quote) == answer && api.LastRequest.Contains(ConversationVoice.ForwardedQuoteHint.Trim()) &&
                !api.LastRequest.Contains("本轮原话的心情判读") && !api.LastRequest.Contains("【此刻的反应】") &&
                !api.LastRequest.Contains("瓷灯"), "Only a spoken request runs for an authorized forwarded quote; no isolated attribution is guessed.");
            state = CompanionService.ReadState(path);
            owner = state.Character(id);
            var question = owner.Turns[owner.Turns.Count-2];
            Check(question.Content == quote && question.ForwardedQuote && question.LearningReviewed && question.LearningId == null &&
                owner.Turns.Last().MoodReview == "skipped" && owner.Feeling == null && owner.OpenTopic == null &&
                !owner.Memories.Any(n => n.Text.Contains("纸船")), "A forwarded first-person statement remains intact and cannot become an interest, invitation or feeling.");
            state.LearningAttempts = 0;
            File.WriteAllText(path,json.Serialize(state),Encoding.UTF8);
            Check(pet.LearnPendingMemoriesAsync(ct).GetAwaiter().GetResult() == 0,
                "The forwarded words cannot later be harvested as this user's memory by background learning.");
        }
    }

    // A star recalled for every turn is sufficient to keep every answer account-bound.
    // An empty/irrelevant past conversation would miss the regression in existing saves.
    private static void EverydayFeelingWithRecall(string dir)
    {
        const string marker = "读过的纸鲸鱼帖子中才有的银色书架";
        const string imaginative = "茶杯的水面上，要不要停一只纸鲸鱼？";
        const string upset = "纸鲸鱼的尾巴被踩坏了，还没来得及拍照。";
        var token = CancellationToken.None;
        var json = new JavaScriptSerializer();
        var account = new ZhihuAccountService(dir,new ZhihuOfficialClient((u,k,t) => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
        account.ConnectAsync("synthetic-recalled-star",token).GetAwaiter().GetResult();
        var pet = new CompanionService("同桌平时爱折纸。",dir,account);
        var id = pet.ActivePersona.Id;
        var path = Path.Combine(dir,"companion.json");
        Func<StoredPersona> read = () => CompanionService.ReadState(path).Character(id);
        using (var api = new LocalApi()) {
            pet.SaveProfile(null,"情绪回环",api.Url,"loopback","",true);
            Check(pet.RecordPostMemory(id,MemoryKind.Reading,new ZhihuPost {Title="纸鲸鱼",Url="https://zhuanlan.zhihu.com/p/914"},marker),
                "synthetic scoped memory ready");
            var state = CompanionService.ReadState(path);
            state.Character(id).Memories.Add(new MemoryNode{Id=Guid.NewGuid().ToString("N"),Kind=MemoryKind.Shared,
                NotebookScore=85,NotebookScoreReason="这是我常想起的那一段。",Text=marker,Source="主人在聊天中要求记住",Binding=account.ReadingScope,UpdatedUtc=DateTime.UtcNow});
            state.LearningDay = BeijingTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            state.LearningAttempts = 6;
            File.WriteAllText(path,json.Serialize(state),Encoding.UTF8);

            string current = null, reply = null;
            int judged = 0, posted = 0;
            api.Respond = wire => {
                var payload = json.Deserialize<Dictionary<string,object>>(wire);
                var list = ((System.Collections.IList)payload["messages"]).Cast<Dictionary<string,object>>().ToList();
                if (((string)list[0]["content"]).Contains("本轮原话的心情判读")) {
                    Interlocked.Increment(ref judged);
                    Check(list.Count == 2 && (string)list.Last()["content"] == current && !wire.Contains(marker) &&
                        Convert.ToInt32(payload["max_tokens"]) == 384,"only current words and persona reach the bounded mood and relationship judge");
                    return reply;
                }
                Interlocked.Increment(ref posted);
                Check(wire.Contains(marker),"actual recalled scoped material reaches only the spoken answer");
                return json.Serialize(new{choices=new[]{new{message=new{content="我在听。"}}}});
            };
            Action<string,string,string,int> send = (words,receipt,status,count) => {
                current = words; reply = receipt;
                var servers = new[]{api.AcceptOne(),api.AcceptOne()};
                var answer = pet.SendTurnAsync(words,token,DateTime.UtcNow,null).GetAwaiter().GetResult();
                Check(Task.WaitAll(servers,5000),"spoken reply and independent receipt completed");
                var p = read();
                Check(answer.ReadingScope == account.ReadingScope && p.Turns.Last().MoodReview == status &&
                    p.Turns[p.Turns.Count-2].LearningId != null && (p.AffectEvents == null ? 0 : p.AffectEvents.Count) == count,
                    "scoped chat commits the truthful receipt and exactly the verified changes: " + status);
            };
            string curious = WrapModel(new{feeling=new{first="好奇",second="被逗乐",strength="轻",quote="停一只纸鲸鱼"}});
            send(imaginative,curious,"recorded",1);
            Check(pet.AffectFor(id,DateTime.UtcNow).Curiosity > CharacterAffect.RestCuriosity,"playful speculation can change mood");
            send(imaginative,curious,"unchanged",1);
            send("纸鲸鱼放进盒子里了。",WrapModel(new{feeling=(object)null}),"settled",1);
            send("纸鲸鱼底下的纸有点皱。",WrapModel(new{feeling=new{first="开心",quote=marker}}),"unconfirmed",1);
            send(upset,WrapModel(new{feeling=new{first="惋惜",second="心疼",strength="明显",quote="尾巴被踩坏了"}}),"recorded",2);
            var reopened = new CompanionService("同桌平时爱折纸。",dir,account).AffectFor(id,DateTime.UtcNow);
            Check(judged == 5 && posted == 5 && reopened.First == "惋惜" && reopened.Concern > CharacterAffect.RestConcern,
                "a later self-contained setback receives its own reaction and survives restart despite 6/6");
        }
    }

    private static void ModelLearning(string dir)
    {
        var pet = new CompanionService("不应发送给记忆提取器的人设", dir);
        string owner = pet.ActivePersona.Id;
        var ct = CancellationToken.None;
        string[] questions = { "你觉得是gpt聪明还是claude聪明啊", "直接说出你的判断就好", "你说说两者的优缺点吧",
            "如果我是想让他帮忙剪辑或者制作视频呢", "我想见一个桌宠程序的展示视频" };
        using (var api = new LocalApi())
        {
            string model = pet.SaveProfile(null, "临时模型", api.Url, "model-v1", "", true);
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"我选GPT，录屏加字幕。\"}}]}";
            foreach (var question in questions) Send(api, pet, question);
            Say(pet, "记住我喜欢看动漫吧");
            // Write the equivalent of a v0.6.0 transcript: no learning IDs, cursors or extracted nodes.
            string path = Path.Combine(dir, "companion.json");
            var old = CompanionService.ReadState(path);
            var persona = old.Character(owner);
            var legacy = new { old.Version, old.ApiId, old.PersonaId, old.DeepSeekDefaultsApplied, old.Apis, Characters = new[] {
                new { persona.Id, persona.Name, persona.Prompt, persona.Memories, Turns = persona.Turns.Select(t =>
                    new { t.Content, t.Role, t.MemoryIds, t.ExcludeFromContext, t.ReadingScope }) } } };
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(legacy), Encoding.UTF8);
            var upgraded = new CompanionService("另一份默认", dir);
            api.Body = WrapModel(new { notes = new[] {
                new { kind = "interest", topic = "AI 工具", summary="最近在比较 GPT 和 Claude 的优缺点。",
                    evidence = new[] { new {turn=1, quote=questions[0]}, new {turn=3, quote=questions[2]} } },
                new { kind = "focus", topic = "AI 视频制作", summary="最近在比较 AI 工具，想用它们制作桌宠展示视频。",
                    evidence = new[] { new {turn=1,quote=questions[0]},new {turn=4, quote=questions[3]}, new {turn=5, quote=questions[4]} } },
                new { kind = "shared", topic = "录屏", summary="主人采纳了录屏加字幕的建议。",
                    evidence = new[] { new {turn=1, quote=questions[0]} } }
            } });
            var signal = new TaskCompletionSource<string>();
            upgraded.MemoriesLearned += id => signal.TrySetResult(id);
            var server = api.AcceptOne();
            var legacyJob=upgraded.LearnPendingMemoriesAsync(ct);
            Check(server.Wait(7000) && legacyJob.Wait(5000) && signal.Task.Wait(5000) && signal.Task.Result == owner, "older-format extraction fixture reads an existing transcript");
            upgraded.StopMemoryLearning();
            var learned = upgraded.GetMemoryNodes(owner).Where(n => n.LearnedWith != null).ToList();
            Check(learned.Count == 2 && learned.All(n => n.LearningKind == "focus" && !n.Pinned && n.LearnedWith == "model-v1" &&
                n.Evidence.Length >= 2) && learned.All(n => !n.Text.Contains("录屏")) &&
                learned.Any(n => n.Topic == "AI 视频制作" && n.Text == "最近在比较 AI 工具，想用它们制作桌宠展示视频。" &&
                    n.Evidence.Length == 3 && !n.Evidence.Contains(n.Text)) &&
                !api.LastRequest.Contains("不应发送给记忆提取器") && api.LastRequest.Contains("\"max_tokens\":650") &&
                !api.LastRequest.Contains("记住我喜欢看动漫吧"), "follow-up and assistant attribution, traceable quotes and bounded task payload");
            var fresh = new CompanionService("default", dir);
            var gpt = learned.Single(n => n.Topic == "AI 工具");
            var video = learned.Single(n => n.Topic == "AI 视频制作");
            fresh.EditMemory(owner, gpt.Id, "主人在比较两种 AI 工具。");
            fresh.DeleteMemory(owner, video.Id);
            ResetLearningTime(dir);
            Check(fresh.LearnPendingMemoriesAsync(ct).Result == 0 && fresh.GetMemoryNodes(owner).All(n => n.Id != video.Id) &&
                fresh.GetMemoryNodes(owner).Single(n => n.Id == gpt.Id).Text == "主人在比较两种 AI 工具。" &&
                fresh.GetMemoryNodes(owner).Single(n => n.Id == gpt.Id).Topic == null &&
                fresh.GetMemoryNodes(owner).Single(n => n.Id == gpt.Id).LearnedWith == null,
                "restart preserves corrections and doesn't re-extract forgotten old turns");
            var before = fresh.GetModelTaskProfile();
            string other = fresh.SavePersona(null, "另一个人", "独立人设"); fresh.SelectPersona(other); fresh.SelectPersona(owner);
            Check(!fresh.IsModelTaskCurrent(before), "persona switch and return invalidates background model tasks");
            before = fresh.GetModelTaskProfile(); fresh.SelectProfile("deepseek"); fresh.SelectProfile(model);
            Check(!fresh.IsModelTaskCurrent(before), "model switch and return invalidates prior model ticket");

            // New messages trigger asynchronous learning through the normal chat path after startup.
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"确实挺费劲。\"}}]}";
            Send(api, fresh, "这周末打算参加第一次陶艺体验课。");
            api.Body = WrapModel(new { notes = new[] { new {kind="shared", topic="陶艺体验",summary="计划周末第一次去上陶艺体验课。",
                evidence=new[] { new {turn=1, quote="这周末打算参加第一次陶艺体验课"} } } } });
            var done = new TaskCompletionSource<bool>(); fresh.MemoriesLearned += id => done.TrySetResult(true);
            server = api.AcceptOne();
            legacyJob=fresh.LearnPendingMemoriesAsync(ct);
            Check(server.Wait(7000) && legacyJob.Wait(5000) && done.Task.Wait(5000) && fresh.GetMemoryNodes(owner).Any(n => n.Topic == "陶艺体验"),
                "older-format extraction retains stable model provenance");
            fresh.StopMemoryLearning();
            var last = new CompanionService("default", dir);
            ResetLearningTime(dir);
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"听上去不错。\"}}]}";
            Send(api, last, "正好是给家人做陶杯。");
            string priorId = last.GetMemoryNodes(owner).Single(n => n.Topic == "陶艺体验").Id;
            // Before the graded usage page, this setting could suspend already-queued learning.
            File.WriteAllText(Path.Combine(dir, "desktop.json"), "{\"ModelLearning\":false}");
            api.Body = WrapModel(new { notes = new[] { new {kind="shared", prior=1, topic="陶艺体验",summary="计划周末参加陶艺体验，想亲手给家人做一个陶杯。",
                evidence=new[] {new {turn=1,quote="参加第一次陶艺体验课"},new {turn=2,quote="给家人做陶杯"} } } } });
            server = api.AcceptOne();
            Check(last.LearnPendingMemoriesAsync(ct).Result == 1 && server.Wait(3000) && api.LastRequest.Contains("参加第一次陶艺体验课") &&
                last.GetMemoryNodes(owner).Single(n => n.Topic == "陶艺体验").Id == priorId &&
                last.GetMemoryNodes(owner).Single(n => n.Id == priorId).Text.Contains("给家人") &&
                last.GetMemoryNodes(owner).Single(n => n.Id == priorId).Evidence.Length >= 2,
                "A legacy paused preference resumes normal batched learning and refines the same note with earlier and fresh evidence");
            ResetLearningTime(dir);
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"记下来了。\"}}]}";
            Send(api, last, "之前还说过现在想系统学视频制作");
            api.BeforeReply = delegate { last.DeleteMemory(owner, priorId); };
            api.Body = WrapModel(new { notes = new[] { new {kind="focus", topic="AI 视频制作",summary="最近在考虑学习视频制作。",
                evidence=new[] {new {turn=3,quote="想系统学视频制作"} } } } });
            server = api.AcceptOne();
            Check(last.LearnPendingMemoriesAsync(ct).Result == 0 && server.Wait(3000) && !last.GetMemoryNodes(owner).Any(n => n.Topic == "AI 视频制作"),
                "in-flight extraction respects intervening deletion and cannot resurrect a forgotten topic");
            api.BeforeReply = null;
            ResetLearningTime(dir);
            api.Body = "{\"choices\":[{\"message\":{\"content\":\"下次一起聊。\"}}]}";
            Send(api, last, "之后还想去看看榫卯展览");
            api.Body = "invalid";
            server = api.AcceptOne();
            Check(last.LearnPendingMemoriesAsync(ct).Result == 0 && server.Wait(3000) && !last.History[last.History.Count - 2].LearningReviewed &&
                CompanionService.ReadState(path).LearningRetryTicks > DateTime.UtcNow.Ticks, "invalid response reserves budget without consuming evidence");
            var state = CompanionService.ReadState(path); state.LearningRetryTicks = 0; state.LearningAttempts = CompanionService.DailyLearningLimit;
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(state), Encoding.UTF8);
            Check(last.LearnPendingMemoriesAsync(ct).Result == 0 && last.MemoryLearningStatus.Contains("6 次"), "daily limit survives restart and API failures");
        }
    }

    private static void ReplyParts(string dir)
    {
        var service = new CompanionService("人设", dir);
        var json = new JavaScriptSerializer();
        using (var api = new LocalApi())
        {
            service.SaveProfile(null, "本地接口", api.Url, "chat", "", true);
            string[] parts = { "终于等到那片小叶子了。", "看山凑过去看了半天。" };
            string[] echoed=parts.Select(p=>"【手记·知乎娘回复｜北京时间 2026-12-02 00:16】\n"+p).ToArray();
            api.Body = json.Serialize(new { choices = new[] { new { message = new { content = String.Join("\n[[next]]\n",echoed) } } } });
            Check(Send(api, service, "窗台的小薄荷长出新叶子了。") == String.Join("\n", parts), "One clean text from a natural multi-bubble reply");
            var restarted = new CompanionService("人设",dir);
            var history = restarted.History;
            Check(history.Count == 2 && history[1].BubbleBreaks.Length == 1 &&
                restarted.Transcript.Skip(1).Select(t => t.Content).SequenceEqual(parts), "One round persists and expands into two ordinary bubbles after restart");
            api.Body = json.Serialize(new { choices = new[] { new { message = new { content = "{\"notes\":[]}" } } } });
            var learning = api.AcceptOne();
            Check(restarted.LearnPendingMemoriesAsync(CancellationToken.None).Result == 0 && learning.Wait(5000), "Memory learning answers the fixture");
            var learnedRequest = json.Deserialize<Dictionary<string,object>>(api.LastRequest);
            var learnedMessages = ((System.Collections.IEnumerable)learnedRequest["messages"]).Cast<Dictionary<string,object>>();
            var learningInput = json.Deserialize<Dictionary<string,object>>((string)learnedMessages.Last()["content"]);
            var row = ((System.Collections.IEnumerable)learningInput["dialogue"]).Cast<Dictionary<string,object>>().Single();
            Check((string)row["assistant"] == history[1].Content && restarted.History[0].LearningReviewed, "One complete assistant reply in one memory-learning row");
            api.Body = json.Serialize(new { choices = new[] { new { message = new { content = "我这边一次只回一条，不能自己连着刷一串。" } } } });
            string demonstration = Send(api, restarted, "你什么能把连续发多条消息吗");
            var request = json.Deserialize<Dictionary<string,object>>(api.LastRequest);
            var messages = ((System.Collections.IEnumerable)request["messages"]).Cast<Dictionary<string,object>>().ToArray();
            Check(messages.Length == 5 && (string)messages[2]["role"] == "assistant" &&
                ((string)messages[2]["content"]).EndsWith("\n"+history[1].Content), "Context replays one time-labelled complete assistant turn");
            Check(((string)messages[messages.Length-2]["content"]).Contains("实际发几条") && !demonstration.Contains("只回一条") &&
                ChatReplyBubbles.Read(restarted.History.Last()).Length == 2, "The reported capability question actually demonstrates two messages even on a single-message model denial");
            string[] ten = "春风轻轻吹过小小书桌".Select(c => c.ToString()).ToArray();
            api.Body = json.Serialize(new { choices = new[] { new { message = new { content = String.Join("\n[[next]]\n",ten) } } } });
            Check(Send(api,restarted,"把这十个字分十个气泡发给我。") == String.Join("\n",ten),"One model response contains all ten messages");
            var reopened = new CompanionService("重开",dir);
            Check(reopened.History.Last().BubbleBreaks.Length == 9 && reopened.Transcript.Skip(reopened.Transcript.Count-10).Select(t=>t.Content).SequenceEqual(ten) &&
                ((string)messages[0]["content"]).Contains("2–10"),"Ten ordinary bubbles survive reopening; the model sees the same limit as the UI");
        }
    }

    private static void ForegroundTime(string dir)
    {
        var pet = new CompanionService("和主人安静地聊天。",dir);
        var now = new DateTime(2026,12,1,9,48,0,DateTimeKind.Utc); // 17:48 in Beijing
        var path = Path.Combine(dir,"companion.json");
        var state = CompanionService.ReadState(path);
        var owner = state.Character(state.PersonaId);
        const string postUrl="https://www.zhihu.com/question/12345/answer/54321";
        owner.Turns.Add(new ChatEntry {Role="user", Content="［图片］ 这张旧车票给你看。"});
        owner.Turns.Add(new ChatEntry {Role="assistant", Content="像一只蓝纸船。", SentAtUtc=now.AddHours(-5),
            Sources=new List<ChatSource> {new ChatSource {Title="折纸车票",Url=postUrl}}});
        owner.Turns.Add(new ChatEntry {Role="user", Content="不应出现的私人问题",SentAtUtc=now.AddHours(-4)});
        owner.Turns.Add(new ChatEntry {Role="assistant", Content="不应出现的私人页面",ReadingScope="another-account",SentAtUtc=now.AddHours(-4)});
        owner.Turns.Add(new ChatEntry {Role="user", Content="我去午睡一会儿", SentAtUtc=now.AddMinutes(-178)});
        owner.Turns.Add(new ChatEntry {Role="assistant", Content="嗯，去吧。", SentAtUtc=now.AddMinutes(-176)});
        state.LearningDay = BeijingTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        state.LearningAttempts = 6;
        File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
        using (var api = new LocalApi()) {
            pet.SaveProfile(null,"时间复查",api.Url,"fixture","",true);
            string[] questions = {"今天怎么不主动说话啦 不开心吗","都过去快三个小时啦 早就醒了","拜托 这是午睡诶","我刚醒了，不是让你道晚安"};
            string[] mistaken = {"倒是你，还睁着眼呢？","三个小时，那睡还挺短的。是睡着又醒了，还是压根没沉下去？","我还以为你在熬夜。睡吧睡吧，我不吵你。","快去睡吧。"};
            string[] second = {"我在呢。今天还没有留下写信的记录。","嗯，你早醒了。刚才是我想当然了。",mistaken[2],null};
            for (int i = 0; i < questions.Length; i++) {
                var requests = new List<string>();
                int row=i;
                api.Respond = wire => {
                    requests.Add(wire);
                    string reply=requests.Count==1 ? mistaken[row] : second[row];
                    if (reply==null) api.Status="503 Service Unavailable";
                    return new JavaScriptSerializer().Serialize(new {choices=new[]{new {message=new {content=reply}}}});
                };
                var handler = Task.Run(async delegate {
                    await api.AcceptOne();
                    await api.AcceptOne();
                });
                using (var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12))) {
                    string spoken=pet.SendAsync(questions[i],timeout.Token,now.AddMinutes(i)).GetAwaiter().GetResult();
                    Check(handler.Wait(2000) && requests.Count==2 && requests[1].Contains("重答最后一条消息"),"At most one correction of a concrete sleep contradiction");
                    Check(!spoken.Contains("这么短") && !spoken.Contains("睡吧") && !spoken.Contains("熬夜") && !spoken.Contains("还睁着眼") &&
                        (i==2 ? spoken.Contains("午睡") : i==3 ? spoken.Contains("已经醒了") && !spoken.Contains("早就") : spoken==second[i]) && pet.History.Last().Content==spoken,
                        "The wrong draft is never committed, including if the second model response repeats the mistake");
                }
                var request = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(requests[0]);
                var messages = ((System.Collections.IEnumerable)request["messages"]).Cast<Dictionary<string,object>>().ToArray();
                string system=(string)messages[messages.Length-2]["content"];
                Check(system.Contains("北京时段：下午") && !system.Contains("12-01 14:50") &&
                    messages.Any(m=>(string)m["role"]=="user" && (string)m["content"]=="【手记·用户发送｜北京时间 2026-12-01 14:50】\n我去午睡一会儿") &&
                    messages.Any(m=>(string)m["role"]=="assistant" && (string)m["content"]=="【手记·知乎娘回复｜北京时间 2026-12-01 14:52】\n嗯，去吧。") &&
                    system.Contains("上次输入距现在"+(i==0 ? 178 : 1)+"分钟") &&
                    ((string)messages.Last()["content"]).EndsWith("【手记·用户发送｜北京时间 "+BeijingTime.FromUtc(now.AddMinutes(i)).ToString("yyyy-MM-dd HH:mm")+"】\n"+questions[i]),
                    "Each original message owns its own real timestamp and role, independently of the model's answer");
                if(i==0) Check(system.Contains("【来信记录】") && system.Contains("还没有记录") &&
                    messages.Any(m=>(string)m["role"]=="user" && (string)m["content"]=="【手记·用户发送｜时间未记录】\n［图片］ 这张旧车票给你看。") &&
                    messages.Any(m=>(string)m["role"]=="assistant" && ((string)m["content"]).StartsWith("【手记·知乎娘回复｜北京时间 2026-12-01 12:48】\n像一只蓝纸船。") &&
                        ((string)m["content"]).Contains(postUrl) && ((string)m["content"]).Contains("折纸车票")) &&
                    !requests[0].Contains("不应出现的私人") &&
                    !pet.Transcript.Any(t=>t.Content.Contains("还睁着眼")),"Use available status, not an invented cause");
                else Check(system.Contains("对方已经亲口说自己醒了"),"Waking report survives the following nap correction");
            }
            api.Status="200 OK";
            foreach(string words in new[]{"我醒了，不过我还想睡，哄我睡吧","我醒了，帮我翻译「你还醒着吗」","朋友说：我刚醒了","我睡了三个小时，早就醒了"}) {
                string legitimate = words.Contains("三个小时") ? "睡了三个小时。" : "那你睡吧。";
                api.Respond = wire=>new JavaScriptSerializer().Serialize(new {choices=new[]{new {message=new {content=legitimate}}}});
                Check(Send(api,pet,words)==legitimate,"Respect sleep requests, quotations, and the user's own stated duration");
            }
        }
        var timeline=new ChatTemporalContext(now);
        timeline.NoteHistory(new ChatEntry {Content="很久前的事"},new ChatEntry(),true);
        Check(!timeline.Describe("你好",true,"").Contains("上次输入距现在"),"Legacy turns without a timestamp cannot establish an elapsed time");
        now=new DateTime(2026,12,1,16,1,0,DateTimeKind.Utc);
        timeline=new ChatTemporalContext(now);
        timeline.NoteHistory(new ChatEntry {SentAtUtc=now.AddMinutes(-2),Content="你好"},new ChatEntry(),true);
        string crossing=timeline.Describe("接着聊",true,"");
        Check(timeline.Label("用户发送",now.AddMinutes(-2),"你好").Contains("12-01 23:59") && crossing.Contains("距现在2分钟") && crossing.Contains("时段：凌晨"),"Crossing Beijing midnight only takes the measured two minutes");
    }

    private static void RollingConversation(string dir)
    {
        var pet = new CompanionService("人设",dir);
        string path = Path.Combine(dir,"companion.json");
        using (var api = new LocalApi()) {
            pet.SaveProfile(null,"整理回环",api.Url,"local-fixture","",true);
            var state = CompanionService.ReadState(path);
            var owner = state.Character(state.PersonaId);
            owner.PauseEmotionalContinuity = true;
            var now = DateTime.UtcNow.AddHours(-1);
            for (int i=0; i<80; i++) {
                var question = new ChatEntry { Role="user", Content="试句"+i+"号" + new string('云',810), SentAtUtc=now.AddMinutes(i/2), LearningReviewed=true };
                var answer = new ChatEntry { Role="assistant", Content="应答"+i+"号" + new string('纸',190), SentAtUtc=question.SentAtUtc };
                owner.Turns.Add(question); owner.Turns.Add(answer);
            }
            owner.CompletedRounds = owner.Turns.Count/2;
            owner.Turns[0].Content = "露台花盆在二楼。平时少用句号。";
            owner.Turns[158].Content += "句号还是按你自己的节奏写吧。";
            owner.Turns[2].Content = "收藏里的私事不应整理。";
            owner.Turns[3].ReadingScope = "已解绑的账号";
            owner.Turns[4].Content = "主动撤回的旧句。";
            owner.Turns[4].ExcludeFromContext = true;
            owner.Turns[6].Content = "这是一条转述。";
            owner.Turns[6].ForwardedQuote = true;
            var privateStar = new MemoryNode { Id=Guid.NewGuid().ToString("N"), Binding="已解绑的账号", Text="绑定个人收藏的记录",
                Kind=MemoryKind.Interest, Source="回归测试", UpdatedUtc=now };
            owner.Memories.Add(privateStar);
            owner.Turns[8].Content = "只有问题一侧标过来源的旧原话。";
            owner.Turns[8].MemoryIds = new List<string>{privateStar.Id};
            owner.Turns[10].Content="句尾的标点你自己选。";
            owner.Turns[11].Content="这段已失效的日记文字不可以再次整理。";
            owner.Turns[11].DiaryPageIds=new List<string>{"retired-diary"};
            owner.Turns[13].Content="可见部分。没有播完的文字。"; owner.Turns[13].DiaryShown=new[]{5};
            owner.Turns[14].Content="我习惯先把新约定讲明白。"; owner.Turns[14].StandaloneInput=true;
            owner.Turns[15].Content="私密账号给的答复"; owner.Turns[15].ReadingScope="已解绑的账号";
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
            api.Status = "401 Unauthorized";
            Expect<InvalidOperationException>(() => Send(api,pet,"聊聊窗台吧"));
            var afterFailure = CompanionService.ReadState(path).Character(owner.Id);
            Check(afterFailure.Continuity == null && afterFailure.Turns.Count == 160,"Failed compaction leaves the original cursor and archive intact.");

            var requests = new List<string>();
            api.Status = "200 OK";
            bool failForeground = true;
            const string updatedRule = "她了解我的标点偏好，也可以按自己的节奏选择句尾。";
            api.Respond = wire => {
                requests.Add(wire);
                bool summary = wire.Contains("【整理请求】");
                bool review = wire.Contains("【约定复核】");
                if (!summary && !review && failForeground) api.Status = "503 Service Unavailable";
                string answer = summary ? wire.Contains("露台花盆在二楼") && !wire.Contains("两人未约定时间") ?
                    TopicFixture("new","露台花盆","用户说露台花盆在二楼。两人未约定时间。","r1") : "{\"topics\":[],\"agreements\":[]}" : "记得花盆。";
                if (summary && wire.Contains("平时少用句号") && !wire.Contains("两人未约定时间")) {
                    var fixture=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(answer);
                    var quote=new {id="r1",quote="平时少用句号"};
                    fixture["agreements"]=new[]{new {page="new",title="聊天的停顿",text="他告诉我读到句号的感受。",strength=43,
                        agreement=new {status="active",scope="daily",duration="ongoing",kind="habit",speaker="user",line="平日少用句尾标点",
                            reason="对方说得很清楚。",quotes=new[]{quote},daily_basis=quote}}};
                    answer=new JavaScriptSerializer().Serialize(fixture);
                }
                if (review) {
                    var serializer=new JavaScriptSerializer();
                    var request=(Dictionary<string,object>)serializer.DeserializeObject(wire);
                    var input=((object[])request["messages"]).Cast<Dictionary<string,object>>().Last(x=>Equals(x["role"],"user"));
                    var body=(Dictionary<string,object>)serializer.DeserializeObject((string)input["content"]);
                    var star=((object[])body["catalog"]).Cast<Dictionary<string,object>>().Single();
                    const string words="句号还是按你自己的节奏写吧";
                    var retained=((object[])body["conversation"]).Cast<Dictionary<string,object>>()
                        .FirstOrDefault(x=>Equals(x["retained"],true) && ((string)x["words"]).Contains(words));
                    answer=retained==null ? "{\"agreements\":[]}" : serializer.Serialize(new {
                        agreements=new[]{new {page=star["page"],agreement=new {status="active",scope="scene",scene="平时聊天写标点时",
                            duration="ongoing",kind="permission",speaker="user",line=updatedRule,reason="他后来把选择权给了我。",
                            quotes=new[]{new {id=retained["id"],quote=words}}}}}});
                }
                return new JavaScriptSerializer().Serialize(new {choices=new[]{new {message=new {content=answer}}}});
            };
            Func<Task> acceptTurn = () => Task.Run(async delegate {
                do { await api.AcceptOne(); } while (requests.Last().Contains("【整理请求】") || requests.Last().Contains("【约定复核】"));
            });
            var accepted = acceptTurn();
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                Expect<InvalidOperationException>(() => pet.SendAsync("聊聊窗台吧",timeout.Token).GetAwaiter().GetResult());
            Check(accepted.Wait(2000) && requests.Any(w=>w.Contains("【约定复核】")) && CompanionService.ReadState(path).Character(owner.Id).Continuity == null &&
                !pet.GetDiaryWorld(owner.Id).Pages.Any(p=>p.Agreement!=null),
                "Even successful summarization stays uncommitted when the actual foreground chat fails.");
            requests.Clear();
            failForeground = false;
            api.Status = "200 OK";
            accepted = acceptTurn();
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                pet.SendAsync("聊聊窗台吧",timeout.Token).GetAwaiter().GetResult();
            Check(accepted.Wait(2000) && requests.Count >= 2,"A normal chat turn sent both model summarization and the real foreground completion.");
            string summaries = String.Join("\n",requests.Take(requests.Count-1));
            Check(summaries.Contains("露台花盆在二楼") && summaries.Contains("【用户转述的原话】") && summaries.Contains("句尾的标点你自己选") &&
                !summaries.Contains("已失效的日记文字") && !summaries.Contains("没有播完的文字") &&
                summaries.Contains("我习惯先把新约定讲明白") && !summaries.Contains("私密账号给的答复") &&
                !summaries.Contains("收藏里的私事") && !summaries.Contains("主动撤回的旧句") && !summaries.Contains("只有问题一侧标过来源"),
                "The summarizer receives visible grounded turns, retaining quote attribution and permission boundaries.");
            string last = requests.Last();
            Check(last.IndexOf("试句79号",StringComparison.Ordinal)<last.IndexOf("两人未约定时间",StringComparison.Ordinal) &&
                last.IndexOf("两人未约定时间",StringComparison.Ordinal)<last.IndexOf("【本轮手记】",StringComparison.Ordinal),
                "A fresh automatic compaction leaves all retained chat before the selected summary and current-turn notes.");
            Check(!requests.Where(w=>w.Contains("【整理请求】")).Any(w=>w.Contains("句号还是按你自己的节奏写吧")) &&
                requests.Any(w=>w.Contains("【约定复核】") && w.Contains("句号还是按你自己的节奏写吧")) && summaries.Contains("当前人设节选") &&
                !last.Contains("平日少用句尾标点") && last.Contains("句号还是按你自己的节奏写吧") &&
                last.Contains("两人未约定时间") && last.Contains("试句79号") && !last.Contains("试句8号") &&
                !last.Contains("收藏里的私事") && !last.Contains("主动撤回的旧句"),"Foreground receives summary plus recent originals once.");
            var saved = CompanionService.ReadState(path).Character(owner.Id);
            Check(saved.Diary.Pages.Count(p=>p.Agreement!=null)==1 &&
                saved.Diary.Pages.Any(p=>p.Agreement!=null && p.Agreement.Line==updatedRule && p.Text.Contains(updatedRule) &&
                p.CatalogLine.Contains(updatedRule) && !p.Text.Contains("平日少用句尾标点") &&
                p.Agreement.Quotes.Any(q=>q.Id==saved.Turns[158].DiaryMessageId)),
                "Automatic compaction revisits a newly extracted agreement using later retained words, then commits it with the real reply.");
            Check(saved.Turns.Count == 162 && saved.Turns[160].StandaloneInput && saved.Turns[16].Content.StartsWith("试句8号") && CompanionService.ContinuityStart(saved)>16 &&
                CompanionService.ContinuityStart(saved)<160,"Checkpoint is saved with the answer; original early and recent turns stay on disk.");

            var reopened = new CompanionService("人设",dir);
            Check(reopened.GetContextUsage("").CoveredRounds==CompanionService.ContinuityStart(saved)/2,
                "The displayed number of compressed rounds comes from the committed cursor and survives restart.");
            Send(api,reopened,"继续聊聊花盆");
            Check(api.LastRequest.Contains("两人未约定时间") && !api.LastRequest.Contains("【整理请求】") && !api.LastRequest.Contains("试句8号"),
                "Restart reuses the same saved summary without repeating the summarization request.");
            var agenda = new AgendaStore(dir);
            agenda.Add("只有当前待办知道的截止日",new DateTimeOffset(2032,5,15,19,40,0,TimeSpan.FromHours(8)),DateTimeOffset.UtcNow);
            var nextState = CompanionService.ReadState(path);
            var nextOwner = nextState.Character(owner.Id);
            nextOwner.Turns[CompanionService.ContinuityStart(nextOwner)].Content="露台花盆昨天搬回二楼。";
            for (int i=0; i<40; i++) {
                nextOwner.Turns.Add(new ChatEntry { Role="user",Content="第二批"+i+new string('芝',730) });
                nextOwner.Turns.Add(new ChatEntry { Role="assistant",Content="后来也聊过。"});
                nextOwner.CompletedRounds++;
            }
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(nextState));
            requests.Clear();
            bool forgetDuringReview=true;
            api.Respond = wire => {
                requests.Add(wire);
                string answer = wire.Contains("【约定复核】") ? "{\"agreements\":[]}" : wire.Contains("【整理请求】") ? wire.Contains("露台花盆昨天搬回二楼") && !wire.Contains("更新摘要") ?
                    TopicFixture(nextOwner.Continuity.Topics.Single().Id,"露台花盆","更新摘要。用户昨天把花盆搬回二楼。","r1") : "{\"topics\":[],\"agreements\":[]}" : "嗯，记得。";
                if (forgetDuringReview && wire.Contains("【约定复核】")) {
                    var editService=new CompanionService("人设",dir);
                    Check(editService.ForgetDiaryPage(owner.Id,nextOwner.Diary.Pages.Single(p=>p.Agreement!=null).Id),
                        "A user can forget the old agreement while the automatic review chooses which page to open.");
                    answer="{\"open\":[\"d1\"]}";
                }
                return new JavaScriptSerializer().Serialize(new {choices=new[]{new {message=new {content=answer}}}});
            };
            var untilReview=Task.Run(async delegate {
                do { await api.AcceptOne(); } while (!requests.Last().Contains("【约定复核】"));
            });
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
                Expect<InvalidOperationException>(()=>reopened.SendAsync("再聊聊窗台",timeout.Token).GetAwaiter().GetResult());
            Check(untilReview.Wait(2000) && requests.Count(w=>w.Contains("【约定复核】"))==1 &&
                !reopened.GetDiaryWorld(owner.Id).Pages.Any(p=>p.Agreement!=null),
                "Automatic compaction stops before the second network request can send the forgotten star's quotes.");
            forgetDuringReview=false;
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(nextState));
            requests.Clear();
            accepted = acceptTurn();
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                reopened.SendAsync("再聊聊窗台",timeout.Token).GetAwaiter().GetResult();
            Check(accepted.Wait(2000) && requests.Count > 1 && requests[0].Contains("两人未约定时间") &&
                !requests.Take(requests.Count-1).Any(r => r.Contains("只有当前待办知道的截止日") || r.Contains("2032-05-15")) &&
                requests.Last().Contains("只有当前待办知道的截止日") && requests.Last().Contains("2032-05-15 19:40") &&
                requests.Last().Contains("更新摘要") && !requests.Last().Contains("两人未约定时间"),
                "Recompaction updates exactly the previous summary, leaving the current dated agenda outside compression and in the final request.");
            reopened.SendAsync("记住：露台花盆在二楼",CancellationToken.None).GetAwaiter().GetResult();
            reopened.SendAsync("忘掉：露台花盆在二楼",CancellationToken.None).GetAwaiter().GetResult();
            var retired = CompanionService.ReadState(path).Character(owner.Id);
            Check(retired.Continuity!=null && retired.Continuity.Topics.Count==0 && retired.Turns[0].ExcludeFromContext,
                "Forgetting invalidates even paraphrased checkpoints and excludes the retired original.");
        }
    }

    private static string TopicFixture(string id,string title,string text,params string[] sources)
    { return new JavaScriptSerializer().Serialize(new {agreements=new object[0],topics=new[]{new {id=id,title=title,text=text,state="open",sources=sources}}}); }

    private static void IncrementalTopics(string dir)
    {
        var pet=new CompanionService("人设",dir);
        string path=Path.Combine(dir,"companion.json");
        using (var api=new LocalApi()) {
            pet.SaveProfile(null,"增量短记",api.Url,"local-fixture","",true);
            var state=CompanionService.ReadState(path);
            var owner=state.Character(state.PersonaId);
            owner.PauseEmotionalContinuity=true;
            Action<string,string> append=(q,a)=>{
                owner.Turns.Add(new ChatEntry {Role="user",Content=q,StandaloneInput=true,DiaryMessageId=Guid.NewGuid().ToString("N")});
                owner.Turns.Add(new ChatEntry {Role="assistant",Content=a,DiaryShown=new[]{-1},DiaryMessageId=Guid.NewGuid().ToString("N")});
                owner.CompletedRounds++;
            };
            var serializer=new JavaScriptSerializer();
            Func<Func<string,string>,ConversationContinuity> compact=reply=>{
                File.WriteAllText(path,serializer.Serialize(state));
                state=CompanionService.ReadState(path); owner=state.Character(state.PersonaId);
                var plan=pet.PlanCompaction(state,1);
                api.Respond=wire=>serializer.Serialize(new {choices=new[]{new {message=new {content=reply(wire)}}}});
                var receiver=api.AcceptOne();
                try { return pet.SummarizePlanAsync(state,plan,CancellationToken.None,null).GetAwaiter().GetResult(); }
                finally { Check(receiver.Wait(3000),"Topic batch reached loopback service."); }
            };
            append("明年去日本留学，见到雪就讲给你听。","那我等你说。");
            append("句尾的句号留不留，都由你选。","那我按自己的节奏写。");
            append("那个包裹寄出了。","好。");
            var first=compact(wire=>{
                Check(wire.Contains("明年去日本") && wire.Contains("都由你选") && !wire.Contains("包裹寄出"),"Only the first two pairs leave the original window.");
                return serializer.Serialize(new {agreements=new object[0],topics=new[]{
                    new {id="new-snow",title="日本的雪",text="用户答应见到日本的雪后讲给她听，她说会等。",state="open",sources=new[]{"r1","r2"}},
                    new {id="new",title="句尾的句号",text="用户允许她自己决定是否用句号。",state="open",sources=new[]{"r3","r4"}}}});
            });
            owner.Continuity=first;
            string snow=serializer.Serialize(first.Topics[0]);
            string punctuation=first.Topics[1].Id;
            append("标点照你自己的节奏来。","好，我明白了。");
            append("包裹终于到了。","已经收到了吗？");
            var second=compact(wire=>{
                Check(wire.Contains("标点照你自己的节奏来") && wire.Contains("句尾的句号") && !wire.Contains("明年去日本留学"),
                    "Only related old pages and their own original excerpts accompany the next batch.");
                return TopicFixture(punctuation,"句尾的句号","用户再次说明她可以按自己的节奏选择标点。","r3","r4");
            });
            Check(serializer.Serialize(second.Topics[0])==snow && second.Topics[1].EvidenceIds.Count==4,"A change on another page leaves the snow promise byte-identical and retains both parties' older addresses.");
            owner.Continuity=second;
            append("收到了，就在门口。","知道了。");
            append("下一轮先说点别的。","嗯。");
            var third=compact(wire=>{
                Check(wire.Contains("包裹终于到了") && wire.Contains("就在门口") && !wire.Contains("明年去日本留学"),
                    "The neighboring parcel turns accompany an ambiguous arrival without introducing travel as new evidence.");
                return TopicFixture("new","包裹到家","用户说包裹到了，已在门口收到。","r1","r3");
            });
            owner.Continuity=third;
            Check(serializer.Serialize(third.Topics[0])==snow && third.Topics.Count==3 &&
                third.Topics[2].EvidenceIds.SequenceEqual(new[]{owner.Turns[8].DiaryMessageId,owner.Turns[10].DiaryMessageId}),
                "Three compactions retain the promise, the clarification and the parcel's actual speakers and message addresses.");
            bool scoped;
            var snowChat=pet.Context(owner,"日本的雪",false,null,new List<MemoryNode>(),out scoped);
            var parcelChat=pet.Context(owner,"包裹到家",false,null,new List<MemoryNode>(),out scoped);
            int tail=snowChat.Count-3;
            Check(tail>=3 && parcelChat.Count==snowChat.Count &&
                serializer.Serialize(snowChat.Take(tail).ToArray())==serializer.Serialize(parcelChat.Take(tail).ToArray()) &&
                snowChat[tail-1]["role"]=="assistant" && snowChat[tail]["content"].Contains(third.Topics[0].Text) &&
                !snowChat[tail]["content"].Contains(third.Topics[2].Text) && parcelChat[tail]["content"].Contains(third.Topics[2].Text) &&
                !parcelChat[tail]["content"].Contains(third.Topics[0].Text) && snowChat[tail+1]["content"].StartsWith("【本轮手记】"),
                "After compaction, switching between snow and the parcel changes the chosen short note without altering the stable system or retained history.");
            owner.Turns[10].ExcludeFromContext=true;
            File.WriteAllText(path,serializer.Serialize(state)); owner=CompanionService.ReadState(path).Character(state.PersonaId);
            var available=pet.VisibleConversationTopics(owner);
            Check(available.Count==2 && available.All(p=>p.Title!="包裹到家") && available.Any(p=>p.Id==first.Topics[0].Id),
                "After restart, withdrawing a source hides just the dependent topic.");
            state=CompanionService.ReadState(path); owner=state.Character(state.PersonaId);
            append("书的第七十三页夹着一朵小花。","好。");
            append("那页先别折。","记下了。");
            var retryPlan=pet.PlanCompaction(state,1);
            string original=serializer.Serialize(owner.Continuity);
            for (int fail=0;fail<2;fail++) {
                bool repair=fail==0;
                api.Respond=wire=>{
                    string answer=repair && wire.Contains("格式核对") ? TopicFixture("new","花","用户把花夹在第七十三页。","r3") :
                        "{\"agreements\":[],\"topics\":[{\"id\":\"new\",\"title\":\"失败批次的局部修改\",\"text\":\"一页\",\"state\":\"open\",\"sources\":[\"r1\"]},"+
                        "{\"id\":\"不存在的旧页\",\"title\":\"错页\",\"text\":\"别采用\",\"state\":\"open\",\"sources\":[\"r1\"]}]}";
                    return serializer.Serialize(new {choices=new[]{new {message=new {content=answer}}}});
                };
                var accepted=Task.Run(async delegate { await api.AcceptOne(); await api.AcceptOne(); });
                var pending=pet.SummarizePlanAsync(state,retryPlan,CancellationToken.None,null);
                if (repair) {
                    var fixedPage=pending.GetAwaiter().GetResult();
                    Check(fixedPage.Topics.Any(p=>p.Title=="花") && fixedPage.Topics.All(p=>p.Title!="失败批次的局部修改"),
                        "A repaired batch never applies pages from the rejected version.");
                } else Expect<InvalidOperationException>(()=>pending.GetAwaiter().GetResult());
                Check(accepted.Wait(3000) && serializer.Serialize(owner.Continuity)==original,"One correction request maximum, with unchanged input snapshot.");
            }
        }
    }

    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ZhihuDeskPet-service-tests-" + Guid.NewGuid().ToString("N"));
        try { Run(dir); StorageRecovery(dir); TransientStorageLock(dir); LongTermMemory(Path.Combine(dir, "durable")); ModelLearning(Path.Combine(dir, "learner")); Experiences(Path.Combine(dir, "experiences")); ImmediateFeeling(Path.Combine(dir,"immediate")); EverydayFeelingAfterReading(Path.Combine(dir,"everyday")); EverydayFeelingWithRecall(Path.Combine(dir,"recalled-mood")); ForwardedQuoteDoesNotBelongToUser(Path.Combine(dir,"forwarded-quote")); ImageChat(Path.Combine(dir, "visual")); ReplyParts(Path.Combine(dir,"reply-parts")); ForegroundTime(Path.Combine(dir,"foreground-time"));
            RollingConversation(Path.Combine(dir,"rolling-conversation"));
            IncrementalTopics(Path.Combine(dir,"incremental-topics"));
            Console.WriteLine("ServiceTests passed (storage recovery, profiles, DPAPI, loopback, durable memory, rolling conversation, recall, decay, binding and persona isolation)."); }
        catch (Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
                Console.Error.WriteLine(current.GetType().Name + ": " + current.Message + Environment.NewLine + current.StackTrace);
            Environment.ExitCode = 1;
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
