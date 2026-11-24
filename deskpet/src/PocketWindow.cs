using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private Window pocketWindow;
        private string pocketPage;
        private Rect pocketArea, pocketAnchor;
        internal bool IsPocketVisible { get { return pocketWindow != null && pocketWindow.IsVisible; } }

        internal void OpenPocket(string page, Rect workArea, Rect anchor)
        {
            if (quitting || (page != "agenda" && page != "focus")) return;
            if (IsMiniChatVisible) miniWindow.Hide();
            if (IsVisible) Hide();
            pocketArea = workArea; pocketAnchor = anchor;
            if (pocketWindow == null) CreatePocketWindow();
            bool changed = pocketPage != page;
            if (changed)
            {
                pocketPage = page;
                bool agendaPage = page == "agenda";
                string name = agendaPage ? "待办" : "专注";
                pocketWindow.Title = "知乎娘 · " + name + "便笺";
                pocketWindow.Content = PocketCard(name, agendaPage ? BuildPocketAgenda() : BuildPocketFocus());
            }
            ReanchorPocket(workArea, anchor);
            if (!pocketWindow.IsVisible) pocketWindow.Show();
            pocketWindow.Activate();
            SignalActivity();
        }

        private void CreatePocketWindow()
        {
            pocketWindow = new Window {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
                Background = Brushes.Transparent, FontFamily = Paper.Face, Language = Language, ShowInTaskbar = false,
                Topmost = true, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual,
                UseLayoutRounding = true
            };
            TextOptions.SetTextFormattingMode(pocketWindow, TextFormattingMode.Display);
            pocketWindow.SizeChanged += delegate { PlacePocket(); };
            pocketWindow.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && e.ImeProcessedKey == Key.None && !pocketAgendaComposing)
                { e.Handled = true; HidePocket(); }
            };
            pocketWindow.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (!quitting) { e.Cancel = true; HidePocket(); }
            };
            pocketWindow.IsVisibleChanged += delegate { SignalActivity(); };
        }

        private UIElement PocketCard(string title, UIElement body)
        {
            var content = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            string expandLabel = "在桌边手记中打开" + title;
            var close = MiniTool("\uE711", "收起（Esc）", HidePocket);
            var expand = MiniTool("↗", expandLabel, ExpandPocket);
            expand.FontFamily = new FontFamily("Segoe UI Symbol");
            expand.FontSize = 17;
            close.Width = 22; expand.Width = 24;
            DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
            DockPanel.SetDock(expand, Dock.Right); header.Children.Add(expand);
            header.Children.Add(Paper.Text(title, 17, Paper.Ink, true));
            content.Children.Add(header);
            content.Children.Add(body);
            var card = Paper.Card(content, new Thickness(13, 8, 9, 11), Paper.Cream, Paper.Line, 12);
            card.Effect = new DropShadowEffect { BlurRadius = 7, ShadowDepth = 2, Opacity = .19, Color = Color.FromRgb(48, 65, 68) };
            var root = new Grid { Margin = new Thickness(6, 8, 6, 7) };
            root.Children.Add(card);
            if (title == "待办")
            {
                var tape = new Border { Width = 46, Height = 8, Background = Paper.ColorOf("#EFE0AE"),
                    Opacity = .92, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -3, 0, 0), RenderTransformOrigin = new Point(.5,.5),
                    RenderTransform = new RotateTransform(-4) };
                root.Children.Add(tape);
            }
            return root;
        }

        internal void HidePocket()
        {
            if (IsPocketVisible) pocketWindow.Hide();
        }

        internal void HideCompacts()
        {
            HidePocket();
            if (IsMiniChatVisible) miniWindow.Hide();
        }

        internal void ReanchorPocket(Rect workArea, Rect anchor)
        {
            if (pocketWindow == null) return;
            pocketArea = workArea; pocketAnchor = anchor;
            pocketWindow.Width = Math.Min(pocketPage == "focus" ? 230 : 260, workArea.Width);
            pocketWindow.MaxHeight = workArea.Height;
            PlacePocket();
        }

        private void PlacePocket()
        {
            if (pocketWindow == null || pocketArea.Width <= 0) return;
            double h = pocketWindow.ActualHeight > 0 ? pocketWindow.ActualHeight : 130;
            Point point = MiniPosition(pocketArea, pocketAnchor, pocketWindow.Width, h);
            pocketWindow.Left = point.X; pocketWindow.Top = point.Y;
        }

        private void ExpandPocket()
        {
            string page = pocketPage;
            Point origin = new Point(pocketWindow.Left, pocketWindow.Top);
            ShowJournalFromMini(page, pocketArea, origin);
        }
    }
}
