using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class IdleMotionTests
    {
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

        static void WaitFor(Func<bool> condition, string message)
        {
            if (condition()) return;
            var clock = Stopwatch.StartNew();
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += delegate { if (condition() || clock.Elapsed.TotalSeconds > 6) frame.Continue = false; };
            timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
            Check(condition(), message);
        }

        static byte[] ShortFixture(string sourcePath)
        {
            using (var src = sourcePath == null ? Art.Open(IdleMotion.Resource) : File.OpenRead(sourcePath))
            using (var source = new ZipArchive(src, ZipArchiveMode.Read))
            using (var stream = new MemoryStream())
            {
                using (var pack = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    using (var writer = new StreamWriter(pack.CreateEntry("clip.txt").Open())) writer.Write("3 24 1");
                    for (int i = 0; i < 3; i++)
                    {
                        string name = "f00" + i + ".wdp";
                        using (var input = source.GetEntry(name).Open())
                        using (var output = pack.CreateEntry(name).Open()) input.CopyTo(output);
                    }
                }
                return stream.ToArray();
            }
        }

        static MenuItem ActionMenu(PetWindow pet, string title)
        {
            return pet.BuildMotionMenu().Items.OfType<MenuItem>().Single(b => (string)b.Header == title);
        }

        static void Click(PetWindow pet, string title)
        {
            ActionMenu(pet, title).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        static bool SamePixels(BitmapSource a, BitmapSource b)
        {
            int stride = (a.PixelWidth * a.Format.BitsPerPixel + 7) / 8;
            byte[] left = new byte[stride * a.PixelHeight], right = new byte[left.Length];
            a.CopyPixels(left, stride, 0); b.CopyPixels(right, stride, 0);
            return left.SequenceEqual(right);
        }

        [STAThread]
        internal static void Main()
        {
            var actions = new[] { PetAction.Idle1, PetAction.Idle2, PetAction.Spin, PetAction.Phone, PetAction.Sleep };
            var expectedFrames = new[] { 124, 124, 192, 362, 226 };
            for (int i = 0; i < actions.Length; i++)
            {
                using (var clip = IdleMotion.Open(actions[i]))
                {
                    Check(clip.Count == expectedFrames[i] && clip.RateNumerator == 24 && clip.RateDenominator == 1,
                        "Pack length and source rate: " + actions[i]);
                    Check(Math.Abs(clip.Interval.TotalSeconds * clip.Count - clip.Count / 24.0) < .0001,
                        "Frame timing preserves the source duration to submillisecond precision");
                    foreach (int index in new[] { 0, clip.Count / 2, clip.Count - 1 })
                    {
                        var bitmap = clip.Frame(index);
                        Check(bitmap.IsFrozen && bitmap.PixelWidth == (i == 0 ? 360 : 416) && bitmap.PixelHeight == 384,
                            "Selected frames have the expected canvas: " + actions[i]);
                    }
                }
            }
            bool rejected = false;
            try { using (IdleMotion.Read(new MemoryStream(new byte[] { 1, 2, 3 }),360,384)) { } }
            catch (Exception e) { rejected = IdleMotion.IsMediaError(e); }
            Check(rejected, "A broken clip is reported as a recoverable media failure");

            byte[] narrow = ShortFixture(null);
            byte[] wide = ShortFixture(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "motions", "phone.zip"));
            Func<PetAction, IdleMotion> open = a => a == PetAction.Idle1 ?
                IdleMotion.Read(new MemoryStream(narrow), 360, 384) : IdleMotion.Read(new MemoryStream(wide), 416, 384);
            var data = Path.Combine(Path.GetTempPath(), "ZhihuPet-motion-" + Guid.NewGuid().ToString("N"));
            var panel = new DeskPanel(new CompanionService("test", data));
            var pet = new PetWindow(panel, data, motionSource: open) { Opacity = 0, IsHitTestVisible = false, ShowActivated = false };
            try
            {
                var scene = (Grid)((Viewbox)pet.Content).Child;
                var figure = scene.Children.OfType<Image>().Single();
                var poster = Art.Figure;
                Check(!pet.MotionActive && figure.Source == poster, "No background decoding before Show");
                var menu = pet.BuildMotionMenu();
                Check((string)menu.Header == "动作试播" && menu.Items.Count == 6, "Five actions and automatic idle are available");
                pet.Show();
                WaitFor(() => pet.CurrentAction == PetAction.Idle2 && ((BitmapSource)figure.Source).PixelWidth == 416,
                    "Automatic idle reaches the second clip");
                Check(Math.Abs(figure.Width / figure.Height - 416.0 / 384) < .001, "Full canvas retains the same vertical pixel scale");
                WaitFor(() => pet.CurrentAction == PetAction.Idle1, "Automatic idle returns to the first clip");
                Click(pet, "待机二");
                WaitFor(() => pet.CurrentAction == PetAction.Idle2 && ActionMenu(pet,"待机二").IsChecked, "Manual idle selection");
                Click(pet, "转圈");
                Check(pet.CurrentAction == PetAction.Spin, "Spin starts");
                WaitFor(() => pet.CurrentAction == PetAction.Idle1 && ActionMenu(pet,"自动待机").IsChecked, "Spin ends once and returns to idle");

                Click(pet, "玩手机");
                WaitFor(() => pet.HoldingPose, "Phone holds the final sitting pose");
                using (var clip = open(PetAction.Phone))
                    Check(!pet.MotionActive && SamePixels((BitmapSource)figure.Source, clip.Frame(2)), "Only the phone final frame remains");
                pet.Hide(); Check(figure.Source == poster && !pet.MotionActive, "Tray hides and detaches motion");
                pet.Show();
                WaitFor(() => pet.HoldingPose && !pet.MotionActive && figure.Source != poster, "Recall restores the sitting pose");
                Click(pet, "睡觉");
                WaitFor(() => pet.HoldingPose && panel.DesktopPrefs.Sleeping, "Sleeping plays and holds the last frame");
                Check(!pet.MotionActive, "Sleeping consumes no animation ticks");
                Click(pet, "自动待机");
                WaitFor(() => !panel.DesktopPrefs.Sleeping && pet.MotionActive, "Wake restarts the default idle rotation");
                Click(pet, "玩手机"); Click(pet, "待机一");
                WaitFor(() => pet.CurrentAction == PetAction.Idle1 && ((BitmapSource)figure.Source).PixelWidth == 360,
                    "An interrupted clip cannot overwrite its successor");
                pet.Cleanup();
                Check(!pet.MotionActive && figure.Source == poster, "Shutdown stops work and releases the current frame");
            }
            finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); if (Directory.Exists(data)) Directory.Delete(data, true); }
            Console.WriteLine("Motion playback passed: five actual packs, canvas scale, menu, idle rotation, one-shots, sleep, tray and cancellation.");
        }
    }
}
