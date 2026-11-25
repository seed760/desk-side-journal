using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ReadingDeskUiTests
    {
        private static class OfficialFixture
        {
            internal static int Searches;
            internal static Task<string> Get(Uri uri, string key, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (uri.AbsolutePath == "/api/v1/user/favlists" || uri.AbsolutePath == "/api/v1/user/collections")
                    return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                Check(uri.AbsolutePath == "/api/v1/content/zhihu_search", "Unexpected request: " + uri.AbsolutePath);
                Searches++;
                var titles = new[] {"第一次观星，该从哪里开始？","怎样拍摄星空？","为什么星星有不同的颜色？"};
                var details = new[] {"观星可以先从月亮旁边最亮的那颗星开始，慢慢熟悉夜空。","星空摄影可以先找一个视野开阔的地方。","不同的表面温度会让恒星呈现不同的颜色。"};
                var rows = titles.Select((title,i) => new { Title = title, ContentText = details[i], AuthorName = "观星手记",
                    Url = "https://www.zhihu.com/question/123/answer/" + (456+i) }).ToArray();
                return Task.FromResult(new JavaScriptSerializer().Serialize(new { Code = 0, Data = new { Items = rows } }));
            }
        }
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); ++i)
                foreach (T value in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return value;
        }
        private static void Check(bool value,string message) { if (!value) throw new InvalidOperationException(message); }
        private static void Pump(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
            window.UpdateLayout();
        }
        private static void Until(Window window,Func<bool> reached,string failure)
        {
            var timer = Stopwatch.StartNew();
            while (!reached() && timer.ElapsedMilliseconds < 5000) { Pump(window); Thread.Sleep(5); }
            Check(reached(),failure);
        }
        private static Button Button(Window w,string text)
        { return Find<Button>(w).Single(b => b.IsVisible && (Equals(b.Content,text) || AutomationProperties.GetName(b) == text)); }
        private static void Click(Window w,string text)
        {
            var b = Button(w,text); Check(b.IsEnabled,text + " disabled");
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(w);
        }
        private static void Toggle(DeskPanel panel)
        {
            var b = Find<CheckBox>(panel).Single(x => Equals(x.Content,"允许她自己看知乎"));
            // Run the genuine ToggleButton path (toggles IsChecked before raising Click).
            typeof(ToggleButton).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null); Pump(panel);
        }
        private static FieldInfo PetField(string name)
        { return typeof(PetWindow).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance); }
        private static void Due(PetWindow pet, bool read)
        {
            PetField("nextIdleCard").SetValue(pet,TimeSpan.Zero);
            PetField("nextShare").SetValue(pet,TimeSpan.Zero);
            PetField("nextLetter").SetValue(pet,TimeSpan.MaxValue);
            PetField("nextRead").SetValue(pet,read ? TimeSpan.Zero : TimeSpan.MaxValue);
            pet.OnReadingClock(); Pump(pet);
        }
        private static void Snapshot(Window panel)
        {
            string output = Environment.GetEnvironmentVariable("ZHIHUDESKPET_READING_PREVIEW");
            if (String.IsNullOrWhiteSpace(output)) return;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth),(int)Math.Ceiling(panel.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render((Visual)panel.Content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using (var file = File.Create(output)) png.Save(file);
        }

        [STAThread]
        internal static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var temp = Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-reading-ui-" + Guid.NewGuid().ToString("N"));
            PetWindow pet = null; DeskPanel panel = null;
            try
            {
                var account = new ZhihuAccountService(temp,new ZhihuOfficialClient(OfficialFixture.Get));
                account.ConnectAsync("reading-ui-fixture",CancellationToken.None).GetAwaiter().GetResult();
                var service = new CompanionService("你喜欢天文。",temp,account);
                var persona = service.ActivePersona.Id;
                panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                panel.Show(); Pump(panel);
                var input = Find<TextBox>(panel).Single(x => !x.IsReadOnly);
                input.Text = "记住：我喜欢天文学"; Click(panel,"发送");
                Until(panel,() => service.GetMemoryNodes(persona).Any(n => n.Kind == MemoryKind.Interest),"No-key chat did not store the explicit memory.");
                panel.Navigate("settings"); Pump(panel); Click(panel,"知乎"); Click(panel,"阅读手帐");
                Check(!Button(panel,"现在读一篇").IsEnabled && !Button(panel,"收一封来信").IsEnabled &&
                    !DesktopPreferences.Load(temp).AllowZhihuReading && OfficialFixture.Searches == 0,"Fresh installation starts paused.");
                Toggle(panel);
                Check(DesktopPreferences.Load(temp).AllowZhihuReading && Button(panel,"现在读一篇").IsEnabled,"Reading consent persisted.");
                Click(panel,"现在读一篇");
                Until(panel,() => Button(panel,"收一封来信").IsEnabled,"No letter became available after the first completed read.");
                Check(panel.Reader.Recent().Count == 1 && OfficialFixture.Searches == 1,"Read once through official search.");
                var post = panel.Reader.Recent().Single();
                var prepared = panel.Reader.PrepareShare(true);
                Check(prepared != null && !service.GetMemoryNodes(persona).Any(n => n.Kind == MemoryKind.Letter),"Preparing a letter does not deliver it.");
                Click(panel,"收一封来信");
                Check(Find<TextBlock>(panel).Any(t => t.IsVisible && t.Text == prepared.Text) &&
                    Find<Button>(panel).Any(b => AutomationProperties.GetName(b) == "打开知乎原帖：" + post.Title),
                    "Rendered letter must match prepared body and source.");
                Check(!Button(panel,"收一封来信").IsEnabled && !panel.Reader.MarkShown(prepared) &&
                    service.GetMemoryNodes(persona).Count(n => n.Kind == MemoryKind.Letter && n.Url == post.Url) == 1,"One delivered letter maps to one memory.");
                Snapshot(panel);

                pet = new PetWindow(panel,temp) { Opacity = 0,IsHitTestVisible = false,ShowActivated = false };
                pet.Show(); Pump(pet);
                ((Border)PetField("bubble").GetValue(pet)).Visibility = Visibility.Hidden;
                Due(pet,true); Check(panel.Reader.Recent().Count == 1,"Opening the panel suppresses scheduled browsing.");
                panel.Navigate("focus"); Pump(panel); Click(panel,"开始专注"); panel.Hide(); Pump(panel);
                Check(panel.FocusSessionRunning,"Focus session should actually run.");
                Due(pet,true); Check(panel.Reader.Recent().Count == 1,"An active focus session suppresses browsing after the panel closes.");
                panel.Show(); Pump(panel); Click(panel,"暂停"); panel.Hide(); Pump(panel);
                Due(pet,true); Until(pet,() => panel.Reader.Recent().Count == 2,"Quiet idle deadline did not read another post.");
                var memories = service.GetMemoryNodes(persona).Select(n => n.Id).ToArray();
                Due(pet,false);
                Check(Find<TextBlock>(pet).Any(t => t.IsVisible && t.Text == "看山小知识") && panel.Reader.Recent().Any(e => e.FactShown) &&
                    service.GetMemoryNodes(persona).Select(n => n.Id).SequenceEqual(memories),"A visible fact must mark exposure without adding a memory.");
                var waiting = panel.Reader.PrepareShare(true); Check(waiting != null,"Unread letter can still follow a fact.");
                panel.Show(); panel.OpenSettingsPart("reading"); Pump(panel); Toggle(panel); panel.Hide(); Pump(panel);
                Check(!DesktopPreferences.Load(temp).AllowZhihuReading && !pet.PresentShare(waiting) &&
                    !Find<TextBlock>(pet).Any(t => t.IsVisible && t.Text == "看山小知识"),"Disabling hides the open card and invalidates previously prepared shares.");
                Due(pet,true); Check(panel.Reader.Recent().Count == 2 && service.GetMemoryNodes(persona).Count(n => n.Kind == MemoryKind.Letter) == 1,
                    "Disabled scheduler must neither browse nor deliver.");
                Console.WriteLine("Reading desk UI tests passed (keyless chat, opt-in/out, manual reading and letters, real idle clock, focus, knowledge-only sharing)."); return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally
            {
                if (pet != null) { pet.Hide(); pet.Cleanup(); }
                if (panel != null) panel.ShutdownPanel(); app.Shutdown();
                if (Directory.Exists(temp)) Directory.Delete(temp,true);
            }
        }
    }
}
