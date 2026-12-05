using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        readonly Border knowledgeCard = new Border();
        readonly TextBlock knowledgeCopy = Paper.Text("", 13);
        readonly TextBlock knowledgeByline = Paper.Text("", 11, Paper.Soft);
        readonly TextBlock knowledgeHeading = Paper.Text("看山小知识", 12, Paper.Blue, true);
        readonly DispatcherTimer knowledgeClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer knowledgeHide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(22) };
        readonly Stopwatch knowledgeTime = Stopwatch.StartNew();
        readonly CancellationTokenSource knowledgeLifetime = new CancellationTokenSource();
        TimeSpan nextIdleCard, nextRead, nextSpeech, nextKnowledge, lastSpeechTick;
        TimeSpan nextSpeechCheckpoint;
        TimeSpan lastOnlineCheckpoint;
        static readonly TimeSpan SpeechCheckpointInterval = TimeSpan.FromSeconds(30);
        CancellationTokenSource awakeSession;
        HwndSource powerMessages;
        Button originalLink;
        bool fetchingKnowledge, reading, systemSuspended;
        int knowledgeRequest;

        void InitializeKnowledge()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(Paper.Row());
            grid.RowDefinitions.Add(Paper.Row());
            grid.ColumnDefinitions.Add(Paper.Col(true));
            grid.ColumnDefinitions.Add(Paper.Col());
            panel.ZhihuAccount.Changed += AccountSourceChanged;
            panel.ReadingPreferenceChanged += ReadingPreferenceChanged;
            panel.KnowledgePreferenceChanged += KnowledgePreferenceChanged;
            panel.ReadingPaceChanged += ReadingPaceChanged;
            panel.ActivityChanged += SpeakingActivityChanged;
            SourceInitialized += delegate {
                powerMessages = (HwndSource)PresentationSource.FromVisual(this);
                powerMessages.AddHook(OnPowerMessage);
            };
            var stamp = knowledgeHeading;
            DesktopBalloon.Lettering(stamp);
            DesktopBalloon.Lettering(knowledgeByline);
            DesktopBalloon.Lettering(knowledgeCopy);
            stamp.Margin = new Thickness(0, 0, 5, 0);
            knowledgeByline.TextWrapping = TextWrapping.NoWrap;
            knowledgeByline.TextTrimming = TextTrimming.CharacterEllipsis;
            var heading = new DockPanel();
            heading.Children.Add(stamp); heading.Children.Add(knowledgeByline);
            Paper.Put(grid, heading);
            knowledgeCopy.LineHeight = 18;
            knowledgeCopy.MaxHeight = 58;
            knowledgeCopy.TextTrimming = TextTrimming.CharacterEllipsis;
            knowledgeCopy.Margin = new Thickness(0, 4, 4, 0);
            Paper.Put(grid, knowledgeCopy, 1);
            originalLink = Paper.Button("↗", OpenKnowledgeOriginal);
            originalLink.Width = 27; originalLink.Height = 27; originalLink.MinHeight = 0;
            originalLink.FontFamily = new FontFamily("Segoe UI Symbol");
            originalLink.FontSize = 18; originalLink.Padding = new Thickness(0);
            originalLink.Background = Paper.BlueTint; originalLink.Foreground = Paper.ColorOf("#185BC3");
            originalLink.BorderThickness = new Thickness(0);
            originalLink.VerticalAlignment = VerticalAlignment.Bottom;
            Paper.Put(grid, originalLink, 1, 1);
            var close = Paper.Button("×", HideKnowledge);
            close.Width = 19; close.Height = 18; close.MinHeight = 0; close.Padding = new Thickness(0);
            close.BorderThickness = new Thickness(0); close.Foreground = Paper.Soft; close.Background = Brushes.Transparent;
            close.ToolTip = "收起卡片";
            AutomationProperties.SetName(close, "收起卡片");
            Paper.Put(grid, close, 0, 1);
            knowledgeCard.Child = grid; knowledgeCard.Width = 258;
            knowledgeCard.HorizontalAlignment = HorizontalAlignment.Center; knowledgeCard.VerticalAlignment = VerticalAlignment.Top;
            DesktopBalloon.Frame(knowledgeCard, DesktopBalloon.Knowledge, new CornerRadius(13, 13, 4, 13));
            AutomationProperties.SetAutomationId(knowledgeCard, "KanshanKnowledge");
            knowledgeCard.BorderThickness = new Thickness(1); knowledgeCard.Padding = new Thickness(10, 6, 8, 7);
            knowledgeCard.Visibility = Visibility.Hidden;
            knowledgeCard.MouseEnter += delegate { PauseKnowledgeTimer(); };
            knowledgeCard.MouseLeave += delegate { StartKnowledgeTimer(); };
            InputManager.Current.PreProcessInput += ObserveKnowledgeInput;
            scene.Children.Add(knowledgeCard);
            knowledgeHide.Tick += delegate { HideKnowledge(); };
            knowledgeClock.Tick += delegate { OnReadingClock(); };
            Loaded += delegate {
                panel.NoteDesktopInput();
                ResetReadingSchedule();
                UpdateSpeakingAvailability();
                knowledgeClock.Start();
            };
            IsVisibleChanged += delegate {
                UpdateSpeakingAvailability();
                if (!IsVisible) InterruptKnowledge();
            };
        }

        void SpeakingActivityChanged(string activityName) { UpdateSpeakingAvailability(); }

        void KnowledgePreferenceChanged()
        {
            ++knowledgeRequest;
            waitingKnowledge.RemoveAll(n => !n.Manual);
            if (visibleKnowledge != null && !visibleKnowledge.Manual) HideKnowledge();
        }

        IntPtr OnPowerMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_POWERBROADCAST = 0x0218;
            if (msg == WM_POWERBROADCAST)
            {
                int kind = wParam.ToInt32();
                if (kind == 4 || kind == 6 || kind == 7 || kind == 18) // Suspend / resume broadcasts
                {
                    systemSuspended = kind == 4;
                    panel.MoodPowerChanged(systemSuspended);
                    UpdateSpeakingAvailability();
                    SyncReminderQueue();
                }
            }
            return IntPtr.Zero;
        }

        void UpdateSpeakingAvailability()
        {
            var now = knowledgeTime.Elapsed;
            // If Windows missed the suspend broadcast, the long dispatcher gap cannot count as awake time.
            if (awakeSession != null && now - lastSpeechTick > TimeSpan.FromMinutes(2)) EndAwakeSession(lastSpeechTick);
            bool awake = !cleaned && !systemSuspended && IsLoaded && IsVisible && !prefs.Sleeping && !panel.FocusSessionRunning;
            panel.SetLetterTimerPause(awake ? "" : prefs.Sleeping ? "桌宠正在休息，来信计时暂停。" :
                panel.FocusSessionRunning ? "你开启了专注，来信计时暂停。" : !IsVisible ? "桌宠已经收起，来信计时暂停。" :
                "来信计时已暂停。");
            if (awake == (awakeSession != null)) return;
            if (awake)
            {
                awakeSession = new CancellationTokenSource();
                lastSpeechTick = now;
                lastOnlineCheckpoint = now;
                // Preserve elapsed progress from older releases. A wait from the old
                // knowledge range (up to 120 minutes) cannot exceed the new 45-minute maximum.
                long? personal = prefs.SpeechRemainingTicks, fact = prefs.KnowledgeRemainingTicks ?? personal;
                nextSpeech = now + (personal.HasValue ? TimeSpan.FromTicks(Math.Min(personal.Value, TimeSpan.FromMinutes(45).Ticks)) : SpeechDelay(true));
                nextKnowledge = now + (fact.HasValue ? TimeSpan.FromTicks(Math.Min(fact.Value, TimeSpan.FromMinutes(45).Ticks)) : SpeechDelay(false));
                SaveSpeechProgress(now);
            }
            else EndAwakeSession(now);
        }

        void EndAwakeSession(TimeSpan at)
        {
            var old = awakeSession;
            awakeSession = null;
            InterruptKnowledge();
            SaveSpeechProgress(at);
            nextSpeech = nextKnowledge = TimeSpan.MaxValue;
            if (bubbleLetter != null && activeReminder == null) { bubbleTimer.Stop(); bubble.Visibility = Visibility.Hidden; }
            StopLetterBubbles();
            old.Cancel(); old.Dispose();
        }

        TimeSpan SpeechDelay(bool letter)
        {
            return letter ? panel.Reader.NextLetterInterval(random.NextDouble()) :
                TimeSpan.FromSeconds(random.Next(10 * 60, 45 * 60 + 1));
        }

        void SaveSpeechProgress(TimeSpan now)
        {
            if (now>lastOnlineCheckpoint) prefs.SpeechOnlineTicks += (now-lastOnlineCheckpoint).Ticks;
            lastOnlineCheckpoint=now;
            // MaxValue guards an in-flight opportunity. It is already due if the session is interrupted.
            prefs.SpeechRemainingTicks = nextSpeech == TimeSpan.MaxValue ? 0 : Math.Max(0L, (nextSpeech - now).Ticks);
            prefs.KnowledgeRemainingTicks = nextKnowledge == TimeSpan.MaxValue ? 0 : Math.Max(0L, (nextKnowledge - now).Ticks);
            nextSpeechCheckpoint = now.Add(SpeechCheckpointInterval);
            Persist();
        }

        void RefreshSpeechClock()
        {
            UpdateSpeakingAvailability();
            lastSpeechTick = knowledgeTime.Elapsed;
            if (awakeSession != null && lastSpeechTick >= nextSpeechCheckpoint)
                SaveSpeechProgress(lastSpeechTick);
        }

        bool CanFinishSpeech(CancellationToken token)
        {
            RefreshSpeechClock();
            return !token.IsCancellationRequested && awakeSession != null;
        }

        void DelayKnowledge() { nextIdleCard = knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(2)); }

        TimeSpan AfterMinutes(int min, int max)
        { return knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(random.Next(min * 60, max * 60 + 1))); }

        void ResetReadingSchedule()
        {
            DelayKnowledge();
            nextRead = knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(1));
        }

        TimeSpan NextReading()
        {
            switch (prefs.ReadingPace)
            {
                case 0: return AfterMinutes(40,65);
                case 2: return AfterMinutes(6,14);
                default: return AfterMinutes(18,35);
            }
        }

        void ReadingPaceChanged()
        {
            // A pace change adjusts the next interval without bypassing a budget or starting another first read.
            if (nextRead > knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(3))) nextRead = NextReading();
        }

        void ToggleReading()
        {
            try
            {
                panel.SetReadingAllowed(!prefs.AllowZhihuReading);
                if (prefs.AllowZhihuReading && !panel.ZhihuAccount.IsConnected) OpenPage("reading");
            }
            catch (Exception ex) { ShowBubble("阅读偏好未能保存：" + ex.Message, 7); }
        }

        void ReadingPreferenceChanged()
        {
            ResetReadingSchedule();
        }

        // A clock tick only checks local deadlines. Actual reading and speaking have separate schedules.
        internal async void OnReadingClock()
        {
            RefreshSpeechClock();
            if (awakeSession == null) return;
            var session = awakeSession;
            var now = knowledgeTime.Elapsed;
            try
            {
                PresentWaitingKnowledge();
                if (now >= nextRead && prefs.AllowZhihuReading && panel.ZhihuAccount.ReadingScope != null && !reading)
                {
                    if (panel.Reader.ModelAvailable)
                    {
                        nextRead = NextReading();
                        reading = true;
                        try { await panel.ReadOneAsync(knowledgeLifetime.Token); }
                        finally { reading = false; }
                    }
                    else nextRead = now.Add(TimeSpan.FromSeconds(15));
                }
                RefreshSpeechClock();
                if (session != awakeSession) return;
                now = knowledgeTime.Elapsed;
                bool letterDue = now >= nextSpeech;
                if (!letterDue && now < nextKnowledge) return;
                // An occupied desk defers an already-due knowledge card. It must not
                // consume another 10–45 minutes merely because the journal is still open.
                if (!letterDue && !prefs.MuteKnowledge) {
                    if (fetchingKnowledge || knowledgeCard.IsVisible || waitingKnowledge.Count != 0) return;
                    string reason = KnowledgeWait(false);
                    if (reason != null) {
                        panel.Knowledge.NoteEvent(false, "等空位", reason);
                        return;
                    }
                }
                if (letterDue) nextSpeech = TimeSpan.MaxValue;
                else nextKnowledge = TimeSpan.MaxValue;
                SaveSpeechProgress(knowledgeTime.Elapsed);
                bool waitingForChat = false;
                bool factFinished = prefs.MuteKnowledge;
                try
                {
                    if (!letterDue)
                    {
                        if (!prefs.MuteKnowledge) {
                            factFinished = true; // On provider failure, follow the normal cooldown.
                            factFinished = await OfferKnowledgeAsync(session.Token);
                        }
                    }
                    else if (!prefs.MuteLetters && prefs.ModelInitiative)
                    {
                        waitingForChat = await ConsiderLetter(session.Token);
                    }
                }
                finally
                {
                    RefreshSpeechClock();
                    if (session == awakeSession)
                    {
                        now = knowledgeTime.Elapsed;
                        if (letterDue) nextSpeech = now + (waitingForChat ? TimeSpan.FromMinutes(2) : SpeechDelay(true));
                        else if (nextKnowledge == TimeSpan.MaxValue)
                            nextKnowledge = factFinished ? now + SpeechDelay(false) : now;
                        SaveSpeechProgress(now);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("桌宠自主阅读暂停：" + ex.GetType().Name); }
        }

        private async Task<bool> ConsiderLetter(CancellationToken token)
        {
            string persona = panel.LetterPersonaId;
            LetterOutcome outcome;
            var opening = panel.Reader.ChooseLetterOpening(out outcome);
            if (opening == LetterOpening.Quiet) {
                panel.NoteLetterCheck(persona,outcome);
                return outcome == LetterOutcome.RecentConversation;
            }
            outcome = LetterOutcome.Changed;
            try {
                var letter = await panel.Reader.PrepareOpportunityAsync(opening,
                    panel.CurrentReplyExposure(),token,reason => outcome=reason);
                if (!CanFinishSpeech(token) || prefs.MuteLetters || !prefs.ModelInitiative) return false;
                if (PresentShare(letter)) outcome = LetterOutcome.Delivered;
            } catch (OperationCanceledException) { throw; }
            catch (Exception) { panel.NoteLetterCheck(persona,LetterOutcome.Unavailable); throw; }
            panel.NoteLetterCheck(persona,outcome);
            return outcome == LetterOutcome.RecentConversation || outcome == LetterOutcome.Changed;
        }

        internal bool PresentShare(ReadingShare share)
        {
            if (!IsVisible || cleaned || prefs.Sleeping || prefs.MuteLetters || !prefs.ModelInitiative || panel.FocusSessionRunning || share == null ||
                !share.IsLetter || !panel.Reader.MarkShown(share)) return false;
            panel.RefreshReadingDesk();
            ShowLetterNotification(share);
            return true;
        }

        async Task<bool> OfferKnowledgeAsync(CancellationToken token)
        {
            int request = ++knowledgeRequest;
            var card = await panel.Knowledge.PreviewAsync(token);
            if (!CanFinishSpeech(token) || request != knowledgeRequest || prefs.MuteKnowledge) return false;
            bool share = await panel.Reader.ShouldShareKnowledgeAsync(card, token);
            if (!CanFinishSpeech(token) || request != knowledgeRequest || prefs.MuteKnowledge) return false;
            if (!share) {
                panel.Knowledge.Declined(card);
                return true;
            }
            QueueKnowledge(card, false);
            return false; // The next interval starts on actual display, even if delivery has to wait.
        }

        void AccountSourceChanged()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(AccountSourceChanged)); return; }
            if (cleaned) return;
            ResetReadingSchedule();
        }

        internal async void RequestKnowledge(bool manual)
        {
            if (!manual || cleaned || fetchingKnowledge || !IsVisible || prefs.Sleeping) return;
            ++knowledgeRequest;
            DelayKnowledge();
            fetchingKnowledge = true;
            try
            {
                var card = await panel.Knowledge.PreviewAsync(knowledgeLifetime.Token, true);
                if (cleaned || !IsVisible || prefs.Sleeping) return;
                QueueKnowledge(card, true);
            }
            catch (OperationCanceledException) { }
            catch (Exception) { if (!cleaned && manual) ShowBubble("这条小知识暂时打不开，稍后再点看山试试。", 5); }
            finally { fetchingKnowledge = false; }
        }

        internal void DisplayKnowledge(ZhihuKnowledgeCard card)
        {
            if (activeReminder != null || card == null || !ZhihuOfficialClient.IsPostUrl(card.Url)) return;
            StopLetterBubbles();
            knowledgeCopy.ToolTip = card.Text;
            bubbleTimer.Stop(); bubble.Visibility = Visibility.Hidden;
            knowledgeCopy.Text = card.Text;
            knowledgeByline.Text = card.SourceLabel;
            knowledgeByline.ToolTip = card.SourceLabel + " · " + card.Author;
            originalLink.Tag = card.Url;
            originalLink.ToolTip = "打开知乎原帖 · " + card.Title;
            AutomationProperties.SetName(originalLink, "打开知乎原帖：" + card.Title);
            knowledgeCard.Visibility = Visibility.Visible;
            knowledgeHide.Stop();
            if (!knowledgeCard.IsMouseOver) StartKnowledgeTimer();
        }

        void OpenKnowledgeOriginal()
        {
            string target = originalLink.Tag as string;
            if (ZhihuOfficialClient.IsPostUrl(target)) panel.OpenZhihuBrowser(target);
        }

        void HideKnowledge()
        {
            knowledgeHide.Stop();
            visibleKnowledge = null;
            knowledgeCard.Visibility = Visibility.Hidden;
            originalLink.Tag = null;
        }

        void StopKnowledge()
        {
            InputManager.Current.PreProcessInput -= ObserveKnowledgeInput;
            panel.ZhihuAccount.Changed -= AccountSourceChanged;
            panel.ReadingPreferenceChanged -= ReadingPreferenceChanged;
            panel.KnowledgePreferenceChanged -= KnowledgePreferenceChanged;
            panel.ReadingPaceChanged -= ReadingPaceChanged;
            panel.ActivityChanged -= SpeakingActivityChanged;
            if (powerMessages != null && !powerMessages.IsDisposed) powerMessages.RemoveHook(OnPowerMessage);
            UpdateSpeakingAvailability();
            knowledgeClock.Stop(); knowledgeHide.Stop(); knowledgeLifetime.Cancel(); knowledgeLifetime.Dispose();
        }
    }
}
