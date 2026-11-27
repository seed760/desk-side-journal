using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal static class TrayTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null || root is T) return root as T;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var match = Find<T>(VisualTreeHelper.GetChild(root, i));
                if (match != null) return match;
            }
            return null;
        }

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static void StowUsingMenu(PetWindow pet)
        {
            typeof(PetWindow).GetMethod("OpenMenu", PrivateInstance).Invoke(pet, null);
            pet.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            var menu = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Select(source => Find<ContextMenu>(source.RootVisual)).First(m => m != null && m.IsOpen);
            var item = menu.Items.OfType<MenuItem>().Single(m =>
                Convert.ToString(m.Header).StartsWith("暂时收起到托盘", StringComparison.Ordinal));
            Check(String.IsNullOrEmpty(item.InputGestureText), "Stow has no extra menu caption");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IconId
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct IconRect { public int Left, Top, Right, Bottom; }
        [DllImport("shell32.dll")]
        private static extern int Shell_NotifyIconGetRect(ref IconId id, out IconRect rectangle);
        [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
        private static extern bool Notify(uint operation, IntPtr data);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);

        private static bool InShell(IntPtr hwnd)
        {
            var id = new IconId { Size=(uint)Marshal.SizeOf(typeof(IconId)), Window=hwnd, Id=DesktopTray.IconId };
            IconRect rect;
            return Shell_NotifyIconGetRect(ref id, out rect) >= 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        private static void RemoveOnlyFixtureIcon(IntPtr hwnd)
        {
            // NIM_DELETE needs only cbSize, hWnd and uID. Use a V2-sized zero-filled NOTIFYICONDATAW.
            int size = IntPtr.Size == 8 ? 952 : 936;
            IntPtr data = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(new byte[size], 0, data, size);
                Marshal.WriteInt32(data, size);
                Marshal.WriteIntPtr(data, IntPtr.Size, hwnd);
                Marshal.WriteInt32(data, 2 * IntPtr.Size, DesktopTray.IconId);
                Check(Notify(2, data), "Explorer must acknowledge deleting the fixture icon");
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        private static void TrayEvent(IntPtr hwnd, int message)
        {
            SendMessage(hwnd, DesktopTray.CallbackMessage, new IntPtr(0x00400040),
                new IntPtr(DesktopTray.IconId << 16 | message));
        }

        [STAThread]
        internal static void Main()
        {
            try { Run(); }
            catch (Exception error)
            {
                for (; error != null; error = error.InnerException)
                    Console.Error.WriteLine(error.GetType().Name + ": " + error.Message + Environment.NewLine + error.StackTrace);
                Environment.ExitCode = 1;
            }
        }

        private static Window TaskbarEntry(PetWindow pet)
        {
            return (Window)typeof(PetWindow).GetField("trayRecovery", PrivateInstance).GetValue(pet);
        }

        private static void Pump(PetWindow pet)
        {
            pet.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
        }

        private static void Run()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-tray-" + Guid.NewGuid().ToString("N"));
            var panel = new DeskPanel(new CompanionService("test", data)) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                var live = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false };
                try
                {
                    live.Show();
                    var hwnd = new WindowInteropHelper(live).Handle;
                    var tray = (DesktopTray)typeof(PetWindow).GetField("tray", PrivateInstance).GetValue(live);
                    if (tray.CanRecoverFromTray())
                    {
                        Check(InShell(hwnd), "Explorer must locate the acknowledged test icon");
                        RemoveOnlyFixtureIcon(hwnd);
                        StowUsingMenu(live);
                        Check(!live.IsVisible && InShell(hwnd), "Repair a real Explorer registration before stowing");
                        RemoveOnlyFixtureIcon(hwnd);
                        SendMessage(hwnd, (int)RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
                        Check(InShell(hwnd), "Restore a real registration after the shell announces the taskbar");
                        TrayEvent(hwnd, 0x400);
                        Check(live.IsVisible, "Explorer's callback restores the real window");
                        Console.WriteLine("Interactive Explorer registered, located and restored the live fixture icon.");
                    }
                    else
                    {
                        Check(!InShell(hwnd), "System did not provide a usable icon position");
                        StowUsingMenu(live);
                        var fallback = TaskbarEntry(live);
                        Check(!live.IsVisible && fallback != null && fallback.ShowInTaskbar && fallback.IsVisible &&
                            fallback.WindowState == WindowState.Minimized, "System refusal must produce a real minimized taskbar entry");
                        fallback.WindowState = WindowState.Normal;
                        Pump(live);
                        Check(live.IsVisible && TaskbarEntry(live) == null, "Restoring the fallback HWND recalls the companion");
                        Console.WriteLine("Explorer did not provide a reachable live fixture icon. The taskbar fallback was created and restored.");
                    }
                }
                finally { live.Hide(); live.Cleanup(); }

                bool present = false, available = true, locatable = true;
                string balloonTitle = null;
                IntPtr lastIcon = IntPtr.Zero;
                DesktopTray.ShellOperation shell = delegate(uint operation, ref DesktopTray.IconData value) {
                    if (operation == 2) { present = false; return true; }
                    if (!available) return false;
                    if ((value.Flags & 2) != 0) lastIcon = value.Icon;
                    if (operation == 0) { if (present) return false; present = true; return true; }
                    if ((value.Flags & 16) != 0) balloonTitle = value.InfoTitle;
                    return present;
                };
                var pet = new PetWindow(panel, data, shell, hwnd => present && locatable) { Opacity = 0, ShowActivated = false };
                try
                {
                    pet.Show();
                    var hwnd = new WindowInteropHelper(pet).Handle;
                    var tray = (DesktopTray)typeof(PetWindow).GetField("tray", PrivateInstance).GetValue(pet);
                    Check(present, "Registration is requested at source initialization");
                    present = false;
                    StowUsingMenu(pet);
                    Check(!pet.IsVisible && present && TaskbarEntry(pet) == null && !app.Dispatcher.HasShutdownStarted,
                        "Stow must repair a lost registration before hiding");
                    Check(balloonTitle == null, "Stowing does not send an instructional balloon.");
                    panel.DesktopPrefs.Sleeping = true;
                    var ordinaryIcon = lastIcon;
                    typeof(PetWindow).GetMethod("OnAgendaReminder", PrivateInstance).Invoke(pet,new object[] { "钟点提醒" });
                    var popup = (Window)typeof(PetWindow).GetField("reminderPopup", PrivateInstance).GetValue(pet);
                    var taskbar = (Window)typeof(PetWindow).GetField("notificationEntry", PrivateInstance).GetValue(pet);
                    Check(popup != null && popup.IsVisible && !popup.ShowActivated && !pet.IsVisible && balloonTitle == null,
                        "A stowed or resting pet shows one visible reminder even when Explorer accepts notifications.");
                    Check(taskbar.IsVisible && taskbar.ShowInTaskbar && !taskbar.ShowActivated && taskbar.WindowState == WindowState.Minimized &&
                        taskbar.TaskbarItemInfo.Overlay != null && lastIcon != ordinaryIcon,
                        "Unread reminder highlights both the taskbar and Shell_NotifyIcon without bringing a window forward.");
                    typeof(PetWindow).GetMethod("BlinkUnread", PrivateInstance).Invoke(pet, new object[] {null, EventArgs.Empty});
                    Check(taskbar.TaskbarItemInfo.Overlay == null && lastIcon == ordinaryIcon, "Red phase alternates in both Windows surfaces");
                    TrayEvent(hwnd, 0x400); TrayEvent(hwnd, 0x202); Pump(pet);
                    Check(panel.IsVisible && panel.DesktopPrefs.Sleeping && !pet.IsVisible, "Clicking a reminder opens the notebook while the pet keeps resting.");
                    Check(!taskbar.IsVisible && !popup.IsVisible && lastIcon == ordinaryIcon, "Reading the reminder dismisses both badges and its bubble.");
                    panel.Hide(); panel.DesktopPrefs.Sleeping = false;
                    present = false;
                    SendMessage(hwnd, (int)RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
                    Check(present, "Registration is repaired on a shell restart");
                    TrayEvent(hwnd, 0x7B);
                    Check(!pet.IsVisible && tray.ContextMenuStrip.Visible, "Native right-click opens the menu");
                    tray.ContextMenuStrip.Close();
                    TrayEvent(hwnd, 0x201); TrayEvent(hwnd, 0x202);
                    Check(pet.IsVisible, "Native left-button release restores the pet");
                    StowUsingMenu(pet); TrayEvent(hwnd, 0x201); TrayEvent(hwnd, 0x400);
                    Check(pet.IsVisible, "Native icon-select also restores the pet");
                    locatable = false;
                    StowUsingMenu(pet);
                    Check(present && !pet.IsVisible && TaskbarEntry(pet) != null,
                        "An acknowledged but unlocatable icon needs the taskbar recovery entry too");
                    pet.Recall(); locatable = true;
                    panel.Show(); StowUsingMenu(pet);
                    Check(!panel.IsVisible && !pet.IsVisible, "Stow hides the notebook as well");
                    tray.ContextMenuStrip.Items.Cast<Forms.ToolStripItem>().Single(i => i.Text == "叫她回来").PerformClick();
                    Check(pet.IsVisible, "Menu recall restores only the pet");
                    pet.Close(); Pump(pet);
                    Check(!pet.IsVisible && present, "WPF close preserves a system recovery entry");
                    available = present = false;
                    SendMessage(hwnd, (int)RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
                    Pump(pet);
                    Check(TaskbarEntry(pet) != null && !pet.IsVisible, "A failure after stow also produces a recovery entry");
                    typeof(PetWindow).GetMethod("OnAgendaReminder", PrivateInstance).Invoke(pet,new object[] { "托盘不可用时仍应提醒" });
                    var reminder = (Window)typeof(PetWindow).GetField("reminderPopup", PrivateInstance).GetValue(pet);
                    Check(reminder != null && reminder.IsVisible && !reminder.ShowActivated && !pet.IsVisible,
                        "No shell balloon: show a time-limited, nonactivating reminder while the pet stays hidden.");
                    reminder.Close();
                    pet.OpenPage("notices"); Pump(pet); panel.Hide();
                    pet.Recall();
                    Check(pet.IsVisible && TaskbarEntry(pet) == null, "Relaunch closes the recovery entry and restores the pet");
                    available = true;
                    pet.WindowState = WindowState.Minimized;
                    tray.EnsureRegistered();
                    TrayEvent(hwnd, 0x401);
                    Check(pet.WindowState == WindowState.Normal, "Keyboard select restores a minimized companion");
                    pet.Hide(); pet.Cleanup(); pet.Recall();
                    Check(!pet.IsVisible && !present, "Shutdown removes the shell registration and prevents late recall");
                }
                finally { pet.Cleanup(); }
                Console.WriteLine("Tray fixtures passed: registration, lost icons, Native HWND callbacks, menus, fallback and shutdown.");
            }
            finally
            {
                panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
