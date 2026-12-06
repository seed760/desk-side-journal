using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class DesktopBalloonTests
    {
        private static void Check(bool pass, string reason)
        { if (!pass) throw new InvalidOperationException(reason); }
        private static void CheckStock(Border border)
        {
            var brush = (SolidColorBrush)border.Background;
            Check(border.Opacity == 1 && brush.Color.A >= 153 && brush.Color.A <= 178,
                "Only the desktop bubble fill is translucent.");
        }
        private static void Export(FrameworkElement scene, string name)
        {
            var directory = Environment.GetEnvironmentVariable("ZHIHUDESKPET_PAGE_PREVIEWS");
            if (String.IsNullOrEmpty(directory)) return;
            scene.UpdateLayout();
            var image = new RenderTargetBitmap((int)scene.ActualWidth * 2,(int)scene.ActualHeight * 2,192,192,PixelFormats.Pbgra32);
            image.Render(scene);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(directory,name + ".png"))) encoder.Save(file);
        }
        [STAThread]
        public static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var dir = Path.Combine(Path.GetTempPath(), "DeskPet-bubbles-" + Guid.NewGuid().ToString("N"));
            var panel = new DeskPanel(new CompanionService("测试角色",dir));
            var pet = new PetWindow(panel,dir);
            try
            {
                GlyphTypeface font;
                var style = new Typeface(DesktopBalloon.Face,FontStyles.Normal,FontWeights.Light,FontStretches.Normal);
                Check(style.TryGetGlyphTypeface(out font) && font.FontUri.Scheme == "pack" &&
                    font.FontUri.AbsolutePath.EndsWith("/fonts/naikai-light.ttf") &&
                    "桌面聊天看山".All(c => font.CharacterToGlyphMap.ContainsKey(c)),
                    "Desktop chat must load the supplied light face from inside the portable application.");
                Check(Paper.BodyFace != DesktopBalloon.Face, "Journal typography remains separate.");
                pet.Opacity = 0; pet.ShowActivated = false; pet.IsHitTestVisible = false;
                pet.Topmost = false; pet.Show(); pet.UpdateLayout();
                var scene = (Grid)((Viewbox)pet.Content).Child;
                var reply = scene.Children.OfType<Border>().Single(b => b.Child is TextBlock);
                var words = (TextBlock)reply.Child;
                var receive = typeof(PetWindow).GetMethod("OnReplyBubble",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                receive.Invoke(pet, new object[] { "https://example.org/a" });
                Check(AutomationProperties.GetName(reply) == "阅读完整回复" && words.Text.EndsWith("↗"),
                    "A short link can open its message in the journal.");
                receive.Invoke(pet, new object[] { "收到啦。" });
                Check(AutomationProperties.GetName(reply) == "收起气泡", "A short plain reply can still be dismissed.");
                words.Text = "刚看到月亮了。\n看山也抬头看了一会儿。";
                CheckStock(reply);
                Check(words.FontWeight == FontWeights.Light && words.FontFamily == DesktopBalloon.Face && words.Opacity == 1,
                    "Desktop speech uses Naikai Light with opaque ink.");
                Export(scene,"desktop-speech");
                var knowledge = scene.Children.OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "KanshanKnowledge");
                pet.DisplayKnowledge(new ZhihuKnowledgeCard { Title = "月亮为什么会变形？", Text = "看见的亮面随月球的位置变化。",
                    Url = "https://www.zhihu.com/question/12345/answer/67890", SourceLabel = "知乎", Author = "测试" });
                CheckStock(knowledge);
                Check(knowledge.Visibility == Visibility.Visible && !Equals(reply.Background,knowledge.Background),
                    "Kanshan uses its own translucent stock.");
                Export(scene,"desktop-knowledge");
            }
            finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
            Console.WriteLine("Desktop balloons passed: bundled Naikai Light, independent journal typography and translucent fill on both cards.");
        }
    }
}
