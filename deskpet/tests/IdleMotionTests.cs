using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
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

        static readonly string[] formatNames = { "精灵图集", "PNG 帧序列", "透明 MOV" };
        static readonly PetAction[] formats = { PetAction.CompareSheet, PetAction.ComparePng, PetAction.CompareMov };

        static MenuItem Comparison(PetWindow pet, int index)
        {
            var group = (MenuItem)pet.BuildPetMenu().Items[0];
            Check((string)group.Header == "三种格式对比" && group.Items.Count == formats.Length,
                "The three-format preview is the first submenu on the pet");
            var item = (MenuItem)group.Items[index];
            Check((string)item.Header == formatNames[index], "The format menu names and order match the source exports");
            return item;
        }

        static void StartComparison(PetWindow pet, int index)
        {
            Comparison(pet,index).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(pet.CurrentAction == formats[index] && pet.MotionActive && !pet.HoldingPose && Comparison(pet,index).IsChecked,
                "A format click starts a fresh run and checks its menu entry");
        }

        static void TestComparisonAssets()
        {
            using (var sheet = IdleMotion.Open(PetAction.CompareSheet))
            using (var png = IdleMotion.Open(PetAction.ComparePng))
            using (var mov = IdleMotion.Open(PetAction.CompareMov))
            {
                foreach (var clip in new[] { sheet, png, mov })
                    Check(clip.Count == 44 && clip.RateNumerator == 12 && clip.RateDenominator == 1,
                        "All three comparisons use the selected 44 frames at source speed");
                bool sheetDiffers = false;
                for (int i = 0; i < 44; i++)
                {
                    var a = sheet.Frame(i); var b = png.Frame(i); var c = mov.Frame(i);
                    Check(a.PixelWidth == 416 && b.PixelWidth == 416 && c.PixelWidth == 416 &&
                        a.PixelHeight == 384 && b.PixelHeight == 384 && c.PixelHeight == 384,
                        "The three formats share one untrimmed canvas");
                    Check(SamePixels(b, c), "PNG and MOV have identical decoded pixels at frame " + i);
                    if (i % 11 == 0) sheetDiffers |= !SamePixels(a,b);
                }
                Check(sheetDiffers, "The sheet preserves its different partially transparent edges");
            }
        }

        static void TestComparisonControls(PetWindow pet, Image figure, DeskPanel panel)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var velocity = typeof(PetWindow).GetField("velocity", flags);
            var nextRoam = typeof(PetWindow).GetField("nextRoam", flags);
            var movement = typeof(PetWindow).GetMethod("TickMovement", flags);
            panel.DesktopPrefs.Roam = true;
            var anchor = new Point(pet.Left,pet.Top);
            for (int i = 0; i < formats.Length; i++)
            {
                using (var clip = IdleMotion.Open(formats[i]))
                {
                    var first = clip.Frame(0); var last = clip.Frame(clip.Count-1);
                    velocity.SetValue(pet, new Point(24, 3));
                    StartComparison(pet, i);
                    nextRoam.SetValue(pet, DateTime.MinValue);
                    movement.Invoke(pet, new object[] { null, EventArgs.Empty });
                    movement.Invoke(pet, new object[] { null, EventArgs.Empty });
                    Check(anchor == new Point(pet.Left,pet.Top) && (Point)velocity.GetValue(pet) == new Point(),
                        "Starting a comparison cancels motion and prevents roaming");
                    WaitFor(() => figure.Source != null && ((BitmapSource)figure.Source).PixelWidth == first.PixelWidth &&
                        SamePixels((BitmapSource)figure.Source,first), "The comparison displays its first frame");
                    WaitFor(() => pet.HoldingPose && !pet.MotionActive, "The comparison stops at its last frame");
                    Check(SamePixels((BitmapSource)figure.Source,last) && anchor == new Point(pet.Left,pet.Top),
                        "All formats remain at the same window anchor");
                    if (i == 0)
                    {
                        StartComparison(pet,i);
                        WaitFor(() => SamePixels((BitmapSource)figure.Source,first), "A second click replays from the start");
                    }
                    if (i == 1)
                    {
                        pet.Hide();
                        Check(!pet.MotionActive && figure.Source == Art.Figure, "Hiding releases the comparison");
                        pet.Show();
                        WaitFor(() => pet.HoldingPose && !pet.MotionActive, "A completed comparison recalls its held pose");
                        Check(SamePixels((BitmapSource)figure.Source,last), "Recall keeps the chosen comparison frame");
                    }
                }
            }
            Click(pet,"睡觉");
            WaitFor(() => pet.HoldingPose && panel.DesktopPrefs.Sleeping, "Sleep supersedes a completed comparison");
            StartComparison(pet,0);
            Check(!panel.DesktopPrefs.Sleeping, "Choosing a format wakes the pet at normal opacity");
            StartComparison(pet,2);
            pet.Hide();
            Check(!pet.MotionActive, "An interrupted hidden comparison releases its decoder");
            pet.Show();
            using (var clip = IdleMotion.Open(formats[2]))
            {
                var first = clip.Frame(0);
                WaitFor(() => pet.CurrentAction == formats[2] && ((BitmapSource)figure.Source).PixelWidth == first.PixelWidth &&
                    SamePixels((BitmapSource)figure.Source, first), "An interrupted comparison restarts from its first frame on recall");
            }
            Click(pet, "自动待机");
            Check(pet.MotionActive && pet.CurrentAction == PetAction.Idle1, "Returning to automatic idle exits the comparison");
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
            TestComparisonAssets();
            bool rejected = false;
            try { using (IdleMotion.Read(new MemoryStream(new byte[] { 1, 2, 3 }),360,384)) { } }
            catch (Exception e) { rejected = IdleMotion.IsMediaError(e); }
            Check(rejected, "A broken clip is reported as a recoverable media failure");

            byte[] narrow = ShortFixture(null);
            byte[] wide = ShortFixture(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "motions", "phone.zip"));
            Func<PetAction, IdleMotion> open = a => formats.Contains(a) ? IdleMotion.Open(a) : a == PetAction.Idle1 ?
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
                TestComparisonControls(pet, figure, panel);
                pet.Cleanup();
                Check(!pet.MotionActive && figure.Source == poster, "Shutdown stops work and releases the current frame");
            }
            finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); if (Directory.Exists(data)) Directory.Delete(data, true); }
            Console.WriteLine("Motion playback passed: five actions, three source-speed comparison packs, shared anchors, replay, hold, sleep, tray and cancellation.");
        }
    }
}
