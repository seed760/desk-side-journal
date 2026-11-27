using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class UnreadBadge
    {
        private static readonly BitmapSource[] portraits = new BitmapSource[11];
        private static readonly BitmapSource[] overlays = new BitmapSource[11];
        private static readonly Typeface numerals = new Typeface(new FontFamily("Segoe UI"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        private static readonly Brush red = Paper.ColorOf("#DC2547");

        internal static ImageSource WindowIcon(int count)
        {
            if (count <= 0) return Art.Portrait;
            int n = Math.Min(10, count);
            return portraits[n] ?? (portraits[n] = Render(Art.Portrait, n, 64));
        }

        internal static ImageSource ShellOverlay(int count)
        {
            if (count <= 0) return null;
            int n = Math.Min(10, count);
            return overlays[n] ?? (overlays[n] = Render(null, n, 32));
        }

        internal static BitmapSource Render(ImageSource background, int count, int size)
        {
            // Draw at canonical icon coordinates so both the 16px notification area and a high-DPI
            // taskbar retain a solid numeral and a distinct white separation from the artwork.
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(size / 64.0, size / 64.0));
                if (background != null) dc.DrawImage(background, new Rect(0, 0, 64, 64));
                string label = count > 9 ? "9+" : count.ToString(CultureInfo.InvariantCulture);
                double h = background == null ? 59 : 34;
                double w = background == null ? 60 : label.Length == 2 ? 43 : h;
                var rect = new Rect(63 - w, 1.5, w, h);
                dc.DrawRoundedRectangle(red, new Pen(Brushes.White, 2), rect, h / 2, h / 2);
                var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    numerals, h * (label.Length == 1 ? .81 : .64), Brushes.White, 1.0);
                var glyphs = text.BuildGeometry(new Point());
                var bounds = glyphs.Bounds;
                dc.PushTransform(new TranslateTransform(rect.X + (rect.Width - bounds.Width) / 2 - bounds.X,
                    rect.Y + (rect.Height - bounds.Height) / 2 - bounds.Y));
                dc.DrawGeometry(Brushes.White, null, glyphs);
                dc.Pop(); dc.Pop();
            }
            var result = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            result.Render(visual); result.Freeze();
            return result;
        }
    }
}
