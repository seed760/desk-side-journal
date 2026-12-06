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
        internal static bool ChatRequested(string[] args)
        {
            return args != null && args.Length == 1 && String.Equals(args[0], "--chat", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool RecallRunningVersion(string currentSignal, string sharedSignal, bool openChat = false)
        {
            EventWaitHandle running;
            bool sameVersion = EventWaitHandle.TryOpenExisting(openChat ? currentSignal + ".Chat" : currentSignal, out running);
            if (sameVersion || EventWaitHandle.TryOpenExisting(sharedSignal, out running))
                using (running) running.Set();
            return sameVersion;
        }

        private static RegisteredWaitHandle Listen(EventWaitHandle signal, Application app, Action activate)
        {
            return ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(activate);
            }, null, Timeout.Infinite, false);
        }

        [STAThread]
        public static void Main(string[] args)
        {
            SaveBranch branch;
            try { branch = SaveBranch.FromArguments(args, AppDomain.CurrentDomain.BaseDirectory); }
            catch (Exception ex) {
                if (!(ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)) throw;
                MessageBox.Show(ex.Message, "知乎娘 · 打开测试分支", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string suffix = branch == null ? ProjectStorage.MainInstanceSuffix(AppDomain.CurrentDomain.BaseDirectory) : branch.InstanceSuffix;
            bool openChat = branch != null || ChatRequested(args);
            bool first;
            using (var mutex = new Mutex(true, @"Local\ZhihuDeskPet.2026" + suffix, out first))
            {
                string sharedSignal = @"Local\ZhihuDeskPet.Show" + suffix;
                string signal = sharedSignal + "." + ReleaseInfo.Version;
                if (!first)
                {
                    if (!RecallRunningVersion(signal, sharedSignal, openChat))
                    {
                        MessageBox.Show("另一个版本正在运行。右击桌面上的人物，点「退出桌宠」，再打开 v" +
                            ReleaseInfo.Version + "。", "知乎娘 · 版本切换", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    return;
                }
                // Earlier builds also signal the legacy name when the user starts them twice.
                using (var chat = new EventWaitHandle(false, EventResetMode.AutoReset, signal + ".Chat"))
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, signal))
                using (var legacy = new EventWaitHandle(false, EventResetMode.AutoReset, sharedSignal))
                {
                    RegisteredWaitHandle listener = null;
                    RegisteredWaitHandle legacyListener = null;
                    RegisteredWaitHandle chatListener = null;
                    ZhihuAccountService zhihu = null;
                    CompanionService service = null;
                    try
                    {
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        string data = branch != null ? branch.DirectoryPath : ProjectStorage.PrepareDefault((target, skipped) =>
                            MessageBox.Show("以下旧版文件无法读取或格式异常：\n" + String.Join("\n", skipped) +
                                "\n\n可读取的数据已复制到 " + target + "。\n是否跳过上述文件，使用项目目录中的数据继续？" +
                                "\n选择「是」后，新聊天保存在项目目录，旧版原件保留，两边独立。" +
                                "\n选择「否」将退出，修复旧文件后可再次启动导入。", "知乎娘 · 导入旧数据",
                                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
                        if (data == null) return;
                        service = new CompanionService(Art.ReadPersona(), data);
                        Action reveal=null, revealChat=null;
                        listener = Listen(wake, app, delegate { if (reveal!=null) reveal(); });
                        legacyListener = Listen(legacy, app, delegate { if (reveal!=null) reveal(); });
                        chatListener = Listen(chat, app, delegate { if (revealChat!=null) revealChat(); });
                        if (service.NeedsFirstMeeting) {
                            var meeting=new FirstMeetingWindow(service);
                            reveal=delegate {
                                if (meeting.WindowState==WindowState.Minimized) meeting.WindowState=WindowState.Normal;
                                meeting.Activate();
                            };
                            revealChat=delegate { openChat=true; reveal(); };
                            if (meeting.ShowDialog()!=true) { app.Shutdown(); return; }
                        }
                        service.StartMoodClock();
                        zhihu = service.Zhihu;
                        var panel = new DeskPanel(service);
                        JournalFeedback.Install(panel.DesktopPrefs);
                        var pet = new PetWindow(panel, service.DataDirectory);
                        if (branch != null) {
                            panel.Title = "测试分支 · " + branch.Name + " ｜ " + panel.Title;
                            pet.Title = "测试分支 · " + branch.Name + " ｜ " + pet.Title;
                        }
                        app.MainWindow = pet;
                        Action showChat = delegate {
                            if (!pet.IsVisible) pet.Recall();
                            pet.OpenPage("history");
                        };
                        reveal=pet.Recall;
                        revealChat=showChat;
                        app.SessionEnding += delegate { pet.ExitApp(); };
                        app.Exit += delegate { pet.Cleanup(); };
                        pet.Show();
                        if (openChat) showChat();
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
                        if (service != null) service.StopMoodClock();
                        if (service != null) service.StopMemoryLearning();
                        if (zhihu != null) zhihu.StopFavoritesSync();
                        if (listener != null) listener.Unregister(null);
                        if (legacyListener != null) legacyListener.Unregister(null);
                        if (chatListener != null) chatListener.Unregister(null);
                        mutex.ReleaseMutex();
                    }
                }
            }
        }
    }
}
