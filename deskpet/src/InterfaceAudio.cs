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
        internal sealed class Clip
        {
            internal readonly byte[] Samples;
            internal readonly ushort Channels;
            internal readonly uint Rate;
            internal Clip(byte[] samples,ushort channels,uint rate) { Samples=samples; Channels=channels; Rate=rate; }
        }
        private static readonly Dictionary<string, Clip> samples = new Dictionary<string, Clip>();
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

        private static Clip Load(string cue)
        {
            lock (samples)
            {
                Clip clip;
                if (samples.TryGetValue(cue,out clip)) return clip;
                if (cue=="achievement") clip=AchievementSound.Load(AchievementSound.SteamDirectories());
                else {
                    using (var source=Art.Open("notebook."+cue+".wav")) clip=ReadPcm(source);
                }
                samples.Add(cue,clip);
                return clip;
            }
        }

        internal static Clip ReadPcm(Stream stream)
        {
            using (var reader=new BinaryReader(stream,Encoding.ASCII,true)) {
                if (stream.Length>4*1024*1024 || FourCC(reader)!="RIFF" || reader.ReadUInt32()+8L!=stream.Length ||
                    FourCC(reader)!="WAVE") throw new InvalidDataException("Invalid waveform header.");
                ushort channels=0;
                uint rate=0;
                while (stream.Position+8<=stream.Length) {
                    string type=FourCC(reader);
                    int size=reader.ReadInt32();
                    long end=stream.Position+size;
                    if (size<0 || end>stream.Length) throw new InvalidDataException("Invalid waveform chunk.");
                    if (type=="fmt " && size>=16) {
                        ushort encoding=reader.ReadUInt16();
                        channels=reader.ReadUInt16(); rate=reader.ReadUInt32();
                        uint byteRate=reader.ReadUInt32();
                        ushort alignment=reader.ReadUInt16(), bits=reader.ReadUInt16();
                        if (encoding!=1 || channels<1 || channels>2 || rate<8000 || rate>96000 ||
                            alignment!=channels*2 || bits!=16 || byteRate!=rate*alignment)
                            throw new InvalidDataException("Expected mono or stereo 16-bit PCM.");
                    }
                    if (type=="data" && channels>0 && size>0 && size%(channels*2)==0) {
                        var bytes=reader.ReadBytes(size);
                        if (bytes.Length!=size) throw new EndOfStreamException();
                        return new Clip(bytes,channels,rate);
                    }
                    stream.Position=end+(size&1);
                }
                throw new InvalidDataException("Missing PCM sound samples.");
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
            var clip=Load(cue);
            byte[] pcm = AtVolume(clip.Samples, volume);
            ushort alignment=(ushort)(clip.Channels*2);
            var format = new WaveFormat { Tag=1, Channels=clip.Channels, Rate=clip.Rate,
                BytesPerSecond=clip.Rate*alignment, Alignment=alignment, Bits=16 };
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
                        if (!signal.WaitOne(3000+(int)(1000L*pcm.Length/format.BytesPerSecond))) throw new IOException("Audio output timed out.");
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
