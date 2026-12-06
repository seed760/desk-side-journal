using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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

        static PetAction DrawAmbient(PetWindow pet)
        { return (PetAction)typeof(PetWindow).GetMethod("NextAmbient",BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pet,null); }

        static void CheckAllSources()
        {
            int[] counts = { 158,226,226,226,223,192,226,226,192,226,158,107,107,
                192,226,192,294,192,184,236,294,192,226,192,226,192,226,277,277,192,192,226,192,192,192 };
            var twentyFps = new[] { PetAction.Spin, PetAction.Flowers, PetAction.Tease, PetAction.Sad, PetAction.Chess,
                PetAction.Comfort, PetAction.Pillow, PetAction.Cat, PetAction.Wave, PetAction.Dejected, PetAction.Shoot,
                PetAction.Moon, PetAction.Violin, PetAction.Foxtail, PetAction.Music, PetAction.PlayKanshan, PetAction.Twig,
                PetAction.Stomp, PetAction.Diary };
            Check(counts.Length == Enum.GetValues(typeof(PetAction)).Length, "Every finished animation has a checked source frame count.");
            foreach (PetAction action in Enum.GetValues(typeof(PetAction)))
            using (var clip = IdleMotion.Open(action))
            {
                Check(clip.Count == counts[(int)action], "All source frames exported: " + action);
                Check(clip.Interval.TotalMilliseconds == (twentyFps.Contains(action) ? 50 : 40), "Source frame timing: " + action);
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

        static void RunSleepLoop(PetWindow pet)
        {
            const PetAction action = PetAction.Sleep;
            const int start = PetWindow.SleepLoopStart, end = PetWindow.SleepLoopEnd;
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame >= end-2, 20, "The seated introduction runs once: "+action);
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame >= start && pet.DisplayedFrame < start+8, 3,
                "Playback returns to matching seated frames: "+action);
            int index = pet.DisplayedFrame;
            var watch = Stopwatch.StartNew();
            RunUntil(() => pet.DisplayedFrame >= index+12, 3, "Tail visibly advances: "+action);
            Check(watch.ElapsedMilliseconds >= 650, "Sleep retains its slowed breathing.");
            Console.WriteLine("{0} tail: 12 frames in {1} ms.",action,watch.ElapsedMilliseconds);
        }

        static void WaitFor(PetWindow pet, PetAction action, string reason)
        {
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame > 0,12,reason);
        }

        static void CheckThinkingLoop(PetWindow pet)
        {
            int prior = -1, loops = 0;
            RunUntil(delegate {
                Check(pet.CurrentAction == PetAction.Think, "Thinking remains active throughout a long wait.");
                int frame = pet.DisplayedFrame;
                if (frame < prior) {
                    Check(prior >= PetWindow.ThinkLoopEnd - 4 && frame >= PetWindow.ThinkLoopStart &&
                        frame < PetWindow.ThinkLoopStart + 4, "Each loop starts at the matching raised-hand pose.");
                    loops++;
                }
                prior = frame;
                return loops >= 2;
            },35,"Two visible thinking loops finish without another model or UI event.");

            // The decoder can fill its queue while the UI is busy. Exercise a tick arriving
            // part of a frame late, where old scheduling compressed the following interval.
            var fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var time = (Stopwatch)typeof(PetWindow).GetField("playbackTime",fields).GetValue(pet);
            var deadline = typeof(PetWindow).GetField("nextFrameTime",fields);
            System.Threading.Thread.Sleep(100);
            var before = time.Elapsed;
            deadline.SetValue(pet,before-TimeSpan.FromMilliseconds(24));
            Invoke(pet,"AdvanceMotion");
            Check(pet.DisplayedFrame == prior + 1 && (TimeSpan)deadline.GetValue(pet) >= before+TimeSpan.FromMilliseconds(40),
                "After a delayed tick the next frame still gets its entire 25 fps interval.");
        }

        static void CheckReturn(PetWindow pet, PetAction action, double rate)
        {
            int first = pet.DisplayedFrame;
            var watch = Stopwatch.StartNew();
            RunUntil(() => pet.CurrentAction == action && pet.DisplayedFrame <= first-20 && pet.DisplayedFrame >= 0,5,"Return visibly reverses: "+action);
            Check(watch.ElapsedMilliseconds >= 20 * 40 / rate * .86, "The return speed uses the requested reduction: "+action);
            Console.WriteLine("{0} return: 20 frames in {1} ms.",action,watch.ElapsedMilliseconds);
        }

        static void DoubleTap(PetWindow pet)
        {
            Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,false);
            Invoke(pet,"BeginFigurePress",2); Invoke(pet,"CompleteFigurePress",false,false);
        }

        static void CheckPreviewMenu(PetWindow pet, string directory)
        {
            var build = typeof(PetWindow).GetMethod("BuildPetMenu",BindingFlags.Instance | BindingFlags.NonPublic);
            var menu = (ContextMenu)build.Invoke(pet,null);
            var preview = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header,"动作预览"));
            Check(!menu.Items.OfType<MenuItem>().Any(i => Equals(i.Header,"空闲时散步") || Equals(i.Header,"朗读聊天回复") ||
                Equals(i.Header,"看看手机") || Equals(i.Header,"收起手机")),
                "Retired actions are absent from the pet's own menu.");
            var entries = preview.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>())
                .ToDictionary(item => (string)item.Header);
            Check(entries.Count == 34 && !entries.ContainsKey("变猫猫") && entries.ContainsKey("猫尾草"),
                "A legacy save previews all 34 ordinary exports including both transitions; the easter egg stays hidden.");
            entries["猫尾草"].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitFor(pet, PetAction.Foxtail, "Foxtail remains an ordinary preview.");
            Invoke(pet,"PlayOneAction",PetAction.Cat);
            Check(pet.CurrentAction == PetAction.Foxtail, "A locked clip cannot be forced through the preview path.");
            DoubleTap(pet);
            Check(pet.CurrentAction == PetAction.Pat && !DesktopPreferences.Load(directory).CatMotionUnlocked,
                "Ordinary gestures have no easter-egg trigger assigned.");
            string file = Environment.GetEnvironmentVariable("ZHIHUDESKPET_MOTION_MENU_PREVIEW");
            if (!String.IsNullOrEmpty(file))
            {
                try {
                    menu.Placement = PlacementMode.Center; menu.IsOpen = true;
                    menu.UpdateLayout(); preview.IsSubmenuOpen = true;
                    var popup = (Popup)preview.Template.FindName("PART_Popup",preview);
                    RunUntil(() => popup.Child != null && popup.Child.IsVisible && popup.Child.RenderSize.Height > 50,3,"Preview opens");
                    var sheet = (FrameworkElement)popup.Child; sheet.UpdateLayout();
                    int w = (int)Math.Ceiling(menu.ActualWidth + sheet.ActualWidth + 16);
                    int h = (int)Math.Ceiling(Math.Max(menu.ActualHeight,sheet.ActualHeight) + 12);
                    var drawing = new DrawingVisual();
                    using (var dc = drawing.RenderOpen()) {
                        dc.DrawRectangle(Paper.Canvas,null,new Rect(0,0,w,h));
                        dc.DrawRectangle(new VisualBrush(menu),null,new Rect(4,6,menu.ActualWidth,menu.ActualHeight));
                        dc.DrawRectangle(new VisualBrush(sheet),null,new Rect(menu.ActualWidth+8,6,sheet.ActualWidth,sheet.ActualHeight));
                    }
                    var bitmap = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                    bitmap.Render(drawing);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var output = File.Create(file)) png.Save(output);
                } finally { preview.IsSubmenuOpen = false; menu.IsOpen = false; }
            }
            var bag=(List<PetAction>)typeof(PetWindow).GetField("ambientBag",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(pet);
            if (bag.Count==0) DrawAmbient(pet);
            var remainder=bag.ToArray();
            var service = new CompanionService("test", directory);
            var grass = DeskGift.Shelf.Single(gift => gift.Effect == GiftAffect.Foxtail);
            service.FinishArcadeRound(CoinGame.Runner,service.StartCoinRound(CoinGame.Runner),grass.Price);
            Check(service.BuyGameGift(service.ActivePersona.Id,grass,service.CoinPurse.Revision)==null,"Buy a real foxtail.");
            PetAction reaction;
            Check(service.SendOwnedGameGift(service.ActivePersona.Id,grass,service.CoinPurse.Revision,out reaction,max=>0)==null &&
                reaction==PetAction.Cat && !service.IsAchievementUnlocked("catnip"),"Drawing the rare gift alone does not announce the cat.");
            Invoke(pet,"PlayGiftReaction",reaction);
            RunUntil(()=>pet.CurrentAction==PetAction.Cat && pet.DisplayedFrame>=0 && service.IsAchievementUnlocked("catnip"),
                10,"The first displayed cat frame earns the badge.");
            pet.UnlockCatMotion();
            Check(bag.Count==remainder.Length+1 && bag.Contains(PetAction.Cat) && remainder.All(bag.Contains),
                "Unlock adds one new action immediately without restarting the current draw.");
            Check(DesktopPreferences.Load(directory).CatMotionUnlocked,"The discovered event survives a preferences reload.");
            entries=preview.Items.OfType<MenuItem>().SelectMany(group=>group.Items.OfType<MenuItem>()).ToDictionary(item=>(string)item.Header);
            Check(entries.Count==35 && entries.ContainsKey("变猫猫"),"The existing preview menu receives the unlocked clip once.");
            var unlockedRound=new HashSet<PetAction>();
            for (int at=0;at<remainder.Length+1;at++) unlockedRound.Add(DrawAmbient(pet));
            Check(unlockedRound.SetEquals(remainder.Concat(new[]{PetAction.Cat})),"The new clip is eligible during the same round.");
            unlockedRound.Clear();
            for (int at=0;at<32;at++) unlockedRound.Add(DrawAmbient(pet));
            Check(unlockedRound.Count==32 && unlockedRound.Contains(PetAction.Cat),"Subsequent rounds keep all 32 standalone actions.");
            var additions = new Dictionary<string,PetAction> {
                { "吹泡泡", PetAction.Bubbles }, { "戴花花", PetAction.Flowers }, { "调戏", PetAction.Tease },
                { "魔法", PetAction.Magic }, { "起风了", PetAction.Wind }, { "伤心", PetAction.Sad },
                { "跳舞", PetAction.Dance }, { "下棋", PetAction.Chess },
                { "安慰的握手", PetAction.Comfort }, { "抱枕", PetAction.Pillow }, { "变猫猫", PetAction.Cat },
                { "打招呼", PetAction.Wave }, { "沮丧", PetAction.Dejected }, { "开枪", PetAction.Shoot },
                { "看月亮", PetAction.Moon }, { "拉小提琴", PetAction.Violin }, { "猫尾草", PetAction.Foxtail },
                { "听音乐", PetAction.Music }, { "玩看山", PetAction.PlayKanshan }, { "玩树枝", PetAction.Twig },
                { "无聊跺脚脚", PetAction.Stomp }, { "写心事", PetAction.Diary }
            };
            foreach (var added in additions) {
                entries[added.Key].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                WaitFor(pet,added.Value,"The menu plays the matching clip: " + added.Key);
            }
            entries["玩手机"].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(pet.CurrentAction == PetAction.Phone,"Selecting a real preview item plays the clip immediately.");
        }

        static void CheckChessReactions(PetWindow pet, DeskPanel panel, string directory)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var play = typeof(DeskPanel).GetMethod("PlaySquare",flags);
            var board = (int[])typeof(DeskPanel).GetField("board",flags).GetValue(panel);
            play.Invoke(panel,new object[]{0});
            WaitFor(pet,PetAction.Chess,"The first move in a round starts the chess animation.");
            RunUntil(() => board.Contains(-1),3,"The opponent finishes her opening move.");
            Array.Copy(new[] { 1,1,0,-1,-1,0,0,0,0 },board,9);
            play.Invoke(panel,new object[]{2});
            WaitFor(pet,PetAction.Sad,"A win for the user triggers the pet's sad reaction.");
            var state = CompanionService.ReadState(Path.Combine(directory,"companion.json"));
            var result = state.Character(state.PersonaId).LastGame;
            Check(result != null && result.GameId != null && result.Result == "用户胜" &&
                result.LastMove == "用户落在右上" && result.Line == "左上、正上、右上",
                "The played game supplies the same last move and winning line used in chat.");
        }

        [STAThread] public static void Main()
        {
            CheckAllSources();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var directory = Path.Combine(Path.GetTempPath(),"DeskPet-finished-motion-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"desktop.json"),"{\"Roam\":true,\"Speak\":true,\"Size\":0.8}");
            var panel = new DeskPanel(new CompanionService("test", directory));
            Check(panel.DesktopPrefs.Size == .8,"A legacy roaming or speech setting does not discard the user's other preferences.");
            panel.DesktopPrefs.Save(directory);
            string upgraded = File.ReadAllText(Path.Combine(directory,"desktop.json"));
            Check(!upgraded.Contains("\"Roam\"") && !upgraded.Contains("\"Speak\""),"Obsolete switches are retired on save.");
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
                var variants = Enum.GetValues(typeof(PetAction)).Cast<PetAction>()
                    .Except(new[]{PetAction.Idle2,PetAction.Idle2To1,PetAction.Idle1To2,PetAction.Cat}).ToArray();
                Check(variants.Length == 31, "31 standalone choices plus the standing pose and two real bridges use all 34 ordinary exports.");
                RunUntil(() => variants.Contains(pet.CurrentAction),15,"Idle two leads into an ambient variation.");
                var recent = pet.CurrentAction;
                var bag = new System.Collections.Generic.HashSet<PetAction> { recent };
                for (int draw=1; draw<variants.Length * 3; draw++) {
                    var next = DrawAmbient(pet);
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
                    CheckThinkingLoop(pet);
                    setSending.Invoke(panel,new object[]{ null });
                    RunUntil(() => pet.CurrentAction == PetAction.Think && pet.DisplayedFrame > 10 && pet.DisplayedFrame < 85,
                        2,"Return uses the short first sway and lowering gesture.");
                    CheckReturn(pet,PetAction.Think,1);
                    WaitFor(pet,PetAction.Idle1To2,"The return from thinking crosses back through the dedicated clip.");
                    WaitFor(pet,PetAction.Idle2,"Finishing the reply restores the shared pose.");
                }

                Invoke(pet,"RequestAction",PetAction.Think);
                Check(pet.CurrentAction == PetAction.Idle2To1,"A bridge is playing before the interrupt.");
                DoubleTap(pet);
                Check(pet.CurrentAction == PetAction.Pat,"Double click preempts an unfinished bridge synchronously.");
                WaitFor(pet,PetAction.Pat,"Double click triggers a head pat.");
                Check(!panel.IsMiniChatVisible,"Double click does not open chat.");
                using (var pending = new System.Threading.CancellationTokenSource()) {
                    setSending.Invoke(panel,new object[]{ pending }); setSending.Invoke(panel,new object[]{ null });
                    Check(pet.CurrentAction == PetAction.Pat,"A reply arriving during the pat does not interrupt it.");
                }
                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,true);
                Check(!panel.IsMiniChatVisible && pet.CurrentAction == PetAction.Pat,"Dragging does not start another action.");
                Invoke(pet,"BeginFigurePress",1); Invoke(pet,"CompleteFigurePress",false,false);
                RunUntil(() => panel.IsMiniChatVisible,3,"Single click still opens the chat.");
                panel.HideCompacts();

                pet.Hide(); pet.Show();
                panel.SetReadingAllowed(true);
                Check(pet.CurrentAction == PetAction.Idle2,"Reading permission does not start an animation.");
                panel.SetReadingAllowed(false);
                Invoke(pet,"PlayGiftReaction",PetAction.Foxtail);
                WaitFor(pet,PetAction.Foxtail,"Sending grass starts the finished foxtail clip.");
                Invoke(pet,"PlayGiftReaction",PetAction.Foxtail);
                Check(pet.CurrentAction==PetAction.Foxtail && pet.DisplayedFrame==-1,"Two separate gifts can replay the same clip.");
                Invoke(pet,"PlayReplyExpression",PetAction.Comfort);
                WaitFor(pet,PetAction.Comfort,"An accepted comforting gesture plays its finished animation.");
                RunUntil(()=>pet.DisplayedFrame>=2,3,"First chat gesture reaches the screen.");
                Invoke(pet,"PlayReplyExpression",PetAction.Comfort);
                Check(pet.CurrentAction==PetAction.Comfort && pet.DisplayedFrame==-1,"A second reply can choose and start the same handshake again.");
                Invoke(pet,"PlayReplyExpression",PetAction.Stomp);
                Check(pet.CurrentAction==PetAction.Stomp,"The model's new choice can play immediately after an earlier reply.");
                CheckChessReactions(pet,panel,directory);
                CheckPreviewMenu(pet,directory);
                WaitFor(pet,PetAction.Phone,"Phone starts from its own command while reading is disabled.");
                panel.SetReadingAllowed(true); panel.SetReadingAllowed(false);
                Check(pet.CurrentAction == PetAction.Phone,"Changing reading permission leaves an independent phone action alone.");
                // Both original taps fall between 150 and 215. Step forward through them exactly once,
                // then return via the matched pose before the hand started tapping.
                bool sawTaps = false, returned = false, replayedTaps = false;
                int previous = -1;
                RunUntil(delegate {
                    int frame = pet.DisplayedFrame;
                    if (pet.CurrentAction != PetAction.Phone) return true;
                    if (frame >= 0 && previous > frame && frame > 77) replayedTaps = true;
                    if (returned && frame > 77) replayedTaps = true;
                    if (sawTaps && frame >= 0 && frame <= 77) returned = true;
                    if (frame >= 215) sawTaps = true;
                    if (frame >= 0) previous = frame;
                    return false;
                },17,"Phone finishes one viewing.");
                Check(sawTaps && returned && !replayedTaps && pet.CurrentAction == PetAction.Idle2,
                    "Both taps play once, and the way up skips the tapping sequence.");
                Invoke(pet,"RequestAction",PetAction.Phone);
                RunUntil(() => pet.CurrentAction == PetAction.Phone && pet.DisplayedFrame >= 30,3,"A second phone session starts.");
                Invoke(pet,"RequestAction",PetAction.Idle2);
                CheckReturn(pet,PetAction.Phone,2*.65);
                WaitFor(pet,PetAction.Idle2,"An interrupted phone clip can still return to the idle pose.");
                Invoke(pet,"RequestAction",PetAction.Thanks);
                RunUntil(() => pet.CurrentAction == PetAction.Thanks && pet.DisplayedFrame >= 155,12,"Thanks reaches its full bow before rising.");
                CheckReturn(pet,PetAction.Thanks,1.7*.65);
                WaitFor(pet,PetAction.Idle2,"Thanks stands back up in the second pose.");
                Invoke(pet,"RequestAction",PetAction.Sleep);
                RunUntil(() => pet.CurrentAction == PetAction.Sleep && pet.DisplayedFrame >= PetWindow.SleepLoopEnd-1,18,
                    "An awake sleeping variation reaches the end of its breathing segment.");
                WaitFor(pet,PetAction.Idle2,"An awake sleeping variation stands back up after one segment.");
                Check(!panel.DesktopPrefs.Sleeping,"Seeing the sleeping clip in the ambient rotation does not put the app to sleep.");
                Invoke(pet,"ToggleSleep");
                RunSleepLoop(pet);
                Invoke(pet,"PlayGiftReaction",PetAction.Flowers);
                Check(pet.CurrentAction==PetAction.Sleep,"A gift never interrupts sleep.");
                DoubleTap(pet);
                Check(pet.CurrentAction == PetAction.Pat && panel.DesktopPrefs.Sleeping,"Double tap interrupts sleeping while keeping rest enabled.");
                RunUntil(() => pet.CurrentAction == PetAction.Pat && pet.DisplayedFrame >= 10,3,"Pat starts after trimmed lead-in.");
                Check(pet.DisplayedFrame < 16,"The first displayed head-pat frame keeps at most six quiet frames.");
                RunUntil(() => pet.CurrentAction == PetAction.Sleep && pet.DisplayedFrame > 0,20,
                    "After the pat and its return bridge, the pet resumes her resting state.");
                pet.Hide(); Check(figure.Source == Art.Figure, "Tray pauses decoding and drops the displayed frame.");
                pet.Show(); RunUntil(() => pet.CurrentAction == PetAction.Sleep && pet.DisplayedFrame > 1,4, "Sleep survives recall.");
                Invoke(pet,"ToggleSleep");
                WaitFor(pet,PetAction.Idle2,"Waking returns to idle without putting a phone in her hands.");
                pet.GreetKanshan();
                RunUntil(() => pet.CurrentAction == PetAction.Hug && pet.DisplayedFrame > 0,4,"Kanshan uses the supplied hug.");
                pet.Cleanup(); Check(figure.Source == Art.Figure, "Exit stops the producer and timer.");
                using (var process = Process.GetCurrentProcess())
                    Console.WriteLine("Motion tests passed: 35 exports, grouped previews, chess reactions, both bridges and interruptions, ambient round, reply gestures, double click, independent phone and paced sleep. First WPF frame {0} ms; peak {1} MiB.",firstMs,process.PeakWorkingSet64/(1024*1024));
            }
            finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); app.Shutdown(); if (Directory.Exists(directory)) Directory.Delete(directory,true); }
        }
    }
}
