using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class PocketNavigationTests
    {
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); }

        private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var c in Controls<T>(VisualTreeHelper.GetChild(root, i))) yield return c;
        }

        private static void Click(Window window, string label)
        {
            var button = Controls<Button>(window).Single(b => AutomationProperties.GetName(b) == label);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            window.UpdateLayout();
        }

        private static void Preview(Window window, string name)
        {
            string folder = Environment.GetEnvironmentVariable("ZHIHUDESKPET_POCKET_PREVIEW");
            if (String.IsNullOrEmpty(folder)) return;
            var body = (FrameworkElement)window.Content;
            // The content is offset by its outer margin. Capture the whole client area including the shadow.
            var png = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2),
                (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            png.Render(body);
            var file = new PngBitmapEncoder();
            file.Frames.Add(BitmapFrame.Create(png));
            Directory.CreateDirectory(folder);
            using (var stream = File.Create(Path.Combine(folder, name + ".png"))) file.Save(stream);
        }

        [STAThread]
        public static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-routes-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            PetWindow pet = null;
            try
            {
                var store = new AgendaStore(data);
                var now = DateTimeOffset.Now;
                store.Add("读完第二章", now.AddHours(4), now);
                store.Add("整理读书笔记", null, now);
                panel = new DeskPanel(new CompanionService("测试人设", data)) { Opacity = 0, ShowActivated = false };
                pet = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false, IsHitTestVisible = false };
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(DeskPanel).GetMethod("CreatePocketWindow", flags).Invoke(panel, null);
                typeof(DeskPanel).GetMethod("InitializeMiniWindow", flags).Invoke(panel, null);
                foreach (var w in app.Windows.Cast<Window>()) { w.Opacity = 0; w.ShowActivated = false; }
                pet.Show();
                Layout(pet);
                pet.OpenPage("agenda");
                Window pocket = app.Windows.Cast<Window>().Single(w => w.Title == "知乎娘 · 待办便笺");
                Layout(pocket);
                Check(!panel.IsVisible && panel.IsPocketVisible && pocket.Width == 260, "Pet opens only the small agenda");
                Preview(pocket, "agenda");
                double before = pocket.Left;
                pet.Left -= 35;
                Layout(pocket);
                Check(Math.Abs(pocket.Left - before) > 1, "Visible note follows the pet");
                var editor = Controls<TextBox>(pocket).Single();
                editor.Text = "未提交的便笺";
                pet.OpenPage("focus");
                Layout(pocket);
                Check(pocket.Title.Contains("专注") && pocket.Width == 230 && !panel.IsMiniChatVisible, "One pocket changes function");
                Preview(pocket, "focus");
                Click(pocket, "在桌边手记中打开专注");
                Layout(panel);
                Check(!pocket.IsVisible && panel.IsVisible && Controls<TextBlock>(panel).Any(t => t.Text == "专注计时"),
                    "Expand opens the correct notebook bookmark");
                pet.OpenPage("agenda");
                Layout(pocket);
                Check(!panel.IsVisible && Controls<TextBox>(pocket).Single().Text == "未提交的便笺", "Draft survives returning from focus");
                pet.OpenPage("chat");
                Check(!pocket.IsVisible && panel.IsMiniChatVisible, "Chat and agenda do not overlap");
                pet.OpenPage("agenda");
                Layout(pocket);
                Check(!panel.IsMiniChatVisible && pocket.IsVisible, "Agenda closes chat");
                Click(pocket, "收起（Esc）");
                Check(!panel.IsPocketVisible, "Close collapses the note");
                pet.OpenPage("focus");
                pet.Hide();
                Check(!panel.IsPocketVisible, "Hiding pet removes its note");
                pet.Recall();
                pet.OpenPage("journal");
                Layout(panel);
                Check(panel.IsVisible && !panel.IsPocketVisible && Controls<TextBlock>(panel).Any(t => t.Text == "专注计时"),
                    "The last full page survives intervening agenda, focus and mini-chat windows.");
                pet.OpenPage("game"); Layout(panel); panel.Hide();
                pet.OpenPage("journal"); Layout(panel);
                Check(Controls<Button>(panel).Any(b => AutomationProperties.GetName(b) == "三子棋" &&
                    AutomationProperties.GetItemStatus(b) == "当前页"), "A hidden journal reopens at the same bookmark.");
                Check(DesktopPreferences.Load(data).LastJournalPage == "game", "The last full page also survives a restart.");
                Console.WriteLine("Pocket navigation tests passed: pet routes, size, follow, exclusive tools, expand, hide and unsent task.");
            }
            finally
            {
                if (pet != null) pet.Cleanup();
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
