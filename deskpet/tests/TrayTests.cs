using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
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
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
        private const string FixtureAppId = "ZhihuDeskPet.UnreadBadge.Fixture";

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

        private static void DeliverDue(DeskPanel panel, string directory, params string[] titles)
        {
            var agenda = (AgendaView)typeof(DeskPanel).GetField("agenda", PrivateInstance).GetValue(panel);
            var store = new AgendaStore(directory);
            var now = DateTimeOffset.Now;
            Func<List<AgendaItem>> add = () => store.AddRange(titles.Select(t =>
                new AgendaDraft { Title = t, Due = now.AddMinutes(-1) }), now.AddMinutes(-2));
            typeof(AgendaView).GetMethod("TryUpdate", PrivateInstance).Invoke(agenda, new object[] { add, false });
            typeof(AgendaView).GetMethod("CheckReminders", PrivateInstance).Invoke(agenda, null);
        }

        private static void CheckNativeBadge(Window window, int expected)
        {
            var handle = SendMessage(new WindowInteropHelper(window).Handle, 0x007F, new IntPtr(1), IntPtr.Zero); // WM_GETICON, ICON_BIG
            Check(handle != IntPtr.Zero, "Taskbar window has a native HICON");
            using (var borrowed = System.Drawing.Icon.FromHandle(handle))
            using (var bitmap = borrowed.ToBitmap())
            {
                int red = 0, white = 0;
                for (int x = bitmap.Width / 2; x < bitmap.Width; ++x)
                    for (int y = 0; y < bitmap.Height / 2; ++y)
                    {
                        var c = bitmap.GetPixel(x, y);
                        if (c.R > 170 && c.G < 90 && c.B < 125) red++;
                        if (c.R > 240 && c.G > 240 && c.B > 240) white++;
                    }
                Check(red > bitmap.Width * bitmap.Height / 20 && white > 0,
                    "Actual HWND icon has red badge and white lettering in its upper right corner");
                string previews = Environment.GetEnvironmentVariable("ZHIHUDESKPET_BADGE_PREVIEWS");
                if (!String.IsNullOrEmpty(previews))
                    bitmap.Save(Path.Combine(previews, "taskbar-hwnd-" + expected + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private static void CaptureExplorerButton(Window window)
        {
            var previews = Environment.GetEnvironmentVariable("ZHIHUDESKPET_BADGE_PREVIEWS");
            var shell = FindWindow("Shell_TrayWnd", null);
            if (String.IsNullOrEmpty(previews) || shell == IntPtr.Zero) return;
            // A real Shell button may be absent on hosted desktops. Only take a crop if Explorer
            // identifies this exact fixture's task, without recording other applications.
            var taskbar = AutomationElement.FromHandle(shell);
            var end = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < end)
            {
                window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                var buttons = taskbar.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                foreach (AutomationElement button in buttons)
                {
                    var target = button.Current;
                    if (target.IsOffscreen || !((target.Name ?? "").StartsWith(window.Title, StringComparison.Ordinal) ||
                        (target.AutomationId ?? "").IndexOf(FixtureAppId, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    var r = target.BoundingRectangle;
                    if (r.Width < 16 || r.Height < 16 || r.Width > 280 || r.Height > 100) continue;
                    using (var bitmap = new System.Drawing.Bitmap((int)r.Width, (int)r.Height))
                    using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                    {
                        graphics.CopyFromScreen((int)r.X, (int)r.Y, 0, 0, bitmap.Size);
                        bitmap.Save(Path.Combine(previews, "explorer-taskbar-button.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Console.WriteLine("Captured the matching fixture button directly from Explorer.");
                    return;
                }
                System.Threading.Thread.Sleep(150);
            }
            Console.WriteLine("Explorer did not expose a matching on-screen taskbar button for capture.");
        }

        private static void Run()
        {
            if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("ZHIHUDESKPET_BADGE_PREVIEWS")))
                SetCurrentProcessExplicitAppUserModelID(FixtureAppId);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-tray-" + Guid.NewGuid().ToString("N"));
            var service = new CompanionService("test", data);
            var panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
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
                string tip = null;
                IntPtr lastIcon = IntPtr.Zero;
                DesktopTray.ShellOperation shell = delegate(uint operation, ref DesktopTray.IconData value) {
                    if (operation == 2) { present = false; return true; }
                    if (!available) return false;
                    if ((value.Flags & 2) != 0) { lastIcon = value.Icon; tip = value.Tip; }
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
                    DeliverDue(panel, data, "钟点提醒", "交报告");
                    var popup = (Window)typeof(PetWindow).GetField("reminderPopup", PrivateInstance).GetValue(pet);
                    var taskbar = (Window)typeof(PetWindow).GetField("notificationEntry", PrivateInstance).GetValue(pet);
                    Check(popup != null && popup.IsVisible && !popup.ShowActivated && !pet.IsVisible && balloonTitle == null,
                        "A stowed or resting pet shows one visible reminder even when Explorer accepts notifications.");
                    Check(taskbar.IsVisible && taskbar.ShowInTaskbar && !taskbar.ShowActivated && taskbar.WindowState == WindowState.Minimized &&
                        (DesktopTray.HasDesktopTaskbar() ? taskbar.TaskbarItemInfo != null && taskbar.TaskbarItemInfo.Overlay != null :
                            taskbar.TaskbarItemInfo == null) && lastIcon != ordinaryIcon && tip.Contains("2 条未读"),
                        "Unread reminder highlights both the taskbar and Shell_NotifyIcon without bringing a window forward.");
                    CheckNativeBadge(taskbar, 2);
                    CaptureExplorerButton(taskbar);
                    var lastingIcon = lastIcon;
                    present = false;
                    SendMessage(hwnd, (int)RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
                    Check(taskbar.Icon == UnreadBadge.WindowIcon(2) && lastIcon == lastingIcon && tip.Contains("2 条未读"),
                        "Two tasks stay badged while stowed, including a fresh Explorer registration");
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
                    DeliverDue(panel, data, "托盘不可用时仍应提醒");
                    var reminder = (Window)typeof(PetWindow).GetField("reminderPopup", PrivateInstance).GetValue(pet);
                    Check(reminder != null && reminder.IsVisible && !reminder.ShowActivated && !pet.IsVisible,
                        "No shell balloon: show a time-limited, nonactivating reminder while the pet stays hidden.");
                    CheckNativeBadge(TaskbarEntry(pet), 1);
                    reminder.Close();
                    service.SendAsync("记住：上次我们给看山折了一把小纸伞",System.Threading.CancellationToken.None).GetAwaiter().GetResult();
                    service.SaveProfile(null,"本地测试","http://127.0.0.1:10101/v1","test-model","",true);
                    var letterTime = DateTime.UtcNow.AddMinutes(3);
                    var seed = service.ReserveQuietLetter(letterTime);
                    string body = "看山那把纸伞。\n我还记得。";
                    Check(service.DeliverLetter(seed.Persona, null, null, body, seed.Receipt, letterTime, seed) == LetterDelivery.Added,
                        "One durable multi-part letter delivered with a real receipt");
                    Pump(pet);
                    Check(TaskbarEntry(pet).Icon == UnreadBadge.WindowIcon(2) &&
                        new CompanionService("restart", data).CountUnreadLetters(false) == 1,
                        "A two-bubble letter increments the badge once and persists across a restart");
                    pet.OpenPage("notices"); Pump(pet); panel.Hide();
                    Check(service.CountUnreadLetters(false) == 1 && new AgendaStore(data).Read().All(i => !i.NoticeHours.HasValue || i.NoticeViewed),
                        "Opening reminders acknowledges tasks durably and preserves the letter");
                    panel.ShowInTaskbar = true;
                    panel.Navigate("focus"); panel.Show(); Pump(pet);
                    CheckNativeBadge(panel, 1);
                    Check(panel.Icon == UnreadBadge.WindowIcon(1), "The actual journal receives the remaining badge");
                    pet.OpenPage("history"); Pump(pet);
                    Check(service.CountUnreadLetters(false) == 0 && panel.Icon == Art.Portrait &&
                        (panel.TaskbarItemInfo == null || panel.TaskbarItemInfo.Overlay == null),
                        "Opening the conversation clears the last badge and restores the original HWND artwork");
                    DeliverDue(panel, data, Enumerable.Range(1, 10).Select(i => "排程 " + i).ToArray());
                    Check(panel.Icon == UnreadBadge.WindowIcon(47) && (!DesktopTray.HasDesktopTaskbar() ||
                        panel.TaskbarItemInfo.Description.Contains("10 条未读")),
                        "Ten tasks use a legible 9+ badge at small sizes and preserve the exact accessible count");
                    CheckNativeBadge(panel, 10);
                    pet.OpenPage("notices"); Pump(pet);
                    panel.Hide();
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
