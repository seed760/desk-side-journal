using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class JournalTests
    {
        private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Controls<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Layout(FrameworkElement root, int width, int height)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        }

        private static void ExportPreview(FrameworkElement root, string target)
        {
            if (String.IsNullOrWhiteSpace(target)) return;
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * 1.5),
                (int)Math.Ceiling(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            image.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(target)) encoder.Save(file);
        }

        private static void ExercisePageTurns(DeskPanel panel, FrameworkElement root, string preview)
        {
            panel.Navigate("chat"); panel.ShowActivated = false; panel.ShowInTaskbar = false;
            panel.WindowStartupLocation = WindowStartupLocation.Manual; panel.Left = -20000; panel.Top = -20000;
            panel.Width = 746; panel.Height = 556; panel.Show(); panel.UpdateLayout();
            if (!String.IsNullOrEmpty(preview)) ExportPreview(root,Path.Combine(Path.GetDirectoryName(preview),"before.png"));
            var turn = Controls<NotebookTurn>(root).Single();
            var drift = (TranslateTransform)((DrawingBrush)((Grid)root).Background).Transform;
            panel.Navigate("agenda"); panel.UpdateLayout();
            if (SystemParameters.ClientAreaAnimation)
            {
                Check(drift.HasAnimatedProperties && turn.Running && !turn.Backward, "Visible journal animates grid and forward page.");
                Check(!turn.IsHitTestVisible, "Other bookmarks remain clickable throughout the turn.");
                var amount = (DependencyProperty)typeof(NotebookTurn).GetField("AmountProperty",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
                var model = (Model3DGroup)((ModelVisual3D)Controls<Viewport3D>(turn).Single().Children[0]).Content;
                var mesh = (MeshGeometry3D)model.Children.OfType<GeometryModel3D>().Single().Geometry;
                // Sample the production curl at specific positions, independent of machine animation speed.
                turn.BeginAnimation(amount, null); turn.SetValue(amount, .52d);
                Check(mesh.Positions.Max(p=>p.Z)>16 && mesh.Normals.Any(n=>n.Z<-.75) && mesh.Normals.Any(n=>n.Z>.75),
                    "Page has a curved spine and both facing surfaces in mid-turn.");
                if (!String.IsNullOrEmpty(preview)) ExportTurn(root,turn,amount,Path.Combine(Path.GetDirectoryName(preview),"forward"),false);
                panel.Navigate("settings"); panel.UpdateLayout();
                Check(turn.Running && !turn.Backward && Controls<Button>(root).Single(b => AutomationProperties.GetName(b)=="聊天").Opacity == 1,
                    "Rapid forward navigation releases the previous moving tab.");
                panel.Navigate("agenda"); panel.UpdateLayout();
                Check(turn.Running && turn.Backward && Controls<Button>(root).Single(b => AutomationProperties.GetName(b)=="待办").Opacity == 0,
                    "Returning through exposed tabs pulls the incoming leaf and its own bookmark forward.");
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(800) };
                timer.Tick += delegate { timer.Stop(); frame.Continue=false; }; timer.Start(); Dispatcher.PushFrame(frame);
                Check(!turn.Running && Controls<Button>(root).Single(b => AutomationProperties.GetName(b)=="待办").Opacity == 1,
                    "The turn finishes, releases its textures, and leaves the destination bookmark attached.");
                if (!String.IsNullOrEmpty(preview)) {
                    ExportPreview(root,Path.Combine(Path.GetDirectoryName(preview),"after.png"));
                    panel.Navigate("chat"); panel.UpdateLayout();
                    ExportTurn(root,turn,amount,Path.Combine(Path.GetDirectoryName(preview),"back"),true);
                }
                panel.Navigate("focus"); panel.WindowState=WindowState.Minimized; panel.UpdateLayout();
                Check(!turn.Running && !drift.HasAnimatedProperties, "Minimizing freezes the notebook.");
                panel.WindowState=WindowState.Normal; panel.UpdateLayout();
            }
            else Check(!drift.HasAnimatedProperties && !turn.Running, "Reduced motion navigates immediately.");
            panel.Hide(); panel.Navigate("settings");
            Check(!turn.Running && !drift.HasAnimatedProperties, "Hidden windows allocate no animation tasks.");
        }

        private static void ExportTurn(FrameworkElement root, NotebookTurn turn, DependencyProperty amount, string folder, bool reverse)
        {
            Directory.CreateDirectory(folder);
            turn.BeginAnimation(amount,null);
            for (int i=0;i<=18;i++) {
                double phase=(1-Math.Cos(Math.PI*i/18))*.5d;
                turn.SetValue(amount,reverse ? 1-phase : phase);
                ExportPreview(root,Path.Combine(folder,i.ToString("00")+".png"));
            }
        }

        [STAThread]
        public static void Main()
        {
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-Journal-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            try
            {
                var store = new AgendaStore(data);
                DateTimeOffset now = DateTimeOffset.Now;
                var rows = store.AddRange(new[] {
                    new AgendaDraft { Title = "读完第二章", Category = "学习", Project = "读书会", Due = now.Date.AddDays(1).AddHours(18),
                        Location = "图书馆" },
                    new AgendaDraft { Title = "整理读书笔记", Category = "学习", Project = "读书会" },
                    new AgendaDraft { Title = "把书放进背包", Category = "生活" }
                }, now);
                var completed = rows.Single(t => t.Title == "把书放进背包");
                store.SetDone(completed.Id, true);
                panel = new DeskPanel(new CompanionService("示例人设", data));
                var root = (FrameworkElement)panel.Content;
                string[] labels = { "聊天", "待办", "专注", "三子棋", "设置" };
                string[] headings = { "桌边聊天", "待办手帐", "专注计时", "三子棋", "设置" };
                foreach (int width in new[] { 450, 728 })
                {
                    int height = width < 500 ? 343 : 516;
                    Layout(root, width, height);
                    for (int i = 0; i < labels.Length; i++)
                    {
                        var tab = Controls<Button>(root).Single(c => AutomationProperties.GetName(c) == labels[i]);
                        tab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout(root, width, height);
                        var position = tab.TranslatePoint(new Point(), root);
                        Check(position.X > width * .7 && position.Y + tab.ActualHeight <= height, "Bookmark visible at " + width);
                        Check(AutomationProperties.GetItemStatus(tab) == "当前页" && tab.Focusable, "Keyboard accessible current page");
                        Check(Controls<TextBlock>(root).Any(t => t.IsVisible == root.IsVisible && t.Text == headings[i] &&
                            t.FontSize >= 20), "Correct page for " + labels[i]);
                        if (i != 1) continue;
                        var add = Controls<Button>(root).Single(c => Equals(c.Content, "整理成待办"));
                        var input = Controls<TextBox>(root).Single(c => AutomationProperties.GetName(c) == "待办原文");
                        var row = Controls<CheckBox>(root).Single(c => AutomationProperties.GetName(c).Contains("读完第二章"));
                        Check(row.TranslatePoint(new Point(), root).Y < input.TranslatePoint(new Point(), root).Y,
                            "Task list is above its composer");
                        Check(input.ActualWidth > 100 && add.ActualHeight >= 28, "Task entry remains usable");
                        if (width > 500) ExportPreview(root, Environment.GetEnvironmentVariable("ZHIHUDESKPET_JOURNAL_PREVIEW"));
                    }
                }
                ExercisePageTurns(panel, root, Environment.GetEnvironmentVariable("ZHIHUDESKPET_JOURNAL_PREVIEW"));
                Console.WriteLine("Journal tests passed: paper surfaces, five exposed tabs, compact and full layouts, grid, forward and reverse curls, interruption and hidden windows.");
            }
            finally
            {
                if (panel != null) panel.ShutdownPanel();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
