using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class AchievementShelfTests
    {
        private static void Check(bool ok,string message) {if (!ok) throw new Exception(message);}

        private static Window AwaitToast(string name)
        {
            var watch=Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds<7000) {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                var toast=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="成就解锁 · "+name);
                if (toast!=null) return toast;
                Thread.Sleep(15);
            }
            throw new Exception("Missing toast: "+name);
        }

        [STAThread] public static int Main()
        {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            string dir=Path.Combine(Path.GetTempPath(),"deskpet-awards-"+Guid.NewGuid().ToString("N"));
            try {
                var service=new CompanionService("这是一份测试存档。",dir);
                var other=new CompanionService("另一扇窗口",dir);
                Check(Achievement.All.Count()==11 && Achievement.All.Select(a=>a.Id).Distinct().Count()==11,
                    "Eleven distinct catalogue entries");
                var awards=new[]{service,other}.Select(s=>Task.Run(()=>s.UnlockAchievement("catnip"))).ToArray();
                Task.WaitAll(awards);
                Check(awards.Count(t=>t.Result)==1 && !service.UnlockAchievement("catnip"),"Concurrent grants and replay yield one award");
                Check(service.UnlockAchievement("world") && other.UnlockedAchievements().SetEquals(new[]{"world","catnip"}),
                    "Old and new processes see the same earned achievements; reading the gallery does not claim them");
                var restarted=new CompanionService("重新打开",dir);
                var screen=new Rect(25,35,820,600);
                using (var shows=new AchievementNotices(restarted,Dispatcher.CurrentDispatcher,()=>screen)) {
                    var toast=AwaitToast("猫尾？！草");
                    Check(Math.Abs(toast.Left+toast.ActualWidth/2-(screen.Left+screen.Width/2))<1 &&
                        toast.Top>=screen.Top && toast.Top<screen.Top+24 && !toast.ShowInTaskbar && !toast.ShowActivated &&
                        toast.Topmost && !toast.IsHitTestVisible,"Toast sits at the screen's top centre and leaves input alone");
                }
                // Exit during the first toast: the one shown is consumed and the next one survives.
                restarted=new CompanionService("再次打开",dir);
                using (var shows=new AchievementNotices(restarted,Dispatcher.CurrentDispatcher,()=>screen)) {
                    AwaitToast("她的世界");
                    restarted.UnlockAchievement("cheats");
                    var next=AwaitToast("杂鱼");
                    Check(next.IsVisible && Application.Current.Windows.OfType<Window>().Count(w=>w.Title.StartsWith("成就解锁"))==1,
                        "Consecutive awards are displayed in sequence");
                }
                Check(new CompanionService("最后打开",dir).TakeAchievementNotice()==null &&
                    !other.UnlockAchievement("world"),"Both displayed awards stay consumed across processes and restarts");
                Console.WriteLine("Achievement shelf passed: one-time grants, pending restart, FIFO, non-activating top-centred notices and durable claims.");
                return 0;
            } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally {app.Shutdown(); if (Directory.Exists(dir)) Directory.Delete(dir,true);}
        }
    }
}
