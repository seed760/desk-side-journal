using System;
using System.Diagnostics;
using System.IO;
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

        [STAThread]
        internal static void Main()
        {
            var motion = IdleMotion.Load();
            Check(motion != null && motion.IsFrozen && motion.RepeatBehavior == RepeatBehavior.Forever,
                "The packaged frames decode into an immutable loop");
            int count = motion.KeyFrames.Count;
            Check(count > 2 && Math.Abs(motion.Duration.TimeSpan.TotalSeconds - count / 12.0) < .001,
                "Duration matches the prepared sequence");
            var poster = Art.Figure;
            for (int i = 0; i < count; i++)
            {
                var sprite = (DrawingImage)motion.KeyFrames[i].Value;
                var patch = (ImageDrawing)((DrawingGroup)sprite.Drawing).Children.Last();
                Check(patch.ImageSource is BitmapSource && sprite.IsFrozen &&
                    Math.Abs(sprite.Width / sprite.Height - poster.Width / poster.Height) < .01 &&
                    Math.Abs(motion.KeyFrames[i].KeyTime.TimeSpan.TotalSeconds - i / 12.0) < .001,
                    "Each frame is registered and timed relative to the still");
            }
            string clip;
            using (var reader = new StreamReader(Art.Open("pet.idle.clip"))) clip = reader.ReadLine();
            Check(IdleMotion.Decode(new string[0], Art.Open, clip, poster) == null, "An absent clip uses the still");
            Check(IdleMotion.Decode(new[] {"pet.idle.frame.f000.png"}, name => new MemoryStream(new byte[] { 1, 2, 3 }), clip, poster) == null,
                "An unreadable PNG falls back to the still");
            Check(IdleMotion.Decode(new string[0], Art.Open, "200 256 190 250 30 25", poster) == null,
                "Out-of-bounds clip metadata falls back to the still");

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
                Console.WriteLine("Idle motion tests passed: silent embedded frames, timing, fallback, playback, sleep, tray and exit.");
            }
            finally
            {
                pet.Hide(); pet.Cleanup(); panel.ShutdownPanel();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
