using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ZhihuChatTests
    {
        const string TestKey = "fake-zhihu-chat-test";
        static void Check(bool value, string message) { if (!value) throw new Exception(message); }

        static string Feed(Uri endpoint, string key, CancellationToken token)
        {
            Check(key == TestKey, "Official request uses its own test credential");
            token.ThrowIfCancellationRequested();
            object rows = endpoint.AbsolutePath.EndsWith("/favlists") ? (object)new object[0] :
                Enumerable.Range(1, 4).Select(i => new {
                    Url = "https://www.zhihu.com/question/5/answer/" + i, Title = "阅读方法 " + i,
                    Summary = "收藏摘要", ContentText = "搜索摘要", AuthorName = "搜索作者",
                    Author = new { Name = "收藏作者" }
                });
            return new JavaScriptSerializer().Serialize(new { Code = 0, Data = new { Items = rows } });
        }

        static void Parsing()
        {
            Check(ZhihuChatRequest.Parse("请在我的收藏里找英语阅读").Query == "英语阅读", "Folder query");
            Check(ZhihuChatRequest.Parse("看看我的知乎收藏夹").Action == ZhihuChatAction.Favorites &&
                ZhihuChatRequest.Parse("我最近收藏过哪些帖子？").Query == "", "Browse");
            Check(ZhihuChatRequest.Parse("在我的收藏夹里找关于发酵的文章").Query == "发酵", "Natural keyword lookup");
            Check(ZhihuChatRequest.Parse("去知乎搜：咖啡？").Query == "咖啡", "Site search");
            Check(ZhihuChatRequest.Parse("推荐一篇知乎帖子").Query == "", "Interest based recommendation");
            var topic = ZhihuChatRequest.Parse("给我推荐一篇关于天文学的知乎回答");
            Check(topic.Action == ZhihuChatAction.Recommend && topic.Query == "天文学", "Topic recommendation");
            Check(ZhihuChatRequest.Parse("我最近看了一篇谈论收藏的知乎帖子") == null &&
                ZhihuChatRequest.Parse("你知道推荐算法的原理吗") == null, "Ordinary chat remains ordinary");
        }

        // This fixture is intentionally limited to a single local Chat Completions request.
        static Task<string> Answer(TcpListener server, string choice, Action beforeReply = null)
        {
            return Task.Run(delegate {
                using (var peer = server.AcceptTcpClient())
                using (var stream = peer.GetStream())
                using (var header = new MemoryStream())
                {
                    stream.ReadTimeout = 4000;
                    for (int marker = 0; marker < 4;)
                    {
                        int b = stream.ReadByte();
                        if (b < 0 || header.Length > 12000) throw new InvalidDataException();
                        header.WriteByte((byte)b);
                        marker = b == "\r\n\r\n"[marker] ? marker + 1 : b == '\r' ? 1 : 0;
                    }
                    string headers = Encoding.ASCII.GetString(header.ToArray());
                    if (headers.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        byte[] go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(go, 0, go.Length);
                    }
                    string len = headers.Split('\n').First(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                    byte[] data = new byte[int.Parse(len.Substring(len.IndexOf(':') + 1))];
                    for (int at = 0; at < data.Length;)
                    {
                        int n = stream.Read(data, at, data.Length - at); if (n == 0) throw new EndOfStreamException();
                        at += n;
                    }
                    if (beforeReply != null) beforeReply();
                    byte[] body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {
                        choices = new[] { new { message = new { content = choice } } }
                    }));
                    byte[] start = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " +
                        body.Length + "\r\n\r\n");
                    try { stream.Write(start, 0, start.Length); stream.Write(body, 0, body.Length); }
                    catch (IOException) { if (beforeReply == null) throw; } // Cancelling a request may close its socket.
                    return Encoding.UTF8.GetString(data);
                }
            });
        }

        static IEnumerable<Button> Buttons(DependencyObject root)
        {
            if (root is Button) yield return (Button)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var button in Buttons(VisualTreeHelper.GetChild(root, i))) yield return button;
        }

        static void Links(CompanionService service, Application app)
        {
            var panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false };
            try
            {
                panel.Show(); panel.UpdateLayout();
                Check(Buttons(panel).Any(b => AutomationProperties.GetName(b) == "打开知乎原帖：阅读方法 2"), "Full record has official source");
                var setup = typeof(DeskPanel).GetMethod("InitializeMiniWindow", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                setup.Invoke(panel, null);
                var mini = app.Windows.Cast<Window>().Single(w => w != panel); mini.Opacity = 0;
                panel.OpenMiniChat(new Rect(0, 0, 800, 600), new Rect(32, 240, 170, 230));
                mini.UpdateLayout();
                Check(Buttons(mini).Any(b => AutomationProperties.GetName(b) == "打开知乎原帖：阅读方法 2"), "Mini chat has official source");
            }
            finally { panel.ShutdownPanel(); }
        }

        [STAThread]
        public static int Main()
        {
            try { Run(); return 0; }
            catch (Exception ex)
            {
                for (Exception error = ex; error != null; error = error.InnerException)
                    Console.Error.WriteLine(error.GetType().Name + ": " + error.Message + "\n" + error.StackTrace);
                return 1;
            }
        }

        private static void Run()
        {
            Parsing();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "zhihu-chat-" + Guid.NewGuid().ToString("N"));
            var server = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                var account = new ZhihuAccountService(data, new ZhihuOfficialClient((uri, key, cancel) =>
                    Task.FromResult(Feed(uri, key, cancel))));
                var pet = new CompanionService("PRIVATE-PERSONA", data, account);
                var none = CancellationToken.None;
                try { pet.SendAsync("看看我的收藏", none).GetAwaiter().GetResult(); throw new Exception("Expected connect hint"); }
                catch (InvalidOperationException ex) { Check(ex.Message.Contains("Access Secret"), "Clear setup hint"); }
                account.ConnectAsync(TestKey, none).GetAwaiter().GetResult();
                pet.SendAsync("看看我的收藏", none).GetAwaiter().GetResult();
                Check(pet.History.Last().Sources.Count == 3 && pet.History.Last().Content.Contains("收藏作者"), "Read list without a model key");
                pet.SendAsync("搜知乎 阅读", none).GetAwaiter().GetResult();
                Check(pet.History.Last().Sources.Single().Url.EndsWith("/1"), "Ranked list fallback without model account");
                server.Start();
                pet.SaveProfile(null, "local choice", "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port, "local", "", true);
                var reply = Answer(server, "2");
                string result = pet.SendAsync("搜知乎 阅读", none).GetAwaiter().GetResult();
                string request = reply.GetAwaiter().GetResult();
                Check(!request.Contains(TestKey) && !request.Contains("PRIVATE-PERSONA") && !request.Contains("/answer/") &&
                    request.Contains("搜索摘要") && result.Contains("阅读方法 2") && result.Contains("搜索作者") &&
                    pet.History.Last().Sources.Single().Url.EndsWith("/2"), "Model uses excerpts to pick a verified source; credentials and history remain local");
                Links(pet, app);
                reply = Answer(server, "https://example.test/invented");
                result = pet.SendAsync("搜知乎 阅读", none).GetAwaiter().GetResult(); reply.GetAwaiter().GetResult();
                Check(!result.Contains("invented") && pet.History.Last().Sources.Single().Url.EndsWith("/1"), "Malformed model choice cannot change source URL");
                int savedCount = pet.History.Count;
                using (var stop = new CancellationTokenSource())
                {
                    reply = Answer(server, "2", stop.Cancel);
                    try { pet.SendAsync("搜知乎 阅读", stop.Token).GetAwaiter().GetResult(); throw new Exception("Cancelled selection was saved"); }
                    catch (OperationCanceledException) { }
                    reply.GetAwaiter().GetResult();
                    Check(pet.History.Count == savedCount, "Cancellation propagates during candidate selection");
                }
                reply = Answer(server, "2", account.Disconnect);
                try { pet.SendAsync("搜知乎 阅读", none).GetAwaiter().GetResult(); throw new Exception("Stale post was saved"); }
                catch (OperationCanceledException) { }
                reply.GetAwaiter().GetResult();
                Check(pet.History.Count == savedCount, "Account switch during ranking discards stale result");
                Console.WriteLine("Zhihu chat passed: verified search, browse, ranking, no-key fallback, stale requests and original links in both windows.");
            }
            finally
            {
                server.Stop(); app.Shutdown();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
