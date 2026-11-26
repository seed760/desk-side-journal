using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal enum PetAction { Automatic, Idle1, Idle2, Spin, Phone, Sleep, CompareSheet, ComparePng, CompareMov }

    internal sealed class IdleMotion : IDisposable
    {
        internal const string Resource = "pet.idle.clip";
        readonly ZipArchive pack;
        readonly int width, height;
        internal readonly int Count, RateNumerator, RateDenominator;
        internal TimeSpan Interval { get { return TimeSpan.FromTicks(TimeSpan.TicksPerSecond * (long)RateDenominator / RateNumerator); } }

        IdleMotion(ZipArchive archive, int width, int height, int[] metadata)
        {
            pack = archive; this.width = width; this.height = height;
            Count = metadata[0]; RateNumerator = metadata[1]; RateDenominator = metadata[2];
        }

        internal static IdleMotion Open(PetAction action)
        {
            if (action == PetAction.Idle1) return Read(Art.Open(Resource), 360, 384);
            string name;
            switch (action) {
                case PetAction.Idle2: name = "idle2"; break;
                case PetAction.Spin: name = "spin"; break;
                case PetAction.Phone: name = "phone"; break;
                case PetAction.Sleep: name = "sleep"; break;
                case PetAction.CompareSheet: name = "compare-sheet"; break;
                case PetAction.ComparePng: name = "compare-png"; break;
                case PetAction.CompareMov: name = "compare-mov"; break;
                default: throw new ArgumentOutOfRangeException("action");
            }
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "motions", name + ".zip");
            return Read(File.OpenRead(path), 416, 384);
        }

        // Takes ownership of source; validation reads only the directory and the timing manifest.
        internal static IdleMotion Read(Stream source, int width, int height)
        {
            ZipArchive archive = null;
            try
            {
                archive = new ZipArchive(source, ZipArchiveMode.Read);
                var entry = archive.GetEntry("clip.txt");
                if (entry == null || entry.Length > 64) throw new InvalidDataException("缺少动作时间表。");
                string[] fields;
                using (var reader = new StreamReader(entry.Open()))
                    fields = reader.ReadToEnd().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var values = new int[3];
                if (fields.Length != values.Length) throw new InvalidDataException("动作时间表格式有误。");
                for (int i = 0; i < fields.Length; i++)
                    if (!Int32.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) || values[i] < 1)
                        throw new InvalidDataException("动作帧数或帧率有误。");
                if (values[0] < 2 || values[0] != archive.Entries.Count - 1 || (double)values[1] / values[2] > 120)
                    throw new InvalidDataException("动作的帧数与时间表不相符。");
                return new IdleMotion(archive, width, height, values);
            }
            catch
            {
                if (archive != null) archive.Dispose(); else source.Dispose();
                throw;
            }
        }

        internal BitmapSource Frame(int index)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException("index");
            var entry = pack.GetEntry("f" + index.ToString("D3", CultureInfo.InvariantCulture) + ".wdp");
            if (entry == null || entry.Length < 1 || entry.Length > 4L * width * height)
                throw new InvalidDataException("动作帧缺失或大小异常。");
            // WIC needs a seekable stream. OnLoad and Freeze allow its frame to cross threads.
            using (var input = entry.Open())
            using (var file = new MemoryStream((int)entry.Length))
            {
                input.CopyTo(file);
                file.Position = 0;
                var decoder = new WmpBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count != 1) throw new InvalidDataException("动作帧格式错误。");
                var frame = decoder.Frames[0];
                if (frame.PixelWidth != width || frame.PixelHeight != height || frame.Format.Masks.Count != 4)
                    throw new InvalidDataException("动作画布尺寸或透明通道异常。");
                frame.Freeze();
                return frame;
            }
        }

        internal static bool IsMediaError(Exception ex)
        {
            return ex is IOException || ex is InvalidDataException || ex is FormatException ||
                ex is NotSupportedException || ex is COMException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is OverflowException || ex is InvalidOperationException;
        }
        public void Dispose() { pack.Dispose(); }
    }
}
