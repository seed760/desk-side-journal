using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private readonly TranslateTransform heartRise = new TranslateTransform();
        private readonly Path kanshanHeart = new Path();
        private readonly DispatcherTimer motionClock = new DispatcherTimer(DispatcherPriority.Render);
        private readonly Stopwatch playbackTime = new Stopwatch();
        private readonly HashSet<PetAction> unavailable = new HashSet<PetAction>();
        private readonly DispatcherTimer bodyClickTimer = new DispatcherTimer();
        private readonly List<PetAction> ambientBag = new List<PetAction>();
        private MotionPlayer player;
        private TimeSpan nextFrameTime;
        private int displayedFrame = -1;
        private bool sceneRunning, leavingState, secondBodyPress;
        private PetAction? lastAmbient;
        private PetAction currentAction = PetAction.Idle2;
        private PetAction? queuedTouch;
        private PetAction? afterAnchor;

        internal PetAction CurrentAction { get { return currentAction; } }
        internal int DisplayedFrame { get { return displayedFrame; } }

        private PetAction StationaryAction
        {
            get {
                var preferred = prefs.Sleeping ? PetAction.Sleep : panel.WaitingForReply ? PetAction.Think :
                    prefs.AllowZhihuReading ? PetAction.Phone : PetAction.Idle2;
                return unavailable.Contains(preferred) ? PetAction.Idle2 : preferred;
            }
        }
        // Zero-based indices from the matching source manifests. Keep the original
        // frame rate; only the already seated part loops.
        internal static int TailStart(PetAction action) { return action == PetAction.Sleep ? 151 : 134; }
        internal static int TailEnd(PetAction action) { return action == PetAction.Sleep ? 191 : 219; }
        private static bool Seated(PetAction action) { return action == PetAction.Phone || action == PetAction.Sleep; }

        private void InitializeMotion()
        {
            motionClock.Tick += delegate { AdvanceMotion(); };
            bodyClickTimer.Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime);
            bodyClickTimer.Tick += delegate {
                bodyClickTimer.Stop();
                if (IsVisible && !cleaned && !prefs.Sleeping && !pressing) OpenPage("chat");
            };
            panel.ReadingPreferenceChanged += RefreshFigureMotion;
            panel.ReplyWaitChanged += RefreshFigureMotion;
        }

        private PetAction NextAmbient()
        {
            if (ambientBag.Count == 0) {
                ambientBag.AddRange(new[] { PetAction.Idle1, PetAction.Cookie, PetAction.Book, PetAction.Spin, PetAction.Thanks });
                // Put the previous draw last, then exclude it from this round's first draw.
                if (lastAmbient.HasValue) {
                    ambientBag.Remove(lastAmbient.Value); ambientBag.Add(lastAmbient.Value);
                    return TakeAmbient(random.Next(ambientBag.Count - 1));
                }
            }
            var index = random.Next(ambientBag.Count);
            return TakeAmbient(index);
        }
        private PetAction TakeAmbient(int index)
        {
            var action = ambientBag[index];
            ambientBag.RemoveAt(index); lastAmbient = action; return action;
        }

        private void Enter(PetAction action)
        {
            leavingState = false; displayedFrame = -1;
            if (unavailable.Contains(action)) action = PetAction.Idle2;
            if (unavailable.Contains(action)) { StopDecoder(); figure.Source = Art.Figure; return; }
            currentAction = action;
            PlayRange(0, Seated(action) ? TailEnd(action) : -1, false, 1);
        }
        private void PlayRange(int first, int last, bool backwards, double speed)
        {
            StopDecoder();
            player = new MotionPlayer(currentAction, first, last, backwards, speed);
            motionClock.Interval = TimeSpan.FromMilliseconds(5); motionClock.Start();
        }
        private void StopDecoder()
        {
            motionClock.Stop();
            if (player != null) { player.Dispose(); player = null; }
            playbackTime.Reset(); nextFrameTime = TimeSpan.Zero;
        }
        private void FinishAction()
        {
            if (!leavingState && currentAction == PetAction.Think && StationaryAction == currentAction) {
                StopDecoder(); return; // Hold the pensive pose until the reply arrives.
            }
            if (!leavingState && Seated(currentAction) && StationaryAction == currentAction)
            {
                PlayRange(TailStart(currentAction), TailEnd(currentAction), false, 1);
                return;
            }
            if (!leavingState && currentAction == PetAction.Pat)
            {
                // This export ends with a hand on her head. Its frame 69 matches
                // the end pose; play the original entrance back out from there.
                leavingState = true; PlayRange(0, 68, true, 1.4);
                return;
            }
            if (!leavingState && currentAction == PetAction.Thanks) {
                // This clip ends mid-bow: let her stand up before returning to idle.
                leavingState = true; PlayRange(0, displayedFrame, true, 1.7);
                return;
            }
            var desired = StationaryAction;
            if (currentAction == PetAction.Idle2) {
                if (prefs.Sleeping && unavailable.Contains(PetAction.Sleep)) { StopDecoder(); figure.Source = Art.Figure; return; }
                Enter(desired == PetAction.Idle2 ? NextAmbient() : desired);
            } else {
                afterAnchor = queuedTouch ?? (desired == PetAction.Idle2 ? (PetAction?)null : desired);
                queuedTouch = null; Enter(PetAction.Idle2);
            }
        }

        private void AdvanceMotion()
        {
            if (player == null) return;
            if (playbackTime.Elapsed >= nextFrameTime)
            {
                MotionPlayer.Sample sample;
                if (player.TryTake(out sample))
                {
                    displayedFrame = sample.Index; figure.Source = sample.Bitmap;
                    if (currentAction == PetAction.Idle2 && afterAnchor.HasValue) {
                        var target = afterAnchor.Value; afterAnchor = null; Enter(target); return;
                    }
                    if (!playbackTime.IsRunning) playbackTime.Start();
                    nextFrameTime += sample.Interval;
                    if (nextFrameTime < playbackTime.Elapsed - sample.Interval) nextFrameTime = playbackTime.Elapsed + sample.Interval;
                }
                else if (player.Finished)
                {
                    if (player.Error != null) {
                        unavailable.Add(currentAction); Enter(PetAction.Idle2);
                    }
                    else FinishAction();
                    return;
                }
                else { motionClock.Interval = TimeSpan.FromMilliseconds(5); return; }
            }
            var remaining = nextFrameTime - playbackTime.Elapsed;
            motionClock.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining.TotalMilliseconds)));
        }

        private void RefreshFigureMotion()
        {
            if (!IsVisible || cleaned || prefs.Sleeping)
            {
                bodyClickTimer.Stop(); secondBodyPress = false;
                kanshanHeart.BeginAnimation(OpacityProperty, null);
                heartRise.BeginAnimation(TranslateTransform.YProperty, null);
            }
            if (cleaned || !IsVisible)
            {
                sceneRunning = false; queuedTouch = afterAnchor = null; StopDecoder(); figure.Source = Art.Figure;
                if (cleaned) {
                    panel.ReadingPreferenceChanged -= RefreshFigureMotion;
                    panel.ReplyWaitChanged -= RefreshFigureMotion;
                }
                return;
            }
            var target = StationaryAction;
            if (!sceneRunning) { sceneRunning = true; Enter(target); return; }
            if (target == PetAction.Sleep) queuedTouch = null;
            if (currentAction == PetAction.Idle2) {
                afterAnchor = null;
                if (target != PetAction.Idle2) Enter(target);
                return;
            }
            if (leavingState || currentAction == target) return;
            if ((Seated(currentAction) || currentAction == PetAction.Think) && displayedFrame > 0) {
                leavingState = true;
                PlayRange(0, displayedFrame, true, 2);
            } else if (Seated(target) || Seated(currentAction) || target == PetAction.Think || currentAction == PetAction.Think) {
                afterAnchor = target == PetAction.Idle2 ? (PetAction?)null : target;
                Enter(PetAction.Idle2);
            }
        }

        private void StartTouch(PetAction action)
        {
            if (currentAction == PetAction.Phone && displayedFrame > 0 && !leavingState) {
                queuedTouch = action; leavingState = true;
                PlayRange(0, displayedFrame, true, 2); return;
            }
            if (leavingState && Seated(currentAction)) { queuedTouch = action; return; }
            if (currentAction == PetAction.Idle2) { afterAnchor = null; Enter(action); }
            else { afterAnchor = action; Enter(PetAction.Idle2); }
        }

        // The first release waits for Windows' own double-click window. Its second
        // down cancels that pending chat even if the new gesture turns into a drag.
        private void BeginFigurePress(int clickCount)
        {
            secondBodyPress = clickCount == 2 && bodyClickTimer.IsEnabled;
            bodyClickTimer.Stop();
        }
        private void CompleteFigurePress(bool toy, bool wasDrag)
        {
            bool doubleClick = secondBodyPress;
            secondBodyPress = false;
            if (wasDrag || !IsVisible || cleaned) return;
            if (prefs.Sleeping) { ToggleSleep(); return; }
            if (toy) { GreetKanshan(); RequestKnowledge(true); return; }
            if (doubleClick) { StartTouch(PetAction.Pat); return; }
            bodyClickTimer.Start();
        }

        internal static bool HitsKanshan(Point point, Size size)
        {
            return HitsToyAt(point,size,.22,.76,.13,.235);
        }
        private bool HitsCurrentKanshan(Point point, Size size)
        {
            if (currentAction == PetAction.Phone && displayedFrame >= 50)
                return HitsToyAt(point,size,.78,.78,.14,.20);
            return HitsKanshan(point,size);
        }
        private static bool HitsToyAt(Point point, Size size, double centerX, double centerY, double radiusX, double radiusY)
        {
            if (size.Width <= 0 || size.Height <= 0) return false;
            double x = (point.X / size.Width - centerX) / radiusX;
            double y = (point.Y / size.Height - centerY) / radiusY;
            return x * x + y * y < 1;
        }

        private void AddKanshanHeart()
        {
            kanshanHeart.Data = Geometry.Parse("M 8,14 C 5.5,12 1,8.7 1,5 C 1,1 5.8,0 8,3.7 C 10.2,0 15,1 15,5 C 15,8.7 10.5,12 8,14 Z");
            kanshanHeart.Fill = Paper.ColorOf("#EB94AA");
            kanshanHeart.Stroke = Paper.Cream; kanshanHeart.StrokeThickness = 1;
            kanshanHeart.Width = 17; kanshanHeart.Height = 16;
            kanshanHeart.HorizontalAlignment = HorizontalAlignment.Left;
            kanshanHeart.VerticalAlignment = VerticalAlignment.Bottom;
            kanshanHeart.Margin = new Thickness((scene.Width - figure.Width) / 2 + figure.Width * .22 - 8,
                0, 0, figure.Margin.Bottom + figure.Height * .48);
            kanshanHeart.RenderTransform = heartRise;
            kanshanHeart.IsHitTestVisible = false; kanshanHeart.Opacity = 0;
            scene.Children.Add(kanshanHeart);
        }

        internal void GreetKanshan()
        {
            if (!IsVisible || prefs.Sleeping || cleaned) return;
            var shift = kanshanHeart.Margin;
            shift.Left = (scene.Width - figure.Width) / 2 + figure.Width * (currentAction == PetAction.Phone && displayedFrame >= 50 ? .78 : .22) - 8;
            kanshanHeart.Margin = shift;
            StartTouch(PetAction.Hug);
            var duration = TimeSpan.FromMilliseconds(920);
            heartRise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -12, duration) { FillBehavior = FillBehavior.Stop });
            var fade = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(130)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(480)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, duration));
            kanshanHeart.BeginAnimation(OpacityProperty, fade);
        }
    }
}
