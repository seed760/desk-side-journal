using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class IdleMotion
    {
        internal const int FramesPerSecond = 12;
        private const string Prefix = "pet.idle.frame.";

        internal static ObjectAnimationUsingKeyFrames Load()
        {
            var names = typeof(Art).Assembly.GetManifestResourceNames().Where(
                name => name.StartsWith(Prefix, StringComparison.Ordinal)).OrderBy(name => name, StringComparer.Ordinal);
            try
            {
                using (var reader = new StreamReader(Art.Open("pet.idle.clip")))
                    return Decode(names, Art.Open, reader.ReadLine(), Art.Figure);
            }
            catch (InvalidDataException) { return null; }
            catch (IOException) { return null; }
        }

        internal static ObjectAnimationUsingKeyFrames Decode(IEnumerable<string> names, Func<string, Stream> open,
            string clip, BitmapSource poster)
        {
            // The original art stays sharp. Only the rectangle that moves is stored per frame.
            var dimensions = (clip ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int[] values = new int[6];
            if (dimensions.Length != values.Length) return null;
            for (int i = 0; i < values.Length; i++)
                if (!Int32.TryParse(dimensions[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return null;
            int width = values[0], height = values[1], x = values[2], y = values[3], w = values[4], h = values[5];
            if (width <= 0 || height <= 0 || w <= 0 || h <= 0 || x > width - w || y > height - h ||
                Math.Abs((double)width / height - (double)poster.PixelWidth / poster.PixelHeight) > .01) return null;
            var patch = new Rect(x, y, w, h);
            var canvas = new Rect(0, 0, width, height);
            var background = new DrawingGroup { ClipGeometry = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(canvas), new RectangleGeometry(patch)) };
            using (var context = background.Open()) context.DrawImage(poster, canvas);
            background.Freeze();
            var animation = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            int count = 0;
            try
            {
                foreach (string name in names)
                {
                    if (name != Prefix + String.Format(CultureInfo.InvariantCulture, "f{0:D3}.png", count))
                        return null;
                    using (var stream = open(name))
                    {
                        var png = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        var frame = png.Frames[0];
                        if (frame.PixelWidth != w || frame.PixelHeight != h) return null;
                        frame.Freeze();
                        var drawing = new DrawingGroup();
                        using (var context = drawing.Open())
                        {
                            context.DrawRectangle(Brushes.Transparent, null, canvas);
                            context.DrawDrawing(background);
                            context.DrawImage(frame, patch);
                        }
                        var composed = new DrawingImage(drawing);
                        composed.Freeze();
                        animation.KeyFrames.Add(new DiscreteObjectKeyFrame(composed, FrameTime(count++)));
                    }
                }
            }
            catch (IOException) { return null; }
            catch (FormatException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (System.Runtime.InteropServices.COMException) { return null; }
            if (count < 2) return null;
            animation.Duration = FrameTime(count);
            Timeline.SetDesiredFrameRate(animation, FramesPerSecond);
            animation.Freeze();
            return animation;
        }

        private static TimeSpan FrameTime(int index)
        {
            return TimeSpan.FromTicks(index * TimeSpan.TicksPerSecond / FramesPerSecond);
        }
    }
}
