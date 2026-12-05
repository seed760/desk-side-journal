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
        private static Button ButtonNamed(FrameworkElement root, string name)
        {
            return Find<Button>(root).Single(b => AutomationProperties.GetName(b) == name || Equals(b.Content, name));
        }
        private static void Click(FrameworkElement root, string name)
        {
            var button = ButtonNamed(root, name);
            Check(button.IsEnabled, name + " is available.");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); root.UpdateLayout();
        }
        private static void CheckGameHub(FrameworkElement root, DeskPanel panel, CompanionService service, string export)
        {
            Check(Find<TextBlock>(root).Count(t => t.Text == "待开放") == 2 &&
                Find<TextBlock>(root).Any(t => t.Text == "看山快跑") && Find<TextBlock>(root).Any(t => t.Text == "看山快打") &&
                Find<Image>(root).Count(i => i.Source is DrawingImage) >= 3, "All three games have icons; both branch games are placeholders.");
            Snapshot(export, "games", root);
            Click(root, "商店");
            Check(!ButtonNamed(root, "购买花花").IsEnabled && !ButtonNamed(root, "赠送花花").IsEnabled,
                "A new wallet has no coins or gifts.");
            var coinRound = service.StartCoinRound(CoinGame.Runner);
            panel.FinishRunnerRound(coinRound, 75); root.UpdateLayout();
            var actions = new List<PetAction>(); panel.GiftReaction += actions.Add;
            var expected = new[] { "20 币 · 无聊 −5 · 持有 0", "30 币 · 愉悦 +5 · 持有 0", "25 币 · 精力 +5 · 持有 0" };
            Check(expected.All(s => Find<TextBlock>(root).Any(t => t.Text == s)), "Each price, effect and inventory are shown.");
            Snapshot(export, "shop", root);
            foreach (var gift in DeskGift.Shelf)
            {
                int before = actions.Count;
                Click(root, "购买" + gift.Name);
                Check(before == actions.Count && Find<TextBlock>(root).Any(t => t.Text == "已买下" + gift.Name + "。"),
                    "Buying a gift stores it without playing a reaction.");
                Click(root, "赠送" + gift.Name);
                Check(actions.Count == before + 1 && actions.Last() == gift.Action && !ButtonNamed(root, "赠送" + gift.Name).IsEnabled,
                    "Only sending the owned gift plays its matching action.");
            }
            Check(Find<TextBlock>(root).Any(t => t.Text == "Token 币  0"), "The visible balance tracks purchases.");
            Click(root, "成就");
            Check(Find<TextBlock>(root).Any(t => t.Text == "还没有解锁的成就"), "Achievements stay empty until defined.");
            Click(root, "游戏"); Click(root, "打开三子棋");
        }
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
                        CheckGameHub(root, panel, service, export);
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
                        Click(root, "‹ 游戏目录"); Click(root, "打开三子棋");
                        Check(Find<Button>(root).Any(b => AutomationProperties.GetName(b) == "第2行第2列，叉"),
                            "Returning to the catalogue and reopening the game keeps its board.");
                    }
                    Snapshot(export, page, root);
                }
                Console.WriteLine("Notebook inserts passed: fields, timer dial, game catalogue, gift purchase and sending, achievements and playable ink board.");
            }
            finally { panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
