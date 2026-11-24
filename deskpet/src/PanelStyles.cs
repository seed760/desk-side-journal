using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ZhihuPet
{
    internal static class Paper
    {
        internal static readonly SolidColorBrush Ink = ColorOf("#343754"), Soft = ColorOf("#626681"),
            Blue = ColorOf("#465FA6"), BlueTint = ColorOf("#EAF1FF"), Canvas = ColorOf("#FCF9F5"),
            White = ColorOf("#FFFFFF"), Line = ColorOf("#DACFE2"), Coral = ColorOf("#A04454"),
            Peach = ColorOf("#FBE9E7"), Muted = ColorOf("#F5F1F9"), Green = ColorOf("#356D60");
        internal static readonly FontFamily Face = new FontFamily("YouYuan, 幼圆, Nunito, Microsoft YaHei UI, Microsoft YaHei");
        internal static SolidColorBrush ColorOf(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        internal static TextBlock Text(string value, double size, Brush brush = null, bool strong = false)
        {
            return new TextBlock { Text = value, FontFamily = Face, FontSize = size, Foreground = brush ?? Ink,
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
        private static readonly ControlTemplate CommonButtonSkin = ButtonSkin(14);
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
                Padding = new Thickness(9, 6, 9, 6), FontSize = 14, FontFamily = Face, Foreground = Ink,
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
        { return new ComboBox { FontFamily = Face, Foreground = Ink, FontSize = 13, Padding = new Thickness(6, 4, 6, 4), MinHeight = 30 }; }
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
