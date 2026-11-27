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
            int[] counts = { 158,226,226,226,223,192,226,226,192,226,158,107,107 };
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
            var watch = Stopwatch.StartNew();
            RunUntil(() => pet.DisplayedFrame >= index+12, 3, "Tail visibly advances: "+action);
            Check(watch.ElapsedMilliseconds >= (action == PetAction.Sleep ? 650 : 385), "Tail keeps its specified speed: "+action);
            Console.WriteLine("{0} tail: 12 frames in {1} ms.",action,watch.ElapsedMilliseconds);
        }

        static void WaitFor(PetWindow pet, PetAction action, string reason)
        {
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame > 0,12,reason);
        }

        static void CheckReturn(PetWindow pet, PetAction action, double rate)
        {
            int first = pet.DisplayedFrame;
            var watch = Stopwatch.StartNew();
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame <= first-20 && pet.DisplayedFrame >= 0,5,"Return visibly reverses: "+action);
            Check(watch.ElapsedMilliseconds >= 20 * 40 / rate * .86, "The return speed uses the requested reduction: "+action);
            Console.WriteLine("{0} return: 20 frames in {1} ms.",action,watch.ElapsedMilliseconds);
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
                var variants = new[] { PetAction.Idle1, PetAction.Cookie, PetAction.Book, PetAction.Spin, PetAction.Thanks, PetAction.Phone };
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
                // Return to a known clean standing state, then exercise interruptions in both directions.
                pet.Hide(); pet.Show();
                Invoke(pet,"RequestAction",PetAction.Idle1);
                WaitFor(pet,PetAction.Idle2To1,"The supplied 2-to-1 transition precedes idle one.");
                Invoke(pet,"RequestAction",PetAction.Hug);
                WaitFor(pet,PetAction.Idle1To2,"A new pose-two destination waits for the forward bridge to finish before returning.");
                Invoke(pet,"RequestAction",PetAction.Book);
                WaitFor(pet,PetAction.Book,"The latest request wins while the reverse bridge is still playing.");
                var setSending = typeof(DeskPanel).GetMethod("SetSending", BindingFlags.Instance | BindingFlags.NonPublic);
                using (var pending = new System.Threading.CancellationTokenSource()) {
                    setSending.Invoke(panel,new object[]{ pending });
                    WaitFor(pet,PetAction.Idle2To1,"The thinking clip uses the hands-together starting pose.");
                    WaitFor(pet,PetAction.Think,"Waiting for the reply shows the finished thinking animation.");
                    setSending.Invoke(panel,new object[]{ null });
                    WaitFor(pet,PetAction.Idle1To2,"The return from thinking crosses back through the dedicated clip.");
                    WaitFor(pet,PetAction.Idle2,"Finishing the reply restores the shared pose.");
                }

                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,false);
                Invoke(pet,"BeginFigurePress",2); Invoke(pet,"CompleteFigurePress",false,false);
                WaitFor(pet,PetAction.Pat,"Double click triggers a head pat.");
                Check(!panel.IsMiniChatVisible,"Double click does not open chat.");
                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,true);
                Check(!panel.IsMiniChatVisible && pet.CurrentAction == PetAction.Pat,"Dragging does not start another action.");
                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,false);
                RunUntil(() => panel.IsMiniChatVisible,3,"Single click still opens the chat.");
                panel.HideCompacts();

                pet.Hide(); pet.Show();
                panel.SetReadingAllowed(true);
                Check(pet.CurrentAction == PetAction.Idle2,"Reading permission does not start an animation.");
                panel.SetReadingAllowed(false);
                Invoke(pet,"TogglePhone");
                WaitFor(pet,PetAction.Phone,"Phone starts from its own command while reading is disabled.");
                panel.SetReadingAllowed(true); panel.SetReadingAllowed(false);
                Check(pet.CurrentAction == PetAction.Phone,"Changing reading permission leaves an independent phone action alone.");
                RunTail(pet,PetAction.Phone);
                RunUntil(() => pet.CurrentAction == PetAction.Idle2 && pet.DisplayedFrame > 0,19,"Phone returns to idle after two tail loops.");
                Invoke(pet,"TogglePhone");
                RunUntil(() => pet.CurrentAction == PetAction.Phone && pet.DisplayedFrame >= 30,3,"A second phone session starts.");
                Invoke(pet,"TogglePhone");
                CheckReturn(pet,PetAction.Phone,2*.65);
                WaitFor(pet,PetAction.Idle2,"The same menu command can put the phone away early.");
                Invoke(pet,"RequestAction",PetAction.Thanks);
                RunUntil(() => pet.CurrentAction == PetAction.Thanks && pet.DisplayedFrame >= 155,12,"Thanks reaches its full bow before rising.");
                CheckReturn(pet,PetAction.Thanks,1.7*.65);
                WaitFor(pet,PetAction.Idle2,"Thanks stands back up in the second pose.");
                Invoke(pet,"ToggleSleep");
                RunTail(pet,PetAction.Sleep);
                pet.Hide(); Check(figure.Source == Art.Figure, "Tray pauses decoding and drops the displayed frame.");
                pet.Show(); RunUntil(() => pet.CurrentAction == PetAction.Sleep && pet.DisplayedFrame > 1,4, "Sleep survives recall.");
                Invoke(pet,"ToggleSleep");
                WaitFor(pet,PetAction.Idle2,"Waking returns to idle without putting a phone in her hands.");
                pet.GreetKanshan();
                RunUntil(() => pet.CurrentAction == PetAction.Hug && pet.DisplayedFrame > 0,4,"Kanshan uses the supplied hug.");
                pet.Cleanup(); Check(figure.Source == Art.Figure, "Exit stops the producer and timer.");
                using (var process = Process.GetCurrentProcess())
                    Console.WriteLine("Motion tests passed: 13 exports, both directional bridges and interruptions, ambient round, replies, double click, independent phone and paced sleep. First WPF frame {0} ms; peak {1} MiB.",firstMs,process.PeakWorkingSet64/(1024*1024));
            }
            finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(directory)) Directory.Delete(directory,true); }
        }
    }
}
