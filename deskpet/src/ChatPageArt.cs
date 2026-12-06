using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private readonly Dictionary<string, WeakReference> pictureCache = new Dictionary<string, WeakReference>();
        private ImageSource userPortrait;
        private static readonly BitmapSource DefaultPortrait = MakeDefaultPortrait();

        // A little paper boat on water, drawn on a 40 px stamp.
        private static BitmapSource MakeDefaultPortrait()
        {
            var stamp = new DrawingVisual();
            using (var dc = stamp.RenderOpen())
            {
                dc.DrawRectangle(Paper.ColorOf("#D6E7F2"), null, new Rect(0, 0, 40, 40));
                dc.DrawEllipse(Paper.ColorOf("#FCE0AF"), null, new Point(29, 10), 5, 5);
                dc.DrawRectangle(Paper.ColorOf("#AFCCDF"), null, new Rect(0, 26, 40, 14));
                var outline = new Pen(Paper.ColorOf("#46677E"), .9) { LineJoin = PenLineJoin.Round };
                dc.DrawGeometry(Brushes.White, outline, Geometry.Parse("M5,21 L14,23 20,13 25,22 35,19 27,29 14,30 Z"));
                dc.DrawGeometry(Paper.ColorOf("#E2EEF6"), outline, Geometry.Parse("M14,23 L20,13 19,24 Z M5,21 L19,24 35,19 21,27 Z"));
                var wave = new Pen(Paper.White, .9);
                dc.DrawGeometry(null, wave, Geometry.Parse("M1,31 Q5,29 9,31 M24,33 Q29,31 34,33 M8,36 Q12,34 17,36"));
            }
            // Rasterize the stamp once at 3x. Scrolling and page turns reuse a frozen
            // bitmap just like the pet's portrait, including on high-DPI displays.
            var image = new RenderTargetBitmap(120,120,288,288,PixelFormats.Pbgra32);
            image.Render(stamp); image.Freeze(); return image;
        }

        internal static BitmapSource DecodePicture(Stream stream, int maxEdge)
        {
            var info = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand).Frames[0];
            if (stream.Length > 16 * 1024 * 1024 || info.PixelWidth < 1 || info.PixelHeight < 1 ||
                (long)info.PixelWidth * info.PixelHeight > 50000000) throw new InvalidDataException("图片尺寸过大。");
            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit(); bitmap.StreamSource = stream; bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (Math.Max(info.PixelWidth, info.PixelHeight) > maxEdge)
            {
                if (info.PixelWidth >= info.PixelHeight) bitmap.DecodePixelWidth = maxEdge; else bitmap.DecodePixelHeight = maxEdge;
            }
            bitmap.EndInit(); bitmap.Freeze(); return bitmap;
        }

        private static bool PictureReadError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is NotSupportedException ||
                error is FileFormatException || error is InvalidDataException || error is ArgumentException ||
                error is InvalidOperationException || error is COMException;
        }

        private static BitmapSource ReadPicture(string path, int edge)
        {
            if (path == null) return null;
            try { using (var file = File.OpenRead(path)) return DecodePicture(file, edge); }
            catch (Exception error) { if (!PictureReadError(error)) throw; return null; }
        }

        private BitmapSource PreviewPicture(string path)
        {
            if (path == null) return null;
            WeakReference handle;
            if (pictureCache.TryGetValue(path, out handle))
            {
                var cached = handle.Target as BitmapSource;
                if (cached != null) return cached;
            }
            var bitmap = ReadPicture(path, 400);
            if (pictureCache.Count >= 160) pictureCache.Clear();
            if (bitmap != null) pictureCache[path] = new WeakReference(bitmap);
            return bitmap;
        }

        private ImageSource UserPortrait()
        {
            if (userPortrait == null)
                userPortrait = (ImageSource)ReadPicture(Path.Combine(service.ChatDataDirectory, "user-avatar.png"), 192) ?? DefaultPortrait;
            return userPortrait;
        }

        internal void SetUserPortrait(string selected)
        {
            var path = Path.Combine(service.ChatDataDirectory, "user-avatar.png");
            if (selected == null) File.Delete(path);
            else
            {
                var picture = ChatImageAttachment.Load(selected);
                using (var bytes = new MemoryStream(picture.Bytes))
                using (var output = new MemoryStream())
                {
                    var decoded = DecodePicture(bytes, 768);
                    int edge = Math.Min(decoded.PixelWidth, decoded.PixelHeight);
                    var crop = new CroppedBitmap(decoded, new Int32Rect((decoded.PixelWidth-edge)/2, (decoded.PixelHeight-edge)/2, edge, edge));
                    double scale = Math.Min(1, 192d / edge);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(crop, new ScaleTransform(scale, scale))));
                    encoder.Save(output); CompanionService.Persist(path, output.ToArray());
                }
            }
            userPortrait = null;
            RememberDraft(); RefreshStage();
        }

        private void ChooseUserPortrait(bool reset)
        {
            string path = null;
            if (!reset)
            {
                var picker = new OpenFileDialog { Title = "更换我的头像", Filter = "PNG 或 JPEG 图片|*.png;*.jpg;*.jpeg" };
                if (picker.ShowDialog(this) != true) return;
                path = picker.FileName;
            }
            try { SetUserPortrait(path); }
            catch (Exception e)
            {
                if (!PictureReadError(e)) throw;
                chatError = "头像未能保存，请检查图片或数据目录后再试。"; FillConversation();
            }
        }

        private static Border Portrait(ImageSource image, double size, string name)
        {
            double edge = size-2;
            var picture = new Image { Source = image, Stretch = Stretch.UniformToFill, Width=edge, Height=edge,
                Clip = new RectangleGeometry(new Rect(0,0,edge,edge),size/3-1,size/3-1), IsHitTestVisible=false };
            RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
            var frame = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 3),
                BorderThickness = new Thickness(1), BorderBrush = Paper.ColorOf("#BCD0DC"), Background = Paper.BlueTint, Child=picture,
                VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(frame, name); return frame;
        }

        private Button AvatarButton()
        {
            var button = Paper.Button("", delegate { ChooseUserPortrait(false); });
            var tile = new Grid { Width = 36, Height = 35 };
            tile.Children.Add(Portrait(UserPortrait(), 32, "我的头像"));
            var pen = new System.Windows.Shapes.Path { Data = Geometry.Parse("M2,8 L1,11 4,10 10,4 8,2 Z M7,3 L9,5"),
                Stroke = Paper.Blue, StrokeThickness = 1.2, Width = 10, Height = 10, Stretch = Stretch.Uniform };
            var badge = Paper.Card(pen, new Thickness(2), Paper.White, Paper.Line, 5);
            badge.HorizontalAlignment = HorizontalAlignment.Right; badge.VerticalAlignment = VerticalAlignment.Bottom;
            tile.Children.Add(badge);
            button.Content = tile; button.Padding = new Thickness(0);
            button.Background = Brushes.Transparent; button.BorderThickness = new Thickness(0);
            button.ToolTip = "更换我的头像"; AutomationProperties.SetName(button, "更换我的头像");
            var restore = new MenuItem { Header = "恢复纸船头像" };
            restore.Click += delegate { ChooseUserPortrait(true); };
            button.ContextMenu = new ContextMenu(); button.ContextMenu.Items.Add(restore);
            return button;
        }

        private DiaryWorldWindow diaryWindow;
        private Button DiaryPortrait(FrameworkElement portrait)
        {
            var button = DiaryWorldWindow.PlainButton(portrait,"打开她的世界",OpenDiaryWorld);
            button.ToolTip = "看看她的世界"; button.VerticalAlignment = VerticalAlignment.Top;
            return button;
        }
        private void OpenDiaryWorld()
        {
            var owner = service.ActivePersona;
            if (diaryWindow != null && diaryWindow.PersonaId != owner.Id) diaryWindow.Close();
            if (diaryWindow != null) { diaryWindow.ReopenFromJournal(); return; }
            var window = new DiaryWorldWindow(service,owner,id => LocateDiaryMessage(owner.Id,id),OpenZhihuBrowser) { Owner=this };
            diaryWindow=window;
            window.Closed += delegate { if (diaryWindow==window) diaryWindow=null; };
            window.Show();
            service.UnlockAchievement("world");
        }
        private bool LocateDiaryMessage(string owner,string id)
        {
            if (String.IsNullOrEmpty(id) || service.ActivePersona.Id!=owner) return false;
            var history=service.Transcript; ApplyReplyPresentation(history,owner);
            int index=history.FindIndex(t=>t.DiaryMessageId==id);
            if (index<0) return false;
            Navigate("chat"); chatPagePersona=owner;
            chatPageFirst=null; chatPageEnd=Math.Min(history.Count,index+ChatPageSize/2+1); FillConversation(index);
            var target=conversationList.Children.OfType<DockPanel>().FirstOrDefault(row=>Equals(row.Tag,id));
            if(target==null) return false;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate {
                if(target.IsLoaded) { target.BringIntoView(); Activate();
                    var highlight=new SolidColorBrush(Color.FromArgb(0,155,205,247)); target.Background=highlight;
                    highlight.BeginAnimation(SolidColorBrush.ColorProperty,new System.Windows.Media.Animation.ColorAnimation(
                        Color.FromArgb(118,155,205,247),Color.FromArgb(0,155,205,247),TimeSpan.FromSeconds(2)));
                }
            })); return true;
        }

        private void AddChatBubble(StackPanel list, ChatEntry turn, PersonaProfile persona)
        {
            bool mine = turn.Role == "user";
            var side = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            var row = new DockPanel { Margin = new Thickness(mine ? 20 : 0, 1, mine ? 0 : 20, 11), Tag=turn.DiaryMessageId, DataContext=turn };
            row.ToolTip = turn.SentAtUtc.HasValue ? "发送于北京时间 " + BeijingTime.FromUtc(turn.SentAtUtc.Value)
                .ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "旧手记没有记录发送时间";
            FrameworkElement avatar = Portrait(mine ? UserPortrait() : Art.Portrait, 32, mine ? "我的头像" : persona.Name + "头像");
            if(!mine) avatar = DiaryPortrait(avatar);
            avatar.Margin = new Thickness(mine ? 6 : 0, 0, mine ? 0 : 6, 0);
            DockPanel.SetDock(avatar, mine ? Dock.Right : Dock.Left); row.Children.Add(avatar);
            var stack = new StackPanel { HorizontalAlignment = side, MaxWidth = 500 };
            string text = turn.Content;
            if (!mine && turn.Role=="letter" && (turn.PictureId!=null || turn.Artwork!=null) && text=="［图片］") text="";
            var pending = turn == pendingMessage ? pendingImage : null;
            if (mine && (pending != null || !String.IsNullOrEmpty(turn.PictureId) || CompanionService.CanRelinkPicture(turn)))
            {
                string path = service.ChatPicturePath(turn.PictureId);
                BitmapSource preview = pending == null ? PreviewPicture(path) : pending.Thumbnail;
                if (preview != null)
                {
                    string stored = path;
                    var attached = pending;
                    var picture = PictureButton(preview, delegate {
                        BitmapSource full;
                        if (attached != null) { using (var bytes = new MemoryStream(attached.Bytes)) full = DecodePicture(bytes, 2560); }
                        else full = ReadPicture(stored, 2560);
                        if (full != null) OpenChatPicture(full);
                        else { chatError = "图片文件已移除，无法打开。"; FillConversation(); }
                    });
                    picture.HorizontalAlignment = side; stack.Children.Add(picture);
                    text = WithoutPictureMarker(text);
                }
                else if (CompanionService.CanRelinkPicture(turn))
                {
                    var restore = Paper.Button("补上原图", delegate { ChooseMissingPicture(persona.Id, turn); });
                    restore.ToolTip = "从电脑补回这条消息的图片，仅保存到本地";
                    restore.Padding = new Thickness(7,3,7,3); restore.MinHeight = 25;
                    restore.Margin = new Thickness(0,0,0,3); restore.HorizontalAlignment = side;
                    stack.Children.Add(restore); text = WithoutPictureMarker(text);
                }
            }
            if (!String.IsNullOrEmpty(text))
            {
                var message = MessageText(text);
                Paper.FontRole(message, "Body");
                var bubble = Paper.Card(message, new Thickness(10, 7, 10, 7),
                    mine ? Paper.ColorOf("#DDEDFC") : Paper.White, mine ? Paper.ColorOf("#BDDAED") : Paper.ColorOf("#CFDDE4"), 11);
                bubble.CornerRadius = mine ? new CornerRadius(11, 3, 11, 11) : new CornerRadius(3, 11, 11, 11);
                bubble.HorizontalAlignment = side; stack.Children.Add(bubble);
            }
            if (!mine) {
                AddReceivedPicture(stack, turn, false);
                AddZhihuReadReceipt(stack, turn);
                AddSourceLinks(stack, turn.Sources);
            }
            row.Children.Add(stack); list.Children.Add(row);
        }

        private Control MessageText(string text)
        {
            var links = ChatMessageLink.Read(text).ToList();
            System.Windows.Controls.Primitives.TextBoxBase box;
            if (links.Count == 0) box = new TextBox { Text = text, TextWrapping = TextWrapping.Wrap };
            else {
                var paragraph = new Paragraph { Margin = new Thickness(0) };
                int at = 0;
                foreach (var item in links) {
                    if (item.Start > at) paragraph.Inlines.Add(new Run(text.Substring(at,item.Start-at)));
                    var link = new Hyperlink(new Run(item.Label)) { Foreground = Paper.Blue, ToolTip = item.Url };
                    AutomationProperties.SetName(link, "打开消息链接：" + item.Label);
                    string url = item.Url;
                    if (ZhihuWebsite.AllowedPage(url)) link.Click += delegate { OpenZhihuBrowser(url); };
                    else ExternalWebLink.Bind(link, url, service.DataDirectory, LaunchPublicPage);
                    paragraph.Inlines.Add(link);
                    at = item.Start + item.Length;
                }
                if (at < text.Length) paragraph.Inlines.Add(new Run(text.Substring(at)));
                var document = new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
                box = new RichTextBox(document) { IsDocumentEnabled = true };
            }
            box.FontSize = 14; box.IsReadOnly = true; box.IsTabStop = false;
            box.Background = Brushes.Transparent; box.Foreground = Paper.Ink;
            box.BorderThickness = new Thickness(0); box.Padding = new Thickness(0);
            box.VerticalScrollBarVisibility = box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            return box;
        }

        private void AddZhihuReadReceipt(Panel host, ChatEntry turn)
        {
            string note;
            switch (turn.ZhihuRead) {
                case ZhihuReadOutcome.Columns: note="查了栏目概览 · 未读取本人头像"; break;
                case ZhihuReadOutcome.Identity: note="已读取本人主页资料"; break;
                case ZhihuReadOutcome.WebsiteOff:
                    if (service.Zhihu.WebsiteBrowsingEnabled) { note="查询时尚未授权读取本人网页"; break; }
                    var settings=Paper.Button("本人网页未授权 · 打开知乎设置", delegate { OpenSettingsPart("zhihu"); });
                    settings.HorizontalAlignment=HorizontalAlignment.Left;
                    settings.Padding=new Thickness(6,2,6,2); settings.MinHeight=24;
                    settings.Margin=new Thickness(0,3,0,0);
                    host.Children.Add(settings); return;
                case ZhihuReadOutcome.SelfUnavailable: note="此次未读到本人主页资料"; break;
                case ZhihuReadOutcome.AvatarMissing: note="已读取本人主页 · 未取到头像图像"; break;
                case ZhihuReadOutcome.AvatarCaptured: note="已取到本人头像 · 尚未确认接口接收"; break;
                case ZhihuReadOutcome.AvatarRefused: note="已取到本人头像 · 接口拒绝了带图请求"; break;
                case ZhihuReadOutcome.AvatarAccepted: note="本人头像 · 模型接口已接收图片"; break;
                default: return;
            }
            var label=Paper.Text(note,11,Paper.Soft);
            label.Margin=new Thickness(3,3,0,0); host.Children.Add(label);
        }

        private void ChooseMissingPicture(string persona, ChatEntry turn)
        {
            var picker = new OpenFileDialog { Title = "补上聊天原图（仅保存在本机）", Filter = "PNG 或 JPEG 图片|*.png;*.jpg;*.jpeg" };
            if (picker.ShowDialog(this) != true) return;
            try { service.RelinkChatPicture(persona, turn, ChatImageAttachment.Load(picker.FileName)); chatError = ""; }
            catch (Exception e)
            {
                if (!PictureReadError(e)) throw;
                chatError = e is InvalidOperationException ? e.Message : "图片未能保存，请重新选择。";
            }
            FillConversation();
        }

        private static string WithoutPictureMarker(string text)
        {
            const string marker = "［图片］";
            return text.StartsWith(marker, StringComparison.Ordinal) ? text.Substring(marker.Length).TrimStart() : text;
        }

        private static Button PictureButton(BitmapSource source, Action open)
        {
            var image = new Image { Source = source, MaxWidth = 190, MaxHeight = 148, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            AutomationProperties.SetName(image, "聊天图片缩略图");
            var button = Paper.Button("", open); button.Content = image;
            button.Padding = new Thickness(3); button.MinHeight = 0; button.Margin = new Thickness(0, 0, 0, 3);
            button.Background = Paper.White; button.BorderBrush = Paper.ColorOf("#C5D8E5");
            button.ToolTip = "查看大图"; AutomationProperties.SetName(button, "查看聊天图片"); return button;
        }

        private void AddReceivedPicture(Panel host, ChatEntry turn, bool compact)
        {
            string path = service.ChatPicturePath(turn.PictureId);
            BitmapSource artwork = turn.Artwork == "figure" ? Art.Figure :
                turn.Artwork == "portrait" ? Art.Portrait as BitmapSource : null;
            var bitmap = artwork ?? PreviewPicture(path);
            if (bitmap == null) {
                if (!String.IsNullOrEmpty(turn.PictureId))
                    host.Children.Add(Paper.Text("图片暂时无法显示，可点来源查看。", 11, Paper.Soft));
                return;
            }
            var button = PictureButton(bitmap, delegate {
                var full = artwork ?? ReadPicture(path, 2560) ?? bitmap;
                OpenChatPicture(full);
            });
            if (compact) {
                var image = (Image)button.Content;
                image.MaxHeight = 76; image.MaxWidth = 136;
            }
            button.HorizontalAlignment = HorizontalAlignment.Left;
            host.Children.Add(button);
        }

        private void OpenChatPicture(BitmapSource bitmap)
        {
            var photo = new Image { Source = bitmap, Stretch = Stretch.Uniform, Margin = new Thickness(12) };
            var viewer = new Window { Title = "聊天图片", Owner = IsMiniChatVisible ? miniWindow : this, Background = Paper.Cream,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Width = Math.Min(SystemParameters.WorkArea.Width, Math.Max(270, bitmap.PixelWidth + 38)),
                Height = Math.Min(SystemParameters.WorkArea.Height, Math.Max(210, bitmap.PixelHeight + 65)), Content = photo };
            viewer.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) viewer.Close(); };
            viewer.ShowDialog();
        }
    }
}
