using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class IdleArtTests
    {
        private static byte[] Pixels(BitmapSource image, Int32Rect region)
        {
            var rgba = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[region.Width * region.Height * 4];
            rgba.CopyPixels(region, bytes, region.Width * 4, 0);
            return bytes;
        }

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidDataException(reason);
        }

        [STAThread]
        public static void Main()
        {
            var still = Art.Figure;
            using (var motion = IdleMotion.Open(PetAction.Idle1))
            {
                Check(motion != null, "Embedded idle artwork has frames");
                int width = still.PixelWidth, height = still.PixelHeight;
                var canvas = new Int32Rect(0, 0, width, height);
                var basePixels = Pixels(still, canvas);
                var figureBody = new Int32Rect(width / 3, height / 2, width / 2, height / 2);
                var kanshan = new Int32Rect(0, height / 2, width / 3, height / 2);
                var baseBody = Pixels(still, figureBody);
                var baseKanshan = Pixels(still, kanshan);
                int peakBody = 0, peakKanshan = 0;
                for (int i = 0; i < motion.Count; i++)
                {
                    var frame = motion.Frame(i);
                    var pixels = Pixels(frame, canvas);
                    if (i == 0) Check(basePixels.SequenceEqual(pixels), "The first frame and the fallback are visually identical");
                    int clear = 0, solid = 0, partial = 0;
                    for (int p = 3; p < pixels.Length; p += 4)
                    {
                        byte alpha = pixels[p];
                        if (alpha == 0) clear++;
                        else if (alpha == 255) solid++;
                        else partial++;
                    }
                    int area = width * height;
                    Check(clear > area / 5 && solid > area / 3 && partial > area / 100,
                        "Each frame retains transparent desktop, opaque character and soft alpha edges");
                    Check(pixels[3] == 0 && pixels[width * 4 - 1] == 0 && pixels[pixels.Length - 1] == 0,
                        "The desktop shows through the canvas corners");
                    peakBody = Math.Max(peakBody, ChangedPixels(baseBody, Pixels(frame, figureBody)));
                    peakKanshan = Math.Max(peakKanshan, ChangedPixels(baseKanshan, Pixels(frame, kanshan)));
                }
                Check(peakBody > 600 && peakKanshan > 500, "Full action includes motion below the girl's face and in the toy");
                var paw = Pixels(still, new Int32Rect((int)(width * .15), (int)(height * .93), 1, 1));
                Check(paw[0] < 70 && paw[1] < 70 && paw[2] < 70 && paw[3] > 230,
                    "Kanshan's black foot must remain visible on a dark or light desktop");
                Console.WriteLine("Idle art tests passed: true alpha on every frame, full character and toy motion, exact poster and black paw.");
            }
        }

        private static int ChangedPixels(byte[] original, byte[] current)
        {
            int changed = 0;
            for (int p = 0; p < original.Length; p += 4)
                if (Math.Abs(original[p + 3] - current[p + 3]) > 48 ||
                    (original[p + 3] > 224 && current[p + 3] > 224 && Math.Abs(original[p] - current[p]) > 24))
                    changed++;
            return changed;
        }
    }
}
