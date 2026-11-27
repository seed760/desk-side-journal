using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class AgendaTests
    {
        private static void Verify(bool condition, string failure)
        {
            if (!condition) throw new Exception(failure);
        }

        private static IEnumerable<T> ChildrenOf<T>(DependencyObject element) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var child = VisualTreeHelper.GetChild(element, i);
                if (child is T) yield return (T)child;
                foreach (T item in ChildrenOf<T>(child)) yield return item;
            }
        }

        private static void VerifyCardStore(string directory, DateTimeOffset now)
        {
            var store = new AgendaStore(directory);
            string pending = store.Add("未定", null, now)[0].Id;
            string later = store.Add("后到", now.AddDays(8), now).Single(i => i.Title == "后到").Id;
            string first = store.Add("先到", now.AddHours(2), now).Single(i => i.Title == "先到").Id;
            // The previous release had no manual sort metadata.
            string path = Path.Combine(directory, "agenda.json");
            File.WriteAllText(path, File.ReadAllText(path).Replace(",\"ManualOrder\":null", ""));
            var ordered = AgendaStore.InDisplayOrder(store.Read()).Select(i => i.Id);
            Verify(ordered.SequenceEqual(new[] { first, later, pending }), "Legacy rows sort by deadline, then undated");
            var notices = new List<AgendaItem>();
            store.Advance(now.AddHours(1), notices);
            Verify(notices.Single().Id == first, "Reminder exists before quick rescheduling");
            var earlierStage = notices.ToList();
            Verify(store.MarkNoticesViewed(earlierStage).Single(i => i.Id == first).NoticeViewed,
                "Viewing the incoming item persists its badge receipt without removing the task");
            notices.Clear(); store.Advance(now.AddHours(2), notices);
            var newer = store.MarkNoticesViewed(earlierStage).Where(i => i.NoticeHours.HasValue && !i.NoticeViewed).ToArray();
            Verify(newer.Length == 1 && newer[0].Id == first && newer[0].NoticeHours == 0,
                "The same task has one new badge at the next threshold, and a stale view cannot mark it read");
            var revised = store.Reschedule(first, now.AddDays(12), now.AddHours(1)).Single(i => i.Id == first);
            Verify(revised.LastNoticeHours == null && revised.NoticeHours == null && !revised.Reminded,
                "Quick rescheduling clears the earlier reminder stage and receipt");
            store.Move(pending, null, null, later, false);
            var newStore = new AgendaStore(directory);
            Verify(AgendaStore.InDisplayOrder(newStore.Read()).Select(i => i.Id).SequenceEqual(new[] { pending, later, first }),
                "Manually arranged order persists after a new store instance");
            store.Move(later, "学习", "阅读", null, true);
            store.Move(first, "学习", "阅读", later, false);
            var saved = newStore.Read();
            Verify(saved.Single(i => i.Id == first).DueUtc == revised.DueUtc &&
                AgendaStore.InDisplayOrder(saved).Where(i => i.Project == "阅读").Select(i => i.Id).SequenceEqual(new[] { first, later }),
                "Cross-folder moves retain deadlines and the requested insertion point");
            store.SetDone(new[] { first, pending, "missing" }, true);
            Verify(newStore.Read().Where(i => i.Done).Count() == 2 && !newStore.Read().Single(i => i.Id == later).Done,
                "Batch completion ignores missing IDs and preserves unselected tasks");
            Verify(store.Delete(new[] { first, later, "missing" }).Single().Id == pending, "Batch delete preserves the unselected task");
        }

        [STAThread]
        public static int Main()
        {
            string temp = Path.Combine(Path.GetTempPath(), "ZhihuPet-agenda-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new AgendaStore(temp);
                var now = DateTimeOffset.UtcNow;
                Verify(store.Read().Count == 0, "New agenda");
                string first = store.Add("  第一章  ", now.AddMinutes(1), now)[0].Id;
                string second = store.Add("第二章", null, now).Single(i => i.Id != first).Id;
                VerifyCardStore(Path.Combine(temp, "cards"), now);
                Verify(new AgendaStore(temp).Read()[0].Title == "第一章", "Trim and restart");
                var due = new List<AgendaItem>();
                store.Advance(now, due);
                Verify(due.Count == 0, "Early notification");
                store.SetDone(first, true);
                store.Advance(now.AddMinutes(2), due);
                Verify(due.Count == 0, "Completed task notification");
                store.SetDone(first, false);
                store.Advance(now.AddMinutes(2), due);
                Verify(due.Count == 1 && due[0].Title == "第一章" && due[0].NoticeHours == 0, "Due notification");
                store.SetDone(first, true);
                store.SetDone(first, false);
                due.Clear();
                new AgendaStore(temp).Advance(now.AddMinutes(3), due);
                Verify(due.Count == 0, "Duplicate alert after restart");
                Verify(store.Delete(first).Count == 1 && store.Delete(second).Count == 0, "Delete");
                string underLock = Path.Combine(temp, "agenda.json.lock");
                using (new FileStream(underLock, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    bool failed = false;
                    try { store.Add("冲突", null, now); }
                    catch (IOException) { failed = true; }
                    Verify(failed, "Concurrent writer");
                }
                Verify(store.Read().Count == 0, "Conflict recovery");
                store.Add("离开时到期", now.AddMinutes(-1), now.AddHours(-1));

                var view = new AgendaView(temp);
                var notifications = new List<string>();
                view.ReminderDue += notifications.Add;
                view.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Verify(notifications.Count == 1 && notifications[0].Contains("离开时到期"), "Startup alert");
                view.Measure(new Size(620, 460));
                view.Arrange(new Rect(0, 0, 620, 460));
                view.UpdateLayout();
                var input = ChildrenOf<TextBox>(view).First(x => x.MaxLength == 3000);
                input.Text = "复习几何";
                var add = ChildrenOf<Button>(view).First(b => Equals(b.Content, "整理成待办"));
                add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                view.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                view.UpdateLayout();
                Verify(!store.Read().Any(x => x.Title == "复习几何"), "Preview never saves by itself");
                ChildrenOf<Button>(view).Single(b => Equals(b.Content, "确认加入待办"))
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Verify(store.Read().Any(x => x.Title == "复习几何"), "UI add");
                view.Stop();
                Verify(!Directory.GetFiles(temp, "*.tmp").Any(), "Temporary writes");
                Console.WriteLine("Agenda tests passed: persistence, complete/reopen/delete, due timing, deduplication, lock conflict, startup catch-up, WPF input.");
                return 0;
            }
            finally
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, true);
                }
            }
        }
    }
}
