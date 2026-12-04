using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ChatArchiveTests
    {
        private static void Check(bool ok, string detail)
        { if (!ok) throw new InvalidOperationException(detail); }

        private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Children<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static void Layout(DeskPanel panel)
        {
            panel.UpdateLayout();
            panel.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            panel.UpdateLayout();
        }

        private static void CheckPages(CompanionService service)
        {
            var history = service.Transcript;
            var panel = new DeskPanel(service) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
            try {
                panel.Navigate("chat"); panel.Show(); Layout(panel);
                var list = Children<StackPanel>(panel).Single(p => AutomationProperties.GetName(p) == "聊天记录");
                var pages = new List<string>();
                while (true) {
                    var bubbles = list.Children.OfType<DockPanel>().ToList();
                    Check(bubbles.Count > 0 && bubbles.Count <= 80, "The notebook renders one bounded page.");
                    var messages = bubbles.Select(b => Children<TextBox>(b).Single().Text).ToList();
                    if (pages.Count == 0) Check(messages.Last() == history.Last().Content, "Opening shows the latest reply.");
                    pages.InsertRange(0, messages);
                    var older = list.Children.OfType<Button>().SingleOrDefault(b => AutomationProperties.GetName(b) == "更早的消息");
                    if (older == null) break;
                    older.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                }
                Check(pages.SequenceEqual(history.Select(t => t.Content.Replace("［图片］ ", ""))),
                    "All old and new bubbles remain reachable without gaps or duplicates.");
                var newer = list.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "较新的消息");
                newer.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                Check(list.Children.OfType<Button>().Any(b => AutomationProperties.GetName(b) == "更早的消息"), "Can page forward again.");
            } finally { panel.ShutdownPanel(); }
        }

        private static void WriteFixture(string path, CompanionState state)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
            File.WriteAllText(path, serializer.Serialize(state));
        }

        private static void KeepAllRounds(string directory)
        {
            var service = new CompanionService("人设", directory);
            var original = service.ActivePersona.Id;
            var other = service.SavePersona(null, "第二份", "另一份手记");
            service.SelectPersona(other);
            service.SendAsync("记住：周末做面包", CancellationToken.None).GetAwaiter().GetResult();
            service.SelectPersona(original);

            using (var input = Art.Open("pet.portrait")) {
                var picture = ChatImageAttachment.Load(input, "测试图.png", 8000000);
                service.SendTurnAsync("https://example.org/old 把这个链接和这张图片都发给我",
                    CancellationToken.None, DateTime.UtcNow.AddDays(-3), picture).GetAwaiter().GetResult();
            }
            var first = service.History.First();
            Check(first.PictureId != null, "The oldest message has a real saved picture.");
            var path = Path.Combine(directory, "companion.json");
            var state = CompanionService.ReadState(path);
            var owner = state.Character(original);
            for (int i = 1; i < 80; i++) {
                owner.Turns.Add(new ChatEntry { Role = "user", Content = "问" + i + new string('纸', 650) });
                owner.Turns.Add(new ChatEntry { Role = "assistant", Content = "答" + i + new string('墨', 650) });
            }
            owner.CompletedRounds = 80;
            WriteFixture(path, state);
            service.SendAsync("记住：窗边有一盆茉莉", CancellationToken.None).GetAwaiter().GetResult();
            var restart = new CompanionService("人设", directory);
            var saved = restart.History;
            Check(saved.Count == 162 && saved.Sum(t => t.Content.Length) > 100000 && saved[0].Content == first.Content &&
                saved[0].PictureId == first.PictureId && restart.ChatPicturePath(first.PictureId) != null &&
                saved[1].Sources.Any(s => s.Url.StartsWith("https://example.org/old")), "Round, link and picture survive both former limits and restart.");
            bool scoped;
            var context = restart.Context(CompanionService.ReadState(path).Character(original), "再聊一会儿", false, null,
                new List<MemoryNode>(), out scoped);
            Check(context.Any(t => t["content"].Contains("问79")) && context.All(t => !t["content"].Contains("问1纸")) &&
                context.Count(t => t["role"] == "assistant") <= CompanionService.MaxContextRounds &&
                context.Where(t => t["role"] == "assistant" || t["role"] == "user" && t != context.Last())
                    .Sum(t => t["content"].Length) <= CompanionService.MaxContextCharacters,
                "A permanent local archive still sends only a bounded recent window.");
            CheckPages(restart);
            restart.ClearHistory();
            Check(!restart.HasStoredConversation && restart.Transcript.Count == 0 && restart.ChatPicturePath(first.PictureId) == null,
                "Manual clearing removes messages and releases the unreferenced attachment.");
            restart.SelectPersona(other);
            Check(restart.History.Count == 2, "Clearing one persona preserves another persona's conversation.");
        }

        private static void KeepAllLetters(string directory)
        {
            var account = new ZhihuAccountService(directory, new ZhihuOfficialClient((uri, key, ct) =>
                Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var service = new CompanionService("人设", directory, account);
            account.ConnectAsync("archive-fixture", CancellationToken.None).GetAwaiter().GetResult();
            var persona = service.GetReadingPersona();
            var path = Path.Combine(directory, "companion.json");
            var state = CompanionService.ReadState(path);
            var owner = state.Character(state.PersonaId);
            owner.Letters = Enumerable.Range(0, 256).Select(i => new ChatLetter {
                Receipt = "quiet:" + Guid.NewGuid().ToString("N"), Body = "旧来信" + i,
                SentAtUtc = DateTime.UtcNow.AddDays(-3).AddMinutes(i)
            }).ToList();
            WriteFixture(path, state);
            var post = new ZhihuPost { Title = "窗边", Url = "https://www.zhihu.com/question/123/answer/456" };
            Check(service.DeliverLetter(persona, account.ReadingScope, post, "窗边有一朵小花。", ZhihuOfficialClient.PostKey(post.Url),
                DateTime.UtcNow) == LetterDelivery.Added, "The 257th real letter can be delivered.");
            var restart = new CompanionService("人设", directory, account);
            var messages = restart.Transcript;
            Check(messages.Count == 257 && messages[0].Content == "旧来信0" && messages.Last().Sources.Single().Url == post.Url,
                "Restart keeps the earliest and latest letter.");
            restart.ClearHistory();
            Check(!restart.HasStoredConversation && restart.Transcript.Count == 0 &&
                CompanionService.ReadState(path).Character(state.PersonaId).Letters.All(l => l.Body == null),
                "Clearing removes visible text and retains only deduplication receipts.");
        }

        private static void LargeFile(string directory)
        {
            var service = new CompanionService("人设", directory);
            var path = Path.Combine(directory, "companion.json");
            var state = CompanionService.ReadState(path);
            var owner = state.Character(state.PersonaId);
            string chunk = new string('a', 32768);
            for (int i = 0; i < 512; i++) {
                owner.Turns.Add(new ChatEntry { Role = "user", Content = chunk });
                owner.Turns.Add(new ChatEntry { Role = "assistant", Content = chunk });
            }
            owner.CompletedRounds = 512;
            WriteFixture(path, state);
            Check(new FileInfo(path).Length > 32 * 1024 * 1024, "Exercise the actual previous serializer limit.");
            service.SavePersona(owner.Id, "大存档", "人设");
            var updated = CompanionService.ReadState(path).Character(owner.Id);
            Check(updated.Name == "大存档" && updated.Turns.Count == 1024 && updated.Turns[0].Content == chunk &&
                updated.Turns.Last().Content == chunk, "A real large local file can be read, updated and reopened.");
        }

        [STAThread]
        internal static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var directory = Path.Combine(Path.GetTempPath(), "ZhihuDeskPet-archive-" + Guid.NewGuid().ToString("N"));
            try {
                KeepAllRounds(Path.Combine(directory, "rounds"));
                KeepAllLetters(Path.Combine(directory, "letters"));
                LargeFile(Path.Combine(directory, "large"));
                Console.WriteLine("Chat archive passed: durable rounds, pictures, links, letters, notebook pages, manual clearing and large JSON.");
            } finally {
                app.Shutdown();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
