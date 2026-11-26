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
        TimeSpan nextIdleCard, nextRead, nextSpeech, lastSpeechTick;
        TimeSpan nextSpeechCheckpoint;
        static readonly TimeSpan SpeechCheckpointInterval = TimeSpan.FromSeconds(30);
        CancellationTokenSource awakeSession;
        HwndSource powerMessages;
        Button originalLink;
        bool fetchingKnowledge, reading, preferPersonalLetter, systemSuspended;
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
            panel.ReadingPaceChanged += ReadingPaceChanged;
            panel.ActivityChanged += SpeakingActivityChanged;
            SourceInitialized += delegate {
                powerMessages = (HwndSource)PresentationSource.FromVisual(this);
                powerMessages.AddHook(OnPowerMessage);
            };
            var stamp = knowledgeHeading;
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
            knowledgeCard.Background = Paper.ColorOf("#EFF7FF"); knowledgeCard.BorderBrush = Paper.ColorOf("#8BB8DE");
            AutomationProperties.SetAutomationId(knowledgeCard, "KanshanKnowledge");
            knowledgeCard.BorderThickness = new Thickness(1); knowledgeCard.Padding = new Thickness(10, 6, 8, 7);
            knowledgeCard.CornerRadius = new CornerRadius(14, 14, 14, 4); knowledgeCard.Visibility = Visibility.Hidden;
            knowledgeCard.MouseEnter += delegate { knowledgeHide.Stop(); };
            knowledgeCard.MouseLeave += delegate { if (knowledgeCard.IsVisible) knowledgeHide.Start(); };
            scene.Children.Add(knowledgeCard);
            knowledgeHide.Tick += delegate { HideKnowledge(); };
            knowledgeClock.Tick += delegate { OnReadingClock(); };
            Loaded += delegate {
                ResetReadingSchedule();
                UpdateSpeakingAvailability();
                knowledgeClock.Start();
            };
            IsVisibleChanged += delegate {
                UpdateSpeakingAvailability();
                DelayKnowledge(); if (!IsVisible) HideKnowledge();
            };
        }

        void SpeakingActivityChanged(string activityName) { UpdateSpeakingAvailability(); }

        IntPtr OnPowerMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_POWERBROADCAST = 0x0218;
            if (msg == WM_POWERBROADCAST)
            {
                int kind = wParam.ToInt32();
                if (kind == 4 || kind == 6 || kind == 7 || kind == 18) // Suspend / resume broadcasts
                {
                    systemSuspended = kind == 4;
                    UpdateSpeakingAvailability();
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
            if (awake == (awakeSession != null)) return;
            if (awake)
            {
                awakeSession = new CancellationTokenSource();
                lastSpeechTick = now;
                if (prefs.SpeechRemainingTicks.HasValue)
                {
                    nextSpeech = now.Add(TimeSpan.FromTicks(prefs.SpeechRemainingTicks.Value));
                    nextSpeechCheckpoint = now.Add(SpeechCheckpointInterval);
                }
                else ScheduleNextSpeech(now);
            }
            else EndAwakeSession(now);
        }

        void EndAwakeSession(TimeSpan at)
        {
            var old = awakeSession;
            awakeSession = null;
            SaveSpeechProgress(at);
            nextSpeech = TimeSpan.MaxValue;
            old.Cancel(); old.Dispose();
        }

        void ScheduleNextSpeech(TimeSpan now)
        {
            nextSpeech = now.Add(TimeSpan.FromSeconds(random.Next(20 * 60, 120 * 60 + 1)));
            SaveSpeechProgress(now);
        }

        void SaveSpeechProgress(TimeSpan now)
        {
            // MaxValue guards an in-flight opportunity. It is already due if the session is interrupted.
            prefs.SpeechRemainingTicks = nextSpeech == TimeSpan.MaxValue ? 0 : Math.Max(0L, (nextSpeech - now).Ticks);
            nextSpeechCheckpoint = now.Add(SpeechCheckpointInterval);
            Persist();
        }

        void RefreshSpeechClock()
        {
            UpdateSpeakingAvailability();
            lastSpeechTick = knowledgeTime.Elapsed;
            if (awakeSession != null && nextSpeech != TimeSpan.MaxValue && lastSpeechTick >= nextSpeechCheckpoint)
                SaveSpeechProgress(lastSpeechTick);
        }

        bool CanFinishSpeech(CancellationToken token)
        {
            RefreshSpeechClock();
            return !token.IsCancellationRequested && awakeSession != null;
        }

        void DelayKnowledge() { nextIdleCard = knowledgeTime.Elapsed.Add(TimeSpan.FromMinutes(1)); }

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
                if (session != awakeSession || knowledgeTime.Elapsed < nextSpeech) return;
                nextSpeech = TimeSpan.MaxValue;
                SaveSpeechProgress(knowledgeTime.Elapsed);
                try
                {
                    bool fact = CanOfferKnowledge();
                    if (fact && (prefs.MuteLetters || random.Next(2) == 0))
                        await OfferKnowledgeAsync(session.Token);
                    else if (!prefs.MuteLetters)
                    {
                        var post = prefs.AllowZhihuReading && !preferPersonalLetter ? panel.Reader.PrepareShare(true) : null;
                        var token = session.Token;
                        var letter = post ?? await panel.Reader.PrepareQuietLetterAsync(token);
                        if (CanFinishSpeech(token))
                        {
                            preferPersonalLetter = post != null;
                            PresentShare(letter);
                        }
                    }
                }
                finally
                {
                    RefreshSpeechClock();
                    if (session == awakeSession) ScheduleNextSpeech(knowledgeTime.Elapsed);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("桌宠自主阅读暂停：" + ex.GetType().Name); }
        }

        internal bool PresentShare(ReadingShare share)
        {
            if (!IsVisible || cleaned || prefs.Sleeping || prefs.MuteLetters || panel.FocusSessionRunning || share == null ||
                !share.IsLetter || !panel.Reader.MarkShown(share)) return false;
            bool show = knowledgeTime.Elapsed >= nextIdleCard && CanShareIdleKnowledge() && !knowledgeCard.IsVisible;
            panel.RefreshReadingDesk();
            if (show)
            {
                ShowBubble(share.Text, 18, true);
                bubble.Background = Paper.ColorOf("#F8F1FF");
                bubble.BorderBrush = Paper.ColorOf("#B7A3D3");
                bubbleText.Inlines.Clear();
                bubbleText.Inlines.Add(new System.Windows.Documents.Run("知乎娘来信\n") {
                    Foreground = Paper.ColorOf("#6E4C99"), FontWeight = FontWeights.Bold });
                bubbleText.Inlines.Add(new System.Windows.Documents.Run(share.Text));
                bubbleOpensHistory = true;
                bubble.ToolTip = "点开聊天，回她一句";
                AutomationProperties.SetName(bubble, "知乎娘来信，点开聊天");
            }
            return true;
        }

        bool CanShareIdleKnowledge()
        {
            return IsVisible && !prefs.Sleeping && !pressing && !IsMouseOver &&
                !menuOpen && !panel.IsVisible && !panel.IsMiniChatVisible && !panel.IsPocketVisible && !panel.FocusSessionRunning &&
                !panel.IsBrowsingZhihu && (weather == null || !weather.IsVisible) && bubble.Visibility != Visibility.Visible;
        }

        bool CanOfferKnowledge()
        {
            return !cleaned && !fetchingKnowledge && !prefs.MuteKnowledge && !knowledgeCard.IsVisible &&
                knowledgeTime.Elapsed >= nextIdleCard && CanShareIdleKnowledge();
        }

        async Task OfferKnowledgeAsync(CancellationToken token)
        {
            int request = ++knowledgeRequest;
            var card = await panel.Knowledge.PreviewAsync(token);
            if (!CanFinishSpeech(token) || request != knowledgeRequest || !CanOfferKnowledge()) return;
            bool share = await panel.Reader.ShouldShareKnowledgeAsync(card, token);
            if (!CanFinishSpeech(token) || request != knowledgeRequest || !CanOfferKnowledge()) return;
            if (share)
            {
                DisplayKnowledge(card);
                panel.Knowledge.Shown(card);
            }
            else panel.Knowledge.Declined(card);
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
                var card = await panel.Knowledge.NextAsync(knowledgeLifetime.Token);
                if (cleaned || !IsVisible || prefs.Sleeping) return;
                DisplayKnowledge(card);
            }
            catch (OperationCanceledException) { }
            catch (Exception) { if (!cleaned && manual) ShowBubble("这条小知识暂时打不开，稍后再点看山试试。", 5); }
            finally { fetchingKnowledge = false; }
        }

        internal void DisplayKnowledge(ZhihuKnowledgeCard card)
        {
            if (card == null || !ZhihuOfficialClient.IsPostUrl(card.Url)) return;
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
            if (!knowledgeCard.IsMouseOver) knowledgeHide.Start();
        }

        void OpenKnowledgeOriginal()
        {
            string target = originalLink.Tag as string;
            if (ZhihuOfficialClient.IsPostUrl(target)) panel.OpenZhihuBrowser(target);
        }

        void HideKnowledge()
        {
            knowledgeHide.Stop();
            knowledgeCard.Visibility = Visibility.Hidden;
            originalLink.Tag = null;
        }

        void StopKnowledge()
        {
            panel.ZhihuAccount.Changed -= AccountSourceChanged;
            panel.ReadingPreferenceChanged -= ReadingPreferenceChanged;
            panel.ReadingPaceChanged -= ReadingPaceChanged;
            panel.ActivityChanged -= SpeakingActivityChanged;
            if (powerMessages != null && !powerMessages.IsDisposed) powerMessages.RemoveHook(OnPowerMessage);
            UpdateSpeakingAvailability();
            knowledgeClock.Stop(); knowledgeHide.Stop(); knowledgeLifetime.Cancel(); knowledgeLifetime.Dispose();
        }
    }
}
