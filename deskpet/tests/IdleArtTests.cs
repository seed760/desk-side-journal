using System;
using System.Globalization;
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
            int[] layout;
            using (var reader = new StreamReader(Art.Open("pet.idle.clip")))
                layout = reader.ReadLine().Split(' ').Select(v => Int32.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            Check(layout.Length == 6 && layout[0] == still.PixelWidth && layout[1] == still.PixelHeight,
                "The Q-style reference and animated region use the same canvas");
            var box = new Int32Rect(layout[2], layout[3], layout[4], layout[5]);
            var basePixels = Pixels(still, box);
            var names = typeof(Art).Assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith("pet.idle.frame.", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(names.Length >= 3, "Embedded idle artwork has frames");
            int peak = 0;
            for (int i = 0; i < names.Length; i++)
            {
                using (var stream = Art.Open(names[i]))
                {
                    var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                    Check(frame.PixelWidth == box.Width && frame.PixelHeight == box.Height, "All patches have the registered dimensions");
                    var pixels = Pixels(frame, new Int32Rect(0, 0, box.Width, box.Height));
                    if (i == 0 || i == names.Length - 1)
                        Check(basePixels.SequenceEqual(pixels), "Entering, leaving and looping the clip must restore the original still");
                    int changed = 0;
                    for (int p = 0; p < pixels.Length; p += 4)
                    {
                        Check(pixels[p + 3] == basePixels[p + 3], "Failed matte must not erase character outlines");
                        if (Math.Abs(pixels[p + 2] - basePixels[p + 2]) > 24) changed++;
                    }
                    peak = Math.Max(peak, changed);
                }
            }
            Check(peak > box.Width * box.Height / 100, "Video contains a visible expression change");
            var paw = Pixels(still, new Int32Rect((int)(still.PixelWidth * .13), (int)(still.PixelHeight * .9), 1, 1));
            Check(paw[0] < 70 && paw[1] < 70 && paw[2] < 70 && paw[3] > 230,
                "Kanshan's black foot must remain visible on a dark or light desktop");
            Check(Pixels(still, new Int32Rect(0, 0, 1, 1))[3] == 0, "Desktop background remains transparent");
            Console.WriteLine("Idle art tests passed: transparent matte, visible blink, frame registration, exact loop seam and black paw.");
        }
    }
}
