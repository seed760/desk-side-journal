using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ChatTimeDisplayTests
    {
        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); }

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static void CheckBoundaries()
        {
            DateTime today = new DateTime(2026, 11, 25);
            DateTime time = new DateTime(2026,11,25,12,52,0,DateTimeKind.Utc);
            Check(DeskPanel.GroupTimeLabel(null, null, today) == null, "Undated rows have no label");
            Check(DeskPanel.GroupTimeLabel(null, time, today) == "20:52", "First known local time");
            Check(DeskPanel.GroupTimeLabel(time, time.AddMinutes(5).AddTicks(-1), today) == null,
                "No separator inside five minutes");
            Check(DeskPanel.GroupTimeLabel(time, time.AddMinutes(5), today) == "20:57", "Five minutes starts a group");
            Check(DeskPanel.GroupTimeLabel(time, time.AddMinutes(-1), today) == "20:51", "Clock adjustment starts a group");
            DateTime midnight = new DateTime(2026,11,24,16,0,0,DateTimeKind.Utc);
            Check(BeijingTime.ForConversation(midnight).Contains("2026年11月25日 星期三 00:00") &&
                BeijingTime.FromUtc(DateTime.SpecifyKind(midnight, DateTimeKind.Unspecified)) == today &&
                BeijingTime.FromWall(DateTime.SpecifyKind(today,DateTimeKind.Local)).UtcDateTime == midnight,
                "UTC records and wall-clock picker dates have explicit and distinct meanings");
            Check(ReadingQuestion.Within("昨天读了什么",midnight.AddSeconds(-1),midnight) &&
                !ReadingQuestion.Within("今天读了什么",midnight.AddSeconds(-1),midnight),
                "Reading history rolls over at Beijing midnight");
            Check(DeskPanel.GroupTimeLabel(midnight.AddSeconds(-1), midnight, today) == "00:00",
                "A new local date starts a group even one second later");
            Check(DeskPanel.GroupTimeLabel(null, midnight.AddSeconds(-1), today) == "昨天 23:59", "Yesterday");
            Check(DeskPanel.GroupTimeLabel(null, new DateTime(2026,11,23,3,0,0,DateTimeKind.Utc), today) ==
                "11月23日 11:00", "Earlier this year");
            Check(DeskPanel.GroupTimeLabel(null, new DateTime(2025,11,24,16,0,0,DateTimeKind.Utc), today) ==
                "2025年11月25日 00:00", "Previous year");
        }

        private static void CheckPendingRefresh()
        {
            DateTime start = new DateTime(2026, 11, 25, 20, 52, 0, DateTimeKind.Utc);
            var history = new List<ChatEntry> {
                new ChatEntry { Role = "user", Content = "在吗", SentAtUtc = start },
                new ChatEntry { Role = "assistant", Content = "在。", SentAtUtc = start.AddSeconds(1) },
                new ChatEntry { Role = "letter", Content = "给你捎句话。", SentAtUtc = start.AddMinutes(20) }
            };
            var pending = new ChatEntry { Role = "user", Content = "在吗", SentAtUtc = start.AddTicks(1500) };
            DeskPanel.IncludePendingMessage(history, pending);
            Check(history.Count == 3, "An already persisted send is shown just once during a refresh");
            pending.SentAtUtc = start.AddMinutes(7);
            DeskPanel.IncludePendingMessage(history, pending);
            Check(history.Count == 4 && history[2] == pending, "Repeating a message is allowed and respects an intervening letter");
        }

        private static void AddRound(StoredPersona owner, string question, string answer, DateTime? time)
        {
            owner.Turns.Add(new ChatEntry { Role = "user", Content = question, SentAtUtc = time });
            owner.Turns.Add(new ChatEntry { Role = "assistant", Content = answer, SentAtUtc = time.HasValue ?
                time.Value.AddMinutes(1) : (DateTime?)null });
            owner.CompletedRounds++;
        }

        private static string[] DisplayRows(DeskPanel panel)
        {
            panel.UpdateLayout();
            panel.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            panel.UpdateLayout();
            var list = Find<StackPanel>(panel).Single(s => AutomationProperties.GetName(s) == "聊天记录");
            var rows = new List<string>();
            foreach (UIElement child in list.Children)
            {
                var stamp = child as TextBlock;
                if (stamp != null)
                {
                    Check(stamp.HorizontalAlignment == HorizontalAlignment.Center, "Time belongs between messages");
                    rows.Add(stamp.Text);
                }
                else rows.Add(Find<TextBox>(child).Single().Text);
            }
            return rows.ToArray();
        }

        [STAThread]
        internal static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-time-ui-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            try
            {
                CheckBoundaries();
                CheckPendingRefresh();
                var service = new CompanionService("人设", dir);
                string path = Path.Combine(dir, "companion.json");
                string personaId = service.ActivePersona.Id;
                var state = CompanionService.ReadState(path);
                var owner = state.Character(personaId);
                DateTime day = BeijingTime.Today;
                DateTime first = BeijingTime.FromWall(day.AddHours(20).AddMinutes(52)).UtcDateTime;
                AddRound(owner, "旧消息", "旧回复", null);
                AddRound(owner, "一问", "一答", first);
                AddRound(owner, "二问", "二答", first.AddMinutes(5));
                const string body = "月亮出来了。";
                owner.Letters = new List<ChatLetter> { new ChatLetter { Body = body, AfterRound = 3,
                    Receipt = "moment:" + Guid.NewGuid().ToString("N"), SentAtUtc = first.AddMinutes(22) } };
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(state));
                panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                panel.Show();
                string prefix = day == BeijingTime.Today ? "" : "昨天 ";
                Check(DisplayRows(panel).SequenceEqual(new[] {"旧消息", "旧回复", prefix + "20:52",
                    "一问", "一答", "二问", "二答", prefix + "21:14", body}),
                    "Completed rounds and letters share group labels; unknown times stay blank");
                var conversation = Find<StackPanel>(panel).Single(s => AutomationProperties.GetName(s) == "聊天记录");
                var tips = conversation.Children.OfType<DockPanel>().ToDictionary(row => Find<TextBox>(row).Single().Text,
                    row => (string)row.ToolTip);
                Check(tips["旧消息"].Contains("没有记录") && tips["一问"].EndsWith("20:52") &&
                    tips["一答"].EndsWith("20:53") && tips[body].EndsWith("21:14"),
                    "Even when group labels are hidden, each bubble keeps its independently verifiable time.");
                Console.WriteLine("Chat time display passed: five-minute groups, Beijing dates, legacy rows and letters in WPF.");
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
            finally
            {
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
