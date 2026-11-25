using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        readonly Border knowledgeCard = new Border();
        readonly TextBlock knowledgeCopy = Paper.Text("", 13);
        readonly TextBlock knowledgeByline = Paper.Text("", 11, Paper.Soft);
        readonly TextBlock knowledgeHeading = Paper.Text("看山的小知识", 11, Paper.Blue, true);
        readonly DispatcherTimer knowledgeClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer knowledgeHide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(22) };
        readonly Stopwatch knowledgeTime = Stopwatch.StartNew();
        readonly CancellationTokenSource knowledgeLifetime = new CancellationTokenSource();
        TimeSpan nextIdleCard, nextRead, nextShare, nextLetter;
        ZhihuKnowledgeService knowledgeService;
        Button originalLink;
        bool fetchingKnowledge, reading;
        bool accountCardVisible;
        ReadingShare displayedShare;

        void InitializeKnowledge()
        {
            knowledgeService = new ZhihuKnowledgeService(panel.ChatStoreDirectory);
            var grid = new Grid();
            grid.RowDefinitions.Add(Paper.Row());
            grid.RowDefinitions.Add(Paper.Row());
            grid.ColumnDefinitions.Add(Paper.Col(true));
            grid.ColumnDefinitions.Add(Paper.Col());
            panel.ZhihuAccount.Changed += AccountSourceChanged;
            panel.ReadingPreferenceChanged += ReadingPreferenceChanged;
            panel.ReadingPaceChanged += ReadingPaceChanged;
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
            knowledgeCard.Background = Paper.White; knowledgeCard.BorderBrush = Paper.Line;
            knowledgeCard.BorderThickness = new Thickness(1); knowledgeCard.Padding = new Thickness(10, 6, 8, 7);
            knowledgeCard.CornerRadius = new CornerRadius(14, 14, 14, 4); knowledgeCard.Visibility = Visibility.Hidden;
            knowledgeCard.MouseEnter += delegate { knowledgeHide.Stop(); };
            knowledgeCard.MouseLeave += delegate { if (knowledgeCard.IsVisible) knowledgeHide.Start(); };
            scene.Children.Add(knowledgeCard);
            knowledgeHide.Tick += delegate { HideKnowledge(); };
            knowledgeClock.Tick += delegate { OnReadingClock(); };
            Loaded += delegate { ResetReadingSchedule(); knowledgeClock.Start(); };
            IsVisibleChanged += delegate { DelayKnowledge(); if (!IsVisible) HideKnowledge(); };
        }

        void DelayKnowledge() { nextIdleCard = knowledgeTime.Elapsed.Add(TimeSpan.FromMinutes(1)); }

        TimeSpan AfterMinutes(int min, int max)
        { return knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(random.Next(min * 60, max * 60 + 1))); }

        void ResetReadingSchedule()
        {
            DelayKnowledge();
            nextRead = knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(1));
            nextShare = AfterMinutes(6, 14);
            nextLetter = knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(random.Next(18, 76)));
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
            HideKnowledge();
            ResetReadingSchedule();
        }

        // A clock tick only checks local deadlines. Actual reading and speaking have separate schedules.
        internal async void OnReadingClock()
        {
            if (cleaned || !prefs.AllowZhihuReading || !IsVisible || prefs.Sleeping || panel.FocusSessionRunning ||
                panel.ZhihuAccount.ReadingScope == null) return;
            var now = knowledgeTime.Elapsed;
            if (reading || fetchingKnowledge) return;
            try
            {
                if (now >= nextRead)
                {
                    if (panel.Reader.ModelAvailable)
                    {
                        nextRead = NextReading();
                        reading = true;
                        try { await panel.ReadOneAsync(knowledgeLifetime.Token); }
                        finally { reading = false; }
                        return;
                    }
                    nextRead = now.Add(TimeSpan.FromSeconds(15));
                }
                if (now >= nextLetter)
                {
                    // An open journal or chat receives the letter silently. The desktop notice is optional.
                    nextLetter = AfterMinutes(2,5);
                    var letter = panel.Reader.PrepareShare(true);
                    if (letter != null && PresentShare(letter)) { nextLetter = AfterMinutes(90,180); return; }
                }
                if (now < nextShare || now < nextIdleCard || !CanShareIdleKnowledge() || knowledgeCard.IsVisible || prefs.MuteKnowledge) return;
                nextShare = AfterMinutes(14,32);
                var fact = panel.Reader.PrepareShare(false);
                if (fact != null) PresentShare(fact);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("桌宠自主阅读暂停：" + ex.GetType().Name); }
        }

        internal bool PresentShare(ReadingShare share)
        {
            if (!IsVisible || cleaned || prefs.Sleeping || panel.FocusSessionRunning || share == null || !panel.Reader.IsCurrent(share)) return false;
            if (share.IsLetter)
            {
                if (!panel.Reader.MarkShown(share)) return false;
                panel.RefreshReadingDesk();
                if (knowledgeTime.Elapsed < nextIdleCard || !CanShareIdleKnowledge() || knowledgeCard.IsVisible) return true;
            }
            var entry = share.Entry;
            DisplayKnowledge(new ZhihuKnowledgeCard { Title = entry.Title, Text = share.Text, Author = entry.Author,
                Url = entry.Url, SourceLabel = entry.Reason }, true);
            displayedShare = share;
            knowledgeHeading.Text = share.IsLetter ? "知乎娘来信" : "看山小知识";
            knowledgeHeading.Foreground = share.IsLetter ? Paper.Coral : Paper.Blue;
            knowledgeCard.BorderBrush = share.IsLetter ? Paper.Peach : Paper.Line;
            knowledgeCopy.ToolTip = share.Text;
            if (share.IsLetter || (knowledgeCard.IsVisible && panel.Reader.MarkShown(share))) return true;
            HideKnowledge();
            return false;
        }

        bool CanShareIdleKnowledge()
        {
            return IsVisible && !prefs.Sleeping && !pressing && !IsMouseOver &&
                !menuOpen && !panel.IsVisible && !panel.IsMiniChatVisible && !panel.IsPocketVisible && !panel.FocusSessionRunning &&
                (weather == null || !weather.IsVisible) && bubble.Visibility != Visibility.Visible;
        }

        void AccountSourceChanged()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(AccountSourceChanged)); return; }
            if (cleaned) return;
            if (accountCardVisible) HideKnowledge();
            ResetReadingSchedule();
        }

        internal async void RequestKnowledge(bool manual)
        {
            if (!manual || cleaned || fetchingKnowledge) return;
            DelayKnowledge();
            fetchingKnowledge = true;
            try
            {
                var account = panel.ZhihuAccount;
                if (account.IsConnected)
                {
                    int revision = account.Revision;
                    try
                    {
                        var posts = await account.RecommendAsync(null, knowledgeLifetime.Token);
                        if (cleaned || !IsVisible || revision != account.Revision) return;
                        var post = account.TakeForCard(posts, revision);
                        if (post != null)
                        {
                            DisplayKnowledge(new ZhihuKnowledgeCard {
                                Title = post.Title, Text = post.Title, Author = post.Author, Url = post.Url,
                                SourceLabel = "按公开收藏推荐"
                            }, true);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!(ex is InvalidOperationException || ex is TimeoutException || ex is System.IO.InvalidDataException)) throw;
                        if (revision != account.Revision) return;
                    }
                }
                var card = await knowledgeService.NextAsync(knowledgeLifetime.Token);
                if (cleaned || !IsVisible) return;
                DisplayKnowledge(card);
            }
            catch (OperationCanceledException) { }
            catch (Exception) { if (!cleaned && manual) ShowBubble("这条小知识暂时打不开，稍后再点看山试试。", 5); }
            finally { fetchingKnowledge = false; }
        }

        internal void DisplayKnowledge(ZhihuKnowledgeCard card) { DisplayKnowledge(card, false); }

        void DisplayKnowledge(ZhihuKnowledgeCard card, bool fromAccount)
        {
            if (card == null || !(fromAccount ? ZhihuOfficialClient.IsPostUrl(card.Url) : ZhihuKnowledgeService.IsOriginalUrl(card.Url))) return;
            accountCardVisible = fromAccount;
            displayedShare = null;
            knowledgeHeading.Text = fromAccount ? "按收藏推荐" : "看山的小知识";
            knowledgeHeading.Foreground = Paper.Blue; knowledgeCard.BorderBrush = Paper.Line;
            knowledgeCopy.ToolTip = card.Text;
            bubbleTimer.Stop(); bubble.Visibility = Visibility.Hidden;
            knowledgeCopy.Text = card.Text;
            knowledgeByline.Text = card.Author;
            knowledgeByline.ToolTip = card.SourceLabel + " · " + card.Author;
            originalLink.Tag = card.Url;
            originalLink.ToolTip = "打开知乎原帖 · " + card.Title;
            AutomationProperties.SetName(originalLink, "打开知乎原帖：" + card.Title);
            knowledgeCard.Visibility = Visibility.Visible;
            knowledgeHide.Stop();
            if (!knowledgeCard.IsMouseOver) knowledgeHide.Start();
            nextShare = AfterMinutes(14, 32);
        }

        void OpenKnowledgeOriginal()
        {
            string target = originalLink.Tag as string;
            if (displayedShare != null && !panel.Reader.IsCurrent(displayedShare)) { HideKnowledge(); return; }
            if (!(accountCardVisible ? ZhihuOfficialClient.IsPostUrl(target) : ZhihuKnowledgeService.IsOriginalUrl(target))) return;
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Win32Exception) { ShowBubble("请先设置默认浏览器，再打开知乎原帖。", 6); }
        }

        void HideKnowledge()
        {
            knowledgeHide.Stop();
            knowledgeCard.Visibility = Visibility.Hidden;
            accountCardVisible = false;
            displayedShare = null;
            originalLink.Tag = null;
        }

        void StopKnowledge()
        {
            panel.ZhihuAccount.Changed -= AccountSourceChanged;
            panel.ReadingPreferenceChanged -= ReadingPreferenceChanged;
            panel.ReadingPaceChanged -= ReadingPaceChanged;
            knowledgeClock.Stop(); knowledgeHide.Stop(); knowledgeLifetime.Cancel(); knowledgeLifetime.Dispose();
        }
    }
}
