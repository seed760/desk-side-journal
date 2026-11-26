using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    // One optical frame for all the small drawings keeps their rhythm steady at 100–200% display scaling.
    internal static class ChatTools
    {
        internal static readonly Brush Rose = Paper.ColorOf("#F7EAE5"), Sky = Paper.ColorOf("#E5EEF7"),
            Mint = Paper.ColorOf("#E5F0EA"), Honey = Paper.ColorOf("#F6EDDB");
        private static readonly ControlTemplate ToolSkin = MakeToolSkin();

        private static ControlTemplate MakeToolSkin()
        {
            var skin = Paper.ButtonSkin(7);
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, Paper.ColorOf("#7191A1"), "Edge"));
            skin.Triggers.Add(hover);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Paper.Ink, "Edge"));
            skin.Triggers.Add(focus);
            return skin;
        }

        private static DrawingImage Icon(Action<DrawingContext> draw)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
                draw(dc);
            }
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        private static Pen Stroke(string hex)
        {
            return new Pen(Paper.ColorOf(hex), 1.7) {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            };
        }

        internal static readonly DrawingImage Voice = Icon(delegate(DrawingContext dc) {
            var ink = Stroke("#845858");
            dc.DrawRoundedRectangle(Paper.ColorOf("#EAAFA5"), ink, new Rect(8.4, 2.7, 7.2, 11.6), 3.6, 3.6);
            dc.DrawGeometry(null, ink, Geometry.Parse("M 5.1,10.5 C 5.1,19.8 18.9,19.8 18.9,10.5 M 12,17.7 V 21 M 8.8,21 H 15.2"));
        });
        internal static readonly DrawingImage Picture = Icon(delegate(DrawingContext dc) {
            var ink = Stroke("#61728C");
            dc.DrawRoundedRectangle(Paper.ColorOf("#FCFAF2"), ink, new Rect(2.4, 4.1, 19.2, 15.8), 2.6, 2.6);
            dc.DrawEllipse(Paper.ColorOf("#EDC77E"), null, new Point(8, 9.1), 1.9, 1.9);
            dc.DrawGeometry(Paper.ColorOf("#ACD0C1"), ink, Geometry.Parse("M 4.5,17.3 L 9.3,12.6 L 12,15.1 L 15.6,10.9 L 19.7,15.4"));
        });
        internal static readonly DrawingImage History = Icon(delegate(DrawingContext dc) {
            var ink = Stroke("#496984");
            dc.DrawGeometry(Paper.ColorOf("#FFFBED"), ink, Geometry.Parse(
                "M 2.4,4.8 Q 7.4,3.2 12,6.2 Q 16.9,3.2 21.6,4.8 V 18.1 Q 17,16.7 12,19.6 Q 7.3,16.7 2.4,18.1 Z"));
            dc.DrawLine(ink, new Point(12, 6.2), new Point(12, 19));
            dc.DrawGeometry(Paper.ColorOf("#779ABB"), null, Geometry.Parse("M 15.8,5 L 18.5,4.5 V 11 L 17.1,10.2 L 15.8,11.5 Z"));
        });
        internal static readonly DrawingImage Settings = Icon(delegate(DrawingContext dc) {
            var ink = Stroke("#426C62");
            dc.DrawGeometry(null, ink, Geometry.Parse("M 3.4,7.8 H 20.6 M 3.4,16.2 H 20.6"));
            dc.DrawEllipse(Paper.ColorOf("#AED4C2"), ink, new Point(8.3, 7.8), 2.6, 2.6);
            dc.DrawEllipse(Paper.Cream, ink, new Point(15.8, 16.2), 2.6, 2.6);
        });
        internal static readonly DrawingImage Tuck = Icon(delegate(DrawingContext dc) {
            var ink = Stroke("#826247");
            dc.DrawGeometry(Paper.ColorOf("#E7C991"), ink, Geometry.Parse(
                "M 3.4,14 H 8 L 9.6,16.4 H 14.4 L 16,14 H 20.6 L 19.6,19.4 Q 19.3,20.3 18.2,20.3 H 5.8 Q 4.7,20.3 4.4,19.4 Z"));
            dc.DrawGeometry(null, ink, Geometry.Parse("M 12,2.9 V 11.7 M 8.3,8.1 L 12,11.8 L 15.7,8.1"));
        });
        internal static readonly DrawingImage Send = Icon(delegate(DrawingContext dc) {
            dc.DrawGeometry(Paper.Cream, null, Geometry.Parse(
                "M 2,10.8 L 21.8,3.2 L 17.6,20.8 L 11,16 L 8.1,19.4 L 8.5,13.3 Z"));
            var crease = new Pen(Paper.ColorOf("#6C91B5"), 1.15) { StartLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, crease, Geometry.Parse("M 8.6,13.3 L 18.2,6.8 L 11.2,15.6"));
        });
        internal static readonly DrawingImage StopVoice = Icon(delegate(DrawingContext dc) {
            dc.DrawRoundedRectangle(Paper.ColorOf("#AC5F56"), null, new Rect(5.7, 5.7, 12.6, 12.6), 3, 3);
        });
        internal static readonly DrawingImage StopSend = Icon(delegate(DrawingContext dc) {
            dc.DrawRoundedRectangle(Paper.Cream, null, new Rect(5.7, 5.7, 12.6, 12.6), 3, 3);
        });

        internal static Button Button(DrawingImage image, Brush background, string label, Action click)
        {
            var button = Paper.Button("", click);
            button.Template = ToolSkin;
            button.Width = 27; button.MinHeight = 0; button.Height = 25;
            button.Padding = new Thickness(0); button.Background = background;
            button.BorderBrush = Brushes.Transparent;
            button.Content = new Image { Source = image, Width = 18, Height = 18, IsHitTestVisible = false };
            button.ToolTip = label; AutomationProperties.SetName(button, label);
            return button;
        }
    }
}
