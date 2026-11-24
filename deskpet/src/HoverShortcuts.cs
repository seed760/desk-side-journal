using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ZhihuPet
{
    // Windows owns the key dispatch only while the pointer rests on the pet.
    // We inspect focus metadata only; keyboard hooks and raw input are unnecessary.
    internal sealed class HoverShortcuts : IDisposable
    {
        internal static readonly int[] Keys = { 'L', 'D', 'F', 'G', 'W', 'Z', 0x1B };
        const int FirstId = 0x4520, HotKeyMessage = 0x0312;
        const uint NoRepeat = 0x4000;
        readonly HwndSource source;
        readonly Action<int> execute;
        readonly Func<bool> eligible;
        readonly Action bindingChanged;
        readonly HashSet<int> registered = new HashSet<int>();
        readonly WinEventCallback focusChanged;
        IntPtr foregroundHook, focusHook, checkedWindow, checkedFocus;
        bool active, attempted, probing, disposed;
        int generation;

        internal HoverShortcuts(HwndSource source, Func<bool> eligible, Action<int> execute, Action bindingChanged)
        {
            this.source = source;
            this.eligible = eligible;
            this.execute = execute;
            this.bindingChanged = bindingChanged;
            focusChanged = FocusChanged;
            source.AddHook(WindowMessage);
        }

        internal bool Available(int key) { return registered.Contains(key); }
        internal void SetActive(bool enable)
        {
            if (disposed || active == enable) return;
            active = enable;
            if (enable)
            {
                // Only two focus notifications, and only during a live hover.
                foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, focusChanged, 0, 0, 0);
                focusHook = SetWinEventHook(0x8005, 0x8005, IntPtr.Zero, focusChanged, 0, 0, 0);
                Refresh();
            }
            else
            {
                if (foregroundHook != IntPtr.Zero) UnhookWinEvent(foregroundHook);
                if (focusHook != IntPtr.Zero) UnhookWinEvent(focusHook);
                foregroundHook = focusHook = IntPtr.Zero;
                ResetFocus();
            }
        }

        void FocusChanged(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint timestamp)
        {
            if (!active || disposed || source.Dispatcher.HasShutdownStarted) return;
            if (evt == 0x8005 && window != IntPtr.Zero && GetAncestor(window, 2) != GetForegroundWindow()) return;
            ResetFocus();
            source.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(Refresh));
        }

        void ResetFocus()
        {
            generation++;
            checkedWindow = checkedFocus = IntPtr.Zero;
            attempted = false;
            Release();
        }

        void Release()
        {
            if (registered.Count == 0) return;
            foreach (int key in registered) UnregisterHotKey(source.Handle, FirstId + key);
            registered.Clear();
            bindingChanged();
        }

        bool ProbeNative(out IntPtr window, out IntPtr focus)
        {
            window = GetForegroundWindow();
            focus = IntPtr.Zero;
            if (window == IntPtr.Zero || !eligible() || !PointerOverHandle(source.Handle)) return false;
            uint pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            var info = new GuiThreadInfo { size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (thread == 0 || !GetGUIThreadInfo(thread, ref info) || info.caret != IntPtr.Zero ||
                (info.flags & 0x1e) != 0) return false;
            focus = info.focus;
            if (focus == IntPtr.Zero && IsDesktopShell(window)) focus = window;
            return focus != IntPtr.Zero;
        }

        // Called by the pet's existing movement timer for caret/menu transitions.
        internal void Refresh()
        {
            if (!active || disposed) return;
            IntPtr window, focus;
            if (focusHook == IntPtr.Zero || foregroundHook == IntPtr.Zero || !ProbeNative(out window, out focus))
            {
                if (attempted || checkedWindow != IntPtr.Zero) ResetFocus();
                return;
            }
            if (window != checkedWindow || focus != checkedFocus)
            {
                ResetFocus();
                checkedWindow = window;
                checkedFocus = focus;
            }
            if (attempted || probing) return;
            // Cross-process accessibility providers may be slow. Never query them on the WPF thread.
            int request = generation;
            attempted = probing = true;
            Task.Run(() => FocusedControlAllowsLetters(window)).ContinueWith(task =>
            {
                if (source.Dispatcher.HasShutdownStarted) return;
                source.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
                {
                    probing = false;
                    if (!active || disposed) return;
                    if (request != generation) { Refresh(); return; }
                    IntPtr now, nowFocus;
                    if (task.Status != TaskStatus.RanToCompletion || !task.Result ||
                        !ProbeNative(out now, out nowFocus) || now != window || nowFocus != focus) return;
                    foreach (int key in Keys)
                        if (RegisterHotKey(source.Handle, FirstId + key, NoRepeat, (uint)key)) registered.Add(key);
                    bindingChanged();
                }));
            });
        }

        static bool FocusedControlAllowsLetters(IntPtr foreground)
        {
            try
            {
                // The shell desktop has no edit focus while not renaming a file.
                // GUIThreadInfo's native caret guard still applies to Explorer's rename field.
                bool desktop = IsDesktopShell(foreground);
                AutomationElement element = AutomationElement.FocusedElement;
                if (element == null) return desktop;
                var type = element.Current.ControlType;
                if (element.Current.IsPassword || IsInputType(type)) return false;
                object pattern;
                if (element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) &&
                    !((ValuePattern)pattern).Current.IsReadOnly) return false;
                if (type == ControlType.Document || type == ControlType.Custom || type == ControlType.Pane)
                {
                    if (!element.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return desktop;
                    object readOnly = ((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                    return readOnly is bool && (bool)readOnly;
                }
                return IsNonEditor(type);
            }
            catch (Exception) { return false; } // Unknown or inaccessible focus: clickable commands remain available.
        }

        static bool IsDesktopShell(IntPtr window)
        {
            var name = new StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            string value = name.ToString();
            return value == "Progman" || value == "WorkerW";
        }

        static bool IsInputType(ControlType type)
        {
            return type == ControlType.Edit || type == ControlType.ComboBox || type == ControlType.Spinner;
        }

        static bool IsNonEditor(ControlType type)
        {
            return type == ControlType.Button || type == ControlType.CheckBox || type == ControlType.RadioButton ||
                type == ControlType.Window || type == ControlType.List || type == ControlType.ListItem ||
                type == ControlType.Tree || type == ControlType.TreeItem || type == ControlType.TabItem ||
                type == ControlType.Hyperlink || type == ControlType.Text || type == ControlType.ToolBar;
        }

        IntPtr WindowMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg != HotKeyMessage || !active || disposed) return IntPtr.Zero;
            int key = wp.ToInt32() - FirstId;
            if (!registered.Contains(key)) return IntPtr.Zero;
            handled = true;
            IntPtr window, focus;
            if (ProbeNative(out window, out focus) && window == checkedWindow && focus == checkedFocus)
                execute(key);
            else ResetFocus();
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            SetActive(false);
            disposed = true;
            source.RemoveHook(WindowMessage);
        }

        internal static bool PointerOverHandle(IntPtr handle)
        {
            NativePoint point;
            return handle != IntPtr.Zero && GetCursorPos(out point) && WindowFromPoint(point) == handle;
        }

        [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int x, y, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo
        {
            public uint size, flags;
            public IntPtr active, focus, capture, menuOwner, moveSize, caret;
            public NativeRect rect;
        }
        delegate void WinEventCallback(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint timestamp);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint pt);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flag);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int length);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventCallback handler, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    }
}
