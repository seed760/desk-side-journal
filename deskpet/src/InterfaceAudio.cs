using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ZhihuPet
{
    internal static class InterfaceAudio
    {
        // SoundPlayer.Play() replaces the previous sound for the entire process.
        // Give each short gesture its own stream so a page turn can finish under a click.
        private static readonly Dictionary<string, byte[]> samples = new Dictionary<string, byte[]>();
        private static readonly Semaphore slots = new Semaphore(8, 8);

        internal static void Play(string cue, int volume)
        {
            if (volume <= 0 || !slots.WaitOne(0)) return;
            ThreadPool.QueueUserWorkItem(delegate {
                try
                {
                    uint result = PlayToCompletion(cue, volume);
                    if (result != 0) Report(cue, "waveOut error " + result);
                }
                catch (IOException ex) { Report(cue, ex.Message); }
                catch (InvalidDataException ex) { Report(cue, ex.Message); }
                finally { slots.Release(); }
            });
        }

        private static void Report(string cue, string message)
        {
            foreach (TraceListener listener in Trace.Listeners)
                listener.WriteLine("DeskPet audio (" + cue + "): " + message);
        }

        private static byte[] Load(string cue)
        {
            lock (samples)
            {
                byte[] data;
                if (samples.TryGetValue(cue, out data)) return data;
                using (var reader = new BinaryReader(Art.Open("notebook." + cue + ".wav")))
                {
                    if (FourCC(reader) != "RIFF" || reader.ReadUInt32() + 8L != reader.BaseStream.Length ||
                        FourCC(reader) != "WAVE") throw new InvalidDataException("Invalid waveform header.");
                    bool format = false;
                    while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
                    {
                        string type = FourCC(reader);
                        int size = reader.ReadInt32();
                        long end = reader.BaseStream.Position + size;
                        if (size < 0 || end > reader.BaseStream.Length) throw new InvalidDataException("Invalid waveform chunk.");
                        if (type == "fmt " && size >= 16)
                            format = reader.ReadUInt16() == 1 && reader.ReadUInt16() == 1 &&
                                reader.ReadUInt32() == 22050 && reader.ReadUInt32() == 44100 &&
                                reader.ReadUInt16() == 2 && reader.ReadUInt16() == 16;
                        if (type == "data" && format && size > 0 && size % 2 == 0)
                        {
                            data = reader.ReadBytes(size);
                            samples.Add(cue, data);
                            return data;
                        }
                        reader.BaseStream.Position = end + (size & 1);
                    }
                    throw new InvalidDataException("Expected mono 22,050 Hz 16-bit PCM.");
                }
            }
        }

        private static string FourCC(BinaryReader reader) { return Encoding.ASCII.GetString(reader.ReadBytes(4)); }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormat
        {
            public ushort Tag, Channels;
            public uint Rate, BytesPerSecond;
            public ushort Alignment, Bits, Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public IntPtr Data;
            public uint Size, Recorded;
            public UIntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        private const uint Mapper = UInt32.MaxValue, CallbackEvent = 0x50000, StillPlaying = 33;
        private const int Done = 1;
        private static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(WaveHeader));
        private static readonly int FlagsOffset = Marshal.OffsetOf(typeof(WaveHeader), "Flags").ToInt32();
        [DllImport("winmm.dll")] private static extern uint waveOutOpen(out IntPtr output, uint device, ref WaveFormat format,
            IntPtr callback, UIntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(IntPtr output, IntPtr header, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutWrite(IntPtr output, IntPtr header, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(IntPtr output, IntPtr header, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutReset(IntPtr output);
        [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr output);

        // Scale a private buffer for this voice; overlapping cues can share the original recording.
        internal static byte[] AtVolume(byte[] source, int percent)
        {
            if (percent >= 100) return source;
            var scaled = new byte[source.Length];
            if (percent <= 0) return scaled;
            for (int i = 0; i < source.Length; i += 2)
            {
                short sample = unchecked((short)(source[i] | source[i + 1] << 8));
                int value = sample * percent / 100;
                scaled[i] = unchecked((byte)value);
                scaled[i + 1] = unchecked((byte)(value >> 8));
            }
            return scaled;
        }

        internal static uint PlayToCompletion(string cue, int volume = 100)
        {
            if (volume <= 0) return 0;
            byte[] pcm = AtVolume(Load(cue), volume);
            var format = new WaveFormat { Tag = 1, Channels = 1, Rate = 22050, BytesPerSecond = 44100, Alignment = 2, Bits = 16 };
            using (var signal = new AutoResetEvent(false))
            {
                IntPtr output;
                uint result = waveOutOpen(out output, Mapper, ref format, signal.SafeWaitHandle.DangerousGetHandle(), UIntPtr.Zero, CallbackEvent);
                if (result != 0) return result;
                var pinned = new GCHandle();
                IntPtr header = IntPtr.Zero;
                bool prepared = false;
                try
                {
                    pinned = GCHandle.Alloc(pcm, GCHandleType.Pinned);
                    header = Marshal.AllocHGlobal((int)HeaderSize);
                    Marshal.StructureToPtr(new WaveHeader { Data = pinned.AddrOfPinnedObject(), Size = (uint)pcm.Length }, header, false);
                    result = waveOutPrepareHeader(output, header, HeaderSize);
                    if (result != 0) return result;
                    prepared = true;
                    result = waveOutWrite(output, header, HeaderSize);
                    if (result != 0) return result;
                    // WOM_OPEN can wake this event as well. Only WHDR_DONE returns the buffer.
                    while ((Marshal.ReadInt32(header, FlagsOffset) & Done) == 0)
                        if (!signal.WaitOne(3000)) throw new IOException("Audio output timed out.");
                    return 0;
                }
                finally
                {
                    if (prepared)
                    {
                        // On device loss or timeout the driver may still own this pinned buffer.
                        while (waveOutUnprepareHeader(output, header, HeaderSize) == StillPlaying)
                        {
                            waveOutReset(output);
                            signal.WaitOne(30);
                        }
                    }
                    waveOutClose(output);
                    if (header != IntPtr.Zero) Marshal.FreeHGlobal(header);
                    if (pinned.IsAllocated) pinned.Free();
                }
            }
        }
    }
}
