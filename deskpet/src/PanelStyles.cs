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
        internal static readonly SolidColorBrush Ink = ColorOf("#213D61"), Soft = ColorOf("#516B83"),
            Blue = ColorOf("#355E96"), BlueTint = ColorOf("#E2EEFA"), Canvas = ColorOf("#E2ECF5"),
            Cream = ColorOf("#FFFCF5"), White = ColorOf("#FFFEFA"), Line = ColorOf("#C7D5E0"), Coral = ColorOf("#A05040"),
            Peach = ColorOf("#F7E2D8"), Muted = ColorOf("#EFF4F8"), Green = ColorOf("#3C7069");
        internal static readonly FontFamily Round = new FontFamily(
            System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
            "./fonts/#ChillRoundF, Microsoft YaHei UI, Microsoft YaHei, Segoe UI Emoji");
        internal static readonly FontFamily Reading = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        internal static readonly FontFamily Smile = new FontFamily(
            System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
            "./fonts/#FontQu Smile 常规, ./fonts/#ChillRoundF, Microsoft YaHei UI");
        internal static readonly FontFamily Zhuyuan = new FontFamily(
            System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
            "./fonts/#MaokenZhuyuanTi, ./fonts/#ChillRoundF, Microsoft YaHei UI");
        internal static FontFamily Face { get { return Stationery.SelectedFont ?? Round; } }
        internal static FontFamily BodyFace { get { return Stationery.SelectedFont ?? Reading; } }
        internal static FontFamily Hand { get { return Stationery.SelectedFont ?? Smile; } }
        internal static FontFamily TitleFace { get { return Stationery.SelectedFont ?? Zhuyuan; } }

        internal static void FontRole(FrameworkElement element, string role)
        {
            var key = "Notebook.Font." + role;
            if (Application.Current != null && Application.Current.Resources.Contains(key))
                element.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, key);
            else
                element.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,
                    role == "Hand" ? Hand : role == "Title" ? TitleFace : role == "Body" ? BodyFace : Face);
        }
        internal static readonly DrawingBrush GridPaper = MakeGridPaper();
        private static DrawingBrush MakeGridPaper()
        {
            var grid = new DrawingGroup();
            using (var dc = grid.Open())
            {
                dc.DrawRectangle(Canvas, null, new Rect(0, 0, 12, 12));
                var pen = new Pen(ColorOf("#CEDCEB"), .65);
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
            bool heading = strong && size >= 22;
            var text = new TextBlock { Text = value, FontSize = size, Foreground = brush ?? Ink,
                FontWeight = strong && !heading ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
            FontRole(text, heading ? "Title" : strong || size >= 17 ? "Face" : "Body");
            return text;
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
        internal static readonly ControlTemplate CommonButtonSkin = ButtonSkin(8);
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
            var b = new Button { Content = label, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Background = primary ? Blue : White, Foreground = primary ? White : Ink,
                BorderBrush = primary ? Blue : Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 7, 13, 7), MinHeight = 32, Template = CommonButtonSkin,
                Cursor = System.Windows.Input.Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center };
            FontRole(b, "Face");
            if (Application.Current != null && Application.Current.Resources.Contains(Stationery.ButtonKey))
                b.SetResourceReference(Control.TemplateProperty, Stationery.ButtonKey);
            if (click != null) b.Click += delegate { click(); };
            return b;
        }
        internal static TextBox Input(bool multiline = false)
        {
            var input = new TextBox { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6), FontSize = 14, Foreground = Ink,
                Template = NoteField, SelectionBrush = BlueTint, SelectionOpacity = .9, CaretBrush = Blue,
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };
            FontRole(input, "Body");
            return input;
        }
        private static readonly ControlTemplate NoteField = MakeNoteField(typeof(TextBox));
        private static ControlTemplate MakeNoteField(Type editorType)
        {
            var edge = new FrameworkElementFactory(typeof(Border));
            edge.Name = "Edge"; edge.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            // TextBoxBase applies the editor's Padding to PART_ContentHost itself.
            foreach (var property in new[] { Border.BackgroundProperty, Border.BorderBrushProperty, Border.BorderThicknessProperty })
                edge.SetBinding(property, new Binding(property.Name) { RelativeSource = RelativeSource.TemplatedParent });
            var editor = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            editor.SetValue(UIElement.FocusableProperty, false);
            edge.AppendChild(editor);
            var template = new ControlTemplate(editorType) { VisualTree = edge };
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Blue, "Edge")); template.Triggers.Add(focus);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .65, "Edge")); template.Triggers.Add(disabled);
            return template;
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
        {
            var choice = new ComboBox { FontSize = 13, MinHeight = 30 };
            FontRole(choice, "Body");
            if (!SystemParameters.HighContrast) choice.Style = PickerResource.Value;
            return choice;
        }
        private static readonly Lazy<Style> PickerResource = new Lazy<Style>(delegate {
            using (var stream = Art.Open("notebook.pickers.xaml"))
                return (Style)System.Windows.Markup.XamlReader.Load(stream);
        });
        private static readonly ControlTemplate SecretField = MakeNoteField(typeof(PasswordBox));
        internal static PasswordBox Secret()
        {
            var field = new PasswordBox { PasswordChar = '●', MaxLength = 4096, FontFamily = BodyFace,
                FontSize = 14, MinHeight = 32, Padding = new Thickness(9, 6, 9, 6),
                VerticalContentAlignment = VerticalAlignment.Center };
            if (!SystemParameters.HighContrast)
            {
                field.Template = SecretField; field.BorderBrush = Line; field.BorderThickness = new Thickness(1);
                field.Foreground = Ink; field.Background = White; field.CaretBrush = Blue; field.SelectionBrush = BlueTint;
            }
            return field;
        }
        internal static StackPanel Buttons(params Button[] buttons)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in buttons) { b.Margin = new Thickness(0, 0, 8, 0); stack.Children.Add(b); }
            return stack;
        }
        internal static ScrollViewer Scroll(UIElement body)
        {
            var viewer = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            if (!SystemParameters.HighContrast) viewer.Style = (Style)Stationery.Resources["PageScroll"];
            return viewer;
        }
    }
}
