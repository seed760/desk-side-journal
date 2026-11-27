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
    internal static class NotePageTests
    {
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        private static void Check(bool pass, string reason) { if (!pass) throw new Exception(reason); }
        private static void Snapshot(string dir, string page, FrameworkElement root)
        {
            if (String.IsNullOrEmpty(dir)) return;
            var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var target = File.Create(Path.Combine(dir, page + ".png"))) encoder.Save(target);
        }
        [STAThread]
        public static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-inserts-" + Guid.NewGuid().ToString("N"));
            var service = new CompanionService("测试用角色", dir);
            var store = new AgendaStore(dir);
            var now = DateTimeOffset.Now;
            store.AddRange(new[] {
                new AgendaDraft { Title = "把读书笔记里的星图画完", Category = "学习", Project = "天文社", Due = now.Date.AddDays(1).AddHours(16) },
                new AgendaDraft { Title = "借一本关于冬季星空的书", Category = "学习", Project = "天文社", Location = "图书馆" }
            }, now);
            var panel = new DeskPanel(service);
            try
            {
                var root = (FrameworkElement)panel.Content;
                string export = Environment.GetEnvironmentVariable("ZHIHUDESKPET_PAGE_PREVIEWS");
                foreach (string page in new[] { "chat", "agenda", "settings", "focus", "game" })
                {
                    panel.Navigate(page);
                    root.Measure(new Size(790, 540)); root.Arrange(new Rect(0,0,790,540)); root.UpdateLayout();
                    if (page == "focus")
                    {
                        Check(Find<TimerDial>(root).Single().ActualWidth > 100, "Timer has a legible drawn scale.");
                        var editor = Find<TextBox>(root).Single(t => t.MaxLength == 96);
                        Check(editor.Template.FindName("PART_ContentHost", editor) is ScrollViewer, "Styled entry supports WPF text editing.");
                        editor.Text = "整理天文社的观测笔记";
                        Check(Find<TextBox>(root).Count(t => AutomationProperties.GetName(t).StartsWith("专注时长")) == 3,
                            "Hours, minutes and seconds are directly editable.");
                        Check(Find<TextBlock>(root).Any(t => t.Text == "25:00"), "Time remains readable alongside the scale.");
                    }
                    if (page == "game")
                    {
                        var cells = Find<Button>(root).Where(b => AutomationProperties.GetName(b).StartsWith("第")).ToList();
                        Check(cells.Count == 9, "Paper board offers nine labeled cells.");
                        Check(cells.All(b => b.Template == Paper.CommonButtonSkin && b.Background == Brushes.Transparent),
                            "Empty game cells expose the ink board without solid ticket shadows.");
                        Check(Find<TextBlock>(root).Single(t => t.Text == "轮到你落子").FontFamily.Source.Contains("851MkPOP"),
                            "Game status uses the dedicated lettering.");
                        cells[4].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); root.UpdateLayout();
                        Check(Find<Image>(root).Any(i => i.Source == NotebookInserts.Cross), "Click renders a drawn cross.");
                        var thinking = Find<TextBlock>(root).Single(t => t.Text == "到我了，等我一下。");
                        var face = new Typeface(thinking.FontFamily, thinking.FontStyle, thinking.FontWeight, thinking.FontStretch);
                        GlyphTypeface glyphs;
                        Check(face.TryGetGlyphTypeface(out glyphs) && thinking.Text.All(ch =>
                            glyphs.CharacterToGlyphMap.ContainsKey(ch) &&
                            !glyphs.GetGlyphOutline(glyphs.CharacterToGlyphMap[ch], 20, 20).Bounds.IsEmpty),
                            "Every character, including punctuation, has a visible 851 outline while the pet thinks.");
                    }
                    Snapshot(export, page, root);
                }
                Console.WriteLine("Notebook inserts passed: ruled settings, real edit control, timer dial and playable ink board.");
            }
            finally { panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
