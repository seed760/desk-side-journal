using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private UIElement BuildNotebook()
        {
            var shell = new Grid { Background = Paper.GridPaper };
            var book = new Grid { Margin = new Thickness(10, 11, 11, 11) };
            shell.Children.Add(book);
            var cover = new Border { Margin = new Thickness(0, 3, 6, 0), Background = Paper.Blue,
                CornerRadius = new CornerRadius(13), Effect = new DropShadowEffect {
                    Color = Color.FromRgb(52, 76, 90), ShadowDepth = 3, BlurRadius = 7, Opacity = .22 } };
            book.Children.Add(cover);
            book.Children.Add(new Border { Background = Paper.ColorOf("#C5D1C8"), Margin = new Thickness(3, 2, 9, 4),
                CornerRadius = new CornerRadius(11) });
            var sheet = new Grid { Margin = new Thickness(5, 0, 11, 8) };
            book.Children.Add(new Border { Background = Paper.Cream, BorderBrush = Paper.ColorOf("#C4CEC0"),
                BorderThickness = new Thickness(1), Margin = sheet.Margin, CornerRadius = new CornerRadius(10) });
            book.Children.Add(sheet);
            var writing = new Grid { Margin = new Thickness(48, 17, 102, 18) };
            writing.RowDefinitions.Add(Paper.Row()); writing.RowDefinitions.Add(Paper.Row(true));
            var heading = new DockPanel();
            var calendar = Paper.Text("", 15, Paper.Soft, true);
            calendar.FontFamily = new FontFamily("Bahnschrift, Segoe UI");
            Action setDate = delegate { calendar.Text = DateTime.Now.ToString("MM / dd", CultureInfo.InvariantCulture); };
            setDate(); Activated += delegate { setDate(); };
            DockPanel.SetDock(calendar, Dock.Right); heading.Children.Add(calendar);
            heading.Children.Add(Paper.Text("桌边手记", 22, Paper.Ink, true));
            var rule = new Border { Child = heading, Padding = new Thickness(0, 0, 0, 8),
                BorderBrush = Paper.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
            Paper.Put(writing, rule);
            stage.Margin = new Thickness(0, 16, 0, 0);
            Paper.Put(writing, stage, 1); sheet.Children.Add(writing);
            sheet.Children.Add(new BindingRings { Width = 21, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-4, 0, 0, 0), IsHitTestVisible = false });
            var bookmarks = new StackPanel { Width = 80, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 62, 0, 0) };
            AddBookmark(bookmarks, "chat", "聊天", "#D7E7EB");
            AddBookmark(bookmarks, "agenda", "待办", "#C8DCEB");
            AddBookmark(bookmarks, "focus", "专注", "#DBE8DA");
            AddBookmark(bookmarks, "game", "三子棋", "#F3DFAD");
            AddBookmark(bookmarks, "settings", "设置", "#EDDBD4");
            book.Children.Add(bookmarks);
            var divider = new Border { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 85, 13),
                Width = 1, Background = Paper.ColorOf("#E1E7DC"), IsHitTestVisible = false };
            sheet.Children.Add(divider);

            // A small strip of washi bridges the top edge without intercepting mouse input.
            var stripes = new DrawingGroup();
            using (var dc = stripes.Open())
            {
                dc.DrawRectangle(Paper.ColorOf("#E9CF98"), null, new Rect(0, 0, 8, 12));
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, 8, 12)));
                var stripe = new Pen(Paper.ColorOf("#FFF4D7"), 2);
                dc.DrawLine(stripe, new Point(-5, 12), new Point(2, 0));
                dc.DrawLine(stripe, new Point(3, 12), new Point(10, 0));
                dc.Pop();
            }
            var tape = new Rectangle { Width = 66, Height = 12, VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -3, 125, 0),
                RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(-4),
                Fill = new DrawingBrush(stripes) { Viewport = new Rect(0, 0, 8, 12),
                    ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.Tile }, IsHitTestVisible = false };
            book.Children.Add(tape);
            shell.SizeChanged += delegate {
                bool small = shell.ActualWidth < 580;
                writing.Margin = small ? new Thickness(27, 12, 71, 10) : new Thickness(48, 17, 102, 18);
                bookmarks.Width = small ? 60 : 80;
                divider.Margin = new Thickness(0, 14, small ? 58 : 85, 13);
                tape.Visibility = shell.ActualHeight < 350 ? Visibility.Collapsed : Visibility.Visible;
            };
            return shell;
        }

        private void AddBookmark(Panel strip, string page, string name, string tint)
        {
            var tab = Paper.Button(name, delegate { Navigate(page); });
            tab.Tag = Paper.ColorOf(tint); tab.FontSize = 16; tab.Height = 37;
            tab.Padding = new Thickness(1); tab.Margin = new Thickness(0, 0, 0, 7);
            AutomationProperties.SetName(tab, name);
            menu.Add(page, tab); strip.Children.Add(tab);
        }

        private sealed class BindingRings : FrameworkElement
        {
            private static readonly Brush Hole = Paper.ColorOf("#80939B"), Metal = Paper.ColorOf("#BCCACE");
            private static readonly Pen Edge = new Pen(Paper.ColorOf("#7B929E"), .8);
            private static readonly Pen Shine = new Pen(Paper.ColorOf("#E4ECE8"), 1);
            protected override void OnRender(DrawingContext dc)
            {
                double available = ActualHeight - 68;
                if (available < 20) return;
                int rings = Math.Max(2, (int)(available / 55) + 1);
                for (int i = 0; i < rings; i++)
                {
                    double y = 34 + i * available / (rings - 1);
                    dc.DrawEllipse(Hole, null, new Point(16, y), 4.7, 5.0);
                    dc.DrawRoundedRectangle(Metal, Edge, new Rect(.5, y - 2.8, 16, 4.7), 2, 2);
                    dc.DrawLine(Shine, new Point(2.2, y - 1.5), new Point(14.2, y - 1.5));
                }
            }
        }
    }
}
