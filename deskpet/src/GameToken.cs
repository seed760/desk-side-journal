using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;

namespace ZhihuPet
{
    internal static class GameToken
    {
        // Both games use the same 24 x 24 token. Paint the paths from their bundled
        // artwork so that its outline and lettering stay crisp at desktop DPI.
        private static readonly DrawingImage Coin = LoadCoin();

        private static DrawingImage LoadCoin()
        {
            var svg = new XmlDocument { XmlResolver = null };
            using (var stream = Art.Open("notebook.token.svg")) svg.Load(stream);
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
                foreach (XmlElement path in svg.GetElementsByTagName("path")) {
                    Pen outline = null;
                    if (path.GetAttribute("stroke") != "none") {
                        outline = new Pen(Paper.ColorOf(path.GetAttribute("stroke")),
                            double.Parse(path.GetAttribute("stroke-width"), CultureInfo.InvariantCulture)) {
                            LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    }
                    dc.DrawGeometry(Paper.ColorOf(path.GetAttribute("fill")), outline, Geometry.Parse(path.GetAttribute("d")));
                }
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        internal static FrameworkElement Amount(long amount, Display display,bool unlimited=false)
        {
            string number = unlimited ? "∞" : amount.ToString(CultureInfo.InvariantCulture);
            bool balance = display == Display.Balance;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (display == Display.Reward) {
                var heading = Paper.Text("本局奖励", 13, Paper.Soft);
                heading.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(heading);
            }
            double size = balance ? 21 : 16;
            row.Children.Add(new Image { Source = Coin, Width = size, Height = size,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, balance ? 5 : 3, 0) });
            var ink = Paper.ColorOf("#3E5869");
            if (balance) {
                var label = Paper.Text("Token", 12, ink, true);
                label.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(label);
            }
            var digits = Paper.Text(display == Display.Reward ? "+" + number : number, balance ? 18 : 14, ink, true);
            digits.FontFamily = new FontFamily("Consolas");
            digits.FontWeight = FontWeights.Bold;
            row.Children.Add(digits);
            if (!balance) {
                AutomationProperties.SetName(row, (display == Display.Reward ? "本局奖励 " : "") + number + " 枚 Token 币");
                return row;
            }
            var counter = Paper.Card(row, new Thickness(8, 3, 9, 3), Paper.ColorOf("#FFFCF0"), Paper.ColorOf("#819396"), 6);
            counter.BorderThickness = new Thickness(1.5);
            counter.VerticalAlignment = VerticalAlignment.Center;
            string description = "Token 币余额 " + number;
            counter.ToolTip = description;
            AutomationProperties.SetName(counter, description);
            return counter;
        }

        internal enum Display { Balance, Price, Reward }
    }
}
