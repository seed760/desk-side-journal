using System;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Threading;

namespace ZhihuPet
{
    internal static class MicrophoneTests
    {
        // Exercise all production callbacks without ever selecting a physical input device.
        private static string Dictate(Action<SpeechRecognitionEngine> bind, bool expectError)
        {
            using (var done = new ManualResetEvent(false))
            using (var voice = new VoiceInput(bind))
            {
                string words = null, failure = null;
                voice.Start(text => { words = text; done.Set(); }, error => { failure = error; done.Set(); });
                if (!done.WaitOne(TimeSpan.FromSeconds(26))) throw new Exception("No dictation callback.");
                if (expectError != (failure != null)) throw new Exception("Unexpected dictation outcome: " + (failure ?? words));
                return failure ?? words;
            }
        }

        public static int Main()
        {
            try
            {
                var recognizer = VoiceInput.ChineseRecognizer();
                if (recognizer == null) return CheckUnavailable(VoiceInput.NoRecognizer);
                try { using (var installed = new SpeechRecognitionEngine(recognizer.Id)) { } }
                catch (UnauthorizedAccessException) { return CheckUnavailable(); }
                catch (ArgumentException) { return CheckUnavailable(); }
                catch (PlatformNotSupportedException) { return CheckUnavailable(); }
                if (Dictate(engine => { throw new InvalidOperationException("Unavailable device"); }, true) != VoiceInput.NoMicrophone)
                    throw new Exception("An unavailable input should offer microphone settings.");
                using (var synth = new SpeechSynthesizer())
                using (var wave = new MemoryStream())
                {
                    var installedVoice = synth.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.Equals(recognizer.Culture));
                    if (installedVoice == null) { Console.WriteLine("No matching installed TTS voice; skipped audio round trip."); return 0; }
                    synth.SelectVoice(installedVoice.VoiceInfo.Name);
                    synth.SetOutputToWaveStream(wave); synth.Speak("今天的天气怎么样"); synth.SetOutputToNull();
                    wave.Position = 0;
                    string result = Dictate(engine => engine.SetInputToWaveStream(wave), false);
                    if (String.IsNullOrWhiteSpace(result) || !result.Contains("天")) throw new Exception("Unexpected recognized text: " + result);
                    Console.WriteLine("Local Chinese dictation, from synthetic WAV to draft callback: " + result);
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message); return 1; }
        }

        private static int CheckUnavailable(string expected = null)
        {
            bool openedAudio = false;
            string failure = Dictate(engine => openedAudio = true, true);
            // COM can describe the same denial differently on the console and dictation worker threads.
            if (openedAudio || (expected != null && failure != expected) ||
                (failure != VoiceInput.NoRecognizer && failure != VoiceInput.EngineDenied) || !VoiceInput.OffersDeviceHelp(failure))
                throw new Exception("Unavailable speech engine did not offer system typing: " + failure + " (opened input: " + openedAudio + ")");
            Console.WriteLine("Windows speech broker unavailable here; verified recovery without opening audio: " + failure);
            return 0;
        }
    }
}
