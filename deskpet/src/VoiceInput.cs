using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal interface IDictation : IDisposable
    {
        void Start(Action<string> onText, Action<string> onFailure);
        void Stop();
    }

    // A single user-initiated utterance. Only the recognized text leaves the recognizer.
    public sealed class VoiceInput : IDictation
    {
        private sealed class Session
        {
            public ManualResetEvent Stop = new ManualResetEvent(false);
            public SynchronizationContext Context;
            public Action<string> OnText;
            public Action<string> OnFailure;
        }

        internal const string NoRecognizer = "本机中文听写引擎不可用。可安装中文语音组件，或使用系统听写。";
        internal const string NoMicrophone = "本机听写无法打开麦克风。请检查输入设备和桌面应用权限。";
        internal const string EngineDenied = "Windows 拒绝启动本机听写引擎，可改用系统听写。";
        private const string NotHeard = "刚才没听清。可以再点一次话筒，或直接打字。";
        internal const string EngineError = "本机听写中断。可重试或使用系统听写。";
        private readonly Action<SpeechRecognitionEngine> connectAudio;
        private readonly object gate = new object();
        private readonly object microphoneOwner = new object();
        private Session current;
        private bool disposed;

        public VoiceInput() : this(engine => engine.SetInputToDefaultAudioDevice()) { }
        internal VoiceInput(Action<SpeechRecognitionEngine> connectAudio) { this.connectAudio = connectAudio; }

        internal static bool OffersDeviceHelp(string error)
        { return error == NoRecognizer || error == NoMicrophone || error == EngineDenied || error == EngineError; }

        public void Start(Action<string> onText, Action<string> onFailure)
        {
            if (onText == null) throw new ArgumentNullException("onText");
            if (onFailure == null) throw new ArgumentNullException("onFailure");
            lock (gate)
            {
                if (disposed || current != null) return;
                var session = new Session {
                    Context = SynchronizationContext.Current ?? new SynchronizationContext(),
                    OnText = onText, OnFailure = onFailure
                };
                current = session;
                Task.Run(() => Run(session));
            }
        }

        public void Stop()
        {
            lock (gate) Cancel();
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                Cancel();
            }
        }

        private void Cancel()
        {
            if (current == null) return;
            if (current.Stop != null) current.Stop.Set();
            current = null;
        }

        private void Run(Session session)
        {
            string text = null;
            string failure = null;
            try
            {
                // Stop followed immediately by Start waits for the previous SAPI handle to close.
                lock (microphoneOwner)
                {
                    if (session.Stop.WaitOne(0)) return;
                    RecognizerInfo selected = ChineseRecognizer();
                    if (selected == null) failure = NoRecognizer;
                    else text = Listen(selected, session.Stop, out failure);
                }
            }
            catch (PlatformNotSupportedException) { failure = NoRecognizer; }
            catch (ArgumentException) { failure = NoRecognizer; }
            catch (COMException ex) { failure = ex.ErrorCode == unchecked((int)0x80070005) ? EngineDenied : EngineError; }
            catch (UnauthorizedAccessException) { failure = EngineDenied; }
            catch (Exception) { failure = EngineError; }
            finally
            {
                lock (gate)
                {
                    session.Stop.Dispose();
                    session.Stop = null;
                }
            }
            // A closed or switched panel may have cancelled while recognition or dispatch was pending.
            session.Context.Post(delegate {
                lock (gate)
                {
                    if (current != session || disposed) return;
                    current = null;
                }
                if (failure != null) session.OnFailure(failure);
                else if (!String.IsNullOrWhiteSpace(text)) session.OnText(text);
                else session.OnFailure(NotHeard);
            }, null);
        }

        internal static RecognizerInfo ChineseRecognizer()
        {
            return SpeechRecognitionEngine.InstalledRecognizers()
                .Where(info => info.Culture.TwoLetterISOLanguageName == "zh")
                .OrderByDescending(info => info.Culture.Equals(CultureInfo.CurrentUICulture))
                .ThenByDescending(info => info.Culture.Name == "zh-CN")
                .FirstOrDefault();
        }

        private string Listen(RecognizerInfo selected, WaitHandle stop, out string failure)
        {
            failure = null;
            // The RecognizerInfo overload masks Windows' E_ACCESSDENIED as "recognizer not found".
            using (var engine = new SpeechRecognitionEngine(selected.Id))
            {
                engine.InitialSilenceTimeout = TimeSpan.FromSeconds(7);
                engine.BabbleTimeout = TimeSpan.FromSeconds(6);
                engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(750);
                engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromSeconds(1.2);
                engine.LoadGrammar(new DictationGrammar());
                if (stop.WaitOne(0)) return null;
                try { connectAudio(engine); }
                catch (UnauthorizedAccessException) { failure = NoMicrophone; return null; }
                catch (InvalidOperationException) { failure = NoMicrophone; return null; }
                catch (COMException) { failure = NoMicrophone; return null; }

                var completion = new TaskCompletionSource<RecognizeCompletedEventArgs>();
                engine.RecognizeCompleted += (sender, args) => completion.TrySetResult(args);
                try { engine.RecognizeAsync(RecognizeMode.Single); }
                catch (UnauthorizedAccessException) { failure = NoMicrophone; return null; }
                catch (InvalidOperationException) { failure = EngineError; return null; }
                catch (COMException) { failure = EngineError; return null; }
                int ready = WaitHandle.WaitAny(new[] { stop, ((IAsyncResult)completion.Task).AsyncWaitHandle }, TimeSpan.FromSeconds(22));
                if (ready != 1)
                {
                    engine.RecognizeAsyncCancel();
                    if (ready == WaitHandle.WaitTimeout) failure = "这次听写已结束。可以再点一次话筒，说一句短一些的话。";
                    return null;
                }
                RecognizeCompletedEventArgs result = completion.Task.Result;
                if (result.Error != null) { failure = result.Error is UnauthorizedAccessException ? NoMicrophone : EngineError; return null; }
                if (result.Cancelled || result.Result == null) { failure = NotHeard; return null; }
                return result.Result.Text;
            }
        }
    }
}
