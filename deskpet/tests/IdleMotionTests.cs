using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class IdleMotionTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void WaitFor(Func<bool> condition, string message)
        {
            if (condition()) return;
            var clock = Stopwatch.StartNew();
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            timer.Tick += delegate { if (condition() || clock.Elapsed.TotalSeconds > 6) frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            Check(condition(), message);
        }

        private static ObjectAnimationUsingKeyFrames LoadFixture(string metadata, byte[] frame)
        {
            using (var stream = new MemoryStream())
            {
                using (var pack = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    using (var writer = new StreamWriter(pack.CreateEntry("clip.txt").Open())) writer.Write(metadata);
                    if (frame != null)
                    {
                        using (var first = pack.CreateEntry("f000.wdp").Open()) first.Write(frame, 0, frame.Length);
                        using (var second = pack.CreateEntry("f001.wdp").Open()) second.Write(frame, 0, frame.Length);
                    }
                }
                stream.Position = 0;
                return IdleMotion.Decode(stream, Art.Figure.PixelWidth, Art.Figure.PixelHeight);
            }
        }

        [STAThread]
        internal static void Main()
        {
            var motion = IdleMotion.Load();
            Check(motion != null && motion.IsFrozen && motion.RepeatBehavior == RepeatBehavior.Forever,
                "The packaged frames decode into an immutable loop");
            int count = motion.KeyFrames.Count;
            Check(count == 124 && Math.Abs(motion.Duration.TimeSpan.TotalSeconds - count / 24.0) < .000001 &&
                Timeline.GetDesiredFrameRate(motion) == 24, "Full source frame count and timing");
            var poster = Art.Figure;
            for (int i = 0; i < count; i++)
            {
                var sprite = (BitmapSource)motion.KeyFrames[i].Value;
                Check(sprite.IsFrozen && sprite.PixelWidth == poster.PixelWidth && sprite.PixelHeight == poster.PixelHeight &&
                    Math.Abs(motion.KeyFrames[i].KeyTime.TimeSpan.TotalSeconds - i / 24.0) < .000001,
                    "Each full frame keeps the same canvas and source timing");
            }
            using (var invalidZip = new MemoryStream(new byte[] { 1, 2, 3 }))
                Check(IdleMotion.Decode(invalidZip, poster.PixelWidth, poster.PixelHeight) == null, "Unreadable clip uses the still");
            Check(LoadFixture("2 24 1", null) == null, "Missing frames use the still");
            Check(LoadFixture("2 24 1", new byte[] { 1, 2, 3 }) == null, "Unreadable frame uses the still");
            Check(LoadFixture("2 24 0", new byte[] { 1, 2, 3 }) == null, "Invalid frame rate uses the still");

            var data = Path.Combine(Path.GetTempPath(), "ZhihuPet-motion-" + Guid.NewGuid().ToString("N"));
            var panel = new DeskPanel(new CompanionService("test", data));
            var pet = new PetWindow(panel, data) { Opacity = 0, IsHitTestVisible = false, ShowActivated = false };
            try
            {
                var scene = (Grid)((Viewbox)pet.Content).Child;
                var figure = scene.Children.OfType<Image>().Single();
                var tools = scene.Children.OfType<Border>().Single(b => b.Child is StackPanel);
                var sleep = ((StackPanel)tools.Child).Children.OfType<Button>().Single(
                    b => AutomationProperties.GetName(b).EndsWith("Z"));
                Check(figure.Source == poster, "Before showing the pet, only the poster is used");
                pet.Show();
                // Cancel playback while decoding could still be in flight.
                sleep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(figure.Source == poster, "Sleep returns the poster");
                sleep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => figure.Source != poster, "Visible awake pet starts its silent clip");
                var first = figure.Source;
                WaitFor(() => !Object.ReferenceEquals(first, figure.Source), "The source actually advances");
                pet.Hide();
                Check(figure.Source == poster, "Tray hide detaches the video animation");
                pet.Show();
                WaitFor(() => figure.Source != poster, "Showing again restores the clip");
                sleep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                pet.Hide(); pet.Show();
                Check(figure.Source == poster, "A sleeping pet stays still when restored from the tray");
                sleep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(() => figure.Source != poster, "Waking resumes the clip");
                pet.Cleanup();
                Check(figure.Source == poster, "Exit detaches the clip");
                Console.WriteLine("Idle motion tests passed: full 124-frame silent clip, timing, fallback, playback, sleep, tray and exit.");
            }
            finally
            {
                pet.Hide(); pet.Cleanup(); panel.ShutdownPanel();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
