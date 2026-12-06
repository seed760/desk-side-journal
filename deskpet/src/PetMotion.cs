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
        private MenuItem playfulPreviewGroup;
        private PetAction currentAction = PetAction.Idle2;
        private PetAction? destination;
        private PetAction lastStationary;
        private bool previewing;
        private int pendingGiftCats;
        private bool showingGiftCat;

        internal PetAction CurrentAction { get { return currentAction; } }
        internal int DisplayedFrame { get { return displayedFrame; } }

        private PetAction StationaryAction
        {
            get {
                var preferred = prefs.Sleeping ? PetAction.Sleep : panel.WaitingForReply ? PetAction.Think : PetAction.Idle2;
                return unavailable.Contains(preferred) ? PetAction.Idle2 : preferred;
            }
        }
        // Zero-based indices from the matching source manifests.
        internal const int SleepLoopStart = 151, SleepLoopEnd = 191;
        // Her hand is at her chin at both ends; this section includes the blink near frame 210.
        internal const int ThinkLoopStart = 75, ThinkLoopEnd = 220;
        // The second tap settles at 216. Frame 77 matches its grip before either tap.
        private const int PhoneLastTap = 216, PhoneReturn = 77;
        // The hand enters at ~16. Keep six quiet frames on both sides of the gesture.
        // Frame 217 matches 61 on the way back while the hand is still touching her head.
        private const int PatStart = 10, PatEnd = 217, PatReturn = 61;
        private static bool Seated(PetAction action) { return action == PetAction.Phone || action == PetAction.Sleep; }
        private static bool IsTransition(PetAction action) { return action == PetAction.Idle1To2 || action == PetAction.Idle2To1; }
        internal static PetAction RestPose(PetAction action)
        {
            // These five exports begin in the hands-together pose. The other
            // finished actions start with the arms apart, as in idle two.
            switch (action) {
                case PetAction.Idle1: case PetAction.Cookie: case PetAction.Spin:
                case PetAction.Pat: case PetAction.Think: case PetAction.Idle2To1: return PetAction.Idle1;
                default: return PetAction.Idle2;
            }
        }

        private void InitializeMotion()
        {
            pendingGiftCats=panel.PendingGiftCats;
            if (!prefs.CatMotionUnlocked && panel.HasGiftCat) UnlockCatMotion();
            motionClock.Tick += delegate { AdvanceMotion(); };
            bodyClickTimer.Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime);
            bodyClickTimer.Tick += delegate {
                bodyClickTimer.Stop();
                if (!IsVisible || cleaned || pressing) return;
                if (prefs.Sleeping) ToggleSleep(); else OpenPage("chat");
            };
            panel.ReplyWaitChanged += RefreshFigureMotion;
            panel.GameReaction += PlayGameReaction;
            panel.GiftReaction += PlayGiftReaction;
            panel.ReplyExpressionRequested += PlayReplyExpression;
        }

        private PetAction? deferredExpression;

        private bool CanExpress
        {
            get { return IsVisible && !cleaned && !exiting && !prefs.MuteChatExpressions && !prefs.Sleeping &&
                !systemSuspended && !panel.FocusSessionRunning && !panel.WaitingForReply; }
        }
        private bool ExpressionMustWait
        {
            get { return previewing || pressing || activeReminder!=null || currentAction==PetAction.Pat ||
                currentAction==PetAction.Hug || currentAction==PetAction.Phone || destination==PetAction.Pat || destination==PetAction.Hug; }
        }

        private void PlayReplyExpression(PetAction action)
        {
            deferredExpression=null;
            if (!CanExpress || !ReplyExpression.Supports(action) || unavailable.Contains(action)) return;
            if (ExpressionMustWait) { deferredExpression=action; return; }
            // Two separate replies may choose the same clip, including the one already playing.
            if (currentAction==action && !leavingState) Enter(action);
            else RequestAction(action);
        }

        private void TryDeferredExpression()
        {
            if (!deferredExpression.HasValue) return;
            if (!CanExpress) { deferredExpression=null; return; }
            if (ExpressionMustWait) return;
            var action=deferredExpression.Value;
            deferredExpression=null;
            if (panel.IsPresentedReplyCurrent()) PlayReplyExpression(action);
        }

        private void PlayGameReaction(PetAction action)
        {
            if (IsVisible && !cleaned && !previewing && StationaryAction == PetAction.Idle2)
                RequestAction(action);
        }

        private void PlayGiftReaction(PetAction action)
        {
            if (action==PetAction.Cat) {
                pendingGiftCats=panel.PendingGiftCats;
                TryGiftCat();
                return;
            }
            if (!IsVisible || cleaned || exiting || systemSuspended || previewing || prefs.Sleeping || panel.WaitingForReply)
                return;
            if (currentAction == action && !leavingState) Enter(action);
            else RequestAction(action);
        }

        private void TryGiftCat()
        {
            if (pendingGiftCats<=0 || currentAction==PetAction.Cat || !sceneRunning || !IsVisible || cleaned || exiting ||
                systemSuspended || previewing || pressing || prefs.Sleeping || panel.WaitingForReply || unavailable.Contains(PetAction.Cat)) return;
            destination=null;
            Enter(PetAction.Cat);
            showingGiftCat=true;
        }

        private PetAction NextAmbient()
        {
            ambientBag.RemoveAll(unavailable.Contains);
            if (ambientBag.Count == 0) {
                foreach (PetAction action in Enum.GetValues(typeof(PetAction))) {
                    // Idle two already plays between draws; the two bridges play on pose changes.
                    if (action != PetAction.Idle2 && !IsTransition(action) && MotionUnlocked(action) && !unavailable.Contains(action))
                        ambientBag.Add(action);
                }
                if (ambientBag.Count == 0) return PetAction.Idle2;
                if (ambientBag.Count > 1 && lastAmbient.HasValue && ambientBag.Remove(lastAmbient.Value)) {
                    ambientBag.Add(lastAmbient.Value);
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

        private void SwitchFrom(PetAction pose, PetAction target)
        {
            if (unavailable.Contains(target)) target = PetAction.Idle2;
            destination = null;
            if (pose != RestPose(target)) {
                var bridge = pose == PetAction.Idle1 ? PetAction.Idle1To2 : PetAction.Idle2To1;
                if (!unavailable.Contains(bridge)) { destination = target; Enter(bridge); return; }
            }
            Enter(target);
        }
        private void Enter(PetAction action)
        {
            showingGiftCat=false;
            leavingState = false; displayedFrame = -1;
            if (unavailable.Contains(action)) { StopDecoder(); figure.Source = Art.Figure; return; }
            currentAction = action;
            switch (action) {
                case PetAction.Pat: PlayRange(PatStart, PatEnd, false, 1); break;
                case PetAction.Phone: PlayRange(0, PhoneLastTap, false, 1); break;
                case PetAction.Sleep: PlayRange(0, SleepLoopStart - 1, false, 1); break;
                case PetAction.Think:
                    if (!previewing && StationaryAction == PetAction.Think)
                        PlayRange(0, ThinkLoopEnd, false, 1, ThinkLoopStart);
                    else PlayRange(0, -1, false, 1);
                    break;
                default: PlayRange(0, -1, false, 1); break;
            }
        }
        private void PlayRange(int first, int last, bool backwards, double speed, int repeatFrom = -1)
        {
            StopDecoder();
            player = new MotionPlayer(currentAction, first, last, backwards, speed, repeatFrom);
            motionClock.Interval = TimeSpan.FromMilliseconds(5);
            if (!(pressing && dragged)) motionClock.Start();
        }
        private void StopDecoder()
        {
            motionClock.Stop();
            if (player != null) { player.Dispose(); player = null; }
            playbackTime.Reset(); nextFrameTime = TimeSpan.Zero;
        }
        private void FinishAction()
        {
            if (IsTransition(currentAction) || leavingState) {
                previewing = false;
                SwitchFrom(RestPose(currentAction), destination ?? StationaryAction); return;
            }
            if (currentAction == PetAction.Think && !previewing && StationaryAction == currentAction) {
                // A one-shot gesture can already be in progress when a new chat begins.
                PlayRange(ThinkLoopStart, ThinkLoopEnd, false, 1, ThinkLoopStart);
                return;
            }
            if (currentAction == PetAction.Sleep) {
                if ((previewing || StationaryAction != PetAction.Sleep) && displayedFrame == SleepLoopEnd) ReturnToPose();
                else PlayRange(SleepLoopStart, SleepLoopEnd, false, .65);
                return;
            }
            if (currentAction == PetAction.Pat)
            {
                leavingState = true; PlayRange(PatStart, PatReturn, true, 1.4);
                return;
            }
            if (currentAction == PetAction.Thanks || currentAction == PetAction.Phone || currentAction == PetAction.Think) {
                ReturnToPose();
                return;
            }
            var desired = StationaryAction;
            if (previewing) { previewing = false; SwitchFrom(RestPose(currentAction), desired); return; }
            if (currentAction == PetAction.Idle2) {
                if (prefs.Sleeping && unavailable.Contains(PetAction.Sleep)) { StopDecoder(); figure.Source = Art.Figure; return; }
                SwitchFrom(PetAction.Idle2, desired == PetAction.Idle2 ? NextAmbient() : desired);
            } else {
                SwitchFrom(RestPose(currentAction), desired);
            }
        }

        private void AdvanceMotion()
        {
            TryGiftCat();
            TryDeferredExpression();
            if (player == null || (pressing && dragged)) return;
            if (playbackTime.Elapsed >= nextFrameTime)
            {
                MotionPlayer.Sample sample;
                if (player.TryTake(out sample))
                {
                    displayedFrame = sample.Index; figure.Source = sample.Bitmap;
                    if (showingGiftCat) {
                        showingGiftCat=false;
                        try {
                            pendingGiftCats=Math.Max(0,panel.ConfirmGiftCat());
                            UnlockCatMotion();
                        } catch (System.IO.IOException) { ReportSaveFailure(); }
                        catch (UnauthorizedAccessException) { ReportSaveFailure(); }
                    }
                    if (!playbackTime.IsRunning) playbackTime.Start();
                    nextFrameTime += sample.Interval;
                    // A busy chat dispatcher can delay a tick. Give each thinking frame its
                    // source duration instead of paying back that delay with a burst of frames.
                    if (currentAction == PetAction.Think || nextFrameTime < playbackTime.Elapsed - sample.Interval)
                        nextFrameTime = playbackTime.Elapsed + sample.Interval;
                }
                else if (player.Finished)
                {
                    if (player.Error != null) {
                        previewing = false;
                        unavailable.Add(currentAction);
                        SwitchFrom(RestPose(currentAction), destination ?? PetAction.Idle2);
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
            if (!CanExpress) deferredExpression=null;
            if (cleaned || !IsVisible)
            {
                CancelGesture();
                sceneRunning = false; destination = null; previewing = false; StopDecoder(); figure.Source = Art.Figure;
                if (cleaned) {
                    panel.ReplyWaitChanged -= RefreshFigureMotion;
                    panel.GameReaction -= PlayGameReaction;
                    panel.GiftReaction -= PlayGiftReaction;
                    panel.ReplyExpressionRequested -= PlayReplyExpression;
                }
                return;
            }
            var target = StationaryAction;
            if (!sceneRunning) { sceneRunning = true; lastStationary = target; SwitchFrom(PetAction.Idle2,target); return; }
            if (lastStationary == target) return;
            lastStationary = target;
            if (!previewing) RequestAction(target);
        }

        private void CancelGesture()
        {
            bodyClickTimer.Stop(); secondBodyPress = false;
            kanshanHeart.BeginAnimation(OpacityProperty, null);
            heartRise.BeginAnimation(TranslateTransform.YProperty, null);
        }

        private void ReturnToPose()
        {
            double rate = currentAction == PetAction.Phone ? 2 * .65 :
                currentAction == PetAction.Thanks ? 1.7 * .65 : currentAction == PetAction.Think ? 1 : 2;
            int last = currentAction == PetAction.Phone ? Math.Min(displayedFrame, PhoneReturn) : displayedFrame;
            // The head sways roughly every 36 frames with her hand raised.
            // Match that phase in the first sway, then lower her hand at the authored speed.
            if (currentAction == PetAction.Think && last >= 50) last = 50 + (last - 50) % 36;
            leavingState = true; PlayRange(0, last, true, rate);
        }
        private void RequestAction(PetAction target)
        {
            if (!MotionUnlocked(target)) return;
            previewing = false;
            // Requests may change while a bridge or a return is playing. Let its
            // footage reach the declared end pose before routing the latest request.
            if (IsTransition(currentAction) || leavingState) { destination = target; return; }
            if (currentAction == target) return;
            destination = target;
            if ((Seated(currentAction) || currentAction == PetAction.Think || currentAction == PetAction.Thanks) && displayedFrame > 0)
                ReturnToPose();
            else SwitchFrom(RestPose(currentAction),target);
        }
        private bool PhoneActive
        {
            get { return destination == PetAction.Phone || (currentAction == PetAction.Phone && !leavingState); }
        }
        private void TogglePhone()
        {
            if (!IsVisible || cleaned || prefs.Sleeping || panel.WaitingForReply) return;
            RequestAction(PhoneActive ? PetAction.Idle2 : PetAction.Phone);
        }

        private bool MotionUnlocked(PetAction action)
        {
            return action != PetAction.Cat || prefs.CatMotionUnlocked;
        }

        // Reveal the bonus clip once its first gifted performance reaches the screen.
        internal void UnlockCatMotion()
        {
            if (prefs.CatMotionUnlocked || cleaned || exiting) return;
            try { prefs.SaveChoice(dataDir, p => p.CatMotionUnlocked = true); }
            catch (System.IO.IOException) { ReportSaveFailure(); return; }
            catch (UnauthorizedAccessException) { ReportSaveFailure(); return; }
            if (ambientBag.Count > 0 && !unavailable.Contains(PetAction.Cat)) ambientBag.Add(PetAction.Cat);
            if (playfulPreviewGroup != null) AddPreview(playfulPreviewGroup, "变猫猫", PetAction.Cat);
        }

        private MenuItem MotionPreviewMenu()
        {
            var menu = new MenuItem { Header = "动作预览", FontFamily = Paper.Face };
            var daily = PreviewGroup(menu, "日常");
            AddPreview(daily, "吃曲奇", PetAction.Cookie);
            AddPreview(daily, "看书", PetAction.Book);
            AddPreview(daily, "玩手机", PetAction.Phone);
            AddPreview(daily, "下棋", PetAction.Chess);
            AddPreview(daily, "思考", PetAction.Think);
            AddPreview(daily, "睡觉", PetAction.Sleep);
            AddPreview(daily, "抱枕", PetAction.Pillow);
            AddPreview(daily, "写心事", PetAction.Diary);
            var leisure = PreviewGroup(menu, "音乐与闲趣");
            AddPreview(leisure, "听音乐", PetAction.Music);
            AddPreview(leisure, "拉小提琴", PetAction.Violin);
            AddPreview(leisure, "看月亮", PetAction.Moon);
            AddPreview(leisure, "猫尾草", PetAction.Foxtail);
            AddPreview(leisure, "玩树枝", PetAction.Twig);
            AddPreview(leisure, "玩看山", PetAction.PlayKanshan);
            var playful = PreviewGroup(menu, "玩耍");
            playfulPreviewGroup = playful;
            AddPreview(playful, "吹泡泡", PetAction.Bubbles);
            AddPreview(playful, "戴花花", PetAction.Flowers);
            AddPreview(playful, "转圈圈", PetAction.Spin);
            AddPreview(playful, "跳舞", PetAction.Dance);
            AddPreview(playful, "魔法", PetAction.Magic);
            AddPreview(playful, "起风了", PetAction.Wind);
            if (MotionUnlocked(PetAction.Cat)) AddPreview(playful, "变猫猫", PetAction.Cat);
            AddPreview(playful, "开枪", PetAction.Shoot);
            var moods = PreviewGroup(menu, "互动与心情");
            AddPreview(moods, "拥抱看山", PetAction.Hug);
            AddPreview(moods, "摸摸头", PetAction.Pat);
            AddPreview(moods, "调戏", PetAction.Tease);
            AddPreview(moods, "感谢", PetAction.Thanks);
            AddPreview(moods, "伤心", PetAction.Sad);
            AddPreview(moods, "打招呼", PetAction.Wave);
            AddPreview(moods, "安慰的握手", PetAction.Comfort);
            AddPreview(moods, "沮丧", PetAction.Dejected);
            AddPreview(moods, "无聊跺脚脚", PetAction.Stomp);
            var poses = PreviewGroup(menu, "待机与切换");
            AddPreview(poses, "待机一", PetAction.Idle1);
            AddPreview(poses, "待机二", PetAction.Idle2);
            AddPreview(poses, "待机一 → 待机二", PetAction.Idle1To2);
            AddPreview(poses, "待机二 → 待机一", PetAction.Idle2To1);
            return menu;
        }

        private static MenuItem PreviewGroup(MenuItem menu, string title)
        {
            var group = new MenuItem { Header = title, FontFamily = Paper.Face };
            menu.Items.Add(group);
            return group;
        }

        private void AddPreview(MenuItem menu, string name, PetAction action)
        {
            Add(menu, name, delegate { PlayOneAction(action); }).IsEnabled = !unavailable.Contains(action);
        }

        private void PlayOneAction(PetAction action)
        {
            if (!IsVisible || cleaned || unavailable.Contains(action) || !MotionUnlocked(action)) return;
            CancelGesture();
            destination = null;
            previewing = true;
            Enter(action);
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
            if (toy) {
                if (prefs.Sleeping) ToggleSleep();
                else { GreetKanshan(); RequestKnowledge(true); }
                return;
            }
            if (doubleClick) { PlayOneAction(PetAction.Pat); return; }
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
            RequestAction(PetAction.Hug);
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
