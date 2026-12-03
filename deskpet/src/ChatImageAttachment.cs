using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ZhihuPet
{
    internal sealed class ChatImageAttachment
    {
        internal readonly BitmapSource Thumbnail;
        internal readonly byte[] Bytes;
        internal readonly string Mime, FileName;
        private const int MaxFile = 16 * 1024 * 1024, MaxEdge = 2560;
        internal const string DefaultQuestion = "帮我看看这张图。";

        private ChatImageAttachment(BitmapSource preview, byte[] bytes, string mime, string fileName)
        {
            Thumbnail = preview; Bytes = bytes; Mime = mime; FileName = fileName;
        }

        internal static string TranscriptText(string text)
        { return String.IsNullOrWhiteSpace(text) ? "［图片］" : "［图片］ " + text; }

        internal string DataUrl()
        { return "data:" + Mime + ";base64," + Convert.ToBase64String(Bytes); }

        internal string ToolPreviewUrl()
        {
            // Several picks can share one model turn. Keep the actual attachment intact on disk.
            if (Bytes.Length<=256*1024) return DataUrl();
            using (var stream=new MemoryStream(Bytes,false)) {
                var image=new BitmapImage();
                image.BeginInit(); image.StreamSource=stream; image.CacheOption=BitmapCacheOption.OnLoad;
                if (Thumbnail.PixelWidth>=Thumbnail.PixelHeight) image.DecodePixelWidth=640; else image.DecodePixelHeight=640;
                image.EndInit(); image.Freeze();
                var preview=new JpegBitmapEncoder{QualityLevel=80};
                preview.Frames.Add(BitmapFrame.Create(image));
                using (var output=new MemoryStream()) {
                    preview.Save(output);
                    return "data:image/jpeg;base64,"+Convert.ToBase64String(output.ToArray());
                }
            }
        }

        internal static ChatImageAttachment Load(string path)
        {
            using (var input = File.OpenRead(path)) return Load(input, Path.GetFileName(path), 50000000);
        }

        internal static ChatImageAttachment Load(Stream input, string displayName, long pixelLimit)
        {
            if (input.Length == 0 || input.Length > MaxFile) throw new InvalidDataException("请选择 16 MB 以内的 PNG 或 JPEG 图片。");
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            bool jpeg = decoder is JpegBitmapDecoder;
            if (!jpeg && !(decoder is PngBitmapDecoder)) throw new InvalidDataException("目前支持 PNG 和 JPEG 图片。");
            var frame = decoder.Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            if (width <= 0 || height <= 0 || (long)width * height > pixelLimit)
                throw new InvalidDataException("这张图的像素太多，请缩小或裁剪后再添加。");
            int orientation = 1;
            if (jpeg)
            {
                var meta = frame.Metadata as BitmapMetadata;
                object value = meta == null ? null : meta.GetQuery("/app1/ifd/{ushort=274}");
                if (value is ushort) orientation = (ushort)value;
            }
            input.Position = 0;
            var image = new BitmapImage(); image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = input;
            if (width > MaxEdge || height > MaxEdge)
            {
                if (width >= height) image.DecodePixelWidth = MaxEdge; else image.DecodePixelHeight = MaxEdge;
            }
            image.EndInit(); image.Freeze();
            BitmapSource pixels = image;
            if (orientation >= 2 && orientation <= 8)
            {
                var xform = new TransformGroup();
                if (orientation == 2 || orientation == 4 || orientation == 5 || orientation == 7)
                    xform.Children.Add(new ScaleTransform(-1, 1));
                int angle = orientation == 3 || orientation == 4 ? 180 :
                    orientation == 6 || orientation == 7 ? 90 : orientation == 5 || orientation == 8 ? 270 : 0;
                xform.Children.Add(new RotateTransform(angle)); pixels = new TransformedBitmap(pixels, xform);
            }
            // A new pixel-only frame strips EXIF/location, embedded thumbnails and other file metadata.
            BitmapEncoder encoder = jpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 90 } : new PngBitmapEncoder();
            var plain = BitmapFrame.Create(pixels, null, null, null);
            encoder.Frames.Add(plain);
            using (var output = new MemoryStream())
            {
                encoder.Save(output);
                if (output.Length > MaxFile) throw new InvalidDataException("图片处理后仍超过 16 MB，请缩小后再添加。");
                double scale = Math.Min(1, 96d / Math.Max(pixels.PixelWidth, pixels.PixelHeight));
                var thumb = new TransformedBitmap(pixels, new ScaleTransform(scale, scale));
                // Copy the small preview so its source image can be released while the draft is open.
                var preview = new WriteableBitmap(thumb); preview.Freeze();
                return new ChatImageAttachment(preview, output.ToArray(), jpeg ? "image/jpeg" : "image/png", displayName);
            }
        }
    }

    public partial class DeskPanel
    {
        private readonly Dictionary<string, ChatImageAttachment> draftImages = new Dictionary<string, ChatImageAttachment>();

        private ChatImageAttachment DraftImage()
        {
            ChatImageAttachment image;
            return composer != null && composer.Tag is string && draftImages.TryGetValue((string)composer.Tag, out image) ? image : null;
        }

        internal void SetDraftImage(ChatImageAttachment image)
        {
            if (composer == null) return;
            var id = (string)composer.Tag;
            if (image != null && postDrafts.ContainsKey(id))
            {
                if (!ConfirmDraftSwap("用图片替换草稿里引用的帖子吗？")) return;
                postDrafts.Remove(id);
            }
            if (image == null) draftImages.Remove(id); else draftImages[id] = image;
            RememberDraft(); chatError = ""; RefreshStage();
            if (composer != null) composer.Focus();
        }

        private void ChooseChatImage()
        {
            if (composer == null) return;
            EndListening();
            var picker = new OpenFileDialog { Title = "添加聊天图片", Filter = "PNG 或 JPEG 图片|*.png;*.jpg;*.jpeg", CheckFileExists = true };
            if (picker.ShowDialog(miniMode ? miniWindow : this) != true) return;
            try { SetDraftImage(ChatImageAttachment.Load(picker.FileName)); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                    ex is FileFormatException || ex is ArgumentException || ex is InvalidOperationException ||
                    ex is System.Runtime.InteropServices.COMException || ex is InvalidDataException)) throw;
                chatError = ex is InvalidDataException ? ex.Message : "图片读不出来，请重新选择 PNG 或 JPEG 文件。"; FillConversation();
            }
        }

        private void AddDraftPreview(Panel host)
        {
            AddRetryButtons(host);
            var image = DraftImage();
            if (image == null) return;
            var row = new DockPanel { LastChildFill = true };
            var thumb = new Image { Source = image.Thumbnail, Width = 38, Height = 34, Stretch = Stretch.Uniform };
            DockPanel.SetDock(thumb, Dock.Left); row.Children.Add(thumb);
            var remove = Paper.Button("×", delegate { SetDraftImage(null); });
            remove.Padding = new Thickness(2, 0, 2, 0); remove.MinHeight = 24; remove.Width = 26;
            remove.ToolTip = "移除图片"; AutomationProperties.SetName(remove, "移除图片");
            DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
            var label = Paper.Text(image.FileName, 12, Paper.Ink);
            label.Margin = new Thickness(7, 0, 4, 0); label.VerticalAlignment = VerticalAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap; label.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(label);
            var card = Paper.Card(row, new Thickness(5, 3, 5, 3), Paper.BlueTint, Paper.Line, 8);
            card.ToolTip = "点发送后，图片将发给当前连接的模型"; card.Margin = new Thickness(0, 3, 0, 4);
            host.Children.Add(card);
        }
    }
}
