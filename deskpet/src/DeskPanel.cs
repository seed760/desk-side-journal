using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel : Window
    {
        private readonly CompanionService service;
        internal void MoodPowerChanged(bool suspended) { service.MoodPowerChanged(suspended); }
        internal string ChatStoreDirectory { get { return service.ChatDataDirectory; } }
        internal ZhihuAccountService ZhihuAccount { get { return service.Zhihu; } }
        internal readonly DesktopPreferences DesktopPrefs;
        internal readonly DevicePermissions Permissions;
        internal readonly ZhihuReadingService Reader;
        internal readonly ZhihuKnowledgeService Knowledge;
        internal bool FocusSessionRunning { get { return IsFocusRunning; } }
        private readonly AgendaView agenda;
        private readonly IDictation voiceInput;
        private readonly Grid stage = new Grid();
        private readonly Dictionary<string, Button> menu = new Dictionary<string, Button>();
        private readonly Dictionary<string, string> drafts = new Dictionary<string, string>();
        private string currentPage = "", pendingPersona = "", chatError = "";
        private ChatEntry pendingMessage;
        private ChatImageAttachment pendingImage;
        private DateTime conversationDate;
        private CancellationTokenSource sending;
        internal bool WaitingForReply { get { return sending != null; } }
        internal event Action ReplyWaitChanged;
        private void SetSending(CancellationTokenSource value)
        {
            sending = value;
            var changed = ReplyWaitChanged;
            if (changed != null) changed();
        }
        private bool quitting;
        private TextBox composer;
        private ScrollViewer chatScroll;
        private TextBlock chatStatus;
        private ScrollViewer positionedChat;
        private CancellationTokenSource journalCheck;
        private string journalAccessStatus="";
        private Button journalRetry;
        private Button voiceButton;
        private bool listening;
        private StackPanel conversationList;
        private const int ChatPageSize = 80;
        private int? chatPageFirst, chatPageEnd;
        private int chatRender;
        private string chatPagePersona;
        public event Action<string> CompanionNotice, ActivityChanged, ReplyReceived;
        internal event Action<string> ReplyBubbleReceived;
        internal event Action<PetAction> ReplyExpressionRequested;
        internal event Action NoticeViewChanged;
        private int? unreadLetters;
        private bool ViewingJournal { get { return IsActive && IsVisible && WindowState != WindowState.Minimized && !miniMode; } }
        internal bool ViewingLetters { get { return ViewingJournal && currentPage == "chat"; } }
        internal bool ViewingReminders { get { return ViewingJournal && currentPage == "agenda" && agenda.ShowsNotices; } }
        internal int UpdateUnreadLetters()
        {
            if (!unreadLetters.HasValue || (ViewingLetters && unreadLetters != 0))
            {
                try { unreadLetters = service.CountUnreadLetters(ViewingLetters); }
                catch (System.IO.IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return unreadLetters.GetValueOrDefault();
        }
        internal int UpdateUnreadReminders()
        {
            if (ViewingReminders) agenda.AcknowledgeDisplayedNotices();
            return agenda.UnseenNotices;
        }
        internal AgendaView Reminders { get { return agenda; } }
        private void CheckNoticeView() { if (NoticeViewChanged != null) NoticeViewChanged(); }

        public DeskPanel(CompanionService service) : this(service, null) { }

        internal DeskPanel(CompanionService service, DevicePermissions permissions, IDictation dictation = null)
        {
            this.service = service;
            voiceInput = dictation ?? new VoiceInput();
            Permissions = permissions ?? new DevicePermissions(service.DataDirectory);
            DesktopPrefs = DesktopPreferences.Load(service.DataDirectory);
            service.MuteChatExpressions = DesktopPrefs.MuteChatExpressions;
            Knowledge = new ZhihuKnowledgeService(service.ChatDataDirectory, service.Zhihu);
            Reader = new ZhihuReadingService(service);
            Reader.SetPace(DesktopPrefs.ReadingPace);
            Reader.SetEnabled(DesktopPrefs.AllowZhihuReading);
            ZhihuAccount.Changed += OnReadingBindingChanged;
            service.LetterDelivered += OnChatLetterDelivered;
            service.ContextUsageChanged += OnContextUsageChanged;
            service.AchievementsChanged += RefreshAchievementGallery;
            ZhihuAccount.Changed += RefreshChatTimeline;
            Title = "知乎娘 · 桌边手记  v" + ReleaseInfo.Version;
            Icon = Art.Portrait;
            Paper.FontRole(this, "Body");
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
            Background = Paper.Canvas;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(746, area.Width); Height = Math.Min(556, area.Height);
            MinWidth = Math.Min(450, area.Width); MinHeight = Math.Min(380, area.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            UseLayoutRounding = true;
            Content = BuildNotebook();
            agenda = new AgendaView(service);
            agenda.AgendaChanged += CheckNoticeView;
            agenda.NoticePageOpened += CheckNoticeView;
            InitializeFocus();
            Navigate(DesktopPrefs.LastJournalPage);
            Closing += OnClosing;
            Activated += delegate {
                Dispatcher.BeginInvoke(new Action(CheckNoticeView));
                if (conversationList != null && conversationDate != BeijingTime.Today) FillConversation();
            };
            IsVisibleChanged += delegate { if (!IsVisible) EndListening(); SignalActivity(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && !e.Handled && !(Keyboard.FocusedElement is ComboBox) &&
                    (sending == null || currentPage != "chat")) { Hide(); e.Handled = true; }
            };
        }
        public void Navigate(string page)
        {
            HidePocket();
            if (!menu.ContainsKey(page ?? "")) page = "chat";
            if (miniMode) LeaveMiniChat();
            if (currentPage == page && currentPage.Length != 0) return;
            string previousPage = currentPage;
            var previousSheet = PrepareNotebookTurn(previousPage);
            EndListening(); RememberDraft(); currentPage = page;
            if (DesktopPrefs.LastJournalPage != page)
            {
                DesktopPrefs.LastJournalPage = page;
                if (IsVisible) {
                    try { DesktopPrefs.Save(service.DataDirectory); }
                    catch (System.IO.IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            RefreshStage();
            StartNotebookTurn(previousSheet, previousPage, page);
        }
        private void RememberDraft()
        {
            if (currentPage == "chat" && composer != null && composer.Tag is string)
            {
                drafts[(string)composer.Tag] = composer.Text;
                draftCarets[(string)composer.Tag] = composer.CaretIndex;
            }
        }
        private void RefreshStage()
        {
            if (diaryWindow != null && diaryWindow.PersonaId != service.ActivePersona.Id) diaryWindow.Close();
            CancelJournalCheck();
            positionedChat=null;
            ResetContextMeter();
            stage.Children.Clear(); composer = null; chatScroll = null; conversationList = null; chatStatus = null;
            focusDisplay = null; focusToggle = null; focusTask = null; focusLength = null;
            if (miniMode)
            {
                BuildMiniContent();
                SignalActivity();
                return;
            }
            SelectNotebookPage();
            switch (currentPage)
            {
                case "chat": stage.Children.Add(ChatView()); break;
                case "game": stage.Children.Add(GameView()); break;
                case "settings": stage.Children.Add(SettingsView()); break;
                case "focus": stage.Children.Add(FocusView()); break;
                case "agenda": stage.Children.Add(agenda); break;
            }
            SignalActivity();
        }
        private void Tell(string message)
        { var callback = CompanionNotice; if (callback != null && !quitting) callback(message); }
        private void SignalActivity()
        {
            CheckNoticeView();
            var callback = ActivityChanged;
            if (callback != null && !quitting)
                callback(IsFocusRunning ? "focus" : !IsVisible && !IsMiniChatVisible ? "idle" : currentPage == "game" ? "game" : currentPage == "chat" ? "chat" : "idle");
        }
        private void OnClosing(object sender, CancelEventArgs e)
        { if (!quitting) { e.Cancel = true; Hide(); } }
        public void ShutdownPanel()
        {
            if (quitting) return;
            quitting = true;
            CancelJournalCheck();
            StopReplyPresentation();
            ZhihuAccount.Changed -= OnReadingBindingChanged;
            ZhihuAccount.Changed -= RefreshChatTimeline;
            service.LetterDelivered -= OnChatLetterDelivered;
            service.ContextUsageChanged -= OnContextUsageChanged;
            service.AchievementsChanged -= RefreshAchievementGallery;
            ResetContextMeter();
            Reader.Dispose();
            CloseZhihuBrowser();
            if (sending != null) sending.Cancel();
            if (miniWindow != null) miniWindow.Close();
            if (pocketWindow != null) pocketWindow.Close();
            if (diaryWindow != null) diaryWindow.Close();
            voiceInput.Dispose(); agenda.Stop(); StopFocus(); Close();
        }
        private UIElement ChatView()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(Paper.Row()); grid.RowDefinitions.Add(Paper.Row(true)); grid.RowDefinitions.Add(Paper.Row());
            var title = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var mine = AvatarButton(); DockPanel.SetDock(mine, Dock.Right); title.Children.Add(mine);
            var browse = Paper.Button("一起看知乎", OpenReadingTogether);
            JournalFeedback.UseButtonSound(browse);
            AutomationProperties.SetName(browse, "一起看知乎"); DockPanel.SetDock(browse, Dock.Right);
            browse.VerticalAlignment = VerticalAlignment.Center; browse.Margin = new Thickness(0, 0, 7, 0);
            title.Children.Add(browse);
            var ownerPortrait=DiaryPortrait(Portrait(Art.Portrait,32,service.ActivePersona.Name+"头像"));
            ownerPortrait.VerticalAlignment=VerticalAlignment.Center; ownerPortrait.Margin=new Thickness(0,0,6,0);
            title.Children.Add(ownerPortrait); title.Children.Add(Paper.Text("桌边聊天", 26, Paper.Ink, true)); Paper.Put(grid, title);
            conversationList = new StackPanel { Margin = new Thickness(6, 4, 7, 2) };
            AutomationProperties.SetName(conversationList, "聊天记录");
            chatScroll = Paper.Scroll(conversationList);
            var journalScroll=chatScroll;
            journalScroll.IsVisibleChanged += delegate {
                if (journalScroll!=chatScroll) return;
                if (!journalScroll.IsVisible) { CancelJournalCheck(); return; }
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate { OpenTranscript(journalScroll); }));
            };
            Paper.Put(grid, chatScroll, 1);
            var foot = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
            chatStatus = Paper.Text("", 12, Paper.Soft); chatStatus.Margin = new Thickness(2, 0, 0, 6);
            var statusLine=new DockPanel();
            journalRetry=Paper.Button("重新核对",delegate { OpenTranscript(journalScroll); });
            journalRetry.Visibility=Visibility.Collapsed; journalRetry.Padding=new Thickness(7,1,7,1);
            DockPanel.SetDock(journalRetry,Dock.Right); statusLine.Children.Add(journalRetry);
            statusLine.Children.Add(chatStatus); foot.Children.Add(statusLine); foot.Children.Add(CreateDictationActions());
            var entry = new Grid();
            entry.RowDefinitions.Add(Paper.Row()); entry.RowDefinitions.Add(Paper.Row());
            composer = MakeChatEditor();
            AddDraftPreview(foot);
            composer.MinHeight = 33; composer.MaxHeight = 82; composer.MaxLines = 4;
            composer.Background = Brushes.Transparent; composer.BorderThickness = new Thickness(0);
            composer.Padding = new Thickness(5, 3, 3, 4); composer.CaretBrush = Paper.Blue;
            var writing = new Grid(); writing.Children.Add(composer);
            var hint = Paper.Text("写给" + service.ActivePersona.Name + "…", 14, Paper.Soft);
            hint.Margin = composer.Padding; hint.IsHitTestVisible = false; hint.Opacity = .78;
            var box = composer;
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            writing.Children.Add(hint); AddPostArrow(writing, hint); Paper.Put(entry, AddContextQuill(writing, false));
            var toolbar = new DockPanel { LastChildFill = false, Margin = new Thickness(4, 3, 0, 0) };
            Paper.Put(entry, toolbar, 1);
            voiceButton = Paper.Button(listening ? "停止" : "语音", ToggleListening);
            voiceButton.ContextMenu = MakeVoiceMenu();
            voiceButton.IsEnabled = sending == null; voiceButton.Margin = new Thickness(7, 0, 0, 0);
            voiceButton.ToolTip = "语音转文字，确认后再发送";
            voiceButton.Margin = new Thickness(0, 0, 4, 0); voiceButton.MinHeight = 25; voiceButton.Padding = new Thickness(7, 2, 7, 2);
            toolbar.Children.Add(voiceButton);
            var picture = ChatTools.Button(ChatTools.Picture, ChatTools.Sky, "添加图片", ChooseChatImage);
            picture.Margin = new Thickness(5, 0, 0, 0);
            picture.VerticalAlignment = VerticalAlignment.Center; toolbar.Children.Add(picture);
            var button = sending == null ? Paper.Button("发送", SendMessage, true) :
                Paper.Button("取消", delegate { if (sending != null) sending.Cancel(); });
            button.MinWidth = 61; button.MinHeight = 27; button.Padding = new Thickness(9, 3, 9, 3);
            DockPanel.SetDock(button,Dock.Right); toolbar.Children.Add(button);
            DockPanel.SetDock(contextButton, Dock.Right); toolbar.Children.Add(contextButton);
            foot.Children.Add(Paper.Card(entry, new Thickness(8, 6, 8, 6), Paper.White, Paper.ColorOf("#BACEDA"), 10)); Paper.Put(grid, foot, 2);
            FillConversation();
            return grid;
        }
        private void OnChatLetterDelivered(string id)
        { RefreshChatTimeline(); }

        private void CancelJournalCheck()
        {
            var pending=journalCheck; journalCheck=null;
            if (pending!=null) pending.Cancel();
            journalAccessStatus="";
            if (journalRetry!=null) journalRetry.Visibility=Visibility.Collapsed;
        }

        private async void OpenTranscript(ScrollViewer scroll)
        {
            if (quitting || scroll!=chatScroll || !scroll.IsVisible || journalCheck!=null) return;
            // The journal can be constructed while its window is hidden, before it has a viewport.
            if (positionedChat!=scroll) {
                scroll.UpdateLayout();
                if (chatPageEnd.HasValue) scroll.ScrollToTop(); else scroll.ScrollToEnd();
                scroll.UpdateLayout();
                positionedChat=scroll;
            }
            journalRetry.Visibility=Visibility.Collapsed; journalAccessStatus=""; ShowChatStatus();
            if (sending!=null || !service.JournalNeedsWebsiteIdentity()) return;
            string persona=chatPagePersona;
            var check=new CancellationTokenSource(); journalCheck=check;
            bool failed=false;
            try {
                journalAccessStatus="正在核对知乎登录账号，稍后补上相关对话…"; ShowChatStatus();
                await ZhihuAccount.VerifyWebsiteOwnerAsync(ZhihuAccount.Revision,check.Token);
            } catch (OperationCanceledException) {
                // Closing the view and changing the browser grant both cancel this lookup.
            } catch (Exception error) {
                if (!(error is InvalidOperationException || error is TimeoutException || error is System.IO.IOException ||
                    error is UnauthorizedAccessException || error is System.Runtime.InteropServices.COMException ||
                    error is System.ComponentModel.Win32Exception || error is DllNotFoundException)) throw;
                failed=true;
            } finally {
                if (journalCheck==check) {
                    journalCheck=null;
                    if (!quitting && scroll==chatScroll && persona==service.ActivePersona.Id) {
                        journalAccessStatus=failed ? "部分对话需要核对知乎账号。请检查网络和「一起看知乎」的登录状态。" : "";
                        journalRetry.Visibility=failed ? Visibility.Visible : Visibility.Collapsed;
                        if (failed) ShowChatStatus(); else FillConversation();
                    }
                }
                check.Dispose();
            }
        }

        private void ShowChatStatus()
        {
            chatStatus.Text = listening ? "正在听，请说话…" : chatError.Length > 0 ? chatError :
                sending != null ? "正在等回复…" : journalAccessStatus;
            chatStatus.Visibility = chatStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            chatStatus.Foreground = chatError.Length > 0 ? Paper.Coral : Paper.Soft;
        }

        private void RefreshChatTimeline()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                if (quitting) return;
                unreadLetters = null;
                CheckNoticeView();
                if (currentPage != "chat") return;
                if (miniMode) UpdateMiniSources();
                else FillConversation();
            }));
        }

        private void FillConversation(int revealIndex = -1, bool atTop = true)
        {
            if (miniMode) { UpdateMiniStatus(); return; }
            var list = conversationList; var scroll = chatScroll;
            if (list == null) return;
            if (!scroll.IsVisible) positionedChat=null;
            int render=++chatRender;
            // Keep the same visible bubble on an in-place update (letter arrival or account verification).
            ChatEntry anchor=null;
            double anchorY=0;
            if (revealIndex<0 && positionedChat==scroll && scroll.IsVisible && scroll.ViewportHeight>0 &&
                (chatPageEnd.HasValue || scroll.VerticalOffset+2 < scroll.ScrollableHeight)) {
                foreach (var row in list.Children.OfType<DockPanel>()) {
                    double y=row.TranslatePoint(new Point(),scroll).Y;
                    if (y+row.ActualHeight<=0) continue;
                    anchor=row.DataContext as ChatEntry; anchorY=y; break;
                }
            }
            list.Children.Clear();
            var history = service.Transcript; var activePersona = service.ActivePersona;
            ApplyReplyPresentation(history, activePersona.Id);
            string persona = activePersona.Name;
            if (pendingMessage != null && pendingPersona == activePersona.Id)
                IncludePendingMessage(history, pendingMessage);
            if (chatPagePersona != activePersona.Id) { chatPageFirst=chatPageEnd=null; anchor=null; }
            if (chatPageEnd >= history.Count) chatPageEnd = null;
            chatPagePersona = activePersona.Id;
            int end = chatPageEnd ?? history.Count;
            int first = Math.Max(0,Math.Max(end-2*ChatPageSize,Math.Min(chatPageFirst ?? end-ChatPageSize,end-1)));
            if (first > 0) AddChatPageButton(list,"更早的消息", delegate {
                chatPageFirst=Math.Max(0,first-ChatPageSize); chatPageEnd=Math.Min(end,first+ChatPageSize);
                FillConversation(first-1,true);
            });
            if (history.Count == 0)
            {
                var blank = new StackPanel { Margin = new Thickness(10, 30, 10, 22), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 320 };
                var portrait = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = Paper.BlueTint };
                if (Art.Portrait != null) portrait.Background = new ImageBrush(Art.Portrait) { Stretch = Stretch.UniformToFill };
                blank.Children.Add(DiaryPortrait(portrait));
                var greeting = Paper.Text("和" + persona + "聊一会儿", 18, Paper.Ink, true);
                greeting.TextAlignment = TextAlignment.Center; greeting.Margin = new Thickness(0, 10, 0, 5); blank.Children.Add(greeting);
                var tip = Paper.Text("从今天想聊的一件小事开始。", 13, Paper.Soft);
                tip.TextAlignment = TextAlignment.Center; blank.Children.Add(tip); list.Children.Add(blank);
            }
            FrameworkElement target=null;
            DateTime? previousUtc = null;
            conversationDate = BeijingTime.Today;
            for (int index = first; index < end; index++)
            {
                var turn = history[index];
                string time = GroupTimeLabel(previousUtc, turn.SentAtUtc, conversationDate);
                if (time != null)
                {
                    var stamp = Paper.Text(time, 12, Paper.Soft);
                    stamp.HorizontalAlignment = HorizontalAlignment.Center;
                    stamp.Margin = new Thickness(0, 3, 0, 9);
                    list.Children.Add(stamp);
                }
                AddChatBubble(list, turn, activePersona);
                if (index==revealIndex || (anchor!=null && target==null && SameDisplayedBubble(anchor,turn)))
                    target=(FrameworkElement)list.Children[list.Children.Count-1];
                previousUtc = turn.SentAtUtc;
            }
            if (end < history.Count)
                AddChatPageButton(list,"较新的消息", delegate {
                    chatPageFirst=Math.Max(first,end-ChatPageSize); chatPageEnd=Math.Min(history.Count,end+ChatPageSize);
                    FillConversation(end,false);
                });
            SeeDiaryInJournal(history,first,end);
            RefreshDictationActions();
            ShowChatStatus();
            if (history.Count > 0 || sending != null)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                    if (scroll!=chatScroll || render!=chatRender || !scroll.IsVisible) return;
                    scroll.UpdateLayout();
                    positionedChat=scroll;
                    if(target!=null) {
                        double y=target.TranslatePoint(new Point(),scroll).Y;
                        double requested=revealIndex<0 ? anchorY : atTop ? 0 : Math.Max(0,scroll.ViewportHeight-target.ActualHeight);
                        scroll.ScrollToVerticalOffset(scroll.VerticalOffset+y-requested);
                    } else if (chatPageEnd.HasValue) scroll.ScrollToTop(); else scroll.ScrollToEnd();
                }));
        }
        private static bool SameDisplayedBubble(ChatEntry a,ChatEntry b)
        {
            return a.Role==b.Role && a.SentAtUtc==b.SentAtUtc && a.DiaryMessageId==b.DiaryMessageId && a.Content==b.Content;
        }

        private void AddChatPageButton(StackPanel list, string label, Action read)
        {
            var button = Paper.Button(label,read);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.Margin = new Thickness(0, 5, 0, 8);
            AutomationProperties.SetName(button, label);
            list.Children.Add(button);
        }
        internal static void IncludePendingMessage(List<ChatEntry> history, ChatEntry pending)
        {
            // A letter can trigger a repaint after a reply was saved but before the send continuation ran.
            // The local JSON store preserves milliseconds, while the pending message holds the original ticks.
            var latest = history.LastOrDefault(t => t.Role == "user");
            if (latest != null && latest.Content == pending.Content && latest.SentAtUtc.HasValue &&
                latest.SentAtUtc.Value.Ticks / TimeSpan.TicksPerMillisecond ==
                pending.SentAtUtc.Value.Ticks / TimeSpan.TicksPerMillisecond) return;
            CompanionService.InsertTranscriptQuestion(history, pending);
        }

        internal static string GroupTimeLabel(DateTime? previousUtc, DateTime? currentUtc, DateTime beijingToday)
        {
            if (!currentUtc.HasValue) return null;
            DateTime local = BeijingTime.FromUtc(currentUtc.Value);
            if (previousUtc.HasValue && local.Date == BeijingTime.FromUtc(previousUtc.Value).Date &&
                currentUtc >= previousUtc && currentUtc.Value - previousUtc.Value < TimeSpan.FromMinutes(5)) return null;
            string format = local.Date == beijingToday ? "HH:mm" :
                local.Date == beijingToday.AddDays(-1) ? "'昨天' HH:mm" :
                local.Year == beijingToday.Year ? "M月d日 HH:mm" : "yyyy年M月d日 HH:mm";
            return local.ToString(format, CultureInfo.InvariantCulture);
        }
        private static bool IsLoopback(string input)
        { Uri uri; return Uri.TryCreate(input, UriKind.Absolute, out uri) && uri.IsLoopback; }
        private void EndListening()
        {
            if (!listening) return;
            voiceInput.Stop(); listening = false;
            ShowVoiceButtonState();
            if (currentPage == "chat" && !quitting) FillConversation();
        }
        private void ToggleListening()
        {
            if (listening) { EndListening(); return; }
            if (composer == null || sending != null || !AllowDictation()) return;
            bool useSystem;
            try { useSystem = Permissions.PreferSystemTyping; }
            catch (System.IO.IOException) { useSystem = false; }
            catch (UnauthorizedAccessException) { useSystem = false; }
            if (useSystem) { StartSystemDictation(); return; }
            systemDictationEditor = null;
            listening = true; ShowVoiceButtonState(); chatError = ""; FillConversation();
            voiceInput.Start(delegate(string words) {
                if (!listening || quitting || currentPage != "chat" || composer == null) return;
                listening = false; ShowVoiceButtonState();
                int at = composer.SelectionStart; string added = words ?? "";
                int capacity = Math.Max(0, composer.MaxLength - (composer.Text.Length - composer.SelectionLength));
                if (added.Length > capacity) added = added.Substring(0, capacity);
                composer.SelectedText = added; composer.CaretIndex = at + added.Length; composer.Focus();
                FillConversation();
            }, delegate(string failure) {
                if (!listening || quitting) return;
                listening = false; ShowVoiceButtonState(); chatError = failure; FillConversation();
            });
        }

        private bool AllowDictation()
        {
            try
            {
                if (Permissions.Request(miniMode ? miniWindow : this, DeviceFeature.Microphone) != true)
                {
                    chatError = "当前使用键盘输入。可在「设置 → 接口 → 设备权限」开启听写。";
                    FillConversation(); composer.Focus(); return false;
                }
            }
            catch (Exception ex)
            {
                if (!(ex is System.IO.IOException || ex is UnauthorizedAccessException)) throw;
                chatError = "未能保存麦克风选择，可以继续打字。"; FillConversation(); return false;
            }
            return true;
        }

        private void AddSourceLinks(Panel panel, List<ChatSource> sources)
        {
            foreach (var source in ChatSource.Displayed(sources))
            {
                string url = source.Url, title = source.Title;
                if (source.Kind == "local-html") {
                    var copy = Paper.Button("复制本地链接 · " + title, null);
                    copy.Click += delegate {
                        try { CopyLocalAddress(url); copy.Content = "已复制 · " + title; }
                        catch (System.Runtime.InteropServices.ExternalException) { chatError = "剪贴板正忙，稍后再点一次。"; FillConversation(); }
                    };
                    copy.ToolTip = url;
                    copy.MinHeight = 23; copy.Padding = new Thickness(4,2,4,2);
                    copy.HorizontalAlignment = HorizontalAlignment.Left;
                    AutomationProperties.SetName(copy, "复制本地链接：" + title);
                    panel.Children.Add(copy);
                    continue;
                }
                bool outside = (source.Kind == "browser" || source.Kind == "web") && !ZhihuWebsite.AllowedPage(url);
                string kind = ZhihuOfficialClient.IsPostUrl(url) ? "原帖" : ZhihuProfileWeb.IsPerson(url) ? "用户主页" : "页面";
                var link = Paper.Button("", delegate {
                    if (outside) OpenPublicSource(source);
                    else OpenZhihuBrowser(url);
                });
                var caption = Paper.Text("↗ " + (kind == "用户主页" ? "主页 · " : "") + title, 12, Paper.Blue);
                caption.TextWrapping = TextWrapping.NoWrap;
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                link.Content = caption; link.MinHeight = 23;
                link.HorizontalContentAlignment = HorizontalAlignment.Left;
                link.Background = Brushes.Transparent; link.BorderThickness = new Thickness(0);
                link.Padding = new Thickness(4, 2, 4, 2);
                link.ToolTip = outside ? "在浏览器打开 " + new Uri(url).DnsSafeHost + "\n" + title : "打开知乎" + kind + " · " + title;
                AutomationProperties.SetName(link, (outside ? "打开网页来源" : "打开知乎" + kind) + "：" + title);
                panel.Children.Add(link);
                if (!String.IsNullOrWhiteSpace(source.ImageCredit) &&
                    (source.Kind == "browser" || source.Kind == "web" && ChatSource.IsThumbnail(source.ThumbnailUrl))) {
                    var credit = Paper.Text(source.ImageCredit, 11, Paper.Soft);
                    credit.Margin = new Thickness(5, 0, 0, 3);
                    credit.MaxHeight = 32; credit.TextTrimming = TextTrimming.CharacterEllipsis;
                    credit.ToolTip = source.ImageCredit;
                    panel.Children.Add(credit);
                }
            }
        }
        internal Action<string> LaunchPublicPage = url => System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        internal Action<string> CopyLocalAddress = url => Clipboard.SetText(url);

        private void OpenPublicSource(ChatSource source)
        {
            if (quitting || (source.Kind != "browser" && source.Kind != "web") || !source.HasUsableLink) return;
            try { LaunchPublicPage(source.Url); }
            catch (Exception error) {
                if (!(error is System.ComponentModel.Win32Exception || error is InvalidOperationException)) throw;
                chatError = "系统浏览器未能打开这个网页。";
                FillConversation();
            }
        }
        private async void SendMessage() { await SendChatAsync(null); }

        private async Task SendChatAsync(ChatDraft retry)
        {
            if (sending != null || composer == null || quitting) return;
            EndListening();
            RememberDraft();
            string senderId = (string)composer.Tag;
            int draftGeneration = DraftGeneration(senderId);
            ChatDraft attachment;
            postDrafts.TryGetValue(senderId, out attachment);
            var draft = retry ?? new ChatDraft { Owner = senderId, Text = composer.Text,
                Image = DraftImage(), Post = attachment == null ? null : attachment.Post,
                AccountRevision = attachment == null ? ZhihuAccount.Revision : attachment.AccountRevision };
            if (draft.Owner != senderId || senderId != service.ActivePersona.Id) return;
            if (draft.Post != null && draft.AccountRevision != ZhihuAccount.Revision) { ExpirePostDrafts(); return; }
            var post = draft.Post; var image = draft.Image; var text = draft.Text.Trim();
            if (text.Length == 0 && image == null) return;
            var active = service.ActiveProfile;
            bool localShare = post == null && LocalMediaShare.Parse(text,image != null) != null;
            if (!active.HasKey && !IsLoopback(active.BaseUrl) && !localShare && (post != null || image != null ||
                (ChatMemoryCommand.Parse(text) == null && !service.IsClosingAcknowledgment(text) && !service.IsLocalFactQuestion(text) && !service.CanSearchWithoutModel(text))))
            { chatError = "请先在「设置 → 接口」中填写 " + active.Name + " 的密钥。"; FillConversation(); return; }
            var cts = new CancellationTokenSource(); SetSending(cts);
            var exposure = InterruptReplyPresentation();
            chatPageFirst = chatPageEnd = null;
            pendingPersona = senderId;
            DateTime sentAtUtc = DateTime.UtcNow;
            pendingMessage = new ChatEntry { Role = "user", Content = image == null ? text : ChatImageAttachment.TranscriptText(text), SentAtUtc = sentAtUtc };
            pendingImage = image;
            chatError = "";
            if (retry == null) { drafts[senderId] = ""; draftCarets[senderId] = 0; draftImages.Remove(senderId); postDrafts.Remove(senderId); }
            RefreshStage();
            PetAction? expression = null;
            ChatEntry reply = null;
            Exception failure = null;
            try
            {
                // Loading the journal and composing the model context can take time before the first network await.
                // Keep the window's dispatcher available to paint the next animation frame.
                reply = await Task.Run(() => service.SendTurnAsync(text, cts.Token, sentAtUtc, image, post,
                    post == null ? (int?)null : draft.AccountRevision, exposure, senderId), cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) { failure = ex; }
            await Dispatcher.InvokeAsync(delegate {
                try {
                    if (failure != null) {
                        if (!quitting && senderId == service.ActivePersona.Id)
                            chatError = failure is OperationCanceledException ? "已取消发送。" : failure.Message;
                        if (draftGeneration == DraftGeneration(senderId)) { RememberDraft(); RestoreFailedDraft(draft); }
                        return;
                    }
                    retryDrafts.Remove(draft);
                    if (!quitting && senderId == service.ActivePersona.Id && !reply.Silent) {
                        PresentReply(reply, senderId);
                        if (!cts.IsCancellationRequested) expression = reply.Expression;
                        var cb = ReplyReceived; if (cb != null) cb(reply.Content);
                    }
                }
                finally {
                    SetSending(null); pendingMessage = null; pendingImage = null; pendingPersona = ""; cts.Dispose();
                    if (!quitting && !DesktopPrefs.MuteChatExpressions && expression.HasValue && senderId == service.ActivePersona.Id && ReplyExpressionRequested != null)
                        ReplyExpressionRequested(expression.Value);
                    if (!quitting && currentPage == "chat") RefreshStage();
                }
            });
        }
    }
}
