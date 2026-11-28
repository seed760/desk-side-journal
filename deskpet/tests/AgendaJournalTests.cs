using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class AgendaJournalTests
    {
        private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var element in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return element;
        }
        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            window.UpdateLayout();
        }
        private static T Named<T>(Window window, string label) where T : FrameworkElement
        { return Find<T>(window).Single(c => c.IsVisible && AutomationProperties.GetName(c) == label); }

        private static void Click(Window window, string label)
        {
            var ctl = Find<Button>(window).Single(b => b.IsVisible &&
                (Equals(b.Content, label) || AutomationProperties.GetName(b) == label));
            ctl.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(window);
        }

        private static void SelectTask(Window window, string title)
        {
            var check = Named<CheckBox>(window, "选择：" + title);
            check.IsChecked = true;
            check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(window);
        }

        private static void Drop(AgendaView view, Border target, string id, bool after)
        {
            // WPF exposes drag events publicly but constructs their arguments inside its OLE message pump.
            var drag = typeof(AgendaView).GetField("dragging", BindingFlags.Instance | BindingFlags.NonPublic);
            drag.SetValue(view, id);
            try {
                var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { new DataObject("ZhihuPet.Agenda.TaskId", id), DragDropKeyStates.LeftMouseButton,
                        DragDropEffects.Move, target, new Point(5, after ? target.ActualHeight - 1 : 1) }, CultureInfo.InvariantCulture);
                e.RoutedEvent = DragDrop.DropEvent; target.RaiseEvent(e);
                Check(e.Handled && e.Effects == DragDropEffects.Move, "WPF routed drop reaches card/folder handler");
            }
            finally { drag.SetValue(view, null); }
        }

        private static void CardActions(Window window, AgendaView view, AgendaStore store, DateTimeOffset now)
        {
            var draft = store.Read().Single(i => i.Title == "整理错题");
            var poster = store.Read().Single(i => i.Title == "定稿");
            Click(window, "修改截止：整理错题");
            Named<DatePicker>(window, "截止日期").SelectedDate = now.AddDays(2).Date;
            Named<TextBox>(window, "截止时分").Text = "25:90"; Click(window, "保存时间");
            Check(!store.Read().Single(i => i.Id == draft.Id).Done && store.Read().Single(i => i.Id == draft.Id).DueUtc == null,
                "Invalid shortcut date keeps editor open and storage unchanged");
            Named<TextBox>(window, "截止时分").Text = "17:45"; Click(window, "保存时间");
            Check(AgendaStore.Parse(store.Read().Single(i => i.Id == draft.Id).DueUtc).LocalDateTime == now.AddDays(2).Date.AddHours(17).AddMinutes(45),
                "Deadline chip saves calendar date and time");
            Click(window, "修改截止：整理错题"); Click(window, "设为未定");
            Check(store.Read().Single(i => i.Id == draft.Id).DueUtc == null, "Clearing the shortcut deadline persists");
            Click(window, "删除：整理错题"); Click(window, "取消");
            Check(store.Read().Count == 3, "Cancel single deletion keeps original");

            Drop(view, Named<Border>(window, "待办卡片：定稿"), draft.Id, false); Layout(window);
            var moved = store.Read().Single(i => i.Id == draft.Id);
            Check(moved.Category == "工作" && moved.Project == "海报" &&
                AgendaStore.InDisplayOrder(store.Read()).Where(i => i.Project == "海报").First().Id == draft.Id,
                "Dropping above a card persists membership and order");
            Drop(view, Named<Border>(window, "待办卡片：定稿"), draft.Id, true); Layout(window);
            Check(AgendaStore.InDisplayOrder(store.Read()).Where(i => i.Project == "海报").First().Id == poster.Id,
                "Dropping on bottom half inserts after the target");
            var folder = Named<Expander>(window, "项目：终稿"); folder.IsExpanded = false; Layout(window);
            Drop(view, (Border)folder.Parent, draft.Id, true); Layout(window);
            Check(store.Read().Single(i => i.Id == draft.Id).Project == "终稿", "Drop on collapsed folder");
            var category = Named<Expander>(window, "分类：工作");
            Drop(view, (Border)category.Parent, draft.Id, true); Layout(window);
            Check(store.Read().Single(i => i.Id == draft.Id).Project == null, "Category header supports moving out of a project");

            Click(window, "批量管理"); SelectTask(window, "整理错题"); SelectTask(window, "定稿"); Click(window, "批量划去");
            Check(store.Read().Count(i => i.Done) == 2 && !store.Read().Single(i => i.Title == "检查稿件").Done,
                "Batch strike touches only selected tasks");
            SelectTask(window, "整理错题"); Click(window, "批量删除"); Click(window, "取消");
            SelectTask(window, "定稿"); Click(window, "批量删除"); Click(window, "确认删除"); Click(window, "退出批量");
            Check(store.Read().Single().Title == "检查稿件", "Batch deletion requires confirmation and preserves unselected tasks");
            Named<Expander>(window, "项目：终稿").IsExpanded = true; Layout(window);
            Click(window, "删除：检查稿件"); Click(window, "确认删除"); Check(store.Read().Count == 0, "Single delete confirms");
        }

        private static void CheckDrafts(Window window, string text, DateTime day, string previewName)
        {
            Named<TextBox>(window, "待办原文").Text = text;
            Named<DatePicker>(window, "原消息日期").SelectedDate = day;
            Click(window, "整理成待办");
            var selected = Find<CheckBox>(window).Where(c => c.IsVisible &&
                AutomationProperties.GetName(c).StartsWith("选入：", StringComparison.Ordinal)).ToList();
            Check(selected.Count == 2 && selected.All(c => c.IsChecked == true),
                "Both appointments appear as independently selected drafts: " + text);
            var directory = Environment.GetEnvironmentVariable("ZHIHUDESKPET_AGENDA_MULTI_PREVIEW");
            if (String.IsNullOrWhiteSpace(directory)) return;
            var view = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            var paper = new DrawingVisual();
            using (var canvas = paper.RenderOpen())
                canvas.DrawRectangle(Paper.White, null, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
            bitmap.Render(paper);
            bitmap.Render(view);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(directory);
            using (var output = File.Create(Path.Combine(directory, previewName + ".png"))) encoder.Save(output);
        }

        private static void PairedReminders(Window window, string directory)
        {
            var store = new AgendaStore(directory);
            var previous = new HashSet<string>(store.Read().Select(i => i.Id));
            var day = new DateTime(2026, 11, 28);
            CheckDrafts(window, "明天和后天的早上10点提醒我", day, "shared-morning");
            var visibleText = Find<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text).ToList();
            Check(visibleText.Contains("2026-11-29 10:00") && visibleText.Contains("2026-11-30 10:00"),
                "Both dates and their common morning time are legible before saving");
            Click(window, "确认加入待办");
            var entries = new AgendaStore(directory).Read().Where(i => !previous.Contains(i.Id)).ToList();
            Check(entries.Count == 2 && entries.Select(i => AgendaStore.Parse(i.DueUtc).LocalDateTime).OrderBy(t => t)
                .SequenceEqual(new[] { day.AddDays(1).AddHours(10), day.AddDays(2).AddHours(10) }),
                "Both calendar reminders survive a reload");

            previous.UnionWith(entries.Select(i => i.Id));
            DateTimeOffset start = DateTimeOffset.Now;
            CheckDrafts(window, "一分钟和两分钟后分别提醒我一次", start.LocalDateTime.Date, "relative-minutes");
            DateTimeOffset finish = DateTimeOffset.Now;
            Click(window, "确认加入待办");
            var times = new AgendaStore(directory).Read().Where(i => !previous.Contains(i.Id))
                .Select(i => AgendaStore.Parse(i.DueUtc)).OrderBy(t => t).ToList();
            Check(times.Count == 2 && times[0] >= start.AddMinutes(1) && times[0] <= finish.AddMinutes(1) &&
                times[1] - times[0] == TimeSpan.FromMinutes(1), "Both countdowns use the same original timestamp, including seconds");
        }

        [STAThread]
        public static int Main()
        {
            try { Run(); return 0; }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Agenda journal failed: " + ex.GetType().FullName + ": " + ex.Message);
                return 1;
            }
        }

        private static void Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-agenda-journal-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new Window { Width = 420, Height = 390, Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
            AgendaView view = null;
            try
            {
                var store = new AgendaStore(dir);
                var now = DateTimeOffset.Now;
                store.AddRange(new[] {
                    new AgendaDraft { Title = "检查稿件", Category = "工作", Project = "海报", Notes = "先请小陈审核" },
                    new AgendaDraft { Title = "定稿", Category = "工作", Project = "海报", Due = now.AddMinutes(25) }
                }, now.AddHours(-4));
                view = new AgendaView(dir);
                var alerts = new List<string>();
                view.ReminderDue += alerts.Add;
                window.Content = view; window.Show(); Layout(window);
                Check(alerts.Count == 1 && alerts.Single().Contains("1 小时"), "Live agenda raises the newest applicable stage");
                var group = Named<Expander>(window, "分类：工作");
                var project = Named<Expander>(window, "项目：海报");
                project.IsExpanded = false; Layout(window);
                Check(group.IsExpanded && !Find<Button>(window).Any(b => b.IsVisible && AutomationProperties.GetName(b) == "编辑：检查稿件"),
                    "Project collapses independently of its category");
                group.IsExpanded = false; Layout(window);
                Click(window, "知乎娘提醒");
                Check(Find<TextBlock>(window).Any(t => t.IsVisible && t.Text.Contains("提前 1 小时提醒")), "Reminder center identifies the stage");
                Named<TextBox>(window, "到期保留小时").Text = "48"; Click(window, "保存");
                Check(new AgendaStore(dir).RetentionHours == 48, "Retention setting is editable");
                Click(window, "已读：定稿");
                Check(!store.Read().Any(i => i.NoticeHours.HasValue), "Dismissed entry is removed");
                Click(window, "返回待办");
                group = Named<Expander>(window, "分类：工作");
                Check(!group.IsExpanded, "Fold state survives navigation");
                group.IsExpanded = true; Layout(window); project = Named<Expander>(window, "项目：海报");
                Check(!project.IsExpanded, "Project fold state also survives navigation"); project.IsExpanded = true; Layout(window);
                Click(window, "编辑：检查稿件");
                Named<TextBox>(window, "相关人物").Text = "小陈、小李"; Named<TextBox>(window, "地点").Text = "图书馆";
                Named<TextBox>(window, "子项目").Text = "终稿"; Named<TextBox>(window, "说明与交付顺序").Text = "小陈审核后交给小李";
                Named<TextBox>(window, "截止时间").Text = "99:99"; Click(window, "保存更改");
                Check(store.Read().Single(i => i.Title == "检查稿件").DueUtc == null && Named<TextBox>(window, "地点").Text == "图书馆",
                    "Invalid cutoff leaves task and draft intact");
                Named<TextBox>(window, "截止时间").Text = now.AddDays(9).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                Click(window, "保存更改");
                var updated = store.Read().Single(i => i.Title == "检查稿件");
                Check(updated.People == "小陈、小李" && updated.Location == "图书馆" && updated.Notes.Contains("审核后") &&
                    updated.Project == "终稿" && updated.DueUtc != null && Named<Expander>(window, "项目：终稿").IsExpanded,
                    "Editing metadata and cutoff persists and moves the task into its new project");
                Named<TextBox>(window, "待办原文").Text = "准备笔记";
                Click(window, "整理成待办");
                Check(store.Read().Count == 2 && Named<TextBox>(window, "事件").Text.Length > 0, "New drafts are editable before saving");
                Named<TextBox>(window, "分类").Text = "学习"; Named<TextBox>(window, "子项目").Text = "几何";
                Named<TextBox>(window, "事件").Text = "整理错题";
                Click(window, "知乎娘提醒"); Click(window, "返回待办");
                Check(Named<TextBox>(window, "事件").Text == "整理错题", "Visiting the inbox preserves the unsaved review");
                Click(window, "确认加入待办");
                Check(store.Read().Count == 3 && store.Read().Any(i => i.Title == "整理错题" && i.Project == "几何") &&
                    Find<ScrollViewer>(window).All(s => s.ScrollableWidth < 1), "Review adds one task and keeps the narrow journal free of horizontal scroll");
                CardActions(window, view, store, now);
                Named<TextBox>(window, "待办原文").Text = "提醒我3分钟后看电脑";
                DateTimeOffset earliest = DateTimeOffset.Now.AddMinutes(3);
                Click(window, "整理成待办");
                DateTimeOffset latest = DateTimeOffset.Now.AddMinutes(3);
                string draftDeadline = Named<TextBox>(window, "截止时间").Text;
                Check(Named<TextBox>(window, "事件").Text == "看电脑" && store.Read().Count == 0,
                    "Short reminders show the action as a draft before saving");
                Click(window, "确认加入待办");
                var reminder = new AgendaStore(dir).Read().Single();
                var actualDue = AgendaStore.Parse(reminder.DueUtc);
                Check(reminder.Title == "看电脑" && actualDue >= earliest && actualDue <= latest &&
                    draftDeadline == actualDue.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    "Saving the minutes-only draft preserves the full three-minute deadline including seconds");
                Click(window, "修改截止：看电脑"); Click(window, "保存时间");
                Check(new AgendaStore(dir).Read().Single().DueUtc == reminder.DueUtc,
                    "Saving an unchanged deadline chip preserves the relative reminder to the original tick");
                PairedReminders(window, dir);
                Console.WriteLine("Agenda journal passed: paired morning and minute reminders from review to disk, three-minute reminder precision, metadata, folders, drag order, deadline chips, deletion, batch actions and narrow layout.");
            }
            finally
            {
                if (view != null) view.Stop();
                window.Close(); app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
