using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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

        [STAThread]
        public static void Main()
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
                Console.WriteLine("Agenda journal passed: review, editable metadata, fold state, distinct inbox, retention and narrow layout.");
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
