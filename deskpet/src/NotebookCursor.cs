using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace ZhihuPet
{
    internal static class NotebookCursor
    {
        // WPF's stream cursor first writes a temporary file. Load the selected native RT_CURSOR
        // bitmap directly so the portable app also works with a read-only system temp directory.
        internal static Cursor Load(string name, Cursor fallback)
        {
            using (var input = new BinaryReader(Art.Open("notebook." + name)))
            {
                if (input.ReadUInt16() != 0 || input.ReadUInt16() != 2) return fallback;
                int count = input.ReadUInt16();
                int requested = Math.Max(16, GetSystemMetrics(13)); // SM_CXCURSOR honors the Windows pointer size.
                int closest = Int32.MaxValue, offset = 0, length = 0, hotspotX = 0, hotspotY = 0;
                for (int i = 0; i < count; i++)
                {
                    int width = input.ReadByte(); input.ReadByte(); input.ReadUInt16();
                    int x = input.ReadUInt16(), y = input.ReadUInt16();
                    int bytes = input.ReadInt32(), at = input.ReadInt32();
                    int distance = Math.Abs(width - requested);
                    if (distance > closest) continue;
                    closest = distance; offset = at; length = bytes; hotspotX = x; hotspotY = y;
                }
                if (length <= 0 || offset < 6 + count * 16 || (long)offset + length > input.BaseStream.Length) return fallback;
                var resource = new byte[length + 4];
                resource[0] = (byte)hotspotX; resource[1] = (byte)(hotspotX >> 8);
                resource[2] = (byte)hotspotY; resource[3] = (byte)(hotspotY >> 8);
                input.BaseStream.Position = offset;
                int read = 0;
                while (read < length)
                {
                    int n = input.Read(resource, 4 + read, length - read);
                    if (n == 0) return fallback;
                    read += n;
                }
                var native = CreateIconFromResourceEx(resource, resource.Length, false, 0x00030000, requested, requested, 0);
                if (native.IsInvalid) { native.Dispose(); return fallback; }
                return CursorInteropHelper.Create(native);
            }
        }

        private sealed class CursorHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            internal CursorHandle() : base(true) { }
            protected override bool ReleaseHandle() { return DestroyCursor(handle); }
        }
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("user32.dll")] private static extern CursorHandle CreateIconFromResourceEx(
            byte[] resource, int length, bool icon, uint version, int width, int height, uint flags);
    }
}
