using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal sealed class DesktopTray : IDisposable
    {
        internal const int CallbackMessage = 0x8000 + 73;
        internal const int IconId = 1;
        private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
        private const uint Message = 1, IconFlag = 2, Tip = 4, Info = 16, ShowTip = 128;
        private readonly Action recall, lost;
        private Action openNotice;
        private readonly Icon icon, unreadIcon;
        private readonly DispatcherTimer check = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private HwndSource source;
        private string tip;
        private bool registered, version4, disposed, red;
        private int lastMouseCallback, lastMouseCallbackAt;
        internal readonly Forms.ContextMenuStrip ContextMenuStrip;
        internal delegate bool ShellOperation(uint operation, ref IconData data);
        private readonly ShellOperation notify;
        private readonly Func<IntPtr, bool> locate;

        internal DesktopTray(Forms.ContextMenuStrip menu, string title, Action recall, Action lost,
            ShellOperation shell = null, Func<IntPtr, bool> locate = null)
        {
            this.recall = recall;
            this.lost = lost;
            ContextMenuStrip = menu;
            notify = shell ?? NativeNotify;
            this.locate = locate ?? HasShellPosition;
            tip = title;
            var size = Forms.SystemInformation.SmallIconSize;
            using (var stream = Art.Open("pet.tray"))
            using (var resource = new Icon(stream, size))
                icon = (Icon)resource.Clone();
            using (var bitmap = icon.ToBitmap())
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    int d = Math.Max(8, bitmap.Width * 3 / 5);
                    graphics.FillEllipse(Brushes.White, bitmap.Width - d, 0, d, d);
                    graphics.FillEllipse(Brushes.Crimson, bitmap.Width - d + 1, 1, d - 2, d - 2);
                }
                var h = bitmap.GetHicon();
                try { using (var borrowed = Icon.FromHandle(h)) unreadIcon = (Icon)borrowed.Clone(); }
                finally { DestroyIcon(h); }
            }
            check.Tick += delegate { if (!CanRecoverFromTray()) lost(); };
        }

        internal void Attach(HwndSource window)
        {
            source = window;
            source.AddHook(WindowMessage);
            EnsureRegistered();
        }

        internal void SetStowed(bool stowed, string title)
        {
            tip = stowed ? "知乎娘已收起" : title;
            if (registered) EnsureRegistered();
            if (stowed && !disposed) check.Start(); else check.Stop();
        }

        internal bool EnsureRegistered()
        {
            if (disposed || source == null) return false;
            var data = Data(Message | IconFlag | Tip | ShowTip);
            if (registered && notify(Modify, ref data)) return true;
            // Explorer can drop an icon while its owner and the WPF window are both still alive.
            // An explicit acknowledgement is required before hiding the last visible window.
            registered = notify(Add, ref data) || notify(Modify, ref data);
            if (registered)
            {
                data.Version = 4;
                version4 = notify(SetVersion, ref data);
            }
            return registered;
        }

        internal bool CanRecoverFromTray()
        {
            return EnsureRegistered() && locate(source.Handle);
        }

        internal void SetUnreadPhase(bool highlighted)
        {
            if (red == highlighted || disposed) return;
            red = highlighted;
            if (source != null) EnsureRegistered();
        }

        internal static bool HasShellPosition(IntPtr hwnd)
        {
            var id = new IconIdentifier { Size = (uint)Marshal.SizeOf(typeof(IconIdentifier)), Window = hwnd, Id = IconId };
            IconRect rect;
            return Shell_NotifyIconGetRect(ref id, out rect) >= 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        internal bool ShowNotice(string title, string message, Action onClick = null)
        {
            if (!registered || disposed) return false;
            var data = Data(Info);
            data.InfoTitle = title.Length > 63 ? title.Substring(0, 63) : title;
            data.InfoText = message.Length > 255 ? message.Substring(0, 255) : message;
            data.InfoFlags = 1;
            bool displayed = notify(Modify, ref data);
            if (displayed) openNotice = onClick;
            return displayed;
        }

        private IconData Data(uint flags)
        {
            return new IconData { Size = (uint)Marshal.SizeOf(typeof(IconData)), Window = source.Handle,
                Id = IconId, Flags = flags, Callback = CallbackMessage, Icon = (red ? unreadIcon : icon).Handle, Tip = tip };
        }

        private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (disposed) return IntPtr.Zero;
            if (message == taskbarCreated)
            {
                registered = false;
                if (check.IsEnabled) { if (!CanRecoverFromTray()) lost(); }
                else EnsureRegistered();
                return IntPtr.Zero;
            }
            if (message != CallbackMessage) return IntPtr.Zero;
            long payload = lParam.ToInt64();
            if ((version4 ? (payload >> 16) & 0xffff : wParam.ToInt64()) != IconId) return IntPtr.Zero;
            int evt = (int)(payload & 0xffff);
            handled = true;
            const int select = 0x400, keySelect = 0x401, balloonClick = 0x405;
            if (evt == balloonClick) (openNotice ?? recall)();
            else if (evt == keySelect) recall();
            else if (evt == select || evt == 0x202)
            {
                // Some shells emit both WM_LBUTTONUP and NIN_SELECT for one gesture.
                // Preserve either callback by itself, including the legacy mouse route.
                int now = Environment.TickCount;
                if (version4 && lastMouseCallback != 0 && evt != lastMouseCallback &&
                    unchecked((uint)(now - lastMouseCallbackAt)) < 350)
                    lastMouseCallback = 0;
                else
                {
                    lastMouseCallback = evt;
                    recall();
                    // Opening a cold journal may take longer than a double click. Its
                    // companion callback is queued until we return from navigation.
                    lastMouseCallbackAt = Environment.TickCount;
                }
            }
            else if (evt == 0x201) lastMouseCallback = 0; // A new physical press starts another gesture.
            if ((version4 && evt == 0x7B) || (!version4 && evt == 0x205))
            {
                long pos = wParam.ToInt64();
                var anchor = version4 ? new Point((short)pos, (short)(pos >> 16)) : Forms.Cursor.Position;
                if (anchor == new Point(-1,-1)) anchor = Forms.Cursor.Position;
                ContextMenuStrip.Show(anchor);
                SetForegroundWindow(ContextMenuStrip.Handle);
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            check.Stop();
            if (source != null)
            {
                if (registered) { var data = Data(0); notify(Delete, ref data); }
                source.RemoveHook(WindowMessage);
            }
            ContextMenuStrip.Dispose();
            icon.Dispose();
            unreadIcon.Dispose();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct IconData
        {
            internal uint Size;
            internal IntPtr Window;
            internal uint Id, Flags, Callback;
            internal IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
            internal uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string InfoText;
            internal uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
            internal uint InfoFlags;
            internal Guid Guid;
            internal IntPtr BalloonIcon;
        }

        [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeNotify(uint operation, ref IconData data);
        [StructLayout(LayoutKind.Sequential)]
        private struct IconIdentifier { internal uint Size; internal IntPtr Window; internal uint Id; internal Guid Guid; }
        [StructLayout(LayoutKind.Sequential)]
        private struct IconRect { internal int Left, Top, Right, Bottom; }
        [DllImport("shell32.dll")]
        private static extern int Shell_NotifyIconGetRect(ref IconIdentifier id, out IconRect rectangle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr iconHandle);
    }
}
