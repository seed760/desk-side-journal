using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class AgendaLifecycleTests
    {
        private static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
        private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.FromHours(8));

        private static void Milestones(string dir)
        {
            var store = new AgendaStore(dir);
            DateTimeOffset deadline = Start.AddHours(96);
            var draft = new AgendaDraft { Title = "核对素材", People = "小陈、小美", Category = "工作", Project = "桌宠",
                Location = "会议室", Notes = "交给领导前先审核", Due = deadline };
            var rows = store.AddRange(new[] { draft, new AgendaDraft { Title = "待定事项" } }, Start);
            var task = rows.Single(i => i.Title == draft.Title);
            Check(store.RetentionHours == 24 && task.People == draft.People && task.Location == draft.Location &&
                task.Notes == draft.Notes && task.Category == draft.Category && task.Project == draft.Project, "Persisted structured fields");
            string firstReceipt = null;
            foreach (var hours in new[] { 72, 24, 12, 1, 0 })
            {
                store = new AgendaStore(dir);
                var boundary = deadline.AddHours(-hours);
                var fresh = new List<AgendaItem>();
                store.Advance(boundary.AddTicks(-1), fresh);
                Check(fresh.Count == 0, "No notification before the threshold " + hours);
                rows = store.Advance(boundary, fresh);
                task = rows.Single(i => i.Id == task.Id);
                Check(fresh.Single().Id == task.Id && fresh[0].NoticeHours == hours && rows.Count(i => i.NoticeHours.HasValue) == 1 &&
                    task.NoticeUtc == AgendaStore.Stamp(boundary), "Exactly one persisted reminder per task at " + hours);
                if (hours == 72) firstReceipt = task.NoticeUtc;
                if (hours == 24)
                {
                    store.DismissNotice(task.Id, 72, firstReceipt);
                    Check(store.Read().Single(i => i.Id == task.Id).NoticeHours == 24, "Click on a replaced reminder cannot clear the new one");
                    store.DismissNotice(task.Id, 24, task.NoticeUtc);
                    Check(!store.Read().Any(i => i.NoticeHours.HasValue), "Reading the current notice clears its slot");
                }
                fresh.Clear();
                store.Advance(boundary, fresh);
                Check(fresh.Count == 0, "Repeated poll, including after dismiss, is silent");
            }
            Check(task.Done && task.AutoClosed && task.CompletedUtc == task.DueUtc, "Due marks the row as timed out");
            store.RecordDisplay(task, 0, false);
            var noAlerts = new List<AgendaItem>();
            store.Advance(deadline.AddHours(24).AddTicks(-1), noAlerts);
            Check(store.Read().Count == 2, "Retention interval is measured from deadline");
            rows = store.Advance(deadline.AddHours(24), noAlerts);
            Check(rows.Count == 1 && rows[0].DueUtc == null && !rows[0].Done && noAlerts.Count == 0,
                "Exact cleanup boundary removes timed-out task and its outstanding notice together");
        }

        private static void Changes(string dir)
        {
            var store = new AgendaStore(dir);
            Check(store.SetRetentionHours(36).Count == 0 && new AgendaStore(dir).RetentionHours == 36, "Custom duration survives an empty agenda and restart");
            foreach (int invalid in new[] { 0, 8761 })
            {
                try { store.SetRetentionHours(invalid); throw new Exception("Invalid settings accepted"); }
                catch (ArgumentOutOfRangeException) { }
            }
            try {
                store.AddRange(new[] { new AgendaDraft { Title = "有效项" }, new AgendaDraft { Title = "  " } }, Start);
                throw new Exception("Invalid batch accepted");
            } catch (ArgumentException) { }
            Check(store.Read().Count == 0, "Invalid last row cannot partially apply a batch");
            var task = store.Add("将要过期", Start.AddHours(1), Start).Single();
            var fresh = new List<AgendaItem>();
            store.Advance(Start, fresh);
            Check(fresh.Single().NoticeHours == 1, "Exact threshold at creation is eligible");
            var overdue = store.Advance(Start.AddHours(1), new List<AgendaItem>()).Single();
            Check(overdue.AutoClosed, "Timed out");
            DateTimeOffset rescheduled = Start.AddHours(100);
            var changed = store.Edit(task.Id, new AgendaDraft { Title = "延期", Due = rescheduled }, Start.AddHours(98)).Single();
            Check(!changed.Done && changed.NoticeHours == null, "Rescheduling reopens and retires the old notice");
            fresh.Clear();
            store.Advance(Start.AddHours(98), fresh);
            Check(fresh.Count == 0, "No 12-hour catch-up for a newly selected deadline two hours away");
            store.Advance(Start.AddHours(99), fresh);
            Check(fresh.Single().NoticeHours == 1, "New schedule reaches its own one-hour threshold");
            store.Edit(task.Id, new AgendaDraft { Title = "修改交付说明", Due = rescheduled, Notes = "补上日志" }, Start.AddHours(99));
            fresh.Clear();
            var unchangedDeadline = store.Advance(Start.AddHours(99), fresh).Single();
            Check(unchangedDeadline.NoticeHours == 1 && fresh.Count == 0, "Editing a title or description keeps its single current reminder");
            fresh.Clear();
            store.Advance(rescheduled, fresh);
            Check(fresh.Single().NoticeHours == 0, "New schedule reaches deadline");
            var reopened = store.SetDone(task.Id, false).Single();
            Check(!reopened.Done && reopened.DueUtc == null && reopened.NoticeHours == null, "Reopening an expired task makes it actionable");
            var due = Start.AddHours(200);
            store.Add("只保留最新档", due, Start);
            fresh.Clear();
            var latest = new AgendaStore(dir).Advance(due.AddHours(-4), fresh);
            Check(fresh.Single().NoticeHours == 12 && latest.Count(i => i.NoticeHours.HasValue) == 1, "Restart after missed milestones offers only the most recent stage");
            fresh.Clear();
            store.Advance(due.AddHours(36), fresh);
            Check(fresh.Count == 1 && fresh[0].NoticeHours == 0 && store.Read().Count == 2, "Deadline missed while offline still gets its own display after retention elapsed");
            store.RecordDisplay(fresh[0], 0, false); fresh.Clear();
            Check(store.Advance(due.AddHours(36),fresh).Count == 1 && fresh.Count == 0, "After its online display the overdue row can be cleaned immediately");
        }

        private static void ConcurrentReadAndWrite(string dir)
        {
            var store = new AgendaStore(dir);
            var due = Start.AddDays(4);
            store.AddRange(new[] { new AgendaDraft { Title = "校对文稿", Due = due },
                new AgendaDraft { Title = "核算清单", Due = due } }, Start);
            var fresh = new List<AgendaItem>();
            var boundary = due.AddHours(-24);
            using (File.Open(Path.Combine(dir, "agenda.json.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { store.Advance(boundary, fresh); throw new Exception("Locked poll succeeded"); }
                catch (IOException) { }
            }
            Check(fresh.Count == 0 && store.Read().All(i => !i.NoticeHours.HasValue), "Failed poll cannot leak unpublished notices");
            Task<List<AgendaItem>> poll;
            using (var started = new ManualResetEventSlim())
            {
                using (File.Open(Path.Combine(dir, "agenda.json.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    poll = Task.Run(() => { started.Set(); return store.Advance(boundary, fresh); });
                    started.Wait();
                    Thread.Sleep(40);
                    Check(!poll.IsCompleted, "The due check waits briefly for an in-flight agenda read.");
                }
                // The original poll finishes without waiting for the five-second reminder timer.
                var completed = poll.GetAwaiter().GetResult();
                Check(completed.All(i => i.NoticeHours == 24), "The same poll records both due items after the lock clears.");
            }
            var rows = store.Read();
            Check(fresh.Count == 2 && rows.All(i => i.NoticeHours == 24), "Two tasks at the same deadline keep two independent slots");
            store.SetDone(rows[0].Id, true);
            fresh.Clear();
            var advanced = new AgendaStore(dir).Advance(due.AddHours(-1), fresh);
            Check(fresh.Single().Id == rows[1].Id && advanced.Count(i => i.NoticeHours.HasValue) == 1,
                "Completing one task clears exactly its slot");
        }

        private static void DestinationBusy(string dir)
        {
            var store = new AgendaStore(dir);
            var due = Start.AddDays(1);
            var item = store.Add("核对原稿", due, Start).Single();
            string path = Path.Combine(dir, "agenda.json");
            byte[] before = File.ReadAllBytes(path);
            Task<List<AgendaItem>> saving;
            var fresh = new List<AgendaItem>();
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                saving = Task.Factory.StartNew(() => store.Advance(due, fresh), CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default);
                Check(SpinWait.SpinUntil(() => Directory.GetFiles(dir, "agenda.json.*.tmp").Length > 0 || saving.IsCompleted, 3000),
                    "Timed out waiting for staged agenda payload");
                Thread.Sleep(40);
                Check(!saving.IsCompleted && File.ReadAllBytes(path).SequenceEqual(before),
                    "Blocked replace keeps the old bytes readable until the holder releases its handle");
            }
            var saved = saving.GetAwaiter().GetResult().Single();
            Check(saved.Id == item.Id && saved.Done && fresh.Single().Id == item.Id &&
                new AgendaStore(dir).Read().Single().NoticeHours == 0, "Transient sharing conflict commits the complete data and one reminder");
            byte[] committed = File.ReadAllBytes(path);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                try { store.Delete(item.Id); throw new Exception("Persistent delete-sharing conflict was ignored"); }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    if (code != 32 && code != 33 && code != 1175) throw;
                }
                Check(File.ReadAllBytes(path).SequenceEqual(committed), "Persistent conflict leaves the entire committed document unchanged");
            }
            Check(!Directory.GetFiles(dir, "*.tmp").Any() && new AgendaStore(dir).Read().Single().Id == item.Id,
                "Failed replace releases the lock, retires its staged file, and retains a usable original");
        }

        private static void Legacy(string dir)
        {
            Directory.CreateDirectory(dir);
            var old = new[] { new { Id = "before-upgrade", Title = "旧版已发过提醒", CreatedUtc = AgendaStore.Stamp(Start),
                DueUtc = AgendaStore.Stamp(Start.AddDays(2)), Done = false, Reminded = true } };
            File.WriteAllText(Path.Combine(dir, "agenda.json"), new JavaScriptSerializer().Serialize(old));
            var store = new AgendaStore(dir);
            var fresh = new List<AgendaItem>();
            var row = store.Advance(Start.AddDays(2), fresh).Single();
            Check(row.Done && row.AutoClosed && fresh.Count == 0, "A v0.9 deadline receipt survives the upgrade");
            var later = store.Advance(Start.AddDays(3), fresh);
            Check(later.Count == 0 && fresh.Count == 0, "Legacy due reminder expires normally");
        }

        private static void FinishedEarly(string dir)
        {
            var store = new AgendaStore(dir);
            var deadline = Start.AddDays(6);
            var rows = store.AddRange(new[] { new AgendaDraft { Title = "交稿", Due = deadline },
                new AgendaDraft { Title = "自由写作" } }, Start);
            foreach (var task in rows) store.SetDone(task.Id, true);
            store.SetRetentionHours(36);
            var fresh = new List<AgendaItem>();
            foreach (var hours in new[] { -72, -24, -12, -1, 0, 35 })
            {
                rows = new AgendaStore(dir).Advance(deadline.AddHours(hours), fresh);
                Check(fresh.Count == 0 && rows.Count == 2 && rows.All(i => i.Done && !i.AutoClosed && !i.NoticeHours.HasValue),
                    "Manual completion stays quiet through each threshold and the due date");
            }
            var end = deadline.AddHours(36);
            Check(store.Advance(end.AddTicks(-1), fresh).Count == 2, "Retention starts at deadline even when finished early");
            Check(store.Advance(end, fresh).Single().DueUtc == null && fresh.Count == 0,
                "A completed deadline expires exactly at its configured retention boundary");
            Check(new AgendaStore(dir).Advance(end.AddYears(1), fresh).Single().Done && fresh.Count == 0,
                "A manually completed task without a deadline stays available");
        }

        public static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "ZhihuPet-agenda-life-" + Guid.NewGuid().ToString("N"));
            try
            {
                Milestones(Path.Combine(root, "milestones")); Changes(Path.Combine(root, "changes")); Legacy(Path.Combine(root, "legacy"));
                ConcurrentReadAndWrite(Path.Combine(root, "concurrent"));
                DestinationBusy(Path.Combine(root, "replace"));
                FinishedEarly(Path.Combine(root, "early"));
                Console.WriteLine("Agenda lifecycle passed: five milestones, transient and persistent sharing conflicts, retention, rescheduling, batch atomicity and legacy state.");
                return 0;
            }
            catch (Exception ex)
            {
                for (var cause = ex; cause != null; cause = cause.InnerException)
                {
                    Console.Error.WriteLine("{0} HR {1:X8}", cause.GetType().FullName, cause.HResult);
                    try { Console.Error.WriteLine(cause.Message); } catch (Exception) { }
                    Console.Error.WriteLine(cause.StackTrace);
                }
                return 1;
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
