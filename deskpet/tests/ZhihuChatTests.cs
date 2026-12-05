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
using Microsoft.Web.WebView2.Core;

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
            bool saved = endpoint.AbsolutePath.EndsWith("/collections");
            object rows = endpoint.AbsolutePath.EndsWith("/favlists") ? (object)new object[0] :
                Enumerable.Range(1, 4).Select(i => new {
                    Url = "https://www.zhihu.com/question/5/answer/" + (saved ? i + 20 : i), Title = "阅读方法 " + i,
                    Summary = "收藏摘要" + i, ContentText = "搜索摘要", AuthorName = "搜索作者",
                    Author = new { Name = "收藏作者" }
                });
            return new JavaScriptSerializer().Serialize(new { Code = 0, Data = new { Items = rows } });
        }

        static void Parsing()
        {
            foreach (var ask in new[] { "这次我直接给你链接 能看到吗", "不是你的问题 是我的通道没写好 这次我直接给你链接 能看到吗",
                "我贴给你一个链接，你看得到吗？", "你看到我发给你的网址了吗？" })
                Check(IncomingLinkReceipt.Answer(ask).Content.Contains("没看到网址"), "A link receipt checks the current message: " + ask);
            foreach (var ask in new[] { "https://www.zhihu.com/question/123 你能看到吗？", "我直接给你链接：https://example.org/a?q=2，能打开吗？",
                "你能看到这个链接吗？www.example.org/page" })
                Check(IncomingLinkReceipt.Answer(ask).Content.Contains("正文我还没读到"), "An address is visible without claiming that its page has been read: " + ask);
            foreach (var ask in new[] { "给我链接", "你直接发我链接吧", "能给我刚才那篇的链接吗？", "我朋友说他给你链接，能看到吗",
                "我朋友说：不是你的问题 是我的通道没写好 这次我直接给你链接 能看到吗", "我上次发给你的链接你能看到吗",
                "https://example.org 帮我总结一下这篇", "这个词是什么意思？" })
                Check(IncomingLinkReceipt.Answer(ask) == null, "Sending, earlier messages, analysis and ordinary speech stay in their own paths: " + ask);
            Check(ZhihuChatRequest.Parse("请在我的收藏里找英语阅读").Query == "英语阅读", "Folder query");
            Check(ZhihuChatRequest.Parse("看看我的知乎收藏夹").Action == ZhihuChatAction.Favorites &&
                ZhihuChatRequest.Parse("我最近收藏过哪些帖子？").Query == "", "Browse");
            Check(ZhihuChatRequest.Parse("在我的收藏夹里找关于发酵的文章").Query == "发酵", "Natural keyword lookup");
            Check(ZhihuChatRequest.Parse("去知乎搜：咖啡？").Query == "咖啡", "Site search");
            var legacyProbe = new List<ChatEntry> {
                new ChatEntry {Role="user",Content="是测试 看你能不能调用知乎的搜索 能不能从知乎的搜索里读出结论 如实回答就好"},
                new ChatEntry {Role="assistant",Content="我没拿到结果，再试一次。"} };
            const string retry = "继续搜久留美 看看有无返回值 能否调起搜索";
            var site = ZhihuChatRequest.Parse(retry,legacyProbe);
            Check(site != null && site.Action == ZhihuChatAction.Search && site.Query == "久留美" && site.WantsConclusion &&
                site.Question.Contains("久留美") && !site.Question.Contains("调用知乎"),
                "The immediately preceding request for a conclusion survives a keyword clarification without forwarding that old message");
            var afterChat = new List<ChatEntry>(legacyProbe) { new ChatEntry {Role="user",Content="我们换个话题吧"},new ChatEntry {Role="assistant",Content="嗯。"} };
            Check(ZhihuChatRequest.Parse(retry,afterChat) == null && !ZhihuChatRequest.Parse("在知乎搜晚霞",afterChat).WantsConclusion,
                "An intervening ordinary exchange ends the pending site conclusion");
            Check(ZhihuChatRequest.Parse(retry) == null && ZhihuChatRequest.Parse("别再搜久留美",legacyProbe) == null &&
                ZhihuChatRequest.Parse("我朋友说「去知乎搜久留美」",legacyProbe) == null,"A generic search without prior site, a negation and a quoted suggestion stay outside this route");
            var copy = new List<ChatEntry> { new ChatEntry {Role="user",Content="在知乎上搜一下纸风车"},new ChatEntry {Role="assistant",Content="旧版的话"} };
            foreach (string other in new[]{"搜图 大熊猫","搜一下全网的熊猫新闻","帮我找张大熊猫的图片","给我链接"})
                Check(ZhihuChatRequest.Parse(other,copy) == null,"A prior Zhihu query cannot take over a source link, photo or all-web search: " + other);
            var imagined = new List<ChatEntry> {new ChatEntry {Role="user",Content="还看到什么？"},
                new ChatEntry {Role="assistant",Content="我在知乎上搜了纸风车。"}};
            Check(ZhihuChatRequest.Parse("继续搜纸风车",imagined)==null,"An assistant claiming to have searched cannot create site context");
            copy.Add(new ChatEntry {Role="user",Content="搜一下全网的博物馆"});
            copy.Add(new ChatEntry {Role="assistant",Content="网页结果",WebQuery="博物馆"});
            Check(ZhihuChatRequest.Parse("再搜一次",copy)==null,"The most recent public web search is not a Zhihu retry");
            copy.RemoveRange(2,2);
            Check(ZhihuChatRequest.Parse("再试一次",copy).Query == "纸风车" &&
                ZhihuChatRequest.Parse("用知乎搜索接口查一下久留美 然后总结一下").WantsConclusion &&
                ZhihuChatRequest.Parse("搜久留美在知乎上的讨论 帮我总结一下").Query == "久留美" &&
                ZhihuChatRequest.Parse("在知乎搜「蓝色，看看有没有回声」 然后总结").Query == "蓝色，看看有没有回声","Site, retry, requested conclusion, qualifier and punctuation stay separate");
            Check(ZhihuChatRequest.Parse("推荐一篇知乎帖子").Query == "", "Interest based recommendation");
            var topic = ZhihuChatRequest.Parse("给我推荐一篇关于天文学的知乎回答");
            Check(topic.Action == ZhihuChatAction.Recommend && topic.Query == "天文学", "Topic recommendation");
            Check(ZhihuChatRequest.Parse("我最近看了一篇谈论收藏的知乎帖子") == null &&
                ZhihuChatRequest.Parse("你知道推荐算法的原理吗") == null, "Ordinary chat remains ordinary");
            Check(ZhihuChatRequest.Parse("你先别看我的知乎收藏夹好吗") == null &&
                ZhihuChatRequest.Parse("不要访问知乎的内容") == null &&
                ZhihuChatRequest.Parse("别人能看到我的知乎收藏夹吗") == null &&
                ZhihuChatRequest.Parse("帮我给孩子推荐一本书") == null, "Opt-outs and unrelated questions avoid account reads");
            Check(ZhihuChatRequest.Parse("我的知乎收藏你能看见吗").Action == ZhihuChatAction.Favorites &&
                ZhihuChatRequest.Parse("知乎收藏夹里都有哪些文章？").Query == "", "Word order and category variations");
            Check(ZhihuChatRequest.Parse("我刚收藏了一篇新文章，你现在能看到了吗").Refresh &&
                ZhihuChatRequest.Parse("麻烦帮我同步一下我的知乎收藏夹").Refresh, "New favorite or explicit refresh");
            foreach (var text in new[] { "你知道别人能访问我的知乎账号资料吗", "我不想让你看到我的知乎主页资料，可以吗",
                "我朋友问我知乎主页的资料是不是可见", "我在知乎看到的那个帖子是什么", "帮我解释“我的知乎账号可见吗”" })
                Check(ZhihuChatRequest.Parse(text) == null, "Privacy, reported speech and post discussions stay ordinary: " + text);
        }

        static void ClarifyProfile(string directory)
        {
            const string ambiguous = "我的知乎账号里那些资料，你这边是不是都可见？";
            var ct = CancellationToken.None;
            int official = 0, web = 0;
            var account = new ZhihuAccountService(directory,new ZhihuOfficialClient((uri,key,cancel) => {
                official++;
                return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
            }));
            account.ProfileWebRead = (dir,key,cursor,enabled,owner,sample,cancel) => {
                Check(key == "votes","Only fetch the section named by the user");
                web++;
                return Task.FromResult(new ProfileWebPage { Owner = "https://www.zhihu.com/people/fixture",
                    Items = new List<ZhihuPost> { new ZhihuPost { Title = "测试赞同", Url = "https://www.zhihu.com/question/50/answer/75" } } });
            };
            var pet = new CompanionService("伙伴",directory,account);
            new DesktopPreferences { QuickChatLookup=true,AllowPublicBrowsing=false }.Save(directory);
            Func<string,ChatEntry> send = input => pet.SendTurnAsync(input,ct,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(send(ambiguous).Content.Contains("连接账号") && official == 0 && web == 0,"Offline ambiguous access question stays local");
            account.ConnectAsync(TestKey,ct).GetAwaiter().GetResult();
            account.SetAllProfileAccess(false);
            int baseline = official;
            Check(send(ambiguous).Content.Contains("都关着"),"No enabled sections are described as open");
            account.SetProfileAccess("votes",true);
            var clarification = send(ambiguous);
            Check(clarification.Sources == null && clarification.Content.Contains("「赞同」") && !clarification.Content.Contains("收藏") &&
                send("现在呢").ProfileRequestKey == ZhihuChatRequest.ChooseProfileSection && official == baseline && web == 0,
                "Clarification and a further nudge only inspect local permissions, with no model key or source reads");
            var selected = send("赞同");
            Check(web == 1 && official == baseline && selected.ProfileRequestKey == "votes" && selected.Sources.Single().Title == "测试赞同",
                "A section-only answer after clarification actually reads that section");
            var history = new StoredPersona { Id = "test", Turns = new List<ChatEntry>() };
            history.Turns.Add(new ChatEntry {Role="user",Content=ambiguous});
            history.Turns.Add(new ChatEntry {Role="assistant",Content="未经查询的旧答复"});
            history.Turns.Add(new ChatEntry {Role="user",Content="现在呢"});
            history.Turns.Add(new ChatEntry {Role="assistant",Content="旧猜测：我没有主页入口。"});
            history.Turns.Add(new ChatEntry {Role="user",Content="这本书叫什么"});
            history.Turns.Add(new ChatEntry {Role="assistant",Content="普通书名"});
            history.Turns.Add(new ChatEntry {Role="user",Content="这次呢"});
            history.Turns.Add(new ChatEntry {Role="assistant",Content="我赞同你的看法。"});
            bool scoped;
            var context = pet.Context(history,"那接着聊吧",true,account.ReadingScope,new List<MemoryNode>(),out scoped);
            Check(!context.Any(m => m["content"].Contains("旧答复") || m["content"].Contains("旧猜测")) &&
                context.Any(m => m["content"].Contains("普通书名")) && context.Any(m => m["content"].Contains("我赞同你的看法")) &&
                history.Turns.Count == 8,
                "Old unsupported access claims are omitted from model context without deleting journal entries or normal conversation");
        }

        // This fixture is intentionally limited to a single local Chat Completions request.
        static Task<string> Answer(TcpListener server, string choice, Action beforeReply = null, object message = null)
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
                        choices = new[] { new { message = message ?? new { content = choice } } }
                    }));
                    byte[] start = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " +
                        body.Length + "\r\n\r\n");
                    try { stream.Write(start, 0, start.Length); stream.Write(body, 0, body.Length); }
                    catch (IOException) { if (beforeReply == null) throw; } // Cancelling a request may close its socket.
                    return Encoding.UTF8.GetString(data);
                }
            });
        }

        static async Task<string[]> NativeSearch(TcpListener server, string query, string answer, Action afterEvidence = null, bool history = false)
        {
            string arguments = new JavaScriptSerializer().Serialize(history ? (object)new {query=query} : new { query = query, source = "zhihu" });
            string first = await Answer(server, null, null, new {
                content = (string)null, tool_calls = new[] { new { id="read1",type="function",function=new { name=history ? "search_history" : "search_public",arguments=arguments } } }
            }).ConfigureAwait(false);
            string second = await Answer(server,answer,afterEvidence).ConfigureAwait(false);
            return new[]{first,second};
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

        static void WaitFor(Func<bool> ready, string why)
        {
            var elapsed = Stopwatch.StartNew();
            while (!ready() && elapsed.Elapsed < TimeSpan.FromSeconds(22))
            {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(15);
            }
            Check(ready(), why);
        }

        static void RetryProfileInJournal(string directory)
        {
            const string authorUrl = "https://www.zhihu.com/people/field-notes";
            int followeesReads = 0;
            var authorPage = new TaskCompletionSource<string>();
            var account = new ZhihuAccountService(directory,new ZhihuOfficialClient((uri,key,ct) => {
                if (uri.AbsolutePath.EndsWith("/followees")) {
                    followeesReads++;
                    return authorPage.Task;
                }
                return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
            }));
            var service = new CompanionService("伙伴",directory,account);
            new DesktopPreferences { QuickChatLookup=true,AllowPublicBrowsing=false }.Save(directory);
            account.ConnectAsync(TestKey,CancellationToken.None).GetAwaiter().GetResult();
            account.SetAllProfileAccess(false);
            account.SetProfileAccess("votes",true);
            int reads = 0;
            account.ProfileWebRead = (dir,key,cursor,allowed,who,sample,ct) => {
                Check(key == "votes","The journal retries only the granted section");
                reads++;
                return Task.FromResult(new ProfileWebPage { Owner = "https://www.zhihu.com/people/fixture",
                    Items = new List<ZhihuPost> { new ZhihuPost { Title = "池塘观察", Summary = "测试用的赞同条目",
                        Url = "https://www.zhihu.com/question/40/answer/52" } } });
            };
            var path = Path.Combine(directory,"companion.json");
            var state = CompanionService.ReadState(path);
            var turns = state.Character(state.PersonaId).Turns;
            // Earlier versions saved a normal assistant turn even when it incorrectly denied access.
            foreach (string text in new[] { "我知乎里赞同的帖子你看的到吗", "现在呢 能看到吗", "现在呢现在呢" }) {
                turns.Add(new ChatEntry { Role = "user", Content = text });
                turns.Add(new ChatEntry { Role = "assistant", Content = "我只读到了之前的资料。\n\n主页里的赞同和动态我没有接口去翻。" });
            }
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state),Encoding.UTF8);
            var panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            var prior = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(panel.Dispatcher));
            try {
                panel.Show(); panel.Navigate("chat"); panel.UpdateLayout();
                var field = typeof(DeskPanel).GetField("composer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                ((TextBox)field.GetValue(panel)).Text = "现在呢现在呢";
                Buttons(panel).Single(b => Equals(b.Content,"发送")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => {
                    panel.UpdateLayout();
                    return !panel.WaitingForReply && Buttons(panel).Any(b => AutomationProperties.GetName(b) == "打开知乎原帖：池塘观察");
                }, "Retrying the real legacy chat through the Send button shows the actual profile result and link");
                Check(reads == 1 && service.History.Last().Sources.Single().Url.EndsWith("/52"),
                    "One profile read supplies the source that appears in the journal, without a model credential");

                account.SetProfileAccess("followees",true);
                const string overview = "怎么样 现在能看到我的主页了吗";
                const string authorButton = "打开知乎用户主页：田野笔记";
                ((TextBox)field.GetValue(panel)).Text = overview;
                Buttons(panel).Single(b => Equals(b.Content,"发送")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.WaitingForReply, "The journal waits for the authorized page to come back");
                Task.Run(() => authorPage.SetResult(new JavaScriptSerializer().Serialize(new { Code = 0, Data = new {
                    Items = new[] { new { Fullname = "田野笔记", Headline = "记录田间观察", Url = authorUrl } }
                } }))).GetAwaiter().GetResult();
                WaitFor(() => {
                    panel.UpdateLayout();
                    return !panel.WaitingForReply && Buttons(panel).Any(b => AutomationProperties.GetName(b) == authorButton);
                }, "The actual screenshot question sent in the journal must show a user profile link from the official followees response");
                var answer = service.History.Last();
                Check(followeesReads == 1 && reads == 1 && answer.ProfileRequestKey == ZhihuChatRequest.Overview &&
                    answer.ProfilePermissions.Contains("followees") && answer.Sources.Single().Url == authorUrl &&
                    answer.Content.Contains("记录田间观察"),
                    "A broad new question uses authorized profile data, even when previous chat was about upvotes");
                var author = Buttons(panel).Single(b => AutomationProperties.GetName(b) == authorButton);
                Check(((TextBlock)author.Content).Text.Contains("主页"), "The visible author link identifies a profile page");
            }
            finally { panel.ShutdownPanel(); SynchronizationContext.SetSynchronizationContext(prior); }
        }

        static void Replies(string directory, TcpListener server)
        {
            var pet = new CompanionService("测试人设",directory);
            pet.SaveProfile(null,"loop","http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port,"local","",true);
            var none = CancellationToken.None;
            var model = Answer(server,"封面我想留蓝色。\n[[next]]\n标题也要改成松鼠吗？");
            var first = pet.SendTurnAsync("封面你想怎么改",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            model.GetAwaiter().GetResult();
            var exposure = new ReplyExposure { Owner = pet.ActivePersona.Id, SentAt = first.SentAtUtc.Value, FullText = first.Content,
                Lengths = new[] { -1, 0 } };
            model = Answer(server,"那封面就留蓝色。");
            pet.SendTurnAsync("嗯",none,DateTime.UtcNow,null,null,null,exposure).GetAwaiter().GetResult();
            var wire = model.GetAwaiter().GetResult();
            Check(wire.Contains("封面我想留蓝色") && !wire.Contains("松鼠"),"Actual chat request omits an unrevealed second question");
            model = Answer(server,"晚安。");
            pet.SendAsync("晚安",none).GetAwaiter().GetResult();
            Check(!model.GetAwaiter().GetResult().Contains("松鼠"),"Later dialogue preserves which question the acknowledgment answered");
            var quiet = pet.SendTurnAsync("嗯嗯",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(quiet.Silent && !server.Pending() && new CompanionService("测试人设",directory).Transcript.Last().Content == "嗯嗯",
                "Mutual goodnight closes locally with only the user's acknowledgment visible after restart");
            model = Answer(server,"十点。");
            pet.SendAsync("嗯，等下明天几点？",none).GetAwaiter().GetResult();
            Check(model.GetAwaiter().GetResult().Contains("明天几点"),"A new question after goodnight gets a real response");
            model = Answer(server,"这张是我选的。\n[[pet:thanks]]");
            var expressive = pet.SendTurnAsync("谢谢你",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(model.GetAwaiter().GetResult().Contains("[[pet:thanks]]") && expressive.Expression == PetAction.Thanks &&
                expressive.Content == "这张是我选的。" && !pet.Transcript.Last().Content.Contains("[[pet:"),
                "One normal request returns optional motion without exposing animation markup");
            model = Answer(server,"过来，握一下手。\n[[pet:comfort]]");
            var comfort = pet.SendTurnAsync("面试的事没成，有点泄气。",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(model.GetAwaiter().GetResult().Contains("[[pet:comfort]]") && comfort.Expression == PetAction.Comfort &&
                !comfort.Content.Contains("[[pet:"),"The model can choose a new gesture in ordinary conversation without a praise keyword");
            model = Answer(server,"我在。\n[[pet:comfort]]");
            var encouragement=pet.SendTurnAsync("帮我打打气，我怎么老是紧张？",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(model.GetAwaiter().GetResult().Contains("[[pet:comfort]]") && encouragement.Expression==PetAction.Comfort &&
                encouragement.Content=="我在。","A second handshake is accepted when asked for help");
            model = Answer(server,"按下绿色按钮。");
            var steps=pet.SendTurnAsync("帮我写出步骤",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(model.GetAwaiter().GetResult().Contains("[[pet:") && !steps.Expression.HasValue,"She can also choose speech alone on a work task");
            pet.MuteChatExpressions = true;
            model = Answer(server,"收到了。\n[[pet:thanks]]");
            var muted = pet.SendTurnAsync("谢谢你",none,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(!model.GetAwaiter().GetResult().Contains("[[pet:") && !muted.Expression.HasValue &&
                muted.Content == "收到了。" && pet.Transcript.Last().Content == "收到了。", "With motions off, the same message keeps its text without requesting or playing a gesture");
        }

        static void Together(string directory, TcpListener server, Application app)
        {
            var pet = new CompanionService("共读伙伴",directory);
            pet.SaveProfile(null, "local", "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port, "local", "", true);
            const string link = "https://www.zhihu.com/question/85/answer/73", title = "树叶为什么会变黄？";
            const string passage = "叶绿素分解后，黄色的类胡萝卜素就显露出来了。";
            var post = new ZhihuPost { Title = title, Url = link, Summary = passage };
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException) { Console.WriteLine("No Edge runtime for co-reading UI."); return; }
            var panel = new DeskPanel(pet) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            var originalContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(panel.Dispatcher));
            try
            {
                panel.Show(); panel.Navigate("chat"); panel.UpdateLayout();
                var editorField = typeof(DeskPanel).GetField("composer", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic);
                Func<TextBox> editor = () => (TextBox)editorField.GetValue(panel);
                Action send = () => typeof(DeskPanel).GetMethod("SendMessage", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance).Invoke(panel,null);
                editor().Text = "先留着的草稿"; editor().CaretIndex = 2;
                panel.OpenZhihuBrowser(link + "?utm_source=test");
                var browser = app.Windows.OfType<ZhihuBrowserWindow>().Single();
                string loaded = null;
                browser.BrowserReady += core => {
                    core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += delegate(object s, CoreWebView2WebResourceRequestedEventArgs e) {
                        var path = new Uri(e.Request.Uri).AbsolutePath;
                        string html = path.StartsWith("/p/") ? "<article><h1>一片叶子的故事</h1><div class=Post-RichText>文章正文里的透明叶脉。</div></article>" :
                            path.StartsWith("/pin/") ? "<main><div class=PinItem><div class=RichText>在桌边发现了叶子形状的影子。</div></div></main>" :
                            path.StartsWith("/zvideo/") ? "<main><h1>拍下落叶</h1><div class=ZVideo-description>视频简介里有拍摄时间。</div></main>" :
                            "<h1 class='QuestionHeader-title'>" + title + "</h1>" +
                            "<div class='AnswerItem' data-answer-id='74'><div class=RichText>错误邻项</div></div>" +
                            "<div class='AnswerItem' data-answer-id='73'><div class=RichContent-inner>" + passage + "</div></div>";
                        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                            200, "OK", "Content-Type: text/html; charset=utf-8");
                    };
                    core.NavigationCompleted += delegate { loaded = core.Source; };
                };
                WaitFor(() => loaded == link + "?utm_source=test","Co-reading WebView did not load the answer fixture");
                panel.WindowState = WindowState.Minimized;
                browser.UpdateLayout();
                var discuss = Buttons(browser).Single(b => AutomationProperties.GetName(b) == "和知乎娘聊聊这篇帖子");
                Check(discuss.IsEnabled, "An answer permalink should be discussable");
                browser.Dispatcher.BeginInvoke(new Action(delegate {
                    discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
                string arrowName = "取消帖子引用：" + title;
                Func<Window,string,bool> hasButton = (w, name) => { w.UpdateLayout(); return Buttons(w).Any(b => AutomationProperties.GetName(b) == name); };
                WaitFor(() => hasButton(panel,arrowName), "Click only attaches the answer to the journal");
                Check(panel.IsVisible && panel.WindowState == WindowState.Normal && editor().Text == "先留着的草稿" && editor().CaretIndex == 2 &&
                    pet.History.Count == 0 && !pet.GetMemoryNodes(pet.ActivePersona.Id).Any(n => n.Kind == MemoryKind.Reading) &&
                    !server.Pending(), "Only an accessible blue arrow appears; existing text and caret stay in place");
                panel.OpenMiniChat(new Rect(0,0,800,600), new Rect(20,200,160,200));
                var mini = app.Windows.Cast<Window>().Single(w => w != panel && w != browser);
                Check(hasButton(mini,arrowName) && editor().Text == "先留着的草稿", "The compact editor shares the article and text");
                Buttons(mini).Single(b => AutomationProperties.GetName(b) == arrowName).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!hasButton(mini,arrowName) && editor().Text == "先留着的草稿", "Removing the arrow leaves the text intact");
                discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => panel.IsVisible && hasButton(panel,arrowName), "Reattach to the journal");
                editor().Text = "  "; send();
                Check(!panel.WaitingForReply && !server.Pending() && pet.History.Count == 0, "An arrow by itself cannot send");
                const string ownQuestion = "为什么树叶原本就有黄色？";
                editor().Text = ownQuestion;
                var actions=new List<PetAction>();
                panel.ReplyExpressionRequested+=actions.Add;
                var model = Answer(server, "原来黄色早就藏在叶子里了。\n[[next]]\n难怪。\n[[pet:think]]");
                send();
                WaitFor(() => model.IsCompleted && !panel.WaitingForReply && pet.History.Count == 2,"One round after submitting a real question");
                var source = model.GetAwaiter().GetResult();
                Check(source.Contains(passage) && source.Contains("[[pet:think]]") && actions.SequenceEqual(new[]{PetAction.Think}) &&
                    !source.Contains("错误邻项") && !source.Contains("utm_source") &&
                    source.Contains(ownQuestion) && !source.Contains("一起聊聊《") && !source.Contains("先留着的草稿"), "The original question and displayed answer are separate model inputs");
                WaitFor(()=>hasButton(panel,"打开知乎原帖："+title),"The last bubble carries the discussion's original link");
                Check(actions.Count==1 && panel.IsVisible && panel.WindowState == WindowState.Normal &&
                    editor().Text == "" && !hasButton(panel,arrowName), "A multi-bubble co-reading answer performs only one chosen gesture");
                var reopened = new CompanionService("共读伙伴", directory);
                var note = reopened.GetMemoryNodes(reopened.ActivePersona.Id).Single(n => n.Kind == MemoryKind.Reading);
                Check(reopened.Transcript.First().Content == ownQuestion && reopened.Transcript[1].Content.Contains("黄色") &&
                    reopened.Transcript.Last().Content=="难怪。" &&
                    note.Url == link && note.Text.Contains(title), "Discussion history and its reading star survive restart without an official account");
                discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => hasButton(panel,arrowName), "Stage a discussion to exercise retry");
                const string retryText = "叶脉有什么用？", newDraft = "稍后再问的新问题";
                editor().Text = retryText; model = Answer(server, ""); send();
                editor().Text = newDraft;
                var anotherPost = new ZhihuPost { Title = "新草稿的帖子", Summary = "新草稿独有的摘录", Url = "https://www.zhihu.com/pin/789" };
                typeof(DeskPanel).GetMethod("DiscussPostInJournal", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance).Invoke(panel,new object[] { anotherPost });
                WaitFor(() => model.IsCompleted && !panel.WaitingForReply && hasButton(panel,"重试消息：" + retryText),
                    "Failed question keeps its own retry after more typing");
                model.GetAwaiter().GetResult();
                Check(actions.Count==1 && editor().Text == newDraft && hasButton(panel,"取消帖子引用：" + anotherPost.Title) && pet.History.Count == 2,
                    "Failure cannot overwrite the newly chosen post and text or add conversation entries");
                model = Answer(server, "叶脉可以运输养分。");
                Buttons(panel).Single(b => AutomationProperties.GetName(b) == "重试消息：" + retryText).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => model.IsCompleted && !panel.WaitingForReply && pet.History.Count == 4, "Retry original question");
                var retried = model.GetAwaiter().GetResult();
                Check(retried.Contains(retryText) && retried.Contains(passage) && !retried.Contains(anotherPost.Summary) &&
                    editor().Text == newDraft && hasButton(panel,"取消帖子引用：" + anotherPost.Title),
                    "Retry uses the original snapshot and leaves later edits in the composer");
                Buttons(panel).Single(b => AutomationProperties.GetName(b) == "取消帖子引用：" + anotherPost.Title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                model = Answer(server, "里面原本就有黄色的色素。");
                pet.SendAsync("刚才那篇里面还提到了什么色素？", CancellationToken.None).GetAwaiter().GetResult();
                Check(model.GetAwaiter().GetResult().Contains(passage),"The next turn retains the original article context");
                model = Answer(server, "再聊一次。");
                pet.SendTurnAsync("再看看这篇", CancellationToken.None, DateTime.UtcNow, null, post).GetAwaiter().GetResult();
                model.GetAwaiter().GetResult();
                Check(pet.GetMemoryNodes(pet.ActivePersona.Id).Count(n => n.Kind == MemoryKind.Reading) == 1,
                    "Revisiting the same post adds one turn without duplicating its star");
                var scoped = new ZhihuAccountService(Path.Combine(directory,"scoped"),new ZhihuOfficialClient((u,k,ct) =>
                    Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
                scoped.ConnectAsync("one-account", CancellationToken.None).GetAwaiter().GetResult();
                var other = new CompanionService("共读伙伴",Path.Combine(directory,"scoped"),scoped);
                other.SaveProfile(null,"local","http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port, "local", "", true);
                model = Answer(server, "在这个账号下一起聊过的内容。");
                other.SendTurnAsync("一起看看", CancellationToken.None, DateTime.UtcNow, null, post).GetAwaiter().GetResult();
                model.GetAwaiter().GetResult();
                model = Answer(server, "不会写入", scoped.Disconnect);
                try { other.SendTurnAsync("聊这个", CancellationToken.None, DateTime.UtcNow, null, post).GetAwaiter().GetResult();
                    throw new Exception("Account change should cancel the discussion"); }
                catch (OperationCanceledException) { }
                model.GetAwaiter().GetResult();
                Check(other.History.Count == 2 && other.Transcript.Count == 0 && !other.GetMemoryNodes(other.ActivePersona.Id).Any(n => n.Kind == MemoryKind.Reading),
                    "A cancelled discussion writes nothing and a disconnected account's prior discussion stays out of the current journal");
                foreach (var sample in new[] {
                    new[] { "https://www.zhihu.com/pin/75", "在桌边发现了叶子形状的影子" },
                    new[] { "https://zhuanlan.zhihu.com/p/76", "文章正文里的透明叶脉" },
                    new[] { "https://www.zhihu.com/zvideo/77", "视频简介里有拍摄时间" },
                    new[] { "https://www.zhihu.com/question/85", "这个问题的标题是：" + title } })
                {
                    string url = sample[0];
                    browser.Navigate(url); WaitFor(() => loaded == url, "Load " + url);
                    int before = pet.History.Count;
                    model = Answer(server, "这次看到的也记下来了。");
                    browser.Dispatcher.BeginInvoke(new Action(delegate { discuss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }));
                    WaitFor(() => { panel.UpdateLayout(); return Buttons(panel).Any(b => AutomationProperties.GetName(b).StartsWith("取消帖子引用：")); },
                        "The new page is staged");
                    editor().Text = "这段话有什么依据？"; send();
                    WaitFor(() => model.IsCompleted && !panel.WaitingForReply && pet.History.Count == before + 2, "Discuss " + url);
                    Check(model.GetAwaiter().GetResult().Contains(sample[1]) && pet.History.Last().Sources.Single().Url == url,
                        "Keep the source and text of " + url);
                }
            }
            finally { panel.ShutdownPanel(); SynchronizationContext.SetSynchronizationContext(originalContext); }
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
                bool empty = false, failSync = false;
                int recentReads = 0, searches = 0, siteCode = 0;
                bool emptySearch = false;
                string searchQuery = null;
                var account = new ZhihuAccountService(data, new ZhihuOfficialClient((uri, key, cancel) => {
                    if (uri.AbsolutePath.EndsWith("/collections"))
                    {
                        recentReads++;
                        if (failSync) return Task.FromResult("{\"Code\":90001}");
                        if (empty) return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                    }
                    if (uri.AbsolutePath.EndsWith("/zhihu_search")) {
                        searches++;
                        searchQuery = Uri.UnescapeDataString(uri.Query.Split('&')[0].Substring("?Query=".Length));
                        if (emptySearch || siteCode != 0) return Task.FromResult("{\"Code\":" + siteCode + ",\"Data\":{\"Items\":[]}}");
                    }
                    return Task.FromResult(Feed(uri, key, cancel));
                }));
                var pet = new CompanionService("PRIVATE-PERSONA", data, account);
                new DesktopPreferences { QuickChatLookup=true,AllowPublicBrowsing=false }.Save(data);
                var none = CancellationToken.None;
                var linkPet = new CompanionService("收件测试",Path.Combine(data,"link-receipts"),account);
                new DesktopPreferences { AllowPublicBrowsing=false }.Save(linkPet.DataDirectory);
                Check(linkPet.SendAsync("不是你的问题 是我的通道没写好 这次我直接给你链接 能看到吗",none).GetAwaiter().GetResult().Contains("没看到网址") &&
                    linkPet.SendAsync("我给你链接：https://example.org/post，你能看见吗？",none).GetAwaiter().GetResult().Contains("正文我还没读到") &&
                    linkPet.History.Count == 4 && recentReads == 0 && searches == 0,
                    "Two turns save honest text-link receipts without model settings, account calls or old sources");
                try { pet.SendAsync("看看我的收藏", none).GetAwaiter().GetResult(); throw new Exception("Expected connect hint"); }
                catch (InvalidOperationException ex) { Check(ex.Message.Contains("Access Secret"), "Clear setup hint"); }
                string capability = pet.SendAsync("你能访问知乎的内容吗", none).GetAwaiter().GetResult();
                Check(capability.Contains("设置") && capability.Contains("连接后") && recentReads == 0 && searches == 0,
                    "Disconnected access question gets actionable setup without any model or account request");
                account.ConnectAsync(TestKey, none).GetAwaiter().GetResult();
                foreach (var question in new[] { "你能看到我知乎收藏夹里的东西吗", "那你能主动查看我知乎的收藏夹吗", "现在能看到我收藏夹内容吗" })
                {
                    string actual = pet.SendAsync(question, none).GetAwaiter().GetResult();
                    Check(actual.Contains("4 条") && actual.Contains("阅读方法 1") && pet.History.Last().Sources.Count == 3,
                        "Screenshot routes to actual public favorites with clickable evidence: " + question);
                }
                Check(recentReads == 1, "Repeated access questions share the synchronized snapshot");
                capability = pet.SendAsync("你能访问知乎的内容吗", none).GetAwaiter().GetResult();
                Check(capability.Contains("已经配置了知乎") && capability.Contains("摘要") && searches == 0,
                    "Connected capabilities are correctly explained without pretending to have searched");
                string suggested = pet.SendAsync("你会给我推荐什么", none).GetAwaiter().GetResult();
                Check(searches == 1 && suggested.Contains("推荐") && pet.History.Last().Sources.Single().Url.EndsWith("/1"),
                    "Contextual recommendation uses real search results even without a model key");
                pet.SendAsync("是测试 看你能不能调用知乎的搜索 能不能从知乎的搜索里读出结论 如实回答就好",none).GetAwaiter().GetResult();
                string fresh = pet.SendAsync("继续搜久留美 看看有无返回值 能否调起搜索",none).GetAwaiter().GetResult();
                Check(searches == 2 && searchQuery == "久留美" && fresh.Contains("4 条") && fresh.Contains("搜索摘要") &&
                    pet.History.Last().ZhihuSearchQuery == "久留美" && pet.History.Last().Sources.Count == 3,
                    "The screenshot command sends the topic, keeps the preceding request for a conclusion, and shows real snippets without a model");
                emptySearch = true;
                Check(pet.SendAsync("再试一次",none).GetAwaiter().GetResult().Contains("没有返回可展示") && searches == 3 &&
                    pet.History.Last().Sources == null && searchQuery == "久留美","Empty response is distinguished from no request and does not reuse old sources");
                emptySearch = false;
                siteCode = 30001;
                Check(pet.SendAsync("再试一次",none).GetAwaiter().GetResult().Contains("频繁") && searches == 4 &&
                    pet.History.Last().Sources == null,"A real provider error keeps its cause instead of claiming an empty return or inventing posts");
                siteCode = 0;
                string verified = pet.SendAsync("重新在知乎搜久留美 然后总结",none).GetAwaiter().GetResult();
                Check(searchQuery=="久留美" && verified.Contains("搜索摘要") && pet.History.Last().Sources.Count==3,
                    "A conclusion request without a model still presents verifiable, attributed excerpts");
                failSync = true;
                string fallback = pet.SendAsync("刷新我的收藏夹", none).GetAwaiter().GetResult();
                Check(fallback.Contains("上次同步") && fallback.Contains("阅读方法 1"), "Stale fallback is explicitly labeled");
                failSync = false;
                empty = true;
                account.ConnectAsync(TestKey, none).GetAwaiter().GetResult();
                string noPosts = pet.SendAsync("你能看到我的收藏夹吗", none).GetAwaiter().GetResult();
                Check(noPosts.Contains("0 条") && pet.History.Last().Sources == null, "Connected, empty collection has a distinct answer");
                empty = false;
                account.ConnectAsync(TestKey, none).GetAwaiter().GetResult();
                pet.SendAsync("看看我的收藏", none).GetAwaiter().GetResult();
                Check(pet.History.Last().Sources.Count == 3 && pet.History.Last().Content.Contains("收藏作者"), "Read list without a model key");
                pet.SendAsync("搜知乎 阅读", none).GetAwaiter().GetResult();
                Check(pet.History.Last().Sources.Single().Url.EndsWith("/1"), "Ranked list fallback without model account");
                server.Start();
                pet.SaveProfile(null, "local choice", "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port, "local", "", true);
                var preference=DesktopPreferences.Load(data);
                preference.QuickChatLookup=true; preference.Save(data);
                pet.StopMemoryLearning();
                pet.ClearHistory();
                int previousSearches = searches;
                pet.SendAsync("看看我的知乎收藏", none).GetAwaiter().GetResult();
                var reply = Answer(server, "我们一起看第二条的摘要吧。");
                pet.SendAsync("第二篇讲了什么？", none).GetAwaiter().GetResult();
                string followUp = reply.GetAwaiter().GetResult();
                Check(followUp.Contains("阅读方法 2") && followUp.Contains("收藏摘要2") && !followUp.Contains("收藏摘要4"),
                    "Follow-up can discuss displayed summaries without sending undisplayed favorites");
                Check(!server.Pending() && !followUp.Contains("本轮原话的心情判读"),
                    "ordinal question asks for the source once without launching another model request");
                foreach (var prompt in new[]{"还有呢？","那然后呢","看看第十则。","第4条的作者写了什么？"}) {
                    reply = Answer(server,"还可以接着看。");
                    pet.SendAsync(prompt,none).GetAwaiter().GetResult();
                    var wire = reply.GetAwaiter().GetResult();
                    Check(pet.History.Last().ReadingScope == account.ReadingScope && !wire.Contains("本轮原话的心情判读") &&
                        !wire.Contains("【此刻的反应】") && !server.Pending(), "source-only follow-up uses one spoken request: " + prompt);
                }
                foreach (var prompt in new[]{"第一次独自上台，灯照得眼睛都睁不开。","第二天给你捎了两颗杏子。"}) {
                    Check(CompanionService.CanOfferFeeling(prompt),"an ordinal personal experience remains assessable");
                    reply = Answer(server,"我想把这一句记下来。");
                    pet.SendAsync(prompt,none).GetAwaiter().GetResult();
                    var wire = reply.GetAwaiter().GetResult();
                    Check(wire.Contains("【此刻的反应】") && pet.History.Last().ReadingScope == null && !server.Pending(),
                        "an independent ordinal experience releases old source scope and reaches the usual mood pathway");
                }
                pet.ClearHistory();
                reply = Answer(server, "咱们聊聊散步吧。");
                pet.SendAsync("我们聊聊散步吧", none).GetAwaiter().GetResult();
                string ordinary = reply.GetAwaiter().GetResult();
                Check(ordinary.Contains("知乎账号已配置") && !ordinary.Contains("阅读方法") && !ordinary.Contains(TestKey),
                    "Ordinary chat has accurate live capabilities without injecting collection data");
                reply = Answer(server, "可以去附近的公园。");
                pet.SendAsync("那你会给我推荐什么？", none).GetAwaiter().GetResult();
                reply.GetAwaiter().GetResult();
                Check(searches == previousSearches && pet.History.Last().Sources == null, "Follow-up on another topic stays in ordinary chat");
                string pending = pet.SendAsync("看你能不能调用知乎的搜索 能不能从知乎的搜索里读出结论 如实回答就好 PRIVATE-PRIOR-TURN",none).GetAwaiter().GetResult();
                Check(pending.Contains("关键词") && !server.Pending(),"A topic-free probe awaits a keyword without contacting the model");
                string continued = pet.SendAsync("继续搜久留美 看看有无返回值 能否调起搜索",none).GetAwaiter().GetResult();
                Check(searchQuery=="久留美" && continued.Contains("搜索摘要") && pet.History.Last().Sources.Count==3 && !server.Pending(),
                    "Quick lookup uses real snippets and links without sending history or a model request");
                preference.QuickChatLookup=false; preference.Save(data);
                // The two-response server below is dedicated to the tool call and its evidence.
                pet.SetEmotionalContinuity(pet.ActivePersona.Id,false);
                var model = NativeSearch(server,"阅读","我翻了下，其中一篇叫《阅读方法 2》，附上链接。");
                string conclusion = pet.SendAsync("去知乎搜阅读 然后总结一下",none).GetAwaiter().GetResult();
                var requests=model.GetAwaiter().GetResult();
                Check(searchQuery=="阅读" && requests[0].Contains("search_public"),"Native retrieval made the requested search; last query: "+searchQuery);
                Check(requests[1].Contains("tool_call_id"),"Missing tool_call_id on the model's second request");
                Check(requests[1].Contains("搜索摘要"),"Missing real search excerpt from the model's second request: "+conclusion);
                Check(!requests[1].Contains(TestKey),"A Zhihu credential appeared in the model request");
                Check(conclusion.Contains("阅读方法 2") && pet.History.Last().Sources.Count==3 && pet.History.Last().SearchAttempts.Single().ResultCount==4,
                    "Model answer, three displayed links, and total result count are retained: "+conclusion);
                int beforeLinks = searches;
                var savedUrls=pet.History.Last().Sources.Select(s=>s.Url).ToArray();
                model = NativeSearch(server,"阅读","刚才搜到的原帖在这里。",history:true);
                pet.SendAsync("给我链接",none).GetAwaiter().GetResult();
                Check(model.GetAwaiter().GetResult()[1].Contains("tool_call_id") && beforeLinks==searches &&
                    pet.History.Last().Sources.Select(s=>s.Url).SequenceEqual(savedUrls),
                    "Requesting the links shares the last actual sources without inventing links or performing another search");
                Links(pet, app);
                int savedCount = pet.History.Count;
                using (var stop = new CancellationTokenSource())
                {
                    model = NativeSearch(server,"阅读","这里有三篇可点开的文章。",stop.Cancel);
                    try { pet.SendAsync("搜知乎 阅读", stop.Token).GetAwaiter().GetResult(); throw new Exception("Cancelled selection was saved"); }
                    catch (OperationCanceledException) { }
                    model.GetAwaiter().GetResult();
                    Check(pet.History.Count == savedCount, "Cancellation after the tool result discards the unfinished answer");
                }
                model = NativeSearch(server,"阅读","这里有三篇可点开的文章。",account.Disconnect);
                try { pet.SendAsync("搜知乎 阅读", none).GetAwaiter().GetResult(); throw new Exception("Stale post was saved"); }
                catch (OperationCanceledException) { }
                model.GetAwaiter().GetResult();
                Check(pet.History.Count == savedCount, "An account switch after the search discards the stale result");
                Replies(Path.Combine(data,"reply-flow"),server);
                Together(Path.Combine(data,"together"),server,app);
                ClarifyProfile(Path.Combine(data,"profile-clarify"));
                RetryProfileInJournal(Path.Combine(data,"profile-retry"));
                Console.WriteLine("Zhihu chat passed: search, rankings, source links, co-reading drafts and retries, reply visibility, natural closings and optional motions.");
            }
            finally
            {
                server.Stop(); app.Shutdown();
                for (int i = 0; Directory.Exists(data) && i < 50; i++)
                    try { Directory.Delete(data,true); }
                    catch (IOException) { Thread.Sleep(100); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }
}
