using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private PetStacking stacking;

        private void ToggleTopmost()
        {
            Topmost = prefs.Topmost = !prefs.Topmost;
            UpdateStacking();
            Persist();
        }

        private void UpdateStacking()
        {
            if (stacking != null) stacking.SetEnabled(IsVisible && Topmost && !cleaned);
        }

        private void RestoreStacking()
        {
            if (!IsVisible || !Topmost || cleaned || menuOpen || tray.ContextMenuStrip.Visible) return;
            stacking.Restore(PetStacking.GetForegroundWindow());
        }
    }

    // WPF stores the requested Topmost value even when the native z-order changes.
    internal sealed class PetStacking : IDisposable
    {
        private const uint ForegroundEvent = 3, SkipOwnProcess = 2;
        private const int ExtendedStyle = -20, TopmostStyle = 8;
        private const uint PreviousWindow = 3, NoResizeMoveActivateOrReorderOwner = 0x001 | 0x002 | 0x010 | 0x200;
        private static readonly IntPtr TopmostWindow = new IntPtr(-1);
        private readonly HwndSource source;
        private readonly uint ownProcess;
        private readonly Action refresh;
        private readonly WindowEventCallback changed;
        private IntPtr hook;
        private DispatcherOperation pending;
        private bool enabled;

        internal PetStacking(HwndSource source, Action refresh)
        {
            this.source = source;
            this.refresh = refresh;
            GetWindowThreadProcessId(source.Handle, out ownProcess);
            changed = OnForegroundChanged;
            source.AddHook(WindowMessage);
        }

        internal void SetEnabled(bool value)
        {
            if (value == enabled) return;
            enabled = value;
            if (enabled)
            {
                hook = SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero, changed, 0, 0, SkipOwnProcess);
                QueueRefresh();
            }
            else
            {
                if (hook != IntPtr.Zero) UnhookWinEvent(hook);
                hook = IntPtr.Zero;
                if (pending != null) pending.Abort();
                pending = null;
            }
        }

        private void OnForegroundChanged(IntPtr eventHook, uint evt, IntPtr window, int obj, int child, uint thread, uint time)
        {
            if (eventHook == hook) QueueRefresh();
        }

        private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Recover native demotion even if it happened after the new app took focus.
            const int WindowPositionChanged = 0x47;
            if (message == WindowPositionChanged && enabled && !IsNativeTopmost(hwnd)) QueueRefresh();
            return IntPtr.Zero;
        }

        internal void QueueRefresh()
        {
            if (!enabled || pending != null || source.Dispatcher.HasShutdownStarted) return;
            pending = source.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                pending = null;
                if (enabled) refresh();
            }));
        }

        internal void Restore(IntPtr foreground)
        {
            IntPtr pet = source.Handle;
            if (!enabled || pet == IntPtr.Zero || !IsWindowVisible(pet)) return;
            uint pid;
            GetWindowThreadProcessId(foreground, out pid);
            bool pinned = IsNativeTopmost(pet);
            if (pinned && (pid == ownProcess || foreground == IntPtr.Zero || !IsNativeTopmost(foreground))) return;

            // Keep any of our own floating tools above the pet. Never activate or reposition either window.
            var companionsAbovePet = new List<IntPtr>();
            bool covered = false;
            for (IntPtr w = GetWindow(pet, PreviousWindow); w != IntPtr.Zero; w = GetWindow(w, PreviousWindow))
            {
                if (w == foreground) covered = true;
                if (!IsWindowVisible(w) || !IsNativeTopmost(w)) continue;
                uint owner;
                GetWindowThreadProcessId(w, out owner);
                if (owner == ownProcess) companionsAbovePet.Add(w);
            }
            if (!pinned || covered)
            {
                RaiseWithoutFocus(pet);
                foreach (IntPtr tool in companionsAbovePet) RaiseWithoutFocus(tool);
            }
        }

        private static void RaiseWithoutFocus(IntPtr hwnd)
        {
            SetWindowPos(hwnd, TopmostWindow, 0, 0, 0, 0, NoResizeMoveActivateOrReorderOwner);
        }

        public void Dispose()
        {
            SetEnabled(false);
            source.RemoveHook(WindowMessage);
        }

        private static bool IsNativeTopmost(IntPtr hwnd)
        {
            return (GetWindowLong(hwnd, ExtendedStyle) & TopmostStyle) != 0;
        }

        private delegate void WindowEventCallback(IntPtr hook, uint evt, IntPtr window, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WindowEventCallback callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    }
}
