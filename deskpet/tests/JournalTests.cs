using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class JournalTests
    {
        private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Controls<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Layout(FrameworkElement root, int width, int height)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        }

        private static void ExportPreview(FrameworkElement root)
        {
            var target = Environment.GetEnvironmentVariable("ZHIHUDESKPET_JOURNAL_PREVIEW");
            if (String.IsNullOrWhiteSpace(target)) return;
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * 1.5),
                (int)Math.Ceiling(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            image.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(target)) encoder.Save(file);
        }

        [STAThread]
        public static void Main()
        {
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-Journal-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            try
            {
                var store = new AgendaStore(data);
                DateTimeOffset now = DateTimeOffset.Now;
                var rows = store.AddRange(new[] {
                    new AgendaDraft { Title = "读完第二章", Category = "学习", Project = "读书会", Due = now.Date.AddDays(1).AddHours(18),
                        Location = "图书馆" },
                    new AgendaDraft { Title = "整理读书笔记", Category = "学习", Project = "读书会" },
                    new AgendaDraft { Title = "把书放进背包", Category = "生活" }
                }, now);
                var completed = rows.Single(t => t.Title == "把书放进背包");
                store.SetDone(completed.Id, true);
                panel = new DeskPanel(new CompanionService("示例人设", data));
                var root = (FrameworkElement)panel.Content;
                string[] labels = { "聊天", "待办", "专注", "三子棋", "设置" };
                string[] headings = { "桌边聊天", "待办手帐", "专注计时", "三子棋", "设置" };
                foreach (int width in new[] { 450, 728 })
                {
                    int height = width < 500 ? 343 : 516;
                    Layout(root, width, height);
                    for (int i = 0; i < labels.Length; i++)
                    {
                        var tab = Controls<Button>(root).Single(c => AutomationProperties.GetName(c) == labels[i]);
                        tab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(root, width, height);
                        var position = tab.TranslatePoint(new Point(), root);
                        Check(position.X > width * .7 && position.Y + tab.ActualHeight <= height, "Bookmark visible at " + width);
                        Check(AutomationProperties.GetItemStatus(tab) == "当前页" && tab.Focusable, "Keyboard accessible current page");
                        Check(Controls<TextBlock>(root).Any(t => t.IsVisible == root.IsVisible && t.Text == headings[i] &&
                            t.FontSize >= 20), "Correct page for " + labels[i]);
                        if (i != 1) continue;
                        var add = Controls<Button>(root).Single(c => Equals(c.Content, "整理成待办"));
                        var input = Controls<TextBox>(root).Single(c => AutomationProperties.GetName(c) == "待办原文");
                        var row = Controls<CheckBox>(root).Single(c => AutomationProperties.GetName(c).Contains("读完第二章"));
                        Check(row.TranslatePoint(new Point(), root).Y < input.TranslatePoint(new Point(), root).Y,
                            "Task list is above its composer");
                        Check(input.ActualWidth > 100 && add.ActualHeight >= 28, "Task entry remains usable");
                        if (width > 500) ExportPreview(root);
                    }
                }
                Console.WriteLine("Journal tests passed: all five bookmarks, accessible selection, normal and compact layout, agenda composer.");
            }
            finally
            {
                if (panel != null) panel.ShutdownPanel();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
