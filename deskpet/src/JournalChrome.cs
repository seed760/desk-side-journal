using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private static readonly string[] JournalPages = { "chat", "agenda", "focus", "game", "settings" };
        private static readonly string[] JournalLabels = { "聊天", "待办", "专注", "三子棋", "设置" };
        private static readonly string[] JournalTints = { "#C9DFF4", "#C9E1DE", "#E1D8ED", "#F4DFB0", "#CAD8E8" };
        private Grid book, sheet;
        private NotebookTurn turn;
        private TextBlock folio;
        private TranslateTransform gridDrift;
        private bool gridMoving;

        private UIElement BuildNotebook()
        {
            gridDrift = new TranslateTransform();
            var ground = NotebookArt.GridPattern.Clone();
            ground.Transform = gridDrift;
            var shell = new Grid { Background = ground, ClipToBounds = true };
            book = new Grid { Margin = new Thickness(13, 15, 10, 14) };
            shell.Children.Add(book);
            var cover = new Border { Background = NotebookArt.Cover, CornerRadius = new CornerRadius(8, 13, 13, 8),
                BorderThickness = new Thickness(1), BorderBrush = Paper.ColorOf("#597DA3"), Effect = new DropShadowEffect {
                    Color = Color.FromRgb(47, 73, 100), BlurRadius = 9, ShadowDepth = 3, Opacity = .27 } };
            book.Children.Add(cover);
            var pageEdges = new NotebookEdges { IsHitTestVisible = false };
            book.Children.Add(pageEdges);
            var bookmarks = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            for (int i = 0; i < JournalPages.Length; i++) AddBookmark(bookmarks, i);
            book.Children.Add(bookmarks);

            sheet = new Grid();
            sheet.Children.Add(new NotebookLeaf { IsHitTestVisible = false });
            var writing = new Grid();
            writing.RowDefinitions.Add(Paper.Row()); writing.RowDefinitions.Add(Paper.Row(true));
            var heading = new DockPanel { LastChildFill = true };
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var calendar = Paper.Text("", 11, Paper.Soft, false);
            calendar.Margin = new Thickness(0, 0, 9, 0);
            Action setDate = delegate {
                calendar.Text = DateTime.Now.ToString("M月d日  ddd", CultureInfo.GetCultureInfo("zh-CN"));
            };
            setDate(); Activated += delegate { setDate(); };
            tools.Children.Add(calendar);
            tools.Children.Add(JournalFeedback.SoundButton(DesktopPrefs, service.DataDirectory));
            DockPanel.SetDock(tools, Dock.Right); heading.Children.Add(tools);
            var name = Paper.Text("桌边手记", 32, Paper.Ink, false);
            name.FontFamily = Paper.Hand; name.TextWrapping = TextWrapping.NoWrap;
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            var bookMark = new Path { Data = Geometry.Parse("M1,4 Q6,3 10,6 Q15,3 20,4 L20,16 Q14,15 10,18 Q6,15 1,16 Z M10,6 L10,18 M4,7 L7,8 M13,8 L16,7"),
                Stroke = Paper.ColorOf("#436B98"), StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform, Width = 21, Height = 20, Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center, RenderTransform = new RotateTransform(-8), RenderTransformOrigin = new Point(.5,.5) };
            title.Children.Add(bookMark); title.Children.Add(name); heading.Children.Add(title);
            var rule = new Border { Child = heading, BorderBrush = Paper.ColorOf("#BECDDC"), BorderThickness = new Thickness(0,0,0,1) };
            Paper.Put(writing, rule);
            stage.Margin = new Thickness(0, 9, 0, 0);
            Paper.Put(writing, stage, 1); sheet.Children.Add(writing);
            folio = Paper.Text("", 9, Paper.ColorOf("#6684A1"));
            folio.FontFamily = new FontFamily("Consolas, Segoe UI");
            folio.HorizontalAlignment = HorizontalAlignment.Right; folio.VerticalAlignment = VerticalAlignment.Bottom;
            folio.Margin = new Thickness(0, 0, 28, 4); folio.IsHitTestVisible = false;
            sheet.Children.Add(folio); book.Children.Add(sheet);
            turn = new NotebookTurn();
            book.Children.Add(turn);
            var stitches = new NotebookStitches { HorizontalAlignment = HorizontalAlignment.Left, Width = 30, IsHitTestVisible = false };
            book.Children.Add(stitches);

            Action fit = delegate {
                bool small = shell.ActualWidth > 0 && shell.ActualWidth < 565;
                bool low = shell.ActualHeight > 0 && shell.ActualHeight < 405;
                double extension = small ? 47 : 59;
                book.Margin = small ? new Thickness(5, 5, 5, 5) : new Thickness(12, 13, 10, 13);
                cover.Margin = new Thickness(0, 3, extension - 5, 0);
                pageEdges.Margin = new Thickness(7, 2, extension - 1, 3);
                sheet.Margin = new Thickness(10, 0, extension + 3, 8);
                writing.Margin = small ? new Thickness(22, 4, 11, low ? 8 : 14) : new Thickness(36, 7, 18, 16);
                folio.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
                name.FontSize = low ? 24 : 32;
                stage.Margin = new Thickness(0, low ? 5 : 9, 0, 0);
                bookmarks.Width = extension + 14;
                bookmarks.Margin = new Thickness(0, low ? 34 : 61, 0, 0);
                foreach (var item in menu.Values) {
                    item.Height = low ? 35 : 43;
                    item.Margin = new Thickness(0, 0, 0, low ? 6 : 9);
                    var mark = (NotebookTab)item.Content;
                    mark.Compact = small; mark.InvalidateVisual();
                }
            };
            fit(); shell.SizeChanged += delegate { turn.Stop(); fit(); };
            PropertyChangedEventHandler motionChanged = delegate(object sender, PropertyChangedEventArgs e) {
                if (e.PropertyName == "ClientAreaAnimation") UpdateNotebookMotion();
            };
            shell.Loaded += delegate { SystemParameters.StaticPropertyChanged += motionChanged; UpdateNotebookMotion(); };
            shell.Unloaded += delegate { SystemParameters.StaticPropertyChanged -= motionChanged; StopNotebookMotion(); };
            IsVisibleChanged += delegate { UpdateNotebookMotion(); };
            StateChanged += delegate { UpdateNotebookMotion(); };
            return shell;
        }

        private void UpdateNotebookMotion()
        {
            if (!IsVisible || WindowState == WindowState.Minimized || !SystemParameters.ClientAreaAnimation || quitting) {
                StopNotebookMotion(); return;
            }
            if (gridMoving || gridDrift == null) return;
            // Each repeat travels one tile, keeping the grid continuous at its starting position.
            var drift = new DoubleAnimation(0, NotebookArt.TileSize, TimeSpan.FromSeconds(12)) {
                RepeatBehavior = RepeatBehavior.Forever };
            gridDrift.BeginAnimation(TranslateTransform.XProperty, drift);
            gridDrift.BeginAnimation(TranslateTransform.YProperty, drift);
            gridMoving = true;
        }

        private void StopNotebookMotion()
        {
            if (turn != null) turn.Stop();
            if (!gridMoving) return;
            gridDrift.BeginAnimation(TranslateTransform.XProperty, null);
            gridDrift.BeginAnimation(TranslateTransform.YProperty, null);
            gridMoving = false;
        }

        private void AddBookmark(Panel strip, int index)
        {
            string page = JournalPages[index], label = JournalLabels[index];
            var button = Paper.Button(label, delegate { Navigate(page); });
            button.Content = new NotebookTab(index, label, Paper.ColorOf(JournalTints[index]));
            button.Background = Brushes.Transparent; button.BorderThickness = new Thickness(0);
            button.Padding = new Thickness(); button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = presenter };
            AutomationProperties.SetName(button, label);
            AutomationProperties.SetAutomationId(button, "JournalBookmark");
            button.ToolTip = label;
            menu.Add(page, button); strip.Children.Add(button);
        }

        private void SelectNotebookPage()
        {
            int active = Array.IndexOf(JournalPages, currentPage);
            for (int i = 0; i < JournalPages.Length; i++) {
                var button = menu[JournalPages[i]];
                var mark = (NotebookTab)button.Content;
                mark.Selected = i == active; mark.InvalidateVisual();
                AutomationProperties.SetItemStatus(button, mark.Selected ? "当前页" : "");
            }
            if (active >= 0) folio.Text = (active + 1).ToString("00") + " / 05";
        }

        private NotebookFrame PrepareNotebookTurn(string from)
        {
            turn.Stop();
            if (!IsVisible || WindowState == WindowState.Minimized || !SystemParameters.ClientAreaAnimation ||
                String.IsNullOrEmpty(from) || !menu.ContainsKey(from) || sheet.ActualWidth < 20 || !sheet.IsVisible) return null;
            book.UpdateLayout();
            return NotebookFrame.Capture(book, sheet, menu[from]);
        }

        private void StartNotebookTurn(NotebookFrame previous, string previousPage, string nextPage)
        {
            if (previous == null) return;
            book.UpdateLayout();
            bool back = Array.IndexOf(JournalPages, previousPage) > Array.IndexOf(JournalPages, nextPage);
            var tab = menu[back ? nextPage : previousPage];
            var moving = back ? NotebookFrame.Capture(book, sheet, tab) : previous;
            turn.Play(moving, back ? previous : null, back, tab, (NotebookTab)menu[nextPage].Content);
        }
    }
}
