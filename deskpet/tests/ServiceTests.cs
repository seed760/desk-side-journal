using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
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

    private static void Run(string dir)
    {
        var service = new CompanionService("角色甲的提示词", dir);
        string first = service.ActivePersona.Id;
        Check(service.ActiveProfile.Model == "zhida-fast-1p5" && !service.ActiveProfile.HasKey, "Zhihu preset");
        Expect<InvalidOperationException>(() => service.SendAsync("测试", CancellationToken.None).GetAwaiter().GetResult());
        Expect<ArgumentException>(() => service.SaveProfile(null, "不安全地址", "http://example.com/v1", "x", ""));
        Expect<ArgumentException>(() => service.SaveProfile(null, "含凭据地址", "https://user@example.com/v1", "x", ""));
        string second = service.SavePersona(null, "角色乙", "角色乙的提示词");
        using (var api = new LocalApi())
        {
            string profile = service.SaveProfile(null, "本地测试", api.Url, "local-model", "test-local-key");
            service.SelectProfile(profile);
            Check(service.ActiveProfile.HasKey, "encrypted key saved");
            string file = Path.Combine(dir, "companion.json");
            Check(!File.ReadAllText(file).Contains("test-local-key"), "no plaintext key on disk");
            Expect<ArgumentException>(() => service.SaveProfile(profile, "changed", "https://example.org/v1", "m", null));
            Check(service.ActiveProfile.BaseUrl == api.Url, "rejected edit not persisted");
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
            Check(service.ActiveProfile.Name == "知乎直答" && service.Personas.Count == 1, "delete and fallback");
            Expect<InvalidOperationException>(() => service.DeletePersona(second));
            File.WriteAllText(file, "{invalid-json");
            Expect<InvalidDataException>(() => new CompanionService("default", dir));
            Check(File.ReadAllText(file) == "{invalid-json", "corrupt state preserved");
        }
    }

    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ZhihuDeskPet-service-tests-" + Guid.NewGuid().ToString("N"));
        try { Run(dir); Console.WriteLine("ServiceTests passed (storage, profiles, DPAPI, loopback chat, memory, limits, errors)."); }
        catch (Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
                Console.Error.WriteLine(current.GetType().Name + ": " + current.Message);
            Environment.ExitCode = 1;
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
