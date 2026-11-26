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
        private readonly RotateTransform greetingTilt = new RotateTransform();
        private readonly TranslateTransform heartRise = new TranslateTransform();
        private readonly Path kanshanHeart = new Path();
        private readonly DispatcherTimer motionClock = new DispatcherTimer(DispatcherPriority.Render);
        private readonly HashSet<PetAction> failedMotions = new HashSet<PetAction>();
        private readonly Stopwatch playbackTime = new Stopwatch();
        private TimeSpan nextFrameTime;
        private MotionPlayer player;
        private PetAction selectedAction = PetAction.Automatic, currentAction = PetAction.Idle1;
        private bool motionVisible, lastFrameShown, heldPose;
        private Func<PetAction, IdleMotion> openMotion = IdleMotion.Open;

        internal PetAction CurrentAction { get { return currentAction; } }
        internal bool HoldingPose { get { return heldPose; } }
        internal bool MotionActive { get { return player != null && motionClock.IsEnabled; } }

        private void InitializeMotion(Func<PetAction, IdleMotion> source)
        {
            if (source != null) openMotion = source;
            motionClock.Tick += delegate { AdvanceMotion(); };
        }

        internal MenuItem BuildMotionMenu()
        {
            var group = new MenuItem { Header = "动作试播", FontFamily = Paper.Face };
            AddAction(group, "自动待机", PetAction.Automatic);
            AddAction(group, "待机一", PetAction.Idle1);
            AddAction(group, "待机二", PetAction.Idle2);
            AddAction(group, "转圈", PetAction.Spin);
            AddAction(group, "玩手机", PetAction.Phone);
            AddAction(group, "睡觉", PetAction.Sleep);
            return group;
        }

        private MenuItem BuildComparisonMenu()
        {
            var group = new MenuItem { Header = "三种格式对比", FontFamily = Paper.Face,
                ToolTip = "从头播放同一段动作，停在最后一帧。再次选择即可重播。" };
            AddAction(group, "精灵图集", PetAction.CompareSheet);
            AddAction(group, "PNG 帧序列", PetAction.ComparePng);
            AddAction(group, "透明 MOV", PetAction.CompareMov);
            return group;
        }

        private void AddAction(MenuItem group, string title, PetAction action)
        {
            Add(group, title, delegate { SelectAction(action); }, action == (prefs.Sleeping ? PetAction.Sleep : selectedAction));
        }

        private static bool IsComparison(PetAction action)
        {
            return action == PetAction.CompareSheet || action == PetAction.ComparePng || action == PetAction.CompareMov;
        }

        private void SelectAction(PetAction action)
        {
            if (cleaned) return;
            if (action == PetAction.Sleep)
            {
                if (!prefs.Sleeping) ToggleSleep();
                else StartMotion(PetAction.Sleep, false);
                return;
            }
            if (prefs.Sleeping) ToggleSleep();
            if (IsComparison(action))
            {
                velocity = new Point();
                bubbleTimer.Stop();
                bubble.Visibility = Visibility.Hidden;
                HideKnowledge();
                DelayKnowledge();
            }
            selectedAction = action;
            StartMotion(action == PetAction.Automatic ? FirstIdle() : action, false);
        }

        private PetAction FirstIdle()
        {
            return failedMotions.Contains(PetAction.Idle1) && !failedMotions.Contains(PetAction.Idle2) ?
                PetAction.Idle2 : PetAction.Idle1;
        }

        private void StartMotion(PetAction action, bool lastOnly)
        {
            StopDecoder();
            heldPose = false;
            currentAction = action;
            if (!IsVisible || cleaned) return;
            player = new MotionPlayer(action, lastOnly, openMotion);
            motionClock.Interval = TimeSpan.FromMilliseconds(8);
            motionClock.Start();
        }

        private void StopDecoder()
        {
            motionClock.Stop();
            if (player != null) { player.Dispose(); player = null; }
            lastFrameShown = false;
            playbackTime.Reset();
            nextFrameTime = TimeSpan.Zero;
        }

        private void ShowMotionFrame(BitmapSource image)
        {
            // Same feet line and DIP-per-pixel scale on both the cropped and full-width canvases.
            figure.Width = figure.Height * image.PixelWidth / image.PixelHeight;
            figure.Source = image;
        }

        private void AdvanceMotion()
        {
            if (player == null) return;
            if (playbackTime.Elapsed < nextFrameTime)
            {
                ScheduleNextFrame();
                return;
            }
            if (lastFrameShown)
            {
                if (currentAction == PetAction.Phone || currentAction == PetAction.Sleep || IsComparison(currentAction))
                {
                    heldPose = true;
                    StopDecoder();
                    return;
                }
                if (currentAction == PetAction.Spin) selectedAction = PetAction.Automatic;
                var next = selectedAction;
                if (next == PetAction.Automatic)
                {
                    next = currentAction == PetAction.Idle1 ? PetAction.Idle2 : PetAction.Idle1;
                    if (failedMotions.Contains(next)) next = FirstIdle();
                }
                StartMotion(next, false);
                return;
            }
            MotionPlayer.Sample sample;
            if (!player.TryTake(out sample))
            {
                if (player.Finished && player.Error != null)
                {
                    if (IsComparison(currentAction)) ShowBubble("这份对比素材无法读取。", 5);
                    failedMotions.Add(currentAction);
                    StopDecoder();
                    if (!prefs.Sleeping &&
                        !(failedMotions.Contains(PetAction.Idle1) && failedMotions.Contains(PetAction.Idle2)))
                    {
                        selectedAction = PetAction.Automatic;
                        StartMotion(FirstIdle(), false);
                    }
                    else ShowMotionFrame(Art.Figure);
                }
                else motionClock.Interval = TimeSpan.FromMilliseconds(8);
                return;
            }
            ShowMotionFrame(sample.Bitmap);
            if (!playbackTime.IsRunning) playbackTime.Start();
            lastFrameShown = sample.Index == sample.Count - 1;
            // WPF can dispatch late. Keep deadlines on the clip's timeline so small
            // delays do not compound across hundreds of frames.
            nextFrameTime += sample.Interval;
            if (nextFrameTime < playbackTime.Elapsed - sample.Interval)
                nextFrameTime = playbackTime.Elapsed + sample.Interval;
            ScheduleNextFrame();
        }

        private void ScheduleNextFrame()
        {
            var remaining = nextFrameTime - playbackTime.Elapsed;
            motionClock.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining.TotalMilliseconds)));
        }

        private void RefreshFigureMotion()
        {
            bool visible = IsVisible && !cleaned;
            if (!visible || prefs.Sleeping)
            {
                greetingTilt.BeginAnimation(RotateTransform.AngleProperty, null);
                kanshanHeart.BeginAnimation(OpacityProperty, null);
                heartRise.BeginAnimation(TranslateTransform.YProperty, null);
            }
            figure.Opacity = prefs.Sleeping ? .83 : 1;
            if (!visible)
            {
                // A seated pet or finished comparison recalls its last pose. An interrupted comparison restarts.
                heldPose = prefs.Sleeping || selectedAction == PetAction.Phone || (IsComparison(selectedAction) && heldPose);
                if (selectedAction == PetAction.Spin) selectedAction = PetAction.Automatic;
                motionVisible = false;
                StopDecoder();
                ShowMotionFrame(Art.Figure);
                return;
            }
            if (motionVisible) return;
            motionVisible = true;
            var action = prefs.Sleeping ? PetAction.Sleep :
                selectedAction == PetAction.Automatic ? FirstIdle() : selectedAction;
            StartMotion(action, heldPose || (prefs.Sleeping && !shownAwake));
            if (!prefs.Sleeping) shownAwake = true;
        }

        private bool shownAwake;

        private void SleepStateChanged()
        {
            motionVisible = false;
            heldPose = false;
            selectedAction = PetAction.Automatic;
            RefreshFigureMotion();
        }


        internal static bool HitsKanshan(Point point, Size size)
        {
            if (size.Width <= 0 || size.Height <= 0) return false;
            double x = (point.X / size.Width - .17) / .16;
            double y = (point.Y / size.Height - .76) / .235;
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
            kanshanHeart.Margin = new Thickness((scene.Width - figure.Width) / 2 + figure.Width * .16 - 8,
                0, 0, figure.Margin.Bottom + figure.Height * .48);
            kanshanHeart.RenderTransform = heartRise;
            kanshanHeart.IsHitTestVisible = false; kanshanHeart.Opacity = 0;
            scene.Children.Add(kanshanHeart);
        }

        internal void GreetKanshan()
        {
            if (!IsVisible || prefs.Sleeping || cleaned) return;
            var lean = new DoubleAnimation(0, -3.3, TimeSpan.FromMilliseconds(350)) {
                AutoReverse = true, FillBehavior = FillBehavior.Stop,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            greetingTilt.BeginAnimation(RotateTransform.AngleProperty, lean);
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
