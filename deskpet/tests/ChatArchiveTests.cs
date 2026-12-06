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
using System.Windows.Documents;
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
                panel.Navigate("chat"); Layout(panel);
                panel.ShowJournal(Rect.Empty,new Point(),false,delegate { panel.Navigate("chat"); }); Layout(panel);
                var list = Children<StackPanel>(panel).Single(p => AutomationProperties.GetName(p) == "聊天记录");
                var scroll = Children<ScrollViewer>(panel).Single(s=>s.Content==list);
                var expected=history.Select(t=>t.Content.Replace("［图片］ ", "")).ToList();
                Check(scroll.ScrollableHeight>0 && scroll.ScrollableHeight-scroll.VerticalOffset<3,"Opening a previously hidden journal shows its latest bubbles.");
                int first=expected.Count-80, end=expected.Count;
                Func<string,Button> navigation=name=>list.Children.OfType<Button>().SingleOrDefault(b=>AutomationProperties.GetName(b)==name);
                Action verify=delegate {
                    var messages=list.Children.OfType<DockPanel>().Select(b=>{
                        var box=Children<TextBoxBase>(b).Single();
                        var plain=box as TextBox;
                        if (plain!=null) return plain.Text;
                        var paragraph=((RichTextBox)box).Document.Blocks.OfType<Paragraph>().Single();
                        return new TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text;
                    }).ToList();
                    Check(messages.Count>0 && messages.Count<=160 && messages.SequenceEqual(expected.Skip(first).Take(end-first)),
                        "The current window contains contiguous old and new bubbles with no gaps or duplicates.");
                };
                verify();
                while (true) {
                    var older=navigation("更早的消息");
                    if (older == null) break;
                    int boundary=first-1;
                    end=Math.Min(end,first+80); first=Math.Max(0,first-80);
                    scroll.ScrollToTop(); Layout(panel);
                    older.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                    verify();
                    var row=list.Children.OfType<DockPanel>().ElementAt(boundary-first);
                    double y=row.TranslatePoint(new Point(),scroll).Y;
                    Check(Math.Abs(y)<3, "Older history opens at the last new old bubble; actual y="+y);
                    if (boundary>first) {
                        double before=scroll.VerticalOffset;
                        scroll.LineUp(); Layout(panel);
                        Check(scroll.VerticalOffset<before,"Can scroll upward through the loaded history.");
                    }
                }
                Check(first==0,"The first saved picture and question are reachable.");
                while(end<expected.Count) {
                    var newer=navigation("较新的消息");
                    Check(newer!=null,"Can page forward again.");
                    int boundary=end;
                    first=Math.Max(first,end-80); end=Math.Min(expected.Count,end+80);
                    scroll.ScrollToEnd(); Layout(panel);
                    newer.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                    verify();
                    var row=list.Children.OfType<DockPanel>().ElementAt(boundary-first);
                    double y=row.TranslatePoint(new Point(),scroll).Y;
                    Check(Math.Abs(y-Math.Max(0,scroll.ViewportHeight-row.ActualHeight))<3,
                        "Newer history opens at the first new bubble; actual y="+y+", height="+row.ActualHeight+", viewport="+scroll.ViewportHeight);
                    double before=scroll.VerticalOffset;
                    scroll.LineDown(); Layout(panel);
                    Check(scroll.VerticalOffset>before,"Can scroll downward to the next messages.");
                }
                // Return to an older window, then send through the same composer as a user.
                while (navigation("更早的消息")!=null) {
                    navigation("更早的消息").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                }
                Check(navigation("较新的消息")!=null,"Sending starts on a history page that excludes the latest reply.");
                const string note="记住：旧页窗台旁有朵小花";
                Children<TextBox>(panel).Single(t=>AutomationProperties.GetName(t)=="聊天输入框").Text=note;
                Children<Button>(panel).Single(b=>Equals(b.Content,"发送")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Until(panel,()=>!panel.WaitingForReply && service.History.Any(t=>t.Content==note));
                list=Children<StackPanel>(panel).Single(p=>AutomationProperties.GetName(p)=="聊天记录");
                scroll=Children<ScrollViewer>(panel).Single(s=>s.Content==list);
                Layout(panel);
                Check(navigation("较新的消息")==null && scroll.ScrollableHeight-scroll.VerticalOffset<3 &&
                    list.Children.OfType<DockPanel>().Last().DataContext is ChatEntry &&
                    ((ChatEntry)list.Children.OfType<DockPanel>().Last().DataContext).Content==service.Transcript.Last().Content,
                    "Sending from history returns to the newest reply at the bottom of the viewport.");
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
            Check(context.Any(t => t["content"].Contains("问79")) && context.Any(t => t["content"].Contains("问1纸")) &&
                context.Count(t => t["role"] == "assistant") >= 79,
                "Before the model-specific token check, history includes every eligible turn since the checkpoint.");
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

        private static void ColdJournal(string directory)
        {
            const string self="https://www.zhihu.com/people/fixture";
            var original=new CompanionService("虚构人设",directory);
            original.Zhihu.WebsiteRead=(d,o,u,p,a,t)=>Task.FromResult(new WebsitePage {Owner=self});
            original.Zhihu.SetWebsiteBrowsingAsync(true,CancellationToken.None).GetAwaiter().GetResult();
            string path=Path.Combine(directory,"companion.json");
            var state=CompanionService.ReadState(path);
            var owner=state.Character(state.PersonaId);
            var start=DateTime.UtcNow.AddHours(-3);
            owner.Letters=Enumerable.Range(0,6).Select(i=>new ChatLetter {Receipt="quiet:"+Guid.NewGuid().ToString("N"),
                Body="来信"+i,SentAtUtc=start.AddMinutes(i)}).ToList();
            for(int i=0;i<2;i++) {
                owner.Turns.Add(new ChatEntry {Role="user",Content="普通追问"+i,SentAtUtc=start.AddMinutes(7+i*2)});
                owner.Turns.Add(new ChatEntry {Role="assistant",Content="沿用网站上下文的答复"+i,SentAtUtc=start.AddMinutes(8+i*2),
                    ProfilePermissions=new[]{original.Zhihu.WebsitePermission}});
            }
            owner.CompletedRounds=2;
            WriteFixture(path,state);
            original.Zhihu.StopFavoritesSync();
            var restart=new CompanionService("虚构人设",directory);
            int checks=0;
            var wait=new TaskCompletionSource<WebsitePage>();
            restart.Zhihu.WebsiteRead=(d,o,u,p,a,t)=>{
                Check(u=="identity" && o==self && !a,"Opening history only requests the authorized browser identity.");
                checks++; return wait.Task;
            };
            var panel=new DeskPanel(restart) { Opacity=0, ShowInTaskbar=false, ShowActivated=false };
            try {
                panel.Navigate("chat"); Layout(panel);
                Check(checks==0 && restart.Transcript.Count==6,"A hidden cold journal does not visit the website.");
                panel.ShowJournal(Rect.Empty,new Point(),false,delegate { panel.Navigate("chat"); }); Layout(panel);
                var list=Children<StackPanel>(panel).Single(p=>AutomationProperties.GetName(p)=="聊天记录");
                Func<int> count=()=>list.Children.OfType<DockPanel>().Count();
                Check(count()==6 && checks==1,"Unrelated letters render while the journal verifies website history once.");
                var retry=Children<Button>(panel).Single(b=>Equals(b.Content,"重新核对"));
                wait.SetException(new IOException("离线测试"));
                Until(panel,()=>retry.IsVisible);
                Check(count()==6 && Children<TextBlock>(panel).Any(t=>t.IsVisible && t.Text.Contains("请检查网络")),
                    "After a failed connection the open journal explains the issue and retains its ordinary letters.");
                wait=new TaskCompletionSource<WebsitePage>();
                retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                Check(checks==2 && !retry.IsVisible,"After reconnecting the same control can verify the signed-in identity.");
                wait.SetResult(new WebsitePage {Owner="https://www.zhihu.com/people/changed"});
                Until(panel,()=>retry.IsVisible);
                Check(count()==6 && restart.Transcript.Count==6,"Another browser identity cannot unlock the old replies.");
                wait=new TaskCompletionSource<WebsitePage>();
                retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(panel);
                Check(checks==3 && !retry.IsVisible,"Retry needs neither a new chat message nor an app restart.");
                wait.SetResult(new WebsitePage {Owner=self});
                Until(panel,()=>count()==10);
                Check(list.Children.OfType<DockPanel>().Select(r=>((ChatEntry)r.DataContext).Content).SequenceEqual(restart.Transcript.Select(t=>t.Content)) &&
                    restart.History.Count==4,"Identity verification restores both full rounds in order without sending or duplicating a message.");
                panel.Hide(); panel.Show(); Layout(panel);
                Check(checks==3 && count()==10,"Showing an already verified journal does not revisit the website.");
                restart.Zhihu.SetWebsiteBrowsingAsync(false,CancellationToken.None).GetAwaiter().GetResult();
                Until(panel,()=>count()==6);
            } finally {panel.ShutdownPanel();restart.Zhihu.StopFavoritesSync();}
        }

        private static void Until(DeskPanel panel, Func<bool> check)
        {
            var deadline=DateTime.UtcNow.AddSeconds(10);
            do { Layout(panel); if (check()) return; Thread.Sleep(10); } while (DateTime.UtcNow<deadline);
            throw new InvalidOperationException("The open journal did not update.");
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
                ColdJournal(Path.Combine(directory, "cold-journal"));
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
