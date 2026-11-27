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
                uint first = InterfaceAudio.PlayToCompletion("mouse-click");
                if (first == 2 || first == 6) // MMSYSERR_BADDEVICEID / MMSYSERR_NODRIVER
                {
                    Console.WriteLine("Audio render: no default output device. Embedded WAV and input routes tested separately.");
                    return 0;
                }
                if (first != 0) throw new Exception("Opening or writing the initial click returned " + first);
                // All three sounds overlap. A global PlaySound stream would interrupt the page.
                var clock = Stopwatch.StartNew();
                var voices = new[] { "paper-page", "button-tap", "mouse-click", "button-tap" }
                    .Select(cue => Task.Factory.StartNew(() => InterfaceAudio.PlayToCompletion(cue))).ToArray();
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
