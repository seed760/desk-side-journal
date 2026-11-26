using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class MemoryAtlasTests
    {
        private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent is T) yield return (T)parent;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                foreach (var item in Find<T>(VisualTreeHelper.GetChild(parent,i))) yield return item;
        }
        private static void Check(bool value, string failure) { if (!value) throw new Exception(failure); }
        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            window.UpdateLayout();
        }
        private static void Click(Window window, Button button)
        { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(window); }
        private static void Click(Window window, string name)
        {
            Click(window,Find<Button>(window).Single(x => x.IsVisible &&
                (AutomationProperties.GetName(x) == name || Equals(x.Content,name))));
        }
        private static Button[] Stars(Window window)
        { return Find<Button>(window).Where(x => AutomationProperties.GetName(x).StartsWith("星点 · ")).ToArray(); }
        private static void VerifySpacing(Window window)
        {
            var stars = Stars(window);
            var chart = (Canvas)VisualTreeHelper.GetParent(stars[0]);
            var hitBoxes = stars.Select(b => new Rect(b.TranslatePoint(new Point(),chart),b.RenderSize)).ToArray();
            foreach (var hit in hitBoxes)
                Check(hit.Left >= -1 && hit.Right <= chart.ActualWidth+1 && hit.Top >= 0 &&
                    hit.Bottom <= chart.ActualHeight+1 && hit.Width >= 24 && hit.Height >= 24,"Sky must keep every target inside its canvas.");
            for (int i = 0; i < hitBoxes.Length; i++)
                Check(!hitBoxes.Skip(i+1).Any(r => r.IntersectsWith(hitBoxes[i])),"Star hit targets overlap.");
            Check(Find<ScrollViewer>(window).All(scroll => scroll.ScrollableWidth == 0), "Horizontal overflow in atlas.");
        }
        private static void Remember(CompanionService service, string words)
        { service.SendAsync("记住：" + words,CancellationToken.None).GetAwaiter().GetResult(); }

        [STAThread]
        public static int Main()
        {
            string temp = Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-atlas-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            DeskPanel panel = null;
            try
            {
                var client = new ZhihuOfficialClient((uri,key,ct) => Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}"));
                var account = new ZhihuAccountService(temp,client);
                account.ConnectAsync("atlas-test-only",CancellationToken.None).GetAwaiter().GetResult();
                var service = new CompanionService("# 初始人设\n\n我喜欢抬头看星星。",temp,account);
                string persona = service.ActivePersona.Id;
                panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                panel.Show(); panel.Navigate("settings"); Layout(panel); Click(panel,"记忆");
                Check(Stars(panel).Length == 1 && Find<TextBlock>(panel).Any(t => t.Text.Contains("变成星点")), "Empty sky must contain only real identity.");
                Click(panel,"查看或编辑人设");
                Check(Find<TextBox>(panel).Any(x => x.Text.Contains("我喜欢抬头看星星")), "Identity opens the real persona editor.");
                Click(panel,"记忆");
                Remember(service,"我喜欢天文学");
                Remember(service,"我们约好春天一起去看海");
                Remember(service,"我们今天完成了写作比赛");
                var source = new ZhihuPost { Title = "怎样拍摄流星雨？", Url = "https://www.zhihu.com/question/123/answer/456" };
                Check(service.RecordPostMemory(persona,MemoryKind.Reading,source,"我读到一段拍流星雨的经验。"),"Seed reading on connected account.");
                Check(service.RecordPostMemory(persona,MemoryKind.Letter,source,"今晚一起看看天琴座流星雨吧。" + new String('星',85)),"Seed a long letter.");
                Click(panel,"刷新星图");
                Check(Stars(panel).Length == 5 && Find<Button>(panel).Any(b => b.IsVisible && AutomationProperties.GetName(b) == "下一页星点"),"Overview pages real nodes.");
                VerifySpacing(panel);
                Click(panel,Stars(panel).Single(x => AutomationProperties.GetName(x).Contains("阅读手记")));
                string snapshot = Environment.GetEnvironmentVariable("ZHIHUDESKPET_ATLAS_PREVIEW");
                if (!String.IsNullOrEmpty(snapshot))
                {
                    var bmp = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth), (int)Math.Ceiling(panel.ActualHeight),96,96,PixelFormats.Pbgra32);
                    bmp.Render((Visual)panel.Content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
                    using (var output = File.Create(snapshot)) png.Save(output);
                }
                panel.Width = panel.MinWidth; Layout(panel); VerifySpacing(panel);
                Click(panel,Stars(panel).Single(x => AutomationProperties.GetName(x).Contains("知乎娘来信")));
                Check(Find<Button>(panel).Any(x => AutomationProperties.GetName(x) == "打开原帖 ↗"),"Delivered letter carries its real post link.");
                Click(panel,"下一页星点"); Check(Stars(panel).Length == 2,"Page two contains remaining memory and identity.");
                var filter = Find<ComboBox>(panel).Single(x => AutomationProperties.GetName(x) == "筛选记忆分类");
                filter.SelectedIndex = filter.Items.IndexOf("兴趣"); Layout(panel);
                var interest = Stars(panel).Single(b => AutomationProperties.GetName(b).Contains("天文学")); Click(panel,interest);
                var id = (string)interest.Tag;
                Check(Find<TextBlock>(panel).Any(t => t.Text.Contains("已固定")), "Stored pin is visible.");
                Click(panel,"取消固定");
                Check(!service.GetMemoryNodes(persona).Single(n => n.Id == id).Pinned,"Unpin writes to storage.");
                Click(panel,"固定"); Check(service.GetMemoryNodes(persona).Single(n => n.Id == id).Pinned,"Pin writes to storage.");
                Click(panel,"更正"); var input = Find<TextBox>(panel).Single(t => AutomationProperties.GetName(t) == "更正记忆内容");
                input.Text = "我喜欢观测月面"; Click(panel,"保存更正");
                Check(service.GetMemoryNodes(persona).Single(n => n.Id == id).Text == "我喜欢观测月面","Correction persists.");
                Click(panel,"遗忘"); Click(panel,"保留");
                Check(service.GetMemoryNodes(persona).Any(n => n.Id == id),"Cancelling preserves memory.");
                Click(panel,"遗忘"); Click(panel,"确认遗忘");
                Check(!service.GetMemoryNodes(persona).Any(n => n.Id == id) && Stars(panel).Length == 1,"Forgetting updates the open filtered sky.");
                filter.SelectedIndex = 0; Layout(panel);
                account.Disconnect(); Layout(panel);
                Check(!Stars(panel).Any(x => AutomationProperties.GetName(x).Contains("流星雨")),"Disconnect removes account-scoped stars from the open atlas.");
                // Reopen an existing learned note. The learning service has separate end-to-end extraction tests.
                var json = new System.Web.Script.Serialization.JavaScriptSerializer();
                string file = Path.Combine(temp,"companion.json");
                var stored = json.Deserialize<CompanionState>(File.ReadAllText(file));
                var learned = new MemoryNode { Id = "ui-focus-fixture", Kind = MemoryKind.Interest, LearningKind = "focus",
                    Topic = "观星计划", Text = "主人安排了一次和朋友去看星星的周末旅行。", Source = "聊天中学到",
                    LearnedWith = "测试模型", UpdatedUtc = DateTime.UtcNow, Evidence = new[]{"这周末和阿宁去山上","我们想一起拍星轨"} };
                stored.Character(persona).Memories.Add(learned);
                File.WriteAllText(file,json.Serialize(stored));
                Click(panel,"刷新星图"); Click(panel,Stars(panel).Single(b => AutomationProperties.GetName(b).Contains("近期关注 · 观星计划")));
                Check(Find<TextBlock>(panel).Any(t => t.Text == learned.Text) && Find<TextBlock>(panel).Any(t => t.Text.Contains("测试模型")),
                    "An inferred topic shows its synthesized summary and attribution.");
                var evidence = Find<Expander>(panel).Single(x => AutomationProperties.GetName(x) == "查看聊天原句");
                evidence.IsExpanded = true; Layout(panel);
                Check(learned.Evidence.All(quote => Find<TextBlock>(evidence).Any(t => t.IsVisible && t.Text.Contains(quote))),
                    "The selected learned star exposes separate original quotes from both turns.");
                const string preference = "以后回复我时先说结论";
                Remember(service,preference);
                Click(panel,"刷新星图");
                filter.SelectedIndex = filter.Items.IndexOf("相处回忆"); Layout(panel);
                Click(panel,Stars(panel).Single(b => AutomationProperties.GetName(b).Contains("相处偏好")));
                var originalWords = Find<Expander>(panel).Single(x => AutomationProperties.GetName(x) == "查看聊天原句");
                originalWords.IsExpanded = true; Layout(panel);
                Check(Find<TextBlock>(originalWords).Any(t => t.IsVisible && t.Text.Contains(preference)),
                    "The interaction preference is named in the shared-memory filter and shows the owner's words.");
                stored = json.Deserialize<CompanionState>(File.ReadAllText(file));
                var oldPreference = stored.Character(persona).Memories.Single(n => n.Text == preference);
                oldPreference.Kind = MemoryKind.Interest;
                oldPreference.Source = "主人在聊天中要求记住"; oldPreference.LearningKind = null; oldPreference.Evidence = null;
                File.WriteAllText(file,json.Serialize(stored));
                Click(panel,"刷新星图");
                Check(Stars(panel).Any(b => AutomationProperties.GetName(b).Contains("相处偏好")),
                    "A preference saved under interests in an older version is also visible under shared memories.");
                Click(panel,"查看聊天"); Check(Find<TextBlock>(panel).Any(t => t.Text == "桌边聊天"),"Recent conversation remains accessible.");
                Console.WriteLine("Memory atlas tests passed (real settings navigation, empty and paged sky, narrow layout, filter, pin, edit, forget).");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally
            {
                if (panel != null) panel.ShutdownPanel(); app.Shutdown();
                if (Directory.Exists(temp)) Directory.Delete(temp,true);
            }
        }
    }
}
