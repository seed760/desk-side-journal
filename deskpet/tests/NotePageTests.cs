using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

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
            var opened = new List<CoinGame>();
            panel.ArcadeRequested += opened.Add;
            Click(root, "打开看山快打"); Click(root, "打开看山快跑");
            Check(opened.SequenceEqual(new[] { CoinGame.Fight, CoinGame.Runner }), "The two game cards launch their respective games.");
            panel.ArcadeRequested -= opened.Add;
            Snapshot(export, "games", root);
            Click(root, "商店");
            Check(!ButtonNamed(root, "购买花花").IsEnabled && !ButtonNamed(root, "赠送花花").IsEnabled,
                "A new wallet has no coins or gifts.");
            var coinRound = service.StartCoinRound(CoinGame.Runner);
            panel.FinishArcadeRound(CoinGame.Runner, coinRound, 225); root.UpdateLayout();
            var actions = new List<PetAction>(); panel.GiftReaction += actions.Add;
            var counter = Find<Border>(root).Single(b => AutomationProperties.GetName(b) == "Token 币余额 225");
            var coin = Find<Image>(counter).Single().Source as DrawingImage;
            Check(coin != null && coin.IsFrozen && Find<TextBlock>(counter).Any(t => t.Text == "225"),
                "The counter displays the shared game coin and the current wallet balance.");
            var offers = new[] {
                new { Gift = "猫尾草", Price = "60", Effect = "无聊 −5" },
                new { Gift = "花花", Price = "90", Effect = "愉悦 +5" },
                new { Gift = "咖啡", Price = "75", Effect = "精力 +5" }
            };
            foreach (var offer in offers) {
                var card = Find<Border>(root).Single(b => AutomationProperties.GetName(b) == offer.Gift);
                var price = Find<StackPanel>(card).Single(p => AutomationProperties.GetName(p) == offer.Price + " 枚 Token 币");
                Check(Find<Image>(price).Single().Source == coin && Find<TextBlock>(price).Single().Text == offer.Price &&
                    Find<TextBlock>(card).Any(t => t.Text == offer.Effect + " · 持有 0"),
                    offer.Gift + " has the right blue-coin price, effect and inventory.");
            }
            Snapshot(export, "shop", root);
            foreach (var gift in DeskGift.Shelf)
            {
                int before = actions.Count;
                Click(root, "购买" + gift.Name);
                Check(before == actions.Count && Find<TextBlock>(root).Any(t => t.Text == "已买下" + gift.Name + "。"),
                    "Buying a gift stores it without playing a reaction.");
                Click(root, "赠送" + gift.Name);
                Check(actions.Count == before + 1 && (actions.Last() == gift.Action ||
                    gift.Effect == GiftAffect.Foxtail && actions.Last() == PetAction.Cat) && !ButtonNamed(root, "赠送" + gift.Name).IsEnabled,
                    "Only sending the owned gift plays its matching action.");
            }
            Check(Find<Border>(root).Any(b => AutomationProperties.GetName(b) == "Token 币余额 0" &&
                Find<TextBlock>(b).Any(t => t.Text == "0")), "The visible balance tracks purchases.");
            var cheat = Find<CheckBox>(root).Single(box => Equals(box.Content, "无限 Token 币"));
            cheat.IsChecked = true; cheat.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); root.UpdateLayout();
            Check(Find<Border>(root).Any(b => AutomationProperties.GetName(b) == "Token 币余额 ∞") &&
                ButtonNamed(root,"购买花花").IsEnabled && service.IsAchievementUnlocked("cheats"), "The shop toggle enables free purchases.");
            cheat = Find<CheckBox>(root).Single(box => Equals(box.Content, "无限 Token 币"));
            cheat.IsChecked = false; cheat.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); root.UpdateLayout();
            Check(!ButtonNamed(root,"购买花花").IsEnabled && !service.IsAchievementUnlocked("rich"), "Switching back shows the true balance.");
            Click(root, "成就");
            var world=Find<Border>(root).Single(b=>AutomationProperties.GetName(b)=="她的世界");
            Check(Find<TextBlock>(world).Single().Text=="她的世界" &&
                Achievement.All.All(a=>Find<TextBlock>(root).Any(t=>t.Text==a.Name)),
                "Every hidden badge shows its name, but the locked world card keeps its condition secret.");
            var grey=Find<Image>(world).Single().Source;
            service.UnlockAchievement("world");
            root.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            root.UpdateLayout();
            world=Find<Border>(root).Single(b=>AutomationProperties.GetName(b)=="她的世界");
            Check(Find<Image>(world).Single().Source!=grey &&
                Find<TextBlock>(world).Any(t=>t.Text==Achievement.Find("world").Condition),
                "An open gallery updates the badge and reveals its condition after the award is saved.");
            Snapshot(export,"achievements",root);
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
        private static void CheckChessRewards(FrameworkElement root, DeskPanel panel, CompanionService service, string export)
        {
            var cases = new[] {
                new { Board = new[] {1,1,0,-1,-1,0,0,0,0}, Last = "第1行第3列，空位", Reward = 30 },
                new { Board = new[] {1,-1,1,1,-1,-1,-1,1,0}, Last = "第3行第3列，空位", Reward = 20 },
                new { Board = new[] {-1,-1,0,1,0,0,1,0,0}, Last = "第2行第2列，空位", Reward = 20 }
            };
            var cells = (int[])typeof(DeskPanel).GetField("board", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel);
            foreach (var item in cases) {
                Click(root, "重新开局");
                Array.Copy(item.Board, cells, cells.Length);
                var balance = service.CoinPurse.Balance;
                Click(root, item.Last);
                // A losing game finishes on the pet's delayed move.
                var clock = Stopwatch.StartNew();
                while (service.CoinPurse.Balance == balance && clock.ElapsedMilliseconds < 4000) {
                    root.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                    Thread.Sleep(15);
                }
                root.UpdateLayout();
                var receipt = Find<StackPanel>(root).Single(p => AutomationProperties.GetName(p) == "本局奖励 " + item.Reward + " 枚 Token 币");
                Check(service.CoinPurse.Balance == balance + item.Reward && Find<Image>(receipt).Single().Source is DrawingImage &&
                    Find<TextBlock>(receipt).Any(t => t.Text == "+" + item.Reward), "Displayed chess reward matches the shop credit.");
                if (item.Reward == 30) Snapshot(export, "chess-reward", root);
            }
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
                        CheckChessRewards(root, panel, service, export);
                    }
                    Snapshot(export, page, root);
                }
                Console.WriteLine("Notebook inserts passed: fields, timer dial, game catalogue, gift purchase and sending, achievements and playable ink board.");
            }
            finally { panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
