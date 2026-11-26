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

        private const string NoRecognizer = "找不到可用的中文语音识别引擎。请在 Windows 语言设置中为中文安装“语音”组件，或直接打字。";
        private const string NoMicrophone = "无法打开默认麦克风。请在 Windows 声音设置中选择输入设备，并在隐私设置中允许桌面应用使用麦克风。";
        private const string NotHeard = "刚才没听清。可以再点一次话筒，或直接打字。";
        private readonly object gate = new object();
        private readonly object microphoneOwner = new object();
        private Session current;
        private bool disposed;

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
                    RecognizerInfo selected = SpeechRecognitionEngine.InstalledRecognizers()
                        .Where(info => info.Culture.TwoLetterISOLanguageName == "zh")
                        .OrderByDescending(info => info.Culture.Equals(CultureInfo.CurrentUICulture))
                        .ThenByDescending(info => info.Culture.Name == "zh-CN")
                        .FirstOrDefault();
                    if (selected == null) failure = NoRecognizer;
                    else text = Listen(selected, session.Stop, out failure);
                }
            }
            catch (PlatformNotSupportedException) { failure = NoRecognizer; }
            catch (COMException) { failure = NoRecognizer; }
            catch (UnauthorizedAccessException) { failure = NoMicrophone; }
            catch (InvalidOperationException) { failure = NoRecognizer; }
            catch (Exception) { failure = "Windows 语音识别未能启动。可以重新连接麦克风后再试，或直接打字。"; }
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

        private static string Listen(RecognizerInfo selected, WaitHandle stop, out string failure)
        {
            failure = null;
            using (var engine = new SpeechRecognitionEngine(selected))
            {
                engine.InitialSilenceTimeout = TimeSpan.FromSeconds(7);
                engine.BabbleTimeout = TimeSpan.FromSeconds(6);
                engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(750);
                engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromSeconds(1.2);
                engine.LoadGrammar(new DictationGrammar());
                if (stop.WaitOne(0)) return null;
                try { engine.SetInputToDefaultAudioDevice(); }
                catch (InvalidOperationException) { failure = NoMicrophone; return null; }
                catch (COMException) { failure = NoMicrophone; return null; }

                var completion = new TaskCompletionSource<RecognizeCompletedEventArgs>();
                engine.RecognizeCompleted += (sender, args) => completion.TrySetResult(args);
                try { engine.RecognizeAsync(RecognizeMode.Single); }
                catch (InvalidOperationException) { failure = NoMicrophone; return null; }
                catch (COMException) { failure = NoMicrophone; return null; }
                using (WaitHandle completed = ((IAsyncResult)completion.Task).AsyncWaitHandle)
                {
                    int ready = WaitHandle.WaitAny(new[] { stop, completed }, TimeSpan.FromSeconds(22));
                    if (ready != 1)
                    {
                        engine.RecognizeAsyncCancel();
                        if (ready == WaitHandle.WaitTimeout) failure = "这次听写已结束。可以再点一次话筒，说一句短一些的话。";
                        return null;
                    }
                }
                RecognizeCompletedEventArgs result = completion.Task.Result;
                if (result.Error != null) { failure = NoMicrophone; return null; }
                if (result.Cancelled || result.Result == null) { failure = NotHeard; return null; }
                return result.Result.Text;
            }
        }
    }
}
