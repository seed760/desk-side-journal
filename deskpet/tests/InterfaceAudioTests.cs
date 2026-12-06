using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal static class InterfaceAudioTests
    {
        [STAThread]
        public static int Main()
        {
            try
            {
                var raw = new short[] { short.MinValue, -301, 0, 301, short.MaxValue }.SelectMany(BitConverter.GetBytes).ToArray();
                var half = InterfaceAudio.AtVolume(raw, 50);
                if (!new short[] { -16384, -150, 0, 150, 16383 }.SelectMany(BitConverter.GetBytes).SequenceEqual(half)
                    || !raw.SequenceEqual(new short[] { short.MinValue, -301, 0, 301, short.MaxValue }.SelectMany(BitConverter.GetBytes))
                    || !Object.ReferenceEquals(InterfaceAudio.AtVolume(raw, 100), raw)
                    || InterfaceAudio.AtVolume(raw, 0).Any(sample => sample != 0)
                    || InterfaceAudio.PlayToCompletion("silent", 0) != 0)
                    throw new Exception("PCM gain must scale signed samples without changing the cached master or opening a device for zero volume.");
                var fallback=AchievementSound.Load(new string[0]);
                if (fallback.Rate!=22050 || fallback.Channels!=1 || !fallback.Samples.Any(b=>b!=0))
                    throw new Exception("The original achievement cue is available without Steam.");
                var steam=AchievementSound.SteamDirectories().Select(dir=>System.IO.Path.Combine(dir,"steamui","sounds","deck_ui_achievement_toast.wav"))
                    .FirstOrDefault(System.IO.File.Exists);
                if (steam!=null) {
                    var chosen=AchievementSound.Load(AchievementSound.SteamDirectories());
                    using (var f=System.IO.File.OpenRead(steam)) {
                        var original=InterfaceAudio.ReadPcm(f);
                        if (chosen.Channels!=original.Channels || chosen.Rate!=original.Rate || !chosen.Samples.SequenceEqual(original.Samples))
                            throw new Exception("Use the locally installed Steam achievement recording at its original rate and channel count.");
                        Console.WriteLine("Local Steam achievement cue: {0} Hz, {1} channels, {2} PCM bytes.",chosen.Rate,chosen.Channels,chosen.Samples.Length);
                    }
                }
                uint first = InterfaceAudio.PlayToCompletion("mouse-click");
                if (first == 2 || first == 6) // MMSYSERR_BADDEVICEID / MMSYSERR_NODRIVER
                {
                    Console.WriteLine("Audio render: no default output device. Embedded WAV and input routes tested separately.");
                    return 0;
                }
                if (first != 0) throw new Exception("Opening or writing the initial click returned " + first);
                // All three sounds overlap. A global PlaySound stream would interrupt the page.
                var clock = Stopwatch.StartNew();
                var voices = new[] { "paper-page", "button-tap", "mouse-click", "achievement" }
                    .Select((cue, index) => Task.Factory.StartNew(() => InterfaceAudio.PlayToCompletion(cue, 25 + index * 25))).ToArray();
                if (!Task.WaitAll(voices, 9000) || voices.Any(v => v.Result != 0))
                    throw new Exception("At least one overlapping waveform failed to finish.");
                if (clock.ElapsedMilliseconds < 1300)
                    throw new Exception("The 1.52 s page turn ended prematurely during clicks.");
                Console.WriteLine("Windows audio output accepted and completed all overlapping PCM buffers.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
        }
    }
}
