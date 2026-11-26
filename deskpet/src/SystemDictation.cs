using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private WrapPanel dictationActions;
        private TextBox systemDictationEditor;
        private TextBlock finishSystemTyping;
        private Func<IntPtr, bool> openVoiceTyping = WindowsVoiceTyping.Open;

        private WrapPanel CreateDictationActions()
        {
            if (systemDictationEditor != null) chatError = "";
            systemDictationEditor = null;
            dictationActions = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 1, 0, 4) };
            dictationActions.Children.Add(VoiceLink("系统听写（微软在线）", UseSystemDictation));
            dictationActions.Children.Add(VoiceLink("输入设备", delegate { OpenMicSettings("sound"); }));
            dictationActions.Children.Add(VoiceLink("麦克风权限", delegate { OpenMicSettings("privacy-microphone"); }));
            finishSystemTyping = VoiceLink("恢复回车发送", FinishSystemDictation);
            dictationActions.Children.Add(finishSystemTyping);
            return dictationActions;
        }

        private static TextBlock VoiceLink(string title, Action click)
        {
            var link = new Hyperlink(new Run(title)) { Foreground = Paper.Blue };
            link.Click += delegate { click(); };
            var line = new TextBlock { FontSize = 11, Margin = new Thickness(2, 1, 6, 1) };
            line.Inlines.Add(link); return line;
        }

        private void RefreshDictationActions()
        {
            if (dictationActions == null) return;
            bool system = systemDictationEditor != null && systemDictationEditor == composer;
            foreach (UIElement action in dictationActions.Children)
                action.Visibility = (action == finishSystemTyping) == system ? Visibility.Visible : Visibility.Collapsed;
            dictationActions.Visibility = !listening && sending == null && (system || VoiceInput.OffersDeviceHelp(chatError))
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void FinishSystemDictation()
        {
            systemDictationEditor = null;
            chatError = ""; FillConversation();
            if (composer != null) composer.Focus();
        }

        private ContextMenu MakeVoiceMenu()
        {
            var menu = new ContextMenu();
            var local = new MenuItem { Header = "使用本机中文听写" };
            local.Click += delegate {
                if (composer == null || sending != null || !AllowDictation() || !SaveVoiceChoice(false)) return;
                EndListening(); ToggleListening();
            }; menu.Items.Add(local);
            var system = new MenuItem { Header = "使用 Windows 语音键入（微软在线）" };
            system.Click += delegate { UseSystemDictation(); }; menu.Items.Add(system);
            var devices = new MenuItem { Header = "选择 Windows 输入设备" };
            devices.Click += delegate { OpenMicSettings("sound"); }; menu.Items.Add(devices);
            return menu;
        }

        private void OpenMicSettings(string page)
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true }); }
            catch (Win32Exception) { chatError = "请在 Windows 设置中搜索「麦克风」。"; FillConversation(); }
        }

        private void UseSystemDictation()
        {
            if (quitting || currentPage != "chat" || composer == null || sending != null ||
                !AllowDictation() || !SaveVoiceChoice(true)) return;
            StartSystemDictation();
        }

        private bool SaveVoiceChoice(bool system)
        {
            try { Permissions.PreferSystemTyping = system; return true; }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                chatError = "未能保存听写方式，请检查项目数据目录。"; FillConversation(); return false;
            }
        }

        private void StartSystemDictation()
        {
            EndListening();
            var input = composer;
            var window = Window.GetWindow(input);
            // A context menu has a separate HWND. Wait until it closes before focusing the actual draft.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                if (quitting || input != composer || sending != null || window == null || !window.IsVisible) return;
                systemDictationEditor = input;
                bool active = window.IsActive && input.Focus() && Keyboard.Focus(input) == input;
                bool started = active && openVoiceTyping(new WindowInteropHelper(window).Handle);
                chatError = started ? "系统语音键入已唤起。核对文字后点发送。" : "点输入框后按 Win + H 开始系统听写，核对后点发送。";
                FillConversation();
            }));
        }
    }

    // Win+H is the supported entry point for Windows voice typing in a focused editable control.
    internal static class WindowsVoiceTyping
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Explicit)]
        private struct InputData { [FieldOffset(0)] public KeyInput Key; [FieldOffset(0)] public MouseInput Mouse; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Input { public uint Type; public InputData Data; }

        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        private static Input Key(ushort value, bool release)
        {
            return new Input { Type = 1, Data = new InputData { Key = new KeyInput { Key = value, Flags = release ? 2u : 0u } } };
        }
        internal static bool Open(IntPtr expectedForeground)
        {
            if (expectedForeground == IntPtr.Zero || Keyboard.Modifiers != ModifierKeys.None ||
                (GetAsyncKeyState(0x48) & 0x8000) != 0 || PetStacking.GetForegroundWindow() != expectedForeground) return false;
            var shortcut = new[] { Key(0x5b, false), Key(0x48, false), Key(0x48, true), Key(0x5b, true) };
            return SendInput(4, shortcut, Marshal.SizeOf(typeof(Input))) == 4;
        }
    }
}
