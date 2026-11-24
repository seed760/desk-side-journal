using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class StackingTests
    {
        private const uint NoMoveResizeActivate = 0x001 | 0x002 | 0x010;

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static bool Above(IntPtr higher, IntPtr lower)
        {
            for (var w = GetWindow(lower, 3); w != IntPtr.Zero; w = GetWindow(w, 3))
                if (w == higher) return true;
            return false;
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start(); Dispatcher.PushFrame(frame);
        }

        private static Window EditorOn(string signal)
        {
            var editor = new TextBox();
            var window = new Window { Content = editor, ShowInTaskbar = false };
            window.Show(); editor.Focus();
            using (var ready = EventWaitHandle.OpenExisting(signal))
            {
                Console.WriteLine(new WindowInteropHelper(window).Handle.ToInt64());
                Console.Out.Flush();
                ready.Set();
            }
            return window;
        }

        private static void OnPrivateDesktop(string name, Action run)
        {
            IntPtr desktop = OpenDesktop(name, 0, false, 0x01FF);
            if (desktop == IntPtr.Zero) throw new Win32Exception();
            try
            {
                Exception error = null;
                var worker = new Thread(delegate() {
                    try
                    {
                        if (!SetThreadDesktop(desktop)) throw new Win32Exception();
                        run();
                    }
                    catch (Exception ex) { error = ex; }
                });
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start(); worker.Join();
                if (error != null) throw new Exception("Private desktop test failed", error);
            }
            finally { CloseDesktop(desktop); }
        }

        private static void Exercise(IntPtr external, string data)
        {
            var service = new CompanionService("test persona", data);
            var panel = new DeskPanel(service);
            var pet = new PetWindow(panel, data);
            var input = new TextBox();
            var editor = new Window { Topmost = true, ShowInTaskbar = false, Content = input };
            try
            {
                pet.Show(); editor.Show(); input.Focus(); Pump();
                var petHwnd = new WindowInteropHelper(pet).Handle;
                var editorHwnd = new WindowInteropHelper(editor).Handle;
                Check(GetFocus() == editorHwnd && input.IsKeyboardFocused, "Editor has native and WPF input focus");
                var controller = (PetStacking)typeof(PetWindow).GetField("stacking", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pet);
                var toggle = typeof(PetWindow).GetMethod("ToggleTopmost", BindingFlags.Instance | BindingFlags.NonPublic);

                // A normal application rises after the OS demotes the pet's native window.
                SetWindowPos(petHwnd, new IntPtr(-2), 0, 0, 0, 0, NoMoveResizeActivate);
                SetWindowPos(external, IntPtr.Zero, 0, 0, 0, 0, NoMoveResizeActivate);
                Check(!Pinned(petHwnd) && pet.Topmost, "Native demotion leaves WPF's requested value true");
                Pump();
                Check(Pinned(petHwnd) && Above(petHwnd, external), "Native position notification repairs lost pin");
                Check(GetFocus() == editorHwnd && input.IsKeyboardFocused, "Restoring pin preserves typing focus");

                editor.Hide(); editor.Show(); editor.Activate(); input.Focus(); Pump();
                Check(SetWindowPos(editorHwnd, new IntPtr(-1), 0, 0, 0, 0, NoMoveResizeActivate), "Raise own tool");
                Check(Pinned(editorHwnd), "Visible own editor has native topmost style");
                Check(SetWindowPos(external, new IntPtr(-1), 0, 0, 0, 0, NoMoveResizeActivate), "Raise external window");
                Pump();
                Check(Above(external, editorHwnd) && Above(editorHwnd, petHwnd), "Another app covers pet and its tool");
                // This desktop is never switched onto the physical monitor, so Windows assigns no global foreground.
                // Pass the second process's actual HWND to the same native repair used by the foreground hook.
                controller.Restore(external);
                Check(Above(editorHwnd, petHwnd) && Above(petHwnd, external), "Own floating editor stays above pet and foreground");
                Check(GetFocus() == editorHwnd && Keyboard.FocusedElement == input, "Reordering the group keeps edit focus");

                toggle.Invoke(pet, null); Pump();
                controller.Restore(external);
                Check(!pet.Topmost && !Pinned(petHwnd) && !DesktopPreferences.Load(data).Topmost, "Disabled pin stays off");
                toggle.Invoke(pet, null); Pump();
                Check(Pinned(petHwnd) && DesktopPreferences.Load(data).Topmost, "Re-enable sets and persists the pin");
                pet.Hide(); Pump();
                SetWindowPos(petHwnd, new IntPtr(-2), 0, 0, 0, 0, NoMoveResizeActivate);
                controller.Restore(external); Pump();
                Check(!Pinned(petHwnd) && !pet.IsVisible, "Hidden pet ignores foreground activity");
                pet.Show(); Pump();
                Check(Pinned(petHwnd), "Showing the pet restores its requested pin");
                pet.Cleanup();
                SetWindowPos(petHwnd, new IntPtr(-2), 0, 0, 0, 0, NoMoveResizeActivate);
                controller.Restore(external); Pump();
                Check(!Pinned(petHwnd), "Disposal removes native event handling");
            }
            finally
            {
                pet.Hide(); pet.Cleanup(); editor.Close(); panel.ShutdownPanel();
            }
        }

        private static bool Pinned(IntPtr hwnd) { return (GetWindowLong(hwnd, -20) & 8) != 0; }

        [STAThread]
        public static int Main(string[] args)
        {
            try { Run(args); return 0; }
            catch (Exception ex)
            {
                for (var error = ex; error != null; error = error.InnerException)
                    Console.Error.WriteLine(error.GetType().Name + " " + error.Message + " " + error.StackTrace);
                return 1;
            }
        }

        private static void Run(string[] args)
        {
            if (args.Length == 2)
            {
                OnPrivateDesktop(args[0], delegate {
                    var window = EditorOn(args[1]);
                    window.Closed += delegate { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); };
                    Dispatcher.Run();
                });
                return;
            }
            string desktop = "ZhihuPet-stack-" + Guid.NewGuid().ToString("N");
            string data = Path.Combine(Path.GetTempPath(), desktop);
            var native = CreateDesktop(desktop, IntPtr.Zero, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
            if (native == IntPtr.Zero) throw new Win32Exception();
            try
            {
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, desktop))
                using (var helper = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, desktop + " " + desktop) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
                }))
                {
                    IntPtr external = IntPtr.Zero;
                    try
                    {
                        if (!ready.WaitOne(7000))
                            throw new Exception("Second process could not create its editor: " +
                                (helper.HasExited ? helper.ExitCode + " " + helper.StandardError.ReadToEnd() : "timed out"));
                        external = new IntPtr(Int64.Parse(helper.StandardOutput.ReadLine()));
                        OnPrivateDesktop(desktop, delegate { Exercise(external, data); });
                    }
                    finally
                    {
                        if (external != IntPtr.Zero) PostMessage(external, 0x0010, IntPtr.Zero, IntPtr.Zero);
                        if (!helper.WaitForExit(3000)) { helper.Kill(); helper.WaitForExit(); }
                    }
                }
            }
            finally
            {
                CloseDesktop(native);
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
            Console.WriteLine("Stacking tests passed: two-process desktop, native demotion, foreground overlap, typing focus, floating tools, persisted switch and lifecycle.");
        }

        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint rights, IntPtr attributes);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenDesktop(string name, uint flags, bool inherit, uint rights);
        [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32")] static extern IntPtr GetFocus();
        [DllImport("user32", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    }
}
