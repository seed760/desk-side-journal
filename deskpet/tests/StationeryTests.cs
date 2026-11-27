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
        private static Button Button(FrameworkElement root, string label)
        { return Find<Button>(root).Single(b => Equals(b.Content, label)); }
        private static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        private static void Save(FrameworkElement root, string name)
        {
            string dir = Environment.GetEnvironmentVariable("ZHIHUDESKPET_PAGE_PREVIEWS");
            if (String.IsNullOrEmpty(dir)) return;
            var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96,96, PixelFormats.Pbgra32);
            image.Render(root); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(dir,name + ".png"))) encoder.Save(file);
        }
        [STAThread]
        public static void Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var dir = Path.Combine(Path.GetTempPath(), "DeskPet-stationery-" + Guid.NewGuid().ToString("N"));
            var service = new CompanionService("装帧测试", dir);
            var panel = new DeskPanel(service);
            try
            {
                var root = (FrameworkElement)panel.Content;
                panel.Navigate("settings"); Layout(root, 746, 526);
                Click(Button(root,"外观")); Layout(root, 746, 526);
                var audition = Button(root,"听翻页");
                Check(audition.Template == Paper.CommonButtonSkin, "Existing buttons retain their original look by default.");
                Click(Button(root,"压纹纸签")); Layout(root, 746, 526);
                Check(audition.Template == Stationery.ButtonFace("ticket"), "Clicking the specimen restyles a live action.");
                var fonts = Find<ComboBox>(root).Single(c => AutomationProperties.GetName(c) == "手记字体");
                var title = Find<TextBlock>(root).Single(t => t.Text == "手记装帧");
                var example = Find<TextBlock>(root).Single(t => t.Text.StartsWith("把今天"));
                Save(root,"appearance-classic-font");
                foreach (var font in Stationery.Fonts)
                {
                    fonts.SelectedItem = fonts.Items.Cast<ComboBoxItem>().Single(i => Equals(i.Tag,font.Id));
                    Layout(root, 746, 526);
                    Check(title.FontFamily == (font.Family ?? Paper.Zhuyuan) && example.FontFamily == (font.Family ?? Paper.Round),
                        "Both the visible chapter and sample must change to " + font.Label);
                    if (font.Id == "longcang") Save(root,"appearance-handwritten");
                }
                fonts.SelectedIndex = 1; Layout(root, 746, 526); Save(root,"appearance");
                var prefs = DesktopPreferences.Load(dir);
                Check(prefs.JournalButtons == "ticket" && prefs.JournalFont == "wangxing", "The chosen style and font survive restart.");
                Click(Button(root,"素面圆角")); Layout(root,450,350);
                Check(audition.Template == Paper.CommonButtonSkin, "Original buttons can be restored.");
                var scroll = Find<ScrollViewer>(root).Single(s => s.Style == Stationery.Resources["PageScroll"]);
                var bar = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
                Check(bar.IsEnabled && bar.Visibility == Visibility.Visible && scroll.ScrollableHeight > 0, "Narrow journal has a scrollbar.");
                var track = (Track)bar.Template.FindName("PART_Track",bar);
                Check(track.Thumb.ActualHeight >= 24 && track.ActualWidth >= 12, "Thin ribbon has a full-width drag target.");
                scroll.ScrollToEnd(); Layout(root,450,350);
                Check(scroll.VerticalOffset > 0 && Math.Abs(track.Value - scroll.VerticalOffset) < 1, "Scroll and drag positions agree.");
                double bottom = scroll.VerticalOffset;
                ScrollBar.PageUpCommand.Execute(null,track.DecreaseRepeatButton); Layout(root,450,350);
                Check(scroll.VerticalOffset < bottom, "Pressing the track pages upward.");
                double beforeDrag = scroll.VerticalOffset;
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(0,10) { RoutedEvent = Thumb.DragDeltaEvent });
                Layout(root,450,350);
                Check(scroll.VerticalOffset > beforeDrag, "Dragging the ribbon scrolls content.");
                Console.WriteLine("Stationery tests passed: live and persistent fonts, reversible button styling, narrow journal, draggable paper scrollbar.");
            }
            finally { panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
