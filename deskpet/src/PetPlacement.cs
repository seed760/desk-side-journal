using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class PetPlacement
    {
        // Measure the still once. Breathing, tilting and changing frames must not move the limits.
        internal static readonly Rect ArtworkPixels = MeasureArtwork(Art.Figure);

        private static Rect MeasureArtwork(BitmapSource source)
        {
            var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight, stride = width * 4;
            var bytes = new byte[stride * height];
            bitmap.CopyPixels(bytes, stride, 0);
            int left = width, top = height, right = -1, bottom = -1;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (bytes[y * stride + x * 4 + 3] < 32) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = y;
                }
            return right < left ? new Rect(0, 0, width, height) : new Rect(left, top, right - left + 1, bottom - top + 1);
        }

        internal static Point Constrain(Point origin, Rect body, Rect[] screens)
        {
            // Keeping the middle third visible permits one outer third to cross any edge.
            Rect core = body;
            core.Inflate(-body.Width / 3, -body.Height / 3);
            if (Covered(origin, core, screens)) return origin;
            Point best = origin;
            double bestDistance = Double.PositiveInfinity;
            foreach (var screen in screens)
            {
                double x = Math.Max(screen.Left - core.Left, Math.Min(origin.X, screen.Right - core.Right));
                double y = Math.Max(screen.Top - core.Top, Math.Min(origin.Y, screen.Bottom - core.Bottom));
                Nearest(new Point(x, y), origin, ref best, ref bestDistance);
                // At a seam the two displays can jointly cover the core, even along their bottom edge.
                if (screens.Length > 1 && x != origin.X && Covered(new Point(origin.X, y), core, screens))
                    Nearest(new Point(origin.X, y), origin, ref best, ref bestDistance);
                if (screens.Length > 1 && y != origin.Y && Covered(new Point(x, origin.Y), core, screens))
                    Nearest(new Point(x, origin.Y), origin, ref best, ref bestDistance);
            }
            return best;
        }

        private static bool Covered(Point origin, Rect core, Rect[] screens)
        {
            core.Offset(origin.X, origin.Y);
            // Display rectangles in the Windows virtual desktop have disjoint interiors.
            double covered = 0;
            foreach (var screen in screens)
            {
                Rect shared = Rect.Intersect(core, screen);
                if (!shared.IsEmpty) covered += shared.Width * shared.Height;
            }
            return covered >= core.Width * core.Height - .00001;
        }

        private static void Nearest(Point candidate, Point origin, ref Point best, ref double bestDistance)
        {
            double distance = (candidate - origin).LengthSquared;
            if (Double.IsPositiveInfinity(bestDistance) || distance < bestDistance) { best = candidate; bestDistance = distance; }
        }
    }
}
