using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ChatPictureTests
    {
        private static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }

        private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent is T) yield return (T)parent;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(parent, i))) yield return child;
        }

        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            window.UpdateLayout();
        }

        private static void Save(BitmapSource bitmap, string path)
        {
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var target = File.Create(path)) png.Save(target);
        }

        private static void DrawSky(string path)
        {
            var scene = new DrawingVisual();
            using (var dc = scene.RenderOpen())
            {
                var navy = Paper.ColorOf("#243F68");
                dc.DrawRectangle(navy, null, new Rect(0,0,440,224));
                for (int i = 0; i < 55; i++)
                {
                    double r = (i % 4 == 0) ? 1.4 : .8;
                    dc.DrawEllipse(Paper.ColorOf("#BBD4EE"), null, new Point((i*113+40)%440,(i*i*7+13)%218), r,r);
                }
                var gold = Paper.ColorOf("#F9D8A4");
                dc.DrawEllipse(gold,null,new Point(84,68),27,27);
                dc.DrawEllipse(navy,null,new Point(96,57),26,26);
                var stars = new[] {new Point(150,124),new Point(215,90),new Point(245,52),new Point(302,78),new Point(288,139),new Point(335,160)};
                for (int i = 1; i < stars.Length; i++) dc.DrawLine(new Pen(Paper.ColorOf("#8FAECE"),1.2),stars[i-1],stars[i]);
                for (int i = 0; i < stars.Length; i++)
                {
                    var p = stars[i]; dc.PushTransform(new TranslateTransform(p.X,p.Y));
                    dc.DrawGeometry(i % 3 == 0 ? gold : Brushes.White, null,
                        Geometry.Parse("M 0,-7 L 1.7,-1.7 6,0 1.7,1.7 0,7 -1.7,1.7 -6,0 -1.7,-1.7 Z")); dc.Pop();
                }
                dc.DrawGeometry(Paper.ColorOf("#526E8D"),null,Geometry.Parse("M0,205 Q67,158 114,192 Q201,143 258,186 Q313,156 369,177 L440,152 440,224 0,224 Z"));
                dc.DrawGeometry(Paper.ColorOf("#37536D"),null,Geometry.Parse("M0,211 Q99,167 168,212 Q225,177 298,198 Q352,170 440,184 L440,224 0,224 Z"));
            }
            var image = new RenderTargetBitmap(440,224,96,96,PixelFormats.Pbgra32);
            image.Render(scene); Save(image,path);
        }

        private static void CheckPortraits(Window window,bool custom)
        {
            var frames = Find<Border>(window).Where(b => AutomationProperties.GetName(b) == "我的头像").ToArray();
            Check(frames.Length>=2,"Check both the header avatar and the user's message avatar");
            foreach (var frame in frames) {
                frame.BringIntoView(); Layout(window);
                var capture=new RenderTargetBitmap(32,32,96,96,PixelFormats.Pbgra32);
                var crop=new DrawingVisual();
                using(var dc=crop.RenderOpen()) dc.DrawRectangle(new VisualBrush(frame){Stretch=Stretch.Fill},null,new Rect(0,0,32,32));
                capture.Render(crop);
                var pixels = new byte[32*32*4];
                capture.CopyPixels(pixels,32*4,0);
                // The fixture sky is navy; the default boat has distinct cream sun and white sail pixels.
                int navy=0, sun=0, white=0;
                for(int y=4;y<28;y++) for(int x=4;x<28;x++) {
                    int i=(y*32+x)*4;
                    if (pixels[i+3]<240) continue;
                    int b=pixels[i],g=pixels[i+1],r=pixels[i+2];
                    if (r<90 && g<120 && b>r) navy++;
                    if (r>235 && g>198 && g<240 && b<204) sun++;
                    if (r>244 && g>244 && b>244) white++;
                }
                Check(custom ? navy>60 : sun>9 && white>4, "Visible artwork in avatar: custom="+custom+" navy="+navy+" sun="+sun+" white="+white+" parent="+frame.Parent.GetType().Name+" size="+frame.RenderSize);
            }
        }

        [STAThread]
        public static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-chat-art-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            DeskPanel panel = null;
            try
            {
                var service = new CompanionService("知乎娘",dir);
                string filename = Path.Combine(dir,"test.png"); DrawSky(filename);
                var statePath = Path.Combine(dir,"companion.json");
                var state = CompanionService.ReadState(statePath);
                var owner = state.Character(state.PersonaId);
                string id = Guid.NewGuid().ToString("N");
                var media = Path.Combine(dir,"chat-pictures"); Directory.CreateDirectory(media);
                File.Copy(filename,Path.Combine(media,id+".pic"));
                DateTime now = DateTime.UtcNow;
                owner.Turns.Add(new ChatEntry { Role = "user", Content = "［图片］ 我画的星图，星星是不是有点歪？", PictureId = id, LearningReviewed = true, SentAtUtc = now });
                owner.Turns.Add(new ChatEntry { Role = "assistant", Content = "有一点。右下角那颗像是正要溜走，我喜欢它。", SentAtUtc = now.AddSeconds(1) });
                owner.CompletedRounds = 1;
                const string letterText = "刚翻到昨晚那页。那颗小星星，还在呢。";
                owner.Letters = new List<ChatLetter> { new ChatLetter { Body = letterText, AfterRound = 1,
                    Receipt = "moment:" + Guid.NewGuid().ToString("N"), SentAtUtc = now.AddMinutes(25) } };
                File.WriteAllText(statePath,new JavaScriptSerializer().Serialize(state));
                panel = new DeskPanel(service) { ShowActivated = false, ShowInTaskbar = false, Width=806, Height=596 };
                panel.Show(); Layout(panel);
                var photo = Find<Button>(panel).Single(b => AutomationProperties.GetName(b) == "查看聊天图片");
                CheckPortraits(panel,false);
                var thumb = (Image)photo.Content;
                Check(thumb.ActualWidth > 130 && thumb.ActualHeight > 60 &&
                    Find<TextBox>(panel).Any(b => b.Text == "我画的星图，星星是不是有点歪？") &&
                    !Find<TextBox>(panel).Any(b => b.Text.Contains("［图片］")), "Saved picture appears inline, with separate caption");
                var reply = (Border)Find<TextBox>(panel).Single(b => b.Text.StartsWith("有一点")).Parent;
                var letter = (Border)Find<TextBox>(panel).Single(b => b.Text == letterText).Parent;
                Check(reply.Background == letter.Background && reply.CornerRadius.Equals(letter.CornerRadius),"Letter uses the same incoming bubble as a reply");
                bool opened = false;
                panel.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                    var viewer = app.Windows.OfType<Window>().Single(w => w.Title == "聊天图片");
                    opened = ((BitmapSource)((Image)viewer.Content).Source).PixelWidth == 440; viewer.Close();
                }));
                photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Check(opened,"Click opens the larger picture");
                var screenshot = Environment.GetEnvironmentVariable("ZHIHUDESKPET_CHAT_PREVIEW");
                if (!String.IsNullOrWhiteSpace(screenshot))
                {
                    var ui = (UIElement)panel.Content; var size = ui.RenderSize;
                    var capture = new RenderTargetBitmap((int)Math.Ceiling(size.Width),(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
                    capture.Render(ui); Save(capture,screenshot);
                }
                panel.SetUserPortrait(filename); Layout(panel);
                CheckPortraits(panel,true);
                panel.ShutdownPanel(); panel = new DeskPanel(new CompanionService("知乎娘",dir));
                panel.ShowActivated = false; panel.ShowInTaskbar = false; panel.Show(); Layout(panel);
                CheckPortraits(panel,true);
                Check(Find<Button>(panel).Any(b => AutomationProperties.GetName(b) == "查看聊天图片"), "Picture survives restart");
                panel.SetUserPortrait(null); Layout(panel);
                panel.Navigate("agenda"); panel.Navigate("chat"); Layout(panel);
                CheckPortraits(panel,false);
                File.Delete(Path.Combine(media,id+".pic")); panel.Navigate("agenda"); panel.Navigate("chat"); Layout(panel);
                Check(Find<TextBox>(panel).Any(b => b.Text.StartsWith("我画的星图")) &&
                    Find<Button>(panel).Any(b => Equals(b.Content,"补上原图")), "Missing media keeps its caption and can be replaced");
                string pid = service.ActivePersona.Id;
                var record = service.History.First();
                // v0.11.0 wrote only the picture marker and optional caption.
                state = CompanionService.ReadState(statePath); state.Character(pid).Turns[0].PictureId = null;
                File.WriteAllText(statePath,new JavaScriptSerializer().Serialize(state));
                var legacy = service.History.First(); var image = ChatImageAttachment.Load(filename);
                try { service.RelinkChatPicture(pid,record,image); throw new Exception("Stale selection updated a changed record"); }
                catch (InvalidOperationException) { }
                service.RelinkChatPicture(pid,legacy,image);
                Check(service.Transcript.Count == 3 && service.History.First().PictureId != null, "Relinking repairs an old picture in place and creates no conversation turn");
                Console.WriteLine("Chat pictures passed: inline content, caption, viewer, restart, avatars and missing files."); return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + ": " + e.Message + " " + e.StackTrace); return 1; }
            finally { if (panel != null) panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
