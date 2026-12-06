using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Point = System.Windows.Point;
using Rectangle = System.Drawing.Rectangle;

namespace ZhihuPet
{
    internal static class PetPlacementTests
    {
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

        private static void Near(double actual, double expected, double tolerance, string message)
        {
            Check(Math.Abs(actual - expected) <= tolerance, message + ": expected " + expected + ", got " + actual);
        }

        private static void CheckCorners(Rect screen, Rect body, double size)
        {
            foreach (int dx in new[] { -1, 0, 1 })
                foreach (int dy in new[] { -1, 0, 1 })
                {
                    var desired = new Point(screen.Left + screen.Width / 2 + dx * 5000, screen.Top + screen.Height / 2 + dy * 5000);
                    Point at = PetPlacement.Constrain(desired, body, new[] { screen });
                    Rect character = body;
                    character.Offset(at.X, at.Y);
                    Rect visible = Rect.Intersect(character, screen);
                    Near(visible.Width / body.Width, dx == 0 ? 1 : 2d / 3, .00001, "Visible width at size " + size);
                    Near(visible.Height / body.Height, dy == 0 ? 1 : 2d / 3, .00001, "Visible height at size " + size);
                    Check(PetPlacement.Constrain(at, body, new[] { screen }) == at, "Releasing or recalling preserves a parked position");
                }
        }

        private static void CheckMonitorSeam()
        {
            var screens = new[] { new Rect(-1600, 0, 1600, 900), new Rect(0, 0, 1280, 900) };
            var body = new Rect(24, 66, 216, 246);
            for (int x = -400; x <= 120; x += 5)
            {
                var desired = new Point(x, 180);
                Check(PetPlacement.Constrain(desired, body, screens) == desired, "Crossing a monitor seam must not jump");
                var parked = PetPlacement.Constrain(new Point(x, 1000), body, screens);
                Near(parked.X, x, .00001, "Sliding along bottom edge at a seam");
                Near(parked.Y + body.Bottom, 900 + body.Height / 3, .00001, "Sliding stays at the physical bottom");
            }
            var separated = new[] { screens[0], new Rect(100, -300, 1280, 750) };
            var gap = PetPlacement.Constrain(new Point(-80, 650), body, separated);
            Rect center = body;
            center.Inflate(-body.Width / 3, -body.Height / 3);
            center.Offset(gap.X, gap.Y);
            Check(separated.Any(s => s.Contains(center)), "An offset monitor layout must not strand the middle in a gap");
        }

        private static Rect Logical(Rectangle rect, Matrix fromDevice)
        {
            return new Rect(fromDevice.Transform(new Point(rect.Left, rect.Top)), fromDevice.Transform(new Point(rect.Right, rect.Bottom)));
        }

        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start(); Dispatcher.PushFrame(frame);
        }

        private static void DragAndRelease(PetWindow pet, Image figure, Rect work, string data)
        {
            pet.Left = work.Left + work.Width / 3; pet.Top = work.Top + work.Height / 3;
            var origin = new Point(pet.Left, pet.Top);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var type = typeof(PetWindow);
            figure.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            var anchor = (Point)type.GetField("downScreen", flags).GetValue(pet);
            var transform = PresentationSource.FromVisual(pet).CompositionTarget.TransformToDevice;
            var move = type.GetMethod("MoveWithPointer", flags);
            foreach (int dx in new[] { 25, -20, 48 }) {
                move.Invoke(pet, new object[] { anchor + transform.Transform(new Vector(dx, 12)) });
                Near(pet.Left, origin.X + dx, 1.5, "Dragging follows the same horizontal pointer anchor");
                Near(pet.Top, origin.Y + 12, 1.5, "Dragging follows the same vertical pointer anchor");
                Check(figure.RenderTransform.Value.IsIdentity, "Reversing drag direction leaves the character upright");
            }
            var at = new Point(pet.Left, pet.Top);
            int held = pet.DisplayedFrame;
            Pump(220);
            Check(pet.DisplayedFrame == held, "The held artwork stays on the same frame");
            figure.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Pump(500);
            var preferences = DesktopPreferences.Load(data);
            Check(pet.Left == at.X && pet.Top == at.Y && preferences.Left == at.X && preferences.Top == at.Y,
                "Releasing the mouse parks and saves the window without throwing it");
            Check(pet.DisplayedFrame != held, "The character resumes the animation after being put down");
        }

        [STAThread]
        internal static int Main()
        {
            try { Run(); return 0; }
            catch (Exception ex) {
                for (var error = ex; error != null; error = error.InnerException)
                    Console.Error.WriteLine(error.GetType().Name + ": " + error.Message);
                return 1;
            }
        }

        private static void Run()
        {
            CheckMonitorSeam();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-edges-" + Guid.NewGuid().ToString("N"));
            try
            {
                Check(DesktopPreferences.Load(data).Size == .8, "A clean install starts at the compact size.");
                foreach (double size in new[] { .65, .8, 1.0, 1.25 })
                {
                    new DesktopPreferences { Size = size, Sleeping = true, Left = 32000, Top = 32000 }.Save(data);
                    var panel = new DeskPanel(new CompanionService("test", data)) { Opacity = 0, ShowActivated = false };
                    var pet = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false };
                    try
                    {
                        pet.Show(); pet.UpdateLayout();
                        var menu = (ContextMenu)typeof(PetWindow).GetMethod("BuildPetMenu",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(pet,null);
                        var sizes = menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"桌宠大小")).Items.OfType<MenuItem>().ToArray();
                        Check(sizes.Select(i=>(string)i.Header).SequenceEqual(new[]{"更小","小巧","标准","放大"}) &&
                            sizes.Single(i=>i.IsChecked).Header.Equals(size==.65 ? "更小" : size==.8 ? "小巧" : size==1 ? "标准" : "放大"),
                            "The four saved sizes are distinct in the right-click menu.");
                        var scene = (Grid)((Viewbox)pet.Content).Child;
                        var figure = scene.Children.OfType<Image>().First();
                        Point imageOrigin = figure.TranslatePoint(new Point(0, 0), pet);
                        // Frozen metadata measured independently from the bundled, resting 416 x 384 PNG at alpha >= 32.
                        double unit = figure.ActualHeight * size / 384;
                        var body = new Rect(imageOrigin.X + 43 * unit, imageOrigin.Y + unit, 324 * unit, 370 * unit);
                        CheckCorners(new Rect(-1920, -200, 1920, 1080), body, size);
                        var source = PresentationSource.FromVisual(pet);
                        Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
                        var screens = Forms.Screen.AllScreens.Select(s => Logical(s.Bounds, fromDevice)).ToArray();
                        var at = PetPlacement.Constrain(new Point(32000, 32000), body, screens);
                        Near(pet.Left, at.X, 1.5, "Startup uses physical monitor bounds");
                        Near(pet.Top, at.Y, 1.5, "Startup uses the artwork's feet past the taskbar");
                        pet.Hide(); pet.Recall();
                        Near(pet.Left, at.X, 1.5, "Tray recall preserves tucked position");
                        Near(pet.Top, at.Y, 1.5, "Tray recall preserves tucked height");

                        pet.OpenPage("agenda");
                        var pocket = app.Windows.Cast<Window>().Single(w => w.IsVisible && w.Title == "知乎娘 · 待办便笺");
                        Rect work = Logical(Forms.Screen.FromHandle(new WindowInteropHelper(pet).Handle).WorkingArea, fromDevice);
                        work.Inflate(1.5, 1.5);
                        Check(work.Contains(new Rect(pocket.Left, pocket.Top, pocket.ActualWidth, pocket.ActualHeight)),
                            "Companion tools remain fully in the work area");
                        if (size == 1) DragAndRelease(pet, figure, work, data);
                        pet.Hide();
                    }
                    finally { pet.Cleanup(); panel.ShutdownPanel(); }
                }
            }
            finally { app.Shutdown(); if (Directory.Exists(data)) Directory.Delete(data, true); }
            Console.WriteLine("Pet placement tests passed: four edges/corners, four sizes, monitor seams, restore, recall and visible pocket.");
        }
    }
}
