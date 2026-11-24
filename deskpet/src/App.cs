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
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\ZhihuDeskPet.2026", out first))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ZhihuDeskPet.Show"))
            {
                if (!first) { wake.Set(); return; }
                RegisteredWaitHandle listener = null;
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var service = new CompanionService(Art.ReadPersona());
                    var panel = new DeskPanel(service);
                    var pet = new PetWindow(panel, service.DataDirectory);
                    app.MainWindow = pet;
                    listener = ThreadPool.RegisterWaitForSingleObject(wake, delegate
                    {
                        if (!app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvoke(new Action(pet.Recall));
                    }, null, Timeout.Infinite, false);
                    app.SessionEnding += delegate { pet.ExitApp(); };
                    app.Exit += delegate { pet.Cleanup(); };
                    pet.Show();
                    app.Run();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("桌宠启动遇到问题。\n" + ex.GetBaseException().Message,
                        "知乎娘", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    if (listener != null) listener.Unregister(null);
                    mutex.ReleaseMutex();
                }
            }
        }
    }
}
