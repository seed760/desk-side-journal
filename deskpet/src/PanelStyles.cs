using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZhihuPet
{
    internal static class Paper
    {
        internal static readonly SolidColorBrush Ink = ColorOf("#253F59"), Soft = ColorOf("#526975"),
            Blue = ColorOf("#426CA0"), BlueTint = ColorOf("#E1EBF1"), Canvas = ColorOf("#EDF1E9"),
            Cream = ColorOf("#FFFDF5"), White = ColorOf("#FFFEF9"), Line = ColorOf("#CBD6CC"), Coral = ColorOf("#984833"),
            Peach = ColorOf("#F2DDD1"), Muted = ColorOf("#F0F3E9"), Green = ColorOf("#416B5D");
        internal static readonly FontFamily Face = new FontFamily(
            System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
            "./fonts/#ChillRoundF, Microsoft YaHei UI, Microsoft YaHei, Segoe UI Emoji");
        internal static readonly FontFamily BodyFace = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        internal static readonly DrawingBrush GridPaper = MakeGridPaper();
        private static DrawingBrush MakeGridPaper()
        {
            var grid = new DrawingGroup();
            using (var dc = grid.Open())
            {
                dc.DrawRectangle(Canvas, null, new Rect(0, 0, 12, 12));
                var pen = new Pen(ColorOf("#DDE5DE"), .65);
                dc.DrawLine(pen, new Point(0, .5), new Point(12, .5));
                dc.DrawLine(pen, new Point(.5, 0), new Point(.5, 12));
            }
            var brush = new DrawingBrush(grid) { ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 12, 12), TileMode = TileMode.Tile };
            brush.Freeze();
            return brush;
        }
        internal static SolidColorBrush ColorOf(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        internal static TextBlock Text(string value, double size, Brush brush = null, bool strong = false)
        {
            return new TextBlock { Text = value, FontFamily = strong || size >= 17 ? Face : BodyFace, FontSize = size, Foreground = brush ?? Ink,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
        }
        internal static Border Card(UIElement content, Thickness padding, Brush fill = null, Brush stroke = null, double radius = 16)
        {
            return new Border { Child = content, Padding = padding, Background = fill ?? White, BorderBrush = stroke ?? Line,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius) };
        }
        internal static ControlTemplate ButtonSkin(double radius)
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "Edge";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            foreach (var pair in new[] { "Background", "BorderBrush", "BorderThickness", "Padding" })
            {
                var target = pair == "Background" ? Border.BackgroundProperty : pair == "BorderBrush" ? Border.BorderBrushProperty :
                    pair == "BorderThickness" ? Border.BorderThicknessProperty : Border.PaddingProperty;
                border.SetBinding(target, new Binding(pair) { RelativeSource = RelativeSource.TemplatedParent });
            }
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            border.AppendChild(content);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            foreach (var pair in new[] {
                new { P = UIElement.IsMouseOverProperty, B = (object)true, O = .86 },
                new { P = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, B = (object)true, O = .7 },
                new { P = UIElement.IsEnabledProperty, B = (object)false, O = .48 } })
            {
                var t = new Trigger { Property = pair.P, Value = pair.B };
                t.Setters.Add(new Setter(UIElement.OpacityProperty, pair.O, "Edge"));
                template.Triggers.Add(t);
            }
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, Ink, "Edge"));
            template.Triggers.Add(focused);
            return template;
        }
        private static readonly ControlTemplate CommonButtonSkin = ButtonSkin(8);
        internal static readonly ControlTemplate TaskTick = MakeTaskTick();
        private static ControlTemplate MakeTaskTick()
        {
            var box = new FrameworkElementFactory(typeof(Border));
            box.Name = "Box"; box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            box.SetValue(Border.BackgroundProperty, Cream);
            box.SetValue(Border.BorderBrushProperty, ColorOf("#849CAA"));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1.2));
            box.SetValue(FrameworkElement.WidthProperty, 17.0); box.SetValue(FrameworkElement.HeightProperty, 17.0);
            var mark = new FrameworkElementFactory(typeof(Path));
            mark.Name = "Mark"; mark.SetValue(UIElement.VisibilityProperty, Visibility.Hidden);
            mark.SetValue(Path.DataProperty, Geometry.Parse("M 1,5 L 4,8 L 10,1"));
            mark.SetValue(Path.StrokeProperty, Brushes.White); mark.SetValue(Path.StrokeThicknessProperty, 1.8);
            mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            box.AppendChild(mark);
            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = box };
            var ticked = new Trigger { Property = CheckBox.IsCheckedProperty, Value = true };
            ticked.Setters.Add(new Setter(Border.BackgroundProperty, ColorOf("#7B99A2"), "Box"));
            ticked.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Mark"));
            template.Triggers.Add(ticked);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Ink, "Box"));
            focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Box"));
            template.Triggers.Add(focus);
            return template;
        }
        internal static Button Button(string label, Action click, bool primary = false)
        {
            var b = new Button { Content = label, FontFamily = Face, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Background = primary ? Blue : White, Foreground = primary ? White : Ink,
                BorderBrush = primary ? Blue : Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 7, 13, 7), MinHeight = 32, Template = CommonButtonSkin,
                Cursor = System.Windows.Input.Cursors.Hand, VerticalContentAlignment = VerticalAlignment.Center };
            if (click != null) b.Click += delegate { click(); };
            return b;
        }
        internal static TextBox Input(bool multiline = false)
        {
            return new TextBox { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6), FontSize = 14, FontFamily = BodyFace, Foreground = Ink,
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };
        }
        internal static void Put(Grid g, UIElement child, int row = 0, int col = 0)
        { Grid.SetRow(child, row); Grid.SetColumn(child, col); g.Children.Add(child); }
        internal static RowDefinition Row(bool stretch = false)
        { return new RowDefinition { Height = stretch ? new GridLength(1, GridUnitType.Star) : GridLength.Auto }; }
        internal static ColumnDefinition Col(bool stretch = false)
        { return new ColumnDefinition { Width = stretch ? new GridLength(1, GridUnitType.Star) : GridLength.Auto }; }
        internal static void Labelled(Panel into, string label, UIElement input)
        {
            var tag = Text(label, 12, Soft, true); tag.Margin = new Thickness(0, 12, 0, 5);
            System.Windows.Automation.AutomationProperties.SetLabeledBy(input, tag);
            into.Children.Add(tag); into.Children.Add(input);
        }
        internal static ComboBox Choice()
        { return new ComboBox { FontFamily = BodyFace, Foreground = Ink, FontSize = 13, Padding = new Thickness(6, 4, 6, 4), MinHeight = 30 }; }
        internal static StackPanel Buttons(params Button[] buttons)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in buttons) { b.Margin = new Thickness(0, 0, 8, 0); stack.Children.Add(b); }
            return stack;
        }
        internal static ScrollViewer Scroll(UIElement body)
        { return new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; }
    }
}
