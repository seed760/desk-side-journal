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

namespace ZhihuPet
{
    internal static class StationeryTests
    {
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        private static void Layout(FrameworkElement root, double w, double h)
        { root.Measure(new Size(w,h)); root.Arrange(new Rect(0,0,w,h)); root.UpdateLayout(); }
        private static void Check(bool ok, string error)
        { if (!ok) throw new InvalidOperationException(error); }
        [STAThread]
        public static int Main()
        {
            try { Run(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        private static void Run()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var dir = Path.Combine(Path.GetTempPath(), "DeskPet-stationery-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "desktop.json"), "{\"JournalFont\":\"wangxing\",\"JournalButtons\":\"classic\"}");
            var service = new CompanionService("装帧测试", dir);
            var panel = new DeskPanel(service);
            try
            {
                var root = (FrameworkElement)panel.Content;
                panel.Navigate("settings"); Layout(root, 746, 526);
                var buttons = Find<Button>(root).ToList();
                Check(!buttons.Any(b => Equals(b.Content, "外观")), "Removed appearance tab stays hidden with legacy preferences.");
                var action = buttons.First(b => Equals(b.Content, "试聊一句"));
                Check(action.Template == Stationery.ActionButton && (SystemParameters.HighContrast ||
                      action.Template.FindName("Face", action) is TicketLabel), "Regular actions use the ticket design.");
                Check(action.FontFamily == Paper.Face && Find<TextBlock>(root).Any(t => t.Text == "设置" && t.FontFamily == Paper.TitleFace),
                    "Journal fonts keep the mixed classroom typography.");
                var content = new Border { Height = 50000 }; // a transcript much longer than its viewport
                var scroll = Paper.Scroll(content);
                Layout(scroll, 340, 260);
                var bar = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
                Check(bar.IsEnabled && bar.Visibility == Visibility.Visible && scroll.ScrollableHeight > 0, "Narrow journal has a scrollbar.");
                var track = (Track)bar.Template.FindName("PART_Track",bar);
                Check(track.Thumb.ActualHeight >= 24 && track.ActualWidth >= 12, "Thin ribbon has a full-width drag target.");
                Check(track.DecreaseRepeatButton.ActualHeight + track.IncreaseRepeatButton.ActualHeight +
                    track.Thumb.ActualHeight <= track.ActualHeight + 1, "Entire thumb is allocated a visible slot on a long transcript.");
                var drawing = new RenderTargetBitmap(340,260,96,96,PixelFormats.Pbgra32);
                drawing.Render(scroll);
                var sample = new byte[4];
                var top = track.Thumb.TranslatePoint(new Point(track.ActualWidth / 2,0),scroll);
                var bottomEdge = new Int32Rect((int)top.X, (int)(top.Y + track.Thumb.ActualHeight - 5), 1,1);
                drawing.CopyPixels(bottomEdge,sample,4,0);
                Check(sample[3] > 230 && sample[2] < 170, "Bottom half of the blue ribbon is visible on the actual page.");
                scroll.ScrollToEnd(); Layout(scroll,340,260);
                Check(scroll.VerticalOffset > 0 && Math.Abs(track.Value - scroll.VerticalOffset) < 1, "Scroll and drag positions agree.");
                double bottom = scroll.VerticalOffset;
                ScrollBar.PageUpCommand.Execute(null,track.DecreaseRepeatButton); Layout(scroll,340,260);
                Check(scroll.VerticalOffset < bottom, "Pressing the track pages upward.");
                double beforeDrag = scroll.VerticalOffset;
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(0,10) { RoutedEvent = Thumb.DragDeltaEvent });
                Layout(scroll,340,260);
                Check(scroll.VerticalOffset > beforeDrag, "Dragging the ribbon scrolls content.");
                Console.WriteLine("Stationery tests passed: fixed mixed fonts and ticket buttons, full-height draggable ribbon on long transcripts.");
            }
            finally { panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
