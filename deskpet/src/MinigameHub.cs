using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private enum GameSection { Games, Shop, Achievements, Chess }
        private GameSection gameSection;
        private string giftFeedback;
        private ScrollViewer giftList;
        internal event Action<PetAction> GiftReaction;

        private void ShowGameSection(GameSection section)
        {
            gameSection = section;
            giftFeedback = null;
            giftList = null;
            RefreshStage();
        }

        private UIElement GameView()
        {
            if (gameSection == GameSection.Chess) return ChessView();
            var wallet = service.CoinPurse;
            var page = new Grid();
            page.RowDefinitions.Add(Paper.Row()); page.RowDefinitions.Add(Paper.Row());
            page.RowDefinitions.Add(Paper.Row()); page.RowDefinitions.Add(Paper.Row(true));
            var heading = new DockPanel();
            var purse = Paper.Card(Paper.Text("Token 币  " + wallet.Balance, 14, Paper.Ink, true),
                new Thickness(12, 4, 12, 4), Paper.ColorOf("#FFF1CC"), Paper.ColorOf("#DFCA91"), 14);
            purse.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(purse, Dock.Right); heading.Children.Add(purse);
            heading.Children.Add(Paper.Text("小游戏", 26, Paper.Ink, true));
            Paper.Put(page, heading);

            var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 7) };
            AddGameTab(tabs, GameSection.Games, "游戏");
            AddGameTab(tabs, GameSection.Shop, "商店");
            AddGameTab(tabs, GameSection.Achievements, "成就");
            Paper.Put(page, tabs, 1);
            var body = new StackPanel();
            switch (gameSection)
            {
                case GameSection.Shop:
                    BuildGiftShop(body, wallet);
                    if (!String.IsNullOrEmpty(giftFeedback)) {
                        var feedback = Paper.Text(giftFeedback, 13, Paper.Blue, true);
                        feedback.Margin = new Thickness(2, 0, 0, 5); Paper.Put(page, feedback, 2);
                    }
                    break;
                case GameSection.Achievements:
                    var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 18) };
                    empty.Children.Add(MinigameSticker.Draw("medal"));
                    var emptyNote = Paper.Text("还没有解锁的成就", 16, Paper.Soft);
                    emptyNote.Margin = new Thickness(0, 9, 0, 0); empty.Children.Add(emptyNote);
                    body.Children.Add(Paper.Card(empty, new Thickness(8), NotebookInserts.Ruled, Paper.Line, 8));
                    break;
                default:
                    AddGameCard(body, "chess", "三子棋", "和" + service.ActivePersona.Name + "对弈", true);
                    AddGameCard(body, "fight", "看山快打", null, false);
                    AddGameCard(body, "run", "看山快跑", null, false);
                    break;
            }
            var scroll = Paper.Scroll(body);
            if (gameSection == GameSection.Shop) {
                if (giftList != null) scroll.ScrollToVerticalOffset(giftList.VerticalOffset);
                giftList = scroll;
            }
            Paper.Put(page, scroll, 3);
            return page;
        }

        private void AddGameTab(StackPanel tabs, GameSection section, string name)
        {
            bool selected = gameSection == section;
            var tab = Paper.Button(name, delegate { ShowGameSection(section); }, selected);
            tab.Template = Paper.CommonButtonSkin; tab.MinWidth = 62; tab.MinHeight = 27;
            tab.Padding = new Thickness(12, 3, 12, 3); tab.Margin = new Thickness(0, 0, 6, 0);
            AutomationProperties.SetItemStatus(tab, selected ? "当前栏目" : "");
            tabs.Children.Add(tab);
        }

        private static Border GameCard(StackPanel list, string icon, string name, string detail, UIElement actions)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(Paper.Col()); row.ColumnDefinitions.Add(Paper.Col(true)); row.ColumnDefinitions.Add(Paper.Col());
            var sticker = MinigameSticker.Draw(icon);
            sticker.Margin = new Thickness(0, 0, 10, 0); Paper.Put(row, sticker);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            info.Children.Add(Paper.Text(name, 17, Paper.Ink, true));
            if (!String.IsNullOrEmpty(detail)) {
                var note = Paper.Text(detail, 12, Paper.Soft);
                note.Margin = new Thickness(0, 2, 0, 0); info.Children.Add(note);
            }
            Paper.Put(row, info, 0, 1); Paper.Put(row, actions, 0, 2);
            var card = Paper.Card(row, new Thickness(11, 8, 11, 8), Paper.White, Paper.Line, 8);
            card.Margin = new Thickness(0, 1, 3, 6); list.Children.Add(card);
            return card;
        }

        private void AddGameCard(StackPanel list, string icon, string name, string detail, bool playable)
        {
            if (playable)
            {
                var open = Paper.Button("开始对弈", delegate { ShowGameSection(GameSection.Chess); }, true);
                AutomationProperties.SetName(open, "打开三子棋");
                open.VerticalAlignment = VerticalAlignment.Center;
                var card = GameCard(list, icon, name, detail, open);
                card.Background = Paper.ColorOf("#F1F7FD");
                card.BorderBrush = Paper.ColorOf("#AEC6DB");
                return;
            }
            GameCard(list, icon, name, detail, Paper.Text("待开放", 12, Paper.Soft));
        }

        private void BuildGiftShop(StackPanel list, GameWallet wallet)
        {
            string persona = service.ActivePersona.Id;
            foreach (var gift in DeskGift.Shelf)
            {
                int owned = wallet.CountOf(gift);
                string effect = gift.Effect == GiftAffect.Foxtail ? "无聊 −5" : gift.Effect == GiftAffect.Flowers ? "愉悦 +5" : "精力 +5";
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var buy = Paper.Button("购买", delegate {
                    giftFeedback = service.BuyGameGift(persona, gift, wallet.Revision) ?? ("已买下" + gift.Name + "。");
                    RefreshStage();
                });
                var give = Paper.Button("送出", delegate {
                    var error = service.SendOwnedGameGift(persona, gift, wallet.Revision);
                    giftFeedback = error ?? ("已送出" + gift.Name + "。");
                    RefreshStage();
                    var react = GiftReaction;
                    if (error == null && react != null) react(gift.Action);
                }, true);
                buy.Padding = give.Padding = new Thickness(9, 3, 9, 3);
                buy.Margin = new Thickness(0, 0, 5, 0);
                buy.IsEnabled = wallet.Balance >= gift.Price; give.IsEnabled = owned > 0;
                AutomationProperties.SetName(buy, "购买" + gift.Name); AutomationProperties.SetName(give, "赠送" + gift.Name);
                actions.Children.Add(buy); actions.Children.Add(give);
                GameCard(list, gift.Id, gift.Name, gift.Price + " 币 · " + effect + " · 持有 " + owned, actions);
            }
            var note = Paper.Text("礼物的基础效果是 5 点。心情越接近上限或下限，变化越小。", 12, Paper.Soft);
            note.Margin = new Thickness(2, 2, 3, 3);
            list.Children.Add(note);
        }
    }
}
