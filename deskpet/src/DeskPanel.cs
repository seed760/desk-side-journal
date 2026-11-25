using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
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
        internal string ChatStoreDirectory { get { return service.ChatDataDirectory; } }
        internal ZhihuAccountService ZhihuAccount { get { return service.Zhihu; } }
        internal readonly DesktopPreferences DesktopPrefs;
        internal readonly ZhihuReadingService Reader;
        internal readonly ZhihuKnowledgeService Knowledge;
        internal bool FocusSessionRunning { get { return IsFocusRunning; } }
        private readonly AgendaView agenda;
        private readonly VoiceInput voiceInput = new VoiceInput();
        private readonly Grid stage = new Grid();
        private readonly Dictionary<string, Button> menu = new Dictionary<string, Button>();
        private readonly Dictionary<string, string> drafts = new Dictionary<string, string>();
        private string currentPage = "", pendingText = "", pendingPersona = "", chatError = "";
        private CancellationTokenSource sending;
        private bool quitting;
        private TextBox composer;
        private ScrollViewer chatScroll;
        private TextBlock chatStatus;
        private Button voiceButton;
        private bool listening;
        private StackPanel conversationList;
        public event Action<string> CompanionNotice, ActivityChanged, ReplyReceived;

        public DeskPanel(CompanionService service)
        {
            this.service = service;
            DesktopPrefs = DesktopPreferences.Load(service.DataDirectory);
            Knowledge = new ZhihuKnowledgeService(service.ChatDataDirectory, service.Zhihu);
            Reader = new ZhihuReadingService(service);
            Reader.SetPace(DesktopPrefs.ReadingPace);
            Reader.SetEnabled(DesktopPrefs.AllowZhihuReading);
            ZhihuAccount.Changed += OnReadingBindingChanged;
            service.LetterDelivered += OnChatLetterDelivered;
            ZhihuAccount.Changed += RefreshChatTimeline;
            Title = "知乎娘 · 桌边手记  v" + ReleaseInfo.Version;
            FontFamily = Paper.BodyFace;
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
            Background = Paper.Canvas;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(746, area.Width); Height = Math.Min(556, area.Height);
            MinWidth = Math.Min(450, area.Width); MinHeight = Math.Min(380, area.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            UseLayoutRounding = true;
            Content = BuildNotebook();
            agenda = new AgendaView(service.DataDirectory);
            agenda.ReminderDue += Tell;
            InitializeFocus();
            Navigate("chat");
            Closing += OnClosing;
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
            EndListening(); RememberDraft(); currentPage = page;
            RefreshStage();
        }
        private void RememberDraft()
        {
            if (currentPage == "chat" && composer != null && composer.Tag is string)
                drafts[(string)composer.Tag] = composer.Text;
        }
        private void RefreshStage()
        {
            stage.Children.Clear(); composer = null; chatScroll = null; conversationList = null; chatStatus = null;
            focusDisplay = null; focusToggle = null; focusTask = null; focusLength = null;
            if (miniMode)
            {
                BuildMiniContent();
                SignalActivity();
                return;
            }
            foreach (var pair in menu)
            {
                bool on = currentPage == pair.Key;
                pair.Value.Background = on ? Paper.Blue : (Brush)pair.Value.Tag;
                pair.Value.BorderBrush = on ? Paper.Blue : Paper.ColorOf("#ABBFC1");
                pair.Value.Foreground = on ? Brushes.White : Paper.Ink;
                pair.Value.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
                AutomationProperties.SetItemStatus(pair.Value, on ? "当前页" : "");
            }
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
            ZhihuAccount.Changed -= OnReadingBindingChanged;
            ZhihuAccount.Changed -= RefreshChatTimeline;
            service.LetterDelivered -= OnChatLetterDelivered;
            Reader.Dispose();
            CloseZhihuBrowser();
            if (sending != null) sending.Cancel();
            if (miniWindow != null) miniWindow.Close();
            if (pocketWindow != null) pocketWindow.Close();
            voiceInput.Dispose(); agenda.Stop(); StopFocus(); Close();
        }
        private UIElement ChatView()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(Paper.Row()); grid.RowDefinitions.Add(Paper.Row(true)); grid.RowDefinitions.Add(Paper.Row());
            var title = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var manage = Paper.Button("连接设置", delegate { Navigate("settings"); }); DockPanel.SetDock(manage, Dock.Right);
            title.Children.Add(manage); title.Children.Add(Paper.Text("桌边聊天", 26, Paper.Ink, true)); Paper.Put(grid, title);
            conversationList = new StackPanel { Margin = new Thickness(14, 13, 14, 10) };
            chatScroll = Paper.Scroll(conversationList);
            var messages = Paper.Card(chatScroll, new Thickness(0), Paper.White); Paper.Put(grid, messages, 1);
            var foot = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
            chatStatus = Paper.Text("", 12, Paper.Soft); chatStatus.Margin = new Thickness(2, 0, 0, 6);
            foot.Children.Add(chatStatus);
            var entry = new Grid();
            entry.ColumnDefinitions.Add(Paper.Col(true)); entry.ColumnDefinitions.Add(Paper.Col()); entry.ColumnDefinitions.Add(Paper.Col());
            composer = MakeChatEditor();
            composer.MinHeight = 44; composer.MaxHeight = 100; composer.MaxLines = 4;
            Paper.Put(entry, composer);
            voiceButton = Paper.Button(listening ? "停止" : "语音", ToggleListening);
            voiceButton.IsEnabled = sending == null; voiceButton.Margin = new Thickness(7, 0, 0, 0);
            voiceButton.ToolTip = "语音转文字，确认后再发送"; Paper.Put(entry, voiceButton, 0, 1);
            var button = sending == null ? Paper.Button("发送", SendMessage, true) :
                Paper.Button("取消", delegate { if (sending != null) sending.Cancel(); });
            button.MinWidth = 62; button.Margin = new Thickness(7, 0, 0, 0); Paper.Put(entry, button, 0, 2);
            foot.Children.Add(entry); Paper.Put(grid, foot, 2);
            FillConversation();
            return grid;
        }
        private void OnChatLetterDelivered(string id)
        { RefreshChatTimeline(); }

        private void RefreshChatTimeline()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                if (quitting || currentPage != "chat") return;
                if (miniMode) UpdateMiniSources();
                else FillConversation();
            }));
        }

        private void FillConversation()
        {
            if (miniMode) { UpdateMiniStatus(); return; }
            var list = conversationList; var scroll = chatScroll;
            if (list == null) return;
            list.Children.Clear();
            var history = service.Transcript; string persona = service.ActivePersona.Name;
            if (history.Count == 0 && pendingText.Length == 0)
            {
                var blank = new StackPanel { Margin = new Thickness(10, 30, 10, 22), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 320 };
                var portrait = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = Paper.BlueTint };
                if (Art.Portrait != null) portrait.Background = new ImageBrush(Art.Portrait) { Stretch = Stretch.UniformToFill };
                blank.Children.Add(portrait);
                var greeting = Paper.Text("和" + persona + "聊一会儿", 18, Paper.Ink, true);
                greeting.TextAlignment = TextAlignment.Center; greeting.Margin = new Thickness(0, 10, 0, 5); blank.Children.Add(greeting);
                var tip = Paper.Text("从今天想聊的一件小事开始。", 13, Paper.Soft);
                tip.TextAlignment = TextAlignment.Center; blank.Children.Add(tip); list.Children.Add(blank);
            }
            foreach (var turn in history)
                AddBubble(list, turn.Role == "user", turn.Content, persona, turn.Sources, turn.Role == "letter");
            if (sending != null && pendingPersona == service.ActivePersona.Id && pendingText.Length > 0)
                AddBubble(list, true, pendingText, persona);
            var profile = service.ActiveProfile;
            chatStatus.Text = listening ? "正在听，请说话…" : chatError.Length > 0 ? chatError :
                sending != null ? "正在等回复…" : profile.Name + "  ·  " + profile.Model +
                    (profile.HasKey || IsLoopback(profile.BaseUrl) ? "" : "  ·  请先在连接设置中填写密钥");
            chatStatus.Foreground = chatError.Length > 0 ? Paper.Coral : Paper.Soft;
            if (history.Count > 0 || sending != null)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { if (scroll == chatScroll) scroll.ScrollToEnd(); }));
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
            if (composer == null || sending != null) return;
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
        private void AddBubble(StackPanel list, bool mine, string text, string persona, List<ChatSource> sources = null, bool letter = false)
        {
            var stack = new StackPanel { HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(mine ? 35 : 0, 0, mine ? 0 : 35, 10) };
            var label = Paper.Text(mine ? "你" : letter ? persona + "来信" : persona, 11, letter ? Paper.Coral : Paper.Soft, letter);
            label.HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            label.Margin = new Thickness(3, 0, 3, 4); stack.Children.Add(label);
            var message = new TextBox { Text = text, IsReadOnly = true, IsTabStop = false, FontFamily = Paper.BodyFace,
                FontSize = 14, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, Foreground = Paper.Ink,
                BorderThickness = new Thickness(0), Padding = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var fill = mine ? Paper.BlueTint : letter ? Paper.Cream : Paper.Muted;
            stack.Children.Add(Paper.Card(message, new Thickness(12, 8, 12, 8), fill, fill, 10));
            if (!mine) AddSourceLinks(stack, sources);
            list.Children.Add(stack);
        }

        private void AddSourceLinks(Panel panel, List<ChatSource> sources)
        {
            if (sources == null) return;
            foreach (var source in sources.Take(3))
            {
                if (source == null || String.IsNullOrWhiteSpace(source.Title) || !ZhihuOfficialClient.IsPostUrl(source.Url)) continue;
                string url = source.Url, title = source.Title;
                var link = Paper.Button("", delegate {
                    if (!ZhihuOfficialClient.IsPostUrl(url)) return;
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                    catch (Win32Exception) { chatError = "请先设置默认浏览器，再打开知乎原帖。"; FillConversation(); }
                });
                var caption = Paper.Text("↗ " + title, 12, Paper.Blue);
                caption.TextWrapping = TextWrapping.NoWrap;
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                link.Content = caption; link.MinHeight = 23;
                link.HorizontalContentAlignment = HorizontalAlignment.Left;
                link.Background = Brushes.Transparent; link.BorderThickness = new Thickness(0);
                link.Padding = new Thickness(4, 2, 4, 2); link.ToolTip = "打开知乎原帖 · " + title;
                AutomationProperties.SetName(link, "打开知乎原帖：" + title);
                panel.Children.Add(link);
            }
        }
        private async void SendMessage()
        {
            if (sending != null || composer == null) return;
            EndListening();
            var text = composer.Text.Trim(); if (text.Length == 0) return;
            var active = service.ActiveProfile;
            if (!active.HasKey && !IsLoopback(active.BaseUrl) && ChatMemoryCommand.Parse(text) == null &&
                ZhihuChatRequest.Parse(text, service.History, service.Zhihu.IsConnected) == null)
            { chatError = "请先在「连接设置」中填写 " + active.Name + " 的密钥。"; FillConversation(); return; }
            var cts = new CancellationTokenSource(); sending = cts;
            pendingPersona = service.ActivePersona.Id; var senderId = pendingPersona;
            pendingText = text; chatError = ""; drafts[senderId] = ""; RefreshStage();
            try
            {
                var reply = await service.SendAsync(text, cts.Token);
                if (!quitting && senderId == service.ActivePersona.Id)
                { var cb = ReplyReceived; if (cb != null) cb(reply); }
            }
            catch (OperationCanceledException)
            {
                if (!quitting && senderId == service.ActivePersona.Id) chatError = "已取消发送。";
                drafts[senderId] = text;
            }
            catch (Exception ex)
            {
                if (!quitting && senderId == service.ActivePersona.Id) chatError = ex.Message;
                drafts[senderId] = text;
            }
            finally
            {
                sending = null; pendingText = ""; pendingPersona = ""; cts.Dispose();
                if (!quitting && currentPage == "chat") RefreshStage();
            }
        }
    }
}
