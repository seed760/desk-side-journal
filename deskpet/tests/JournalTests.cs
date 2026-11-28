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
            var leaves = Controls<NotebookPage>(root).ToArray();
            var binding = Controls<NotebookStitches>(root).Single();
            var chat = leaves.Single(p => AutomationProperties.GetName(p.Tab) == "聊天");
            var agenda = leaves.Single(p => AutomationProperties.GetName(p.Tab) == "待办");
            var markColors = leaves.Select(p => SampleTint((NotebookTab)p.Tab.Content)).ToArray();
            Check(markColors.Distinct().Count() == 5, "Five material colors are visibly distinct.");
            Check(leaves.Length == 5 && leaves.All(p => p.Tab.Parent == p && p.Body.Parent == p),
                "Five independently stacked leaves each own their sticker.");
            foreach (var leaf in leaves) {
                var sticker = leaf.Tab.TranslatePoint(new Point(), leaf);
                double right = leaf.Body.TranslatePoint(new Point(leaf.Body.ActualWidth, 0),leaf).X;
                Check(Math.Abs(right - (sticker.X + leaf.Tab.ActualWidth / 2)) < 2 && leaf.Tab.ActualHeight <= 32,
                    "Half of each slender index is adhered to its sheet.");
                var hit = (DependencyObject)root.InputHitTest(leaf.Tab.TranslatePoint(new Point(leaf.Tab.ActualWidth*.75, 12),root));
                while (hit != null && !(hit is Button)) hit = VisualTreeHelper.GetParent(hit);
                Check(hit == leaf.Tab, "All five exposed labels are independently clickable.");
            }
            var drift = (TranslateTransform)((DrawingBrush)((Grid)root).Background).Transform;
            Check(NotebookArt.GridTravelTime.TotalSeconds >= 5 && NotebookArt.GridTravelTime.TotalSeconds <= 8,
                "The grid advances one tile in five to eight seconds.");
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
                turn.BeginAnimation(amount, null); turn.SetValue(amount, .32d);
                Check(mesh.Positions.Max(p=>p.Z)>16 && mesh.Normals.Any(n=>n.Z<-.75) && mesh.Normals.Any(n=>n.Z>.75),
                    "Page has a curved spine and both facing surfaces in mid-turn.");
                var ringOverlay = Controls<NotebookStitches>(turn).Single();
                bool coversRings = false;
                for (int i = 1; i < 18; i++) {
                    turn.SetValue(amount, i / 32d);
                    if (ringOverlay.Clip != null && !ringOverlay.Clip.FillContains(new Point(13, 27))) coversRings = true;
                }
                Check(coversRings && chat.Opacity == 0 && Panel.GetZIndex(turn) > Panel.GetZIndex(binding),
                    "Raised paper crosses over the binding and occludes the ring near the top hole.");
                turn.SetValue(amount, .82d);
                Check(Panel.GetZIndex(turn) < leaves.Min(p=>Panel.GetZIndex(p)) && chat.Opacity == 0,
                    "The same textured leaf completes the return leg beneath the stack.");
                if (!String.IsNullOrEmpty(preview)) ExportTurn(root,turn,amount,Path.Combine(Path.GetDirectoryName(preview),"forward"));
                panel.Navigate("focus"); panel.UpdateLayout();
                Check(turn.Running && !turn.Backward && chat.Opacity == 1, "Rapid navigation releases the previous moving sheet.");
                panel.Navigate("agenda"); panel.UpdateLayout();
                Check(turn.Running && turn.Backward && agenda.Opacity == 0 && Panel.GetZIndex(turn)<Panel.GetZIndex(binding),
                    "Backward turns begin with the incoming sheet and sticker at the bottom.");
                var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(920) };
                timer.Tick += delegate { timer.Stop(); frame.Continue=false; }; timer.Start(); Dispatcher.PushFrame(frame);
                Check(!turn.Running && agenda.Opacity == 1 && Panel.GetZIndex(agenda) == leaves.Max(p=>Panel.GetZIndex(p)) &&
                    Panel.GetZIndex(chat) == leaves.Min(p=>Panel.GetZIndex(p)), "Former top is now physically the bottom sheet.");
                Check(markColors.SequenceEqual(leaves.Select(p=>SampleTint((NotebookTab)p.Tab.Content))),
                    "Every tab keeps its paper color on active, exposed and buried sheets.");
                panel.Navigate("settings"); panel.UpdateLayout();
                Check(turn.Backward && leaves.Count(p=>p.Opacity == 0)==2, "A distant bookmark carries the intermediate sheet with it.");
                panel.Navigate("agenda"); panel.UpdateLayout(); turn.Stop();
                if (!String.IsNullOrEmpty(preview)) {
                    ExportPreview(root,Path.Combine(Path.GetDirectoryName(preview),"after.png"));
                    panel.Navigate("chat"); panel.UpdateLayout();
                    ExportTurn(root,turn,amount,Path.Combine(Path.GetDirectoryName(preview),"back"));
                }
                panel.Navigate("focus"); panel.WindowState=WindowState.Minimized; panel.UpdateLayout();
                Check(!turn.Running && !drift.HasAnimatedProperties, "Minimizing freezes the notebook.");
                panel.WindowState=WindowState.Normal; panel.UpdateLayout();
            }
            else Check(!drift.HasAnimatedProperties && !turn.Running, "Reduced motion navigates immediately.");
            panel.Hide(); panel.Navigate("settings");
            Check(!turn.Running && !drift.HasAnimatedProperties, "Hidden windows allocate no animation tasks.");
        }

        private static int SampleTint(FrameworkElement mark)
        {
            var stamp = new RenderTargetBitmap((int)mark.ActualWidth,(int)mark.ActualHeight,96,96,PixelFormats.Pbgra32);
            stamp.Render(mark);
            var pixel = new byte[4];
            stamp.CopyPixels(new Int32Rect((int)mark.ActualWidth-8,(int)mark.ActualHeight-7,1,1),pixel,4,0);
            return BitConverter.ToInt32(pixel,0);
        }

        private static void ExportTurn(FrameworkElement root, NotebookTurn turn, DependencyProperty amount, string folder)
        {
            Directory.CreateDirectory(folder);
            turn.BeginAnimation(amount,null);
            for (int i=0;i<=18;i++) {
                double phase=(1-Math.Cos(Math.PI*i/18))*.5d;
                turn.SetValue(amount,phase);
                root.UpdateLayout();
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
