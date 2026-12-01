using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private static readonly FontFamily GameLettering = new FontFamily(
            System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
            "./fonts/#851MkPOP, ./fonts/#ChillRoundF, Microsoft YaHei UI");
        private readonly int[] board = new int[9];
        private static readonly int[][] lines = { new[] {0,1,2}, new[] {3,4,5}, new[] {6,7,8}, new[] {0,3,6},
            new[] {1,4,7}, new[] {2,5,8}, new[] {0,4,8}, new[] {2,4,6} };
        private static readonly int[] preferred = {4, 0, 2, 6, 8, 1, 3, 5, 7};
        private readonly Random opponent = new Random();
        internal event Action<PetAction> GameReaction;
        private bool thinking, challenge;
        private string gamePersona;
        private Guid chessRound;
        private string giftFeedback;
        private int gameEpoch;
        private static int[] WinningLine(int[] cells)
        { return lines.FirstOrDefault(l => cells[l[0]] != 0 && cells[l[0]] == cells[l[1]] && cells[l[0]] == cells[l[2]]); }
        private static int GameScore(int[] cells, int next, int depth)
        {
            var win = WinningLine(cells); if (win != null) return cells[win[0]] * (10 - depth);
            int score = next == 1 ? -20 : 20; bool moves = false;
            foreach (int i in preferred)
            {
                if (cells[i] != 0) continue;
                moves = true; cells[i] = next;
                var value = GameScore(cells, -next, depth + 1); cells[i] = 0;
                score = next == 1 ? Math.Max(score, value) : Math.Min(score, value);
            }
            return moves ? score : 0;
        }
        private int NextMove()
        {
            var empty = preferred.Where(i => board[i] == 0).ToArray();
            if (!challenge)
            {
                foreach (int side in new[] {-1, 1})
                    foreach (int i in empty)
                    {
                        board[i] = side; var win = WinningLine(board) != null; board[i] = 0;
                        if (win) return i;
                    }
                return empty[opponent.Next(empty.Length)];
            }
            int choice = empty[0], best = 20;
            foreach (int i in empty)
            {
                board[i] = -1; int val = GameScore(board, 1, 0); board[i] = 0;
                if (val < best) { best = val; choice = i; }
            }
            return choice;
        }
        private void ResetGame()
        {
            gameEpoch++; thinking = false; gamePersona = null; chessRound = Guid.Empty; Array.Clear(board, 0, board.Length);
            if (currentPage == "game") RefreshStage();
        }
        private void PlaySquare(int i)
        {
            string persona = service.ActivePersona.Id;
            if (gamePersona != null && gamePersona != persona) ResetGame();
            if (thinking || board[i] != 0 || WinningLine(board) != null) return;
            if (chessRound == Guid.Empty) chessRound = service.StartCoinRound(CoinGame.Chess);
            gamePersona = persona;
            board[i] = 1;
            bool won = WinningLine(board) != null;
            var react = GameReaction;
            if (react != null && (won || !board.Contains(-1)))
                react(won ? PetAction.Sad : PetAction.Chess);
            if (won || !board.Contains(0)) {
                service.RecordChessResult(persona, board, i, WinningLine(board), DateTime.UtcNow, chessRound);
                RefreshStage(); return;
            }
            thinking = true; RefreshStage();
            var epoch = gameEpoch;
            var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
            delay.Tick += delegate {
                delay.Stop();
                if (quitting || epoch != gameEpoch) return;
                if (service.ActivePersona.Id != persona) { ResetGame(); return; }
                int last = NextMove();
                board[last] = -1; thinking = false;
                var line = WinningLine(board);
                if (line != null || !board.Contains(0)) service.RecordChessResult(persona, board, last, line, DateTime.UtcNow, chessRound);
                if (currentPage == "game") RefreshStage();
            }; delay.Start();
        }
        private UIElement GameView()
        {
            var layout = new Grid();
            layout.RowDefinitions.Add(Paper.Row()); layout.RowDefinitions.Add(Paper.Row(true)); layout.RowDefinitions.Add(Paper.Row());
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var reset = Paper.Button("重新开局", ResetGame); DockPanel.SetDock(reset, Dock.Right); head.Children.Add(reset);
            head.Children.Add(Paper.Text("三子棋", 26, Paper.Ink, true)); Paper.Put(layout, head);
            var area = new Grid();
            area.RowDefinitions.Add(Paper.Row()); area.RowDefinitions.Add(Paper.Row(true)); area.RowDefinitions.Add(Paper.Row());
            var top = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; 
            var win = WinningLine(board);
            string result = win != null ? (board[win[0]] == 1 ? "你赢了！再陪我来一局？" : "这条线是我的。再来一局？") :
                !board.Contains(0) ? "平局！这回谁也没让谁。" : thinking ? "到我了，等我一下。" : "轮到你落子";
            var key = Paper.Text(result, 19, win != null ? Paper.Blue : Paper.Ink, true);
            key.FontFamily = GameLettering; key.FontWeight = FontWeights.Normal;
            key.TextAlignment = TextAlignment.Center; top.Children.Add(key);
            var legend = Paper.Text("你执 ×     ·     " + service.ActivePersona.Name + "执 ○", 13, Paper.Soft);
            legend.Margin = new Thickness(0, 5, 0, 0); legend.TextAlignment = TextAlignment.Center; top.Children.Add(legend);
            Paper.Put(area, top);
            var scale = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both,
                Margin = new Thickness(0, 13, 0, 13), MaxWidth = 310, MaxHeight = 310 };
            var tiles = new Grid { Width = 264, Height = 264, Background = new ImageBrush(NotebookInserts.Board) };
            for (int i = 0; i < 3; i++) { tiles.ColumnDefinitions.Add(Paper.Col(true)); tiles.RowDefinitions.Add(Paper.Row(true)); }
            for (int i = 0; i < board.Length; i++)
            {
                var id = i; int piece = board[i]; string symbol = piece == 1 ? "×" : piece == -1 ? "○" : "";
                var tile = Paper.Button(symbol, delegate { PlaySquare(id); });
                tile.Template = Paper.CommonButtonSkin;
                if (piece != 0) tile.Content = new Image { Source = piece == 1 ? NotebookInserts.Cross : NotebookInserts.Circle,
                    Width = 40, Height = 40, Stretch = Stretch.Uniform };
                tile.Padding = new Thickness(0); tile.Margin = new Thickness(3);
                tile.Foreground = piece == 1 ? Paper.Blue : Paper.Coral;
                bool onLine = win != null && Array.IndexOf(win, i) >= 0;
                tile.Background = onLine ? (piece == 1 ? Paper.BlueTint : Paper.Peach) : Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
                tile.IsHitTestVisible = !thinking && piece == 0 && win == null;
                tile.Focusable = tile.IsHitTestVisible;
                System.Windows.Automation.AutomationProperties.SetName(tile, "第" + (i / 3 + 1) + "行第" + (i % 3 + 1) +
                    "列，" + (piece == 0 ? "空位" : piece == 1 ? "叉" : "圈"));
                Paper.Put(tiles, tile, i / 3, i % 3);
            }
            scale.Child = tiles; Paper.Put(area, scale, 1);
            var difficulty = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            difficulty.Children.Add(Paper.Text("棋力", 12, Paper.Soft));
            var choice = Paper.Choice(); choice.Margin = new Thickness(8, 0, 0, 0); choice.Width = 112;
            choice.Items.Add("轻松一局"); choice.Items.Add("认真对弈"); choice.SelectedIndex = challenge ? 1 : 0;
            choice.SelectionChanged += delegate { challenge = choice.SelectedIndex == 1; };
            System.Windows.Automation.AutomationProperties.SetName(choice, "对手棋力");
            difficulty.Children.Add(choice); Paper.Put(area, difficulty, 2);
            Paper.Put(layout, Paper.Card(area, new Thickness(14, 11, 14, 10), NotebookInserts.Ruled, Paper.Line, 5), 1);
            Paper.Put(layout, GiftShelf(), 2);
            return layout;
        }

        private UIElement GiftShelf()
        {
            var wallet = service.CoinPurse;
            string persona = service.ActivePersona.Id;
            var shelf = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var balance = Paper.Text("Token 币  " + wallet.Balance, 16, Paper.Blue, true);
            balance.VerticalAlignment = VerticalAlignment.Center;
            balance.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(balance);
            foreach (var gift in DeskGift.Shelf) {
                var give = Paper.Button("送" + gift.Name + " · " + gift.Price, delegate {
                    giftFeedback = service.GiveGameGift(persona, gift, wallet.Revision) ?? ("已送出" + gift.Name + "。");
                    RefreshStage();
                });
                give.ToolTip = gift.Effect == GiftAffect.Cheer ? "添一点好心情" :
                    gift.Effect == GiftAffect.Novelty ? "添点新鲜感，解解闷" : "松口气，提一点精神";
                give.Margin = new Thickness(2);
                give.IsEnabled = wallet.Balance >= gift.Price;
                row.Children.Add(give);
            }
            shelf.Children.Add(row);
            shelf.Children.Add(Paper.Text(giftFeedback ?? "下完一局棋或在看山快跑中捡币，就能送她一份小礼物。", 12, Paper.Soft));
            return shelf;
        }

        internal Guid StartRunnerRound() { return service.StartCoinRound(CoinGame.Runner); }
        internal void FinishRunnerRound(Guid round, int coins)
        {
            if (service.FinishRunner(round, coins) && currentPage == "game") RefreshStage();
        }
    }
}
