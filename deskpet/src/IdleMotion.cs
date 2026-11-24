using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class IdleMotion
    {
        internal const string Resource = "pet.idle.clip";

        internal static ObjectAnimationUsingKeyFrames Load()
        {
            try
            {
                using (var stream = Art.Open(Resource))
                    return Decode(stream, Art.Figure.PixelWidth, Art.Figure.PixelHeight);
            }
            catch (InvalidDataException) { return null; }
            catch (IOException) { return null; }
        }

        internal static ObjectAnimationUsingKeyFrames Decode(Stream stream, int width, int height)
        {
            try
            {
                using (var pack = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    var metadata = pack.GetEntry("clip.txt");
                    if (metadata == null || metadata.Length > 64) return null;
                    string[] fields;
                    using (var reader = new StreamReader(metadata.Open()))
                        fields = reader.ReadToEnd().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    int count, rateNumerator, rateDenominator;
                    if (fields.Length != 3 ||
                        !Int32.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out count) ||
                        !Int32.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out rateNumerator) ||
                        !Int32.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out rateDenominator) ||
                        count < 2 || count != pack.Entries.Count - 1 || rateNumerator < 1 || rateDenominator < 1 ||
                        (double)rateNumerator / rateDenominator > 120) return null;

                    var animation = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
                    long ticksPerFrame = TimeSpan.TicksPerSecond * (long)rateDenominator;
                    for (int i = 0; i < count; i++)
                    {
                        var entry = pack.GetEntry("f" + i.ToString("D3", CultureInfo.InvariantCulture) + ".wdp");
                        if (entry == null || entry.Length <= 0 || entry.Length > 4L * width * height) return null;
                        // WIC needs a seekable stream. OnLoad materializes the frame before we close it.
                        using (var input = entry.Open())
                        using (var frameFile = new MemoryStream((int)entry.Length))
                        {
                            input.CopyTo(frameFile);
                            frameFile.Position = 0;
                            var decoder = new WmpBitmapDecoder(frameFile, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                            if (decoder.Frames.Count != 1) return null;
                            var frame = decoder.Frames[0];
                            if (frame.PixelWidth != width || frame.PixelHeight != height || frame.Format.Masks.Count != 4)
                                return null;
                            frame.Freeze();
                            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(frame, FrameTime(i, ticksPerFrame, rateNumerator)));
                        }
                    }
                    animation.Duration = FrameTime(count, ticksPerFrame, rateNumerator);
                    Timeline.SetDesiredFrameRate(animation, (int)Math.Ceiling((double)rateNumerator / rateDenominator));
                    animation.Freeze();
                    return animation;
                }
            }
            catch (InvalidDataException) { return null; }
            catch (IOException) { return null; }
            catch (FormatException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (OverflowException) { return null; }
            catch (COMException) { return null; }
        }

        private static TimeSpan FrameTime(int frame, long ticksPerFrame, int rateNumerator)
        {
            return TimeSpan.FromTicks(checked(frame * ticksPerFrame) / rateNumerator);
        }
    }
}
