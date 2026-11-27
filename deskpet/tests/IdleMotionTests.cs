using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class IdleMotionTests
    {
        static void Check(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        static void RunUntil(Func<bool> ready, int seconds, string reason)
        {
            if (ready()) return;
            var clock = Stopwatch.StartNew();
            var loop = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(8) };
            timer.Tick += delegate { if (ready() || clock.Elapsed.TotalSeconds > seconds) loop.Continue = false; };
            timer.Start(); Dispatcher.PushFrame(loop); timer.Stop();
            Check(ready(),reason);
        }
        static void Invoke(PetWindow pet, string name, params object[] args)
        { typeof(PetWindow).GetMethod(name,BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pet,args); }

        static void CheckAllSources()
        {
            int[] counts = { 158,226,226,226,223,192,226,226,192,226,158 };
            foreach (PetAction action in Enum.GetValues(typeof(PetAction)))
            using (var clip = IdleMotion.Open(action))
            {
                Check(clip.Count == counts[(int)action], "All source frames exported: " + action);
                Check(clip.Interval.TotalMilliseconds == (action == PetAction.Spin ? 50 : 40), "Source frame timing: " + action);
                foreach (int i in new[] { 0,clip.Count / 2,clip.Count-1 }) {
                    var frame = clip.Frame(i);
                    Check(frame.IsFrozen && frame.PixelWidth == 416 && frame.PixelHeight == 384 && frame.Format.Masks.Count == 4,
                        "Fixed camera, native alpha and frozen WPF frames: " + action);
                }
            }
            bool invalid = false;
            try { using (var clip = IdleMotion.Read(new MemoryStream(new byte[5]),416,384)) { } }
            catch (InvalidDataException) { invalid = true; }
            Check(invalid, "Invalid archives report a recoverable media error.");
        }

        static void RunTail(PetWindow pet, PetAction action)
        {
            int start = PetWindow.TailStart(action), end = PetWindow.TailEnd(action);
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame >= end-2, 20, "The seated introduction runs once: "+action);
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame >= start && pet.DisplayedFrame < start+8, 3,
                "Playback returns to matching seated frames: "+action);
            int index = pet.DisplayedFrame;
            RunUntil(() => pet.DisplayedFrame > index+2, 2, "Tail visibly advances: "+action);
        }

        [STAThread] public static void Main()
        {
            CheckAllSources();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var directory = Path.Combine(Path.GetTempPath(),"DeskPet-finished-motion-" + Guid.NewGuid().ToString("N"));
            var panel = new DeskPanel(new CompanionService("test", directory));
            var pet = new PetWindow(panel,directory) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                var figure = ((Grid)((Viewbox)pet.Content).Child).Children.OfType<Image>().Single();
                Check(figure.Source == Art.Figure, "No decoder required for the initial paint.");
                var startup = Stopwatch.StartNew();
                pet.Show();
                RunUntil(() => pet.DisplayedFrame >= 0,4,"First frame is available.");
                long firstMs = startup.ElapsedMilliseconds;
                Check(pet.CurrentAction == PetAction.Idle2, "The shared pose starts the pet.");
                var variants = new[] { PetAction.Idle1, PetAction.Cookie, PetAction.Book, PetAction.Spin, PetAction.Thanks };
                RunUntil(() => variants.Contains(pet.CurrentAction),15,"Idle two leads into an ambient variation.");
                var recent = pet.CurrentAction;
                var bag = new System.Collections.Generic.HashSet<PetAction> { recent };
                var nextAmbient = typeof(PetWindow).GetMethod("NextAmbient", BindingFlags.Instance | BindingFlags.NonPublic);
                for (int draw=1; draw<20; draw++) {
                    var next = (PetAction)nextAmbient.Invoke(pet,null);
                    if (draw % variants.Length == 0) bag.Clear();
                    Check(recent != next && bag.Add(next) && variants.Contains(next),"Ambient rounds vary without repetition.");
                    recent = next;
                }
                var setSending = typeof(DeskPanel).GetMethod("SetSending", BindingFlags.Instance | BindingFlags.NonPublic);
                using (var pending = new System.Threading.CancellationTokenSource()) {
                    setSending.Invoke(panel,new object[]{ pending });
                    RunUntil(() => pet.CurrentAction == PetAction.Think && pet.DisplayedFrame > 0,3,"Waiting for the reply shows the finished thinking animation.");
                    setSending.Invoke(panel,new object[]{ null });
                    RunUntil(() => pet.CurrentAction == PetAction.Idle2 && pet.DisplayedFrame >= 0,3,"Finishing the reply restores the shared pose.");
                }

                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,false);
                Invoke(pet,"BeginFigurePress",2); Invoke(pet,"CompleteFigurePress",false,false);
                RunUntil(() => pet.CurrentAction == PetAction.Pat && pet.DisplayedFrame > 0,3,"Double click triggers a head pat.");
                Check(!panel.IsMiniChatVisible,"Double click does not open chat.");
                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,true);
                Check(!panel.IsMiniChatVisible && pet.CurrentAction == PetAction.Pat,"Dragging does not start another action.");
                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,false);
                RunUntil(() => panel.IsMiniChatVisible,3,"Single click still opens the chat.");
                panel.HideCompacts();

                panel.SetReadingAllowed(true);
                RunTail(pet,PetAction.Phone);
                Invoke(pet,"ToggleSleep");
                RunTail(pet,PetAction.Sleep);
                pet.Hide(); Check(figure.Source == Art.Figure, "Tray pauses decoding and drops the displayed frame.");
                pet.Show(); RunUntil(() => pet.CurrentAction == PetAction.Sleep && pet.DisplayedFrame > 1,4, "Sleep survives recall.");
                Invoke(pet,"ToggleSleep");
                RunUntil(() => pet.CurrentAction == PetAction.Phone && pet.DisplayedFrame > 1,5, "Wake returns to permitted Zhihu reading.");
                panel.SetReadingAllowed(false);
                RunUntil(() => pet.CurrentAction == PetAction.Idle2 && pet.DisplayedFrame > 0,4,"Reading off returns to idle two.");
                pet.GreetKanshan();
                RunUntil(() => pet.CurrentAction == PetAction.Hug && pet.DisplayedFrame > 0,4,"Kanshan uses the supplied hug.");
                pet.Cleanup(); Check(figure.Source == Art.Figure, "Exit stops the producer and timer.");
                using (var process = Process.GetCurrentProcess())
                    Console.WriteLine("Finished motion tests passed: eleven complete exports, source timing, shuffled ambient, reply wait, single/double/drag, live sleep and phone tails. First WPF frame {0} ms; test process peak working set {1} MiB.", firstMs,process.PeakWorkingSet64/(1024*1024));
            }
            finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(directory)) Directory.Delete(directory,true); }
        }
    }
}
