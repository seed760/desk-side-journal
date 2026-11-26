using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    public static class Art
    {
        public static readonly BitmapSource Figure = LoadBitmap("pet.idle");
        public static readonly ImageSource Portrait = LoadBitmap("pet.portrait");

        public static Stream Open(string name)
        {
            Stream stream = typeof(Art).Assembly.GetManifestResourceStream(name);
            if (stream == null) throw new InvalidDataException("应用资源缺失：" + name);
            return stream;
        }

        static BitmapSource LoadBitmap(string name)
        {
            using (Stream stream = Open(name))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        public static string ReadPersona()
        {
            using (var reader = new StreamReader(Open("pet.persona"), Encoding.UTF8, true))
                return reader.ReadToEnd();
        }
    }

    internal static class AppEntry
    {
        internal static bool RecallRunningVersion(string currentSignal, string sharedSignal)
        {
            EventWaitHandle running;
            bool sameVersion = EventWaitHandle.TryOpenExisting(currentSignal, out running);
            if (sameVersion || EventWaitHandle.TryOpenExisting(sharedSignal, out running))
                using (running) running.Set();
            return sameVersion;
        }

        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\ZhihuDeskPet.MotionPreview.2026", out first))
            {
                string signal = @"Local\ZhihuDeskPet.MotionPreview.Show." + ReleaseInfo.Version;
                const string sharedSignal = @"Local\ZhihuDeskPet.MotionPreview.Show";
                if (!first)
                {
                    if (!RecallRunningVersion(signal, sharedSignal))
                    {
                        MessageBox.Show("另一个版本正在运行。右击桌面上的人物，点「退出桌宠」，再打开 v" +
                            ReleaseInfo.Version + "。", "知乎娘 · 版本切换", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    return;
                }
                // Earlier builds also signal the legacy name when the user starts them twice.
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, signal))
                using (var legacy = new EventWaitHandle(false, EventResetMode.AutoReset, sharedSignal))
                {
                    RegisteredWaitHandle listener = null;
                    RegisteredWaitHandle legacyListener = null;
                    ZhihuAccountService zhihu = null;
                    CompanionService service = null;
                    try
                    {
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "motion-preview-data");
                        Directory.CreateDirectory(data);
                        service = new CompanionService(Art.ReadPersona(), data);
                        zhihu = service.Zhihu;
                        var panel = new DeskPanel(service);
                        var pet = new PetWindow(panel, service.DataDirectory);
                        app.MainWindow = pet;
                        WaitOrTimerCallback recall = delegate
                        {
                            if (!app.Dispatcher.HasShutdownStarted)
                                app.Dispatcher.BeginInvoke(new Action(pet.Recall));
                        };
                        listener = ThreadPool.RegisterWaitForSingleObject(wake, recall, null, Timeout.Infinite, false);
                        legacyListener = ThreadPool.RegisterWaitForSingleObject(legacy, recall, null, Timeout.Infinite, false);
                        app.SessionEnding += delegate { pet.ExitApp(); };
                        app.Exit += delegate { pet.Cleanup(); };
                        pet.Show();
                        zhihu.StartFavoritesSync();
                        service.StartMemoryLearning();
                        app.Run();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("桌宠启动遇到问题。\n" + ex.Message,
                            "知乎娘", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    finally
                    {
                        if (service != null) service.StopMemoryLearning();
                        if (zhihu != null) zhihu.StopFavoritesSync();
                        if (listener != null) listener.Unregister(null);
                        if (legacyListener != null) legacyListener.Unregister(null);
                        mutex.ReleaseMutex();
                    }
                }
            }
        }
    }
}
