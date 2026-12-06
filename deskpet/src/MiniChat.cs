using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private Window miniWindow;
        private bool miniMode;
        private StackPanel miniSources;
        private Rect miniArea, miniAnchor;
        private TextBlock miniStatus;
        private static readonly FontFamily GlyphFont = new FontFamily("Segoe MDL2 Assets");
        private const double MiniWidth = 248;

        public bool IsMiniChatVisible { get { return miniWindow != null && miniWindow.IsVisible; } }

        public void OpenMiniChat(Rect workArea, Rect anchor)
        {
            if (quitting) return;
            HidePocket();
            miniArea = workArea; miniAnchor = anchor;
            if (miniWindow == null) InitializeMiniWindow();
            if (!miniMode || composer == null || !Equals(composer.Tag, service.ActivePersona.Id))
            {
                EndListening();
                RememberDraft();
                if (IsVisible) Hide();
                miniMode = true;
                currentPage = "chat";
                RefreshStage();
            }
            else if (!miniWindow.IsVisible) UpdateMiniSources();
            miniWindow.Width = Math.Min(MiniWidth, workArea.Width);
            miniWindow.MaxHeight = workArea.Height;
            if (!miniWindow.IsVisible) miniWindow.Show();
            PlaceMiniWindow();
            miniWindow.Activate();
            FocusMiniEditor();
            SignalActivity();
        }

        public void ReanchorMiniChat(Rect workArea, Rect anchor)
        {
            if (!IsMiniChatVisible) return;
            miniArea = workArea; miniAnchor = anchor;
            miniWindow.Width = Math.Min(MiniWidth, workArea.Width);
            miniWindow.MaxHeight = workArea.Height;
            PlaceMiniWindow();
        }

        private void InitializeMiniWindow()
        {
            miniWindow = new Window {
                Title = "知乎娘 · 说点什么", FontFamily = DesktopBalloon.Face, Language = Language,
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual,
                UseLayoutRounding = true
            };
            TextOptions.SetTextFormattingMode(miniWindow, TextFormattingMode.Display);
            miniWindow.SizeChanged += delegate { if (miniMode) PlaceMiniWindow(); };
            miniWindow.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (!quitting) { e.Cancel = true; miniWindow.Hide(); }
            };
            miniWindow.IsVisibleChanged += delegate {
                if (!miniWindow.IsVisible && miniMode && !quitting) { EndListening(); RememberDraft(); }
                SignalActivity();
            };
            miniWindow.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && e.ImeProcessedKey == Key.None && !editorComposing)
                { e.Handled = true; miniWindow.Hide(); }
            };
        }

        private void LeaveMiniChat()
        {
            EndListening();
            RememberDraft();
            miniMode = false;
            miniWindow.Hide();
            miniWindow.Content = null;
            miniStatus = null;
            miniSources = null;
            composer = null;
            currentPage = "";
        }

        private void ExpandMiniChat(string page)
        {
            if (page == "settings") { settingsPart = "api"; settingsMessage = ""; }
            ShowJournalFromMini(page, miniArea, new Point(miniWindow.Left, miniWindow.Top));
        }

        private void ShowJournalFromMini(string page, Rect area, Point origin)
        {
            ShowJournal(area, origin, true, delegate { Navigate(page); });
        }

        internal static Point MiniPosition(Rect area, Rect anchor, double width, double height)
        {
            double x = anchor.Right + 1;
            if (x + width > area.Right) x = anchor.Left - width - 1;
            double y = anchor.Top + anchor.Height * .14 - 6;
            return new Point(Math.Max(area.Left, Math.Min(x, area.Right - width)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - height)));
        }

        private void PlaceMiniWindow()
        {
            if (miniArea.IsEmpty || miniArea.Width <= 0) return;
            double height = miniWindow.ActualHeight > 0 ? miniWindow.ActualHeight : 80;
            var point = MiniPosition(miniArea, miniAnchor, miniWindow.Width, height);
            miniWindow.Left = point.X; miniWindow.Top = point.Y;
        }

        private bool editorComposing;
        private TextBox MakeChatEditor()
        {
            var input = Paper.Input(true);
            string personaId = service.ActivePersona.Id;
            input.Tag = personaId;
            input.MaxLength = 4000; input.MinLines = 1;
            input.ToolTip = "Enter 发送，Shift + Enter 换行";
            string value; if (drafts.TryGetValue(personaId, out value)) input.Text = value;
            int caret;
            input.CaretIndex = draftCarets.TryGetValue(personaId, out caret) ? Math.Min(caret, input.Text.Length) : input.Text.Length;
            input.TextChanged += delegate { drafts[personaId] = input.Text; };
            input.SelectionChanged += delegate { draftCarets[personaId] = input.CaretIndex; };
            AutomationProperties.SetName(input, "聊天输入框");
            editorComposing = false;
            TextCompositionManager.AddPreviewTextInputStartHandler(input, delegate { editorComposing = true; });
            TextCompositionManager.AddPreviewTextInputUpdateHandler(input, delegate { editorComposing = true; });
            TextCompositionManager.AddPreviewTextInputHandler(input, delegate { editorComposing = false; });
            input.LostKeyboardFocus += delegate { editorComposing = false; };
            input.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None && !editorComposing &&
                    Keyboard.Modifiers == ModifierKeys.None && systemDictationEditor != input) { e.Handled = true; SendMessage(); }
            };
            return input;
        }

        private void FocusMiniEditor()
        {
            var input = composer;
            if (input == null || !input.IsEnabled) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                if (input == composer && miniMode && miniWindow.IsActive) Keyboard.Focus(input);
            }));
        }

        private static Button MiniTool(string glyph, string name, Action action, bool primary = false)
        {
            var button = Paper.Button(glyph, action, primary);
            button.FontFamily = GlyphFont; button.FontSize = 14;
            button.FontWeight = FontWeights.Normal; button.Template = Paper.ButtonSkin(9);
            button.Padding = new Thickness(0); button.MinHeight = 0;
            button.Width = primary ? 34 : 26; button.Height = 24;
            button.Margin = new Thickness(0, 0, 3, 0);
            button.BorderThickness = new Thickness(0);
            if (!primary) { button.Background = Brushes.Transparent; button.Foreground = Paper.Soft; }
            button.ToolTip = name; AutomationProperties.SetName(button, name);
            return button;
        }

        private void BuildMiniContent()
        {
            var stack = new StackPanel();
            var entry = new Grid();
            var hint = Paper.Text("说点什么…", 15, Paper.Soft);
            DesktopBalloon.Lettering(hint);
            hint.Margin = new Thickness(2, 2, 0, 0); hint.IsHitTestVisible = false;
            hint.VerticalAlignment = VerticalAlignment.Top;
            composer = MakeChatEditor();
            DesktopBalloon.Lettering(composer);
            composer.VerticalContentAlignment = VerticalAlignment.Top;
            composer.FontSize = 15; composer.BorderThickness = new Thickness(0);
            composer.Background = Brushes.Transparent; composer.Padding = new Thickness(0, 1, 0, 1);
            composer.MinHeight = 22; composer.MaxLines = 5;
            // Explicit minimums let the WPF TextBox ignore MaxLines when measuring a size-to-content window.
            composer.MaxHeight = Math.Ceiling(composer.FontFamily.LineSpacing * composer.FontSize) * 5 + 4;
            entry.Children.Add(composer); entry.Children.Add(hint); AddPostArrow(entry, hint);
            var writingLine = new Border { Child = AddContextQuill(entry, true), BorderBrush = Paper.ColorOf("#D3E2EF"),
                BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(1, 0, 1, 2) };
            stack.Children.Add(writingLine);
            AddDraftPreview(stack);

            miniStatus = Paper.Text("", 11, Paper.Soft);
            DesktopBalloon.Lettering(miniStatus);
            miniStatus.Margin = new Thickness(2, 3, 0, 1);
            stack.Children.Add(miniStatus); stack.Children.Add(CreateDictationActions());
            miniSources = new StackPanel(); stack.Children.Add(miniSources); UpdateMiniSources();
            var rail = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            rail.ColumnDefinitions.Add(Paper.Col(true)); rail.ColumnDefinitions.Add(Paper.Col()); rail.ColumnDefinitions.Add(Paper.Col());
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            voiceButton = ChatTools.Button(listening ? ChatTools.StopVoice : ChatTools.Voice, ChatTools.Rose,
                listening ? "停止听写" : "语音输入", ToggleListening);
            voiceButton.ContextMenu = MakeVoiceMenu();
            voiceButton.IsEnabled = sending == null; tools.Children.Add(voiceButton);
            var picture = ChatTools.Button(ChatTools.Picture, ChatTools.Sky, "添加图片", ChooseChatImage);
            tools.Children.Add(picture);
            tools.Children.Add(ChatTools.Button(ChatTools.History, ChatTools.Sky, "查看完整对话", delegate { ExpandMiniChat("chat"); }));
            tools.Children.Add(ChatTools.Button(ChatTools.Settings, ChatTools.Mint, "连接与人设设置", delegate { ExpandMiniChat("settings"); }));
            tools.Children.Add(ChatTools.Button(ChatTools.Tuck, ChatTools.Honey, "收起（Esc）", delegate { miniWindow.Hide(); }));
            foreach (Button tool in tools.Children) tool.Margin = new Thickness(0, 0, 1, 0);
            Paper.Put(rail, tools);
            Paper.Put(rail, contextButton, 0, 1);
            var send = ChatTools.Button(sending == null ? ChatTools.Send : ChatTools.StopSend, Paper.Blue,
                sending == null ? "发送" : "取消发送", delegate {
                if (sending == null) SendMessage(); else sending.Cancel();
            });
            send.Width = 32;
            Paper.Put(rail, send, 0, 2);
            stack.Children.Add(rail);
            var input = composer;
            Action syncText = delegate {
                hint.Visibility = String.IsNullOrEmpty(input.Text) ? Visibility.Visible : Visibility.Hidden;
                send.IsEnabled = sending != null || !String.IsNullOrWhiteSpace(input.Text) || DraftImage() != null;
            };
            input.TextChanged += delegate { syncText(); };
            syncText();
            var card = Paper.Card(stack, new Thickness(12, 8, 10, 8));
            DesktopBalloon.Frame(card, DesktopBalloon.Speech, new CornerRadius(14, 14, 14, 5));
            card.Margin = new Thickness(6, 5, 6, 7);
            miniWindow.Content = card;
            UpdateMiniStatus();
            if (IsMiniChatVisible) FocusMiniEditor();
        }

        private void ShowVoiceButtonState()
        {
            if (voiceButton == null) return;
            if (miniMode)
            {
                ((Image)voiceButton.Content).Source = listening ? ChatTools.StopVoice : ChatTools.Voice;
                voiceButton.ToolTip = listening ? "停止听写" : "语音输入";
                AutomationProperties.SetName(voiceButton, (string)voiceButton.ToolTip);
            }
            else voiceButton.Content = listening ? "停止" : "语音";
        }

        private void UpdateMiniSources()
        {
            if (miniSources == null) return;
            miniSources.Children.Clear();
            var transcript = service.Transcript;
            var last = transcript.LastOrDefault();
            if (last == null) return;
            if (last.Role == "letter")
            {
                var button = Paper.Button("", delegate { ExpandMiniChat("chat"); });
                var label = Paper.Text(last.Content.Replace('\n', ' '), 12, Paper.Ink);
                DesktopBalloon.Lettering(label);
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                button.Content = label; button.ToolTip = last.Content;
                button.MinHeight = 24; button.Padding = new Thickness(6, 2, 6, 2);
                AutomationProperties.SetName(button, "查看知乎娘来信"); miniSources.Children.Add(button);
            }
            else if (last.Role == "assistant" && sending == null && String.IsNullOrEmpty(chatError)) {
                AddReceivedPicture(miniSources, last, true);
                AddZhihuReadReceipt(miniSources, last);
            }
            else return;
            AddSourceLinks(miniSources,last.Sources);
            var shown = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (var source in ChatSource.Displayed(last.Sources)) {
                var target = ZhihuOutboundLink.Destination(source.Url);
                if (target != null) shown.Add(new Uri(target).AbsoluteUri);
            }
            // A saved reply may have put the URL in an earlier bubble and its sources on the last one.
            int first = transcript.Count - 1;
            while (first > 0 && last.DiaryMessageId != null && transcript[first-1].DiaryMessageId == last.DiaryMessageId &&
                transcript[first-1].Role == last.Role) first--;
            foreach (var item in transcript.Skip(first).SelectMany(t => ChatMessageLink.Read(t.Content))) {
                if (shown.Count >= 3) break;
                if (shown.Add(new Uri(item.Url).AbsoluteUri)) miniSources.Children.Add(ChatLinkButton(item.Url, item.Label, true));
            }
        }

        private void UpdateMiniStatus()
        {
            if (miniStatus == null) return;
            RefreshDictationActions();
            miniStatus.Text = listening ? "正在听…" : sending != null ? "正在等回复…" : chatError;
            miniStatus.Visibility = String.IsNullOrEmpty(miniStatus.Text) ? Visibility.Collapsed : Visibility.Visible;
            miniStatus.Foreground = String.IsNullOrEmpty(chatError) ? Paper.Soft : Paper.Coral;
        }
    }
}
