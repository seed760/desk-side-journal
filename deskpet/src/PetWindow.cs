using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal sealed partial class PetWindow : Window
    {
        const string OpeningGreeting = "看这里";
        readonly DeskPanel panel;
        readonly string dataDir;
        readonly DesktopPreferences prefs;
        readonly Grid scene = new Grid();
        readonly Image figure = new Image();
        readonly Border bubble = new Border();
        readonly TextBlock bubbleText = new TextBlock();
        readonly Border dock = new Border();
        readonly Dictionary<int, TextBlock> keyLabels = new Dictionary<int, TextBlock>();
        TextBlock sleepLabel;
        HoverShortcuts shortcuts;
        bool dismissUntilLeave, menuOpen, bubbleOpensHistory;
        readonly DispatcherTimer bubbleTimer = new DispatcherTimer();
        readonly DispatcherTimer hideDock = new DispatcherTimer();
        readonly DispatcherTimer shortcutTimer = new DispatcherTimer();
        readonly Random random = new Random();
        DesktopTray tray;
        Window trayRecovery, reminderPopup;
        AchievementNotices achievementNotices;
        WeatherWindow weather;
        Point downScreen, downWindow;
        DateTime lastAttempt;
        bool pressing, dragged, cleaned, exiting;
        bool firstGreetingPending;
        static readonly string[] ShortNames = { "聊天", "待办", "专注", "小游戏", "天气", "休息", "收起" };

        internal PetWindow(DeskPanel toolPanel, string dataDirectory, DesktopTray.ShellOperation shell = null,
            Func<IntPtr, bool> locateTray = null, Func<long> onlineClock = null)
        {
            reminderClock = onlineClock ?? OnlineTicks;
            panel = toolPanel;
            firstGreetingPending=panel.PendingFirstGreeting(false);
            panel.FirstMeetingFinished+=QueueFirstGreeting;
            dataDir = dataDirectory;
            prefs = panel.DesktopPrefs;
            Title = "知乎娘 · 桌面伙伴";
            Icon = Art.Portrait;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = null;
            Topmost = prefs.Topmost;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            scene.Width = 278;
            scene.Height = 358;
            SizePet();
            Content = new Viewbox { Child = scene, Stretch = Stretch.Uniform };
            BuildScene();
            InitializeMotion();
            InitializeKnowledge();
            RestorePosition();
            BuildTray(shell, locateTray);
            tray.TaskbarRestored += ClearViewedNotifications;
            SourceInitialized += delegate
            {
                var source = (HwndSource)PresentationSource.FromVisual(this);
                tray.Attach(source);
                ClearViewedNotifications();
                shortcuts = new HoverShortcuts(source, CanUseShortcuts, RunShortcut, PaintKeyHints);
                stacking = new PetStacking(source, RestoreStacking);
                UpdateStacking();
            };
            IsVisibleChanged += delegate {
                UpdatePetMusicVisibility();
                UpdateStacking();
                if (!cleaned)
                {
                    tray.SetStowed(!IsVisible, Title + "  v" + ReleaseInfo.Version);
                    if (IsVisible) { CloseTrayRecovery(); shortcutTimer.Start(); }
                    else shortcutTimer.Stop();
                }
                if (!IsVisible) { EndHover(); panel.HideCompacts(); CloseCompactWeather(); }
                RefreshFigureMotion();
            };
            StateChanged += delegate { UpdatePetMusicVisibility(); };
            LocationChanged += delegate { ReanchorTools(); };
            SizeChanged += delegate { ReanchorTools(); };
            panel.CompanionNotice += OnNotice;
            InitializeReminders();
            Loaded += delegate {
                if (achievementNotices==null && !cleaned) achievementNotices=panel.StartAchievementNotices(CurrentWorkArea);
            };
            panel.NoticeViewChanged += ClearViewedNotifications;
            panel.IsVisibleChanged += SyncTaskbarAttention;
            panel.ReplyBubbleReceived += OnReplyBubble;
            bubbleTimer.Tick += delegate {
                bubbleTimer.Stop();
                if (activeReminder == null) { bubble.Visibility = Visibility.Hidden; NextLetterBubble(); }
            };
            hideDock.Interval = TimeSpan.FromMilliseconds(350);
            hideDock.Tick += delegate { hideDock.Stop(); if (!IsMouseOver) dock.Visibility = Visibility.Hidden; };
            MouseEnter += delegate
            {
                DelayKnowledge();
                hideDock.Stop();
                if (dismissUntilLeave || menuOpen) return;
                dock.Visibility = Visibility.Visible;
                if (shortcuts != null) shortcuts.SetActive(true);
            };
            MouseLeave += delegate { EndHover(); hideDock.Start(); };
            PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenMenu(); };
            Deactivated += delegate { if (!IsMouseOver) dock.Visibility = Visibility.Hidden; };
            shortcutTimer.Interval = TimeSpan.FromMilliseconds(75);
            shortcutTimer.Tick += delegate { if (shortcuts != null) shortcuts.Refresh(); };
            Loaded += delegate
            {
                ReanchorTools();
                RefreshFigureMotion();
                ShowOpeningGreeting(7);
            };
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!exiting) { e.Cancel = true; Dispatcher.BeginInvoke(new Action(HideToTray)); }
            };
        }

        bool CanUseShortcuts()
        {
            var focus = Keyboard.FocusedElement as UIElement;
            return IsVisible && IsMouseOver && !pressing && !menuOpen && !dismissUntilLeave &&
                !cleaned && !exiting && !(focus != null && focus.IsKeyboardFocused &&
                (focus is TextBoxBase || focus is PasswordBox));
        }

        void UpdatePetMusicVisibility()
        {
            panel.SetMusicPetVisible(IsVisible && WindowState != WindowState.Minimized && !cleaned && !exiting);
        }

        void EndHover()
        {
            dismissUntilLeave = false;
            if (shortcuts != null) shortcuts.SetActive(false);
        }

        void DismissTools()
        {
            dock.Visibility = Visibility.Hidden;
            dismissUntilLeave = IsMouseOver;
            if (shortcuts != null) shortcuts.SetActive(false);
        }

        void PaintKeyHints()
        {
            foreach (var pair in keyLabels)
            {
                bool available = shortcuts != null && shortcuts.Available(pair.Key);
                pair.Value.Foreground = available ? Paper.Blue : Paper.Soft;
                pair.Value.Opacity = available ? 1 : .66;
                var button = (Button)pair.Value.Tag;
                button.ToolTip = button.Tag + (available ? " · 悬停时按 " + pair.Value.Text : " · 点击打开（当前快捷键未启用）");
            }
        }

        void RunShortcut(int key)
        {
            switch (key)
            {
                case 'L': OpenPage("chat"); break;
                case 'D': OpenPage("agenda"); break;
                case 'F': OpenPage("focus"); break;
                case 'G': OpenPage("game"); break;
                case 'W': OpenWeather(); break;
                case 'Z': ToggleSleep(); break;
                case 0x1B: DismissTools(); if (activeReminder == null) bubble.Visibility = Visibility.Hidden; HideKnowledge(); break;
            }
        }

        void BuildScene()
        {
            figure.Source = Art.Figure;
            figure.Height = 256;
            figure.Width = 256.0 * Art.Figure.PixelWidth / Art.Figure.PixelHeight;
            figure.Margin = new Thickness(0, 0, 0, 36);
            figure.VerticalAlignment = VerticalAlignment.Bottom;
            figure.HorizontalAlignment = HorizontalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(figure, BitmapScalingMode.HighQuality);
            figure.Cursor = Cursors.Hand;
            AutomationProperties.SetName(figure, "知乎娘，单击聊天，双击摸头，点击看山互动并看小知识，拖动换位置");
            figure.MouseLeftButtonDown += OnDown;
            figure.MouseMove += OnMove;
            figure.MouseLeftButtonUp += OnUp;
            figure.LostMouseCapture += delegate {
                pressing = false;
                if (dragged && !cleaned) {
                    Persist();
                    if (IsVisible && player != null) {
                        if (nextFrameTime > TimeSpan.Zero) playbackTime.Start();
                        motionClock.Start();
                    }
                }
            };
            scene.Children.Add(figure);
            AddKanshanHeart();

            bubble.HorizontalAlignment = HorizontalAlignment.Center;
            bubble.VerticalAlignment = VerticalAlignment.Bottom;
            bubble.Margin = new Thickness(6, 0, 6, 278);
            bubble.MaxWidth = 250;
            bubble.Padding = new Thickness(11, 6, 11, 7);
            DesktopBalloon.Frame(bubble, DesktopBalloon.Speech, new CornerRadius(14, 14, 14, 4));
            DesktopBalloon.Lettering(bubbleText);
            bubbleText.FontSize = 14;
            bubbleText.Foreground = Paper.Ink;
            bubbleText.TextWrapping = TextWrapping.Wrap;
            bubbleText.LineHeight = 18;
            bubble.Child = bubbleText;
            bubble.Visibility = Visibility.Hidden;
            bubble.Cursor = Cursors.Hand;
            bubble.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (activeReminder != null) return;
                bubble.Visibility = Visibility.Hidden;
                if (bubbleOpensHistory) OpenPage("history");
                e.Handled = true;
            };
            scene.Children.Add(bubble);

            dock.VerticalAlignment = VerticalAlignment.Bottom;
            dock.HorizontalAlignment = HorizontalAlignment.Center;
            dock.Margin = new Thickness(0, 0, 0, 1);
            dock.Background = Paper.White;
            dock.BorderBrush = Paper.Line;
            dock.BorderThickness = new Thickness(1);
            dock.CornerRadius = new CornerRadius(15);
            var tools = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 1, 5, 1) };
            for (int i = 0; i < HoverShortcuts.Keys.Length; i++)
            {
                int key = HoverShortcuts.Keys[i];
                string label = ShortNames[i];
                var b = Paper.Button(label, delegate { RunShortcut(key); });
                b.Tag = label;
                b.Focusable = false;
                b.Width = key == 'G' ? 42 : 35; b.Height = 33; b.MinHeight = 0; b.Padding = new Thickness(0);
                b.Background = Brushes.Transparent; b.BorderThickness = new Thickness(0);
                var stack = new StackPanel();
                var name = Paper.Text(key == 'Z' && prefs.Sleeping ? "叫醒" : label, 11.5, Paper.Ink, true);
                name.TextWrapping = TextWrapping.NoWrap;
                name.HorizontalAlignment = HorizontalAlignment.Center;
                if (key == 'Z') sleepLabel = name;
                var hint = Paper.Text(key == 0x1B ? "Esc" : ((char)key).ToString(), 10, Paper.Soft, true);
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.Tag = b; keyLabels.Add(key, hint);
                stack.Children.Add(name); stack.Children.Add(hint); b.Content = stack;
                AutomationProperties.SetName(b, label + "，快捷键 " + hint.Text);
                tools.Children.Add(b);
            }
            PaintKeyHints();
            dock.Child = tools;
            dock.Visibility = Visibility.Hidden;
            scene.Children.Add(dock);
        }

        void BuildTray(DesktopTray.ShellOperation shell, Func<IntPtr, bool> locateTray)
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Closed += delegate { if (stacking != null) stacking.QueueRefresh(); };
            menu.Items.Add("叫她回来", null, delegate { Recall(); });
            menu.Items.Add("打开桌边手记", null, delegate { OpenPage("journal"); });
            menu.Items.Add("聊聊", null, delegate { OpenPage("chat"); });
            menu.Items.Add("学习待办", null, delegate { OpenPage("agenda"); });
            menu.Items.Add("知乎娘提醒", null, delegate { OpenPage("notices"); });
            menu.Items.Add("专注计时", null, delegate { OpenPage("focus"); });
            menu.Items.Add("小游戏", null, delegate { OpenPage("game"); });
            menu.Items.Add("查天气", null, delegate { OpenWeather(); });
            menu.Items.Add("设置", null, delegate { OpenPage("settings"); });
            menu.Items.Add("阅读手帐", null, delegate { OpenPage("reading"); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出桌宠", null, delegate { ExitApp(); });
            JournalFeedback.ConnectTrayMenu(menu);
            tray = new DesktopTray(menu, Title, OpenNotificationOrRecall, delegate {
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (!cleaned && !exiting && !IsVisible && !EnsureTrayRecovery()) { Recall(); ShowTrayUnavailable(); }
                }));
            }, shell, locateTray);
        }

        void QueueFirstGreeting()
        {
            firstGreetingPending=true;
            TryFirstGreeting();
        }

        bool TryFirstGreeting()
        {
            if (!firstGreetingPending || !reminderReady || activeReminder!=null || !IsVisible ||
                WindowState==WindowState.Minimized || cleaned || exiting) return false;
            try {
                bool deliver=panel.PendingFirstGreeting(true);
                firstGreetingPending=false;
                if (!deliver) return false;
            } catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            ShowBubble(CompanionService.FirstGreeting,12,preserveLetters:true);
            return true;
        }

        void ShowOpeningGreeting(double seconds)
        {
            if (!TryFirstGreeting() && !(bubble.IsVisible && bubbleText.Text==CompanionService.FirstGreeting))
                ShowBubble(OpeningGreeting,seconds);
        }

        void ShowBubble(string text, double seconds, bool reply = false, bool preserveLetters = false)
        {
            if (activeReminder != null || String.IsNullOrWhiteSpace(text)) return;
            if (!preserveLetters) StopLetterBubbles();
            InterruptKnowledge();
            DelayKnowledge();
            bubble.Background = DesktopBalloon.Speech;
            bubble.BorderBrush = DesktopBalloon.Outline;
            string compact = String.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            int clip = compact.Length > 35 ? 34 : compact.Length;
            if (clip > 0 && char.IsHighSurrogate(compact[clip - 1]) && clip < compact.Length) clip--;
            bool clipped = clip < compact.Length;
            bubbleOpensHistory = reply && (clipped || ChatMessageLink.Read(text).Any());
            bubbleText.Text = clipped ? compact.Substring(0, clip) + "…" : compact;
            if (bubbleOpensHistory) bubbleText.Text += "  ↗";
            bubble.ToolTip = bubbleOpensHistory ? "点击阅读完整回复" : (reply ? "点击收起" : text);
            AutomationProperties.SetName(bubble, bubbleOpensHistory ? "阅读完整回复" : "收起气泡");
            bubble.Visibility = Visibility.Visible;
            if (reply) panel.ReportDesktopReply(clipped ? clip : -1);
            bubbleTimer.Stop();
            bubbleTimer.Interval = TimeSpan.FromSeconds(seconds);
            bubbleTimer.Start();
        }

        void OnNotice(string text)
        {
            ShowBubble(text, 9);
            if (!panel.IsActive) tray.ShowNotice("知乎娘", text);
        }

        void OnReplyBubble(string text)
        {
            if (cleaned || exiting || prefs.Sleeping || !IsVisible || activeReminder != null) return;
            ShowBubble(text, 8, true);
        }

        internal ContextMenu OpenMenu()
        {
            menuOpen = true;
            DismissTools();
            var menu=BuildPetMenu();
            menu.IsOpen=true;
            return menu;
        }

        private ContextMenu BuildPetMenu()
        {
            var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint, FontSize = 14,
                FontFamily = Paper.Face, Background = Paper.White, Foreground = Paper.Ink, BorderBrush = Paper.Line };
            menu.Closed += delegate { menuOpen = false; if (stacking != null) stacking.QueueRefresh(); };
            Add(menu, "打开桌边手记", delegate { OpenPage("journal"); });
            Add(menu, "聊聊", delegate { OpenPage("chat"); }, null, "L");
            Add(menu, "学习待办", delegate { OpenPage("agenda"); }, null, "D");
            Add(menu, "知乎娘提醒", delegate { OpenPage("notices"); });
            Add(menu, "专注计时", delegate { OpenPage("focus"); }, null, "F");
            Add(menu, "小游戏", delegate { OpenPage("game"); }, null, "G");
            Add(menu, "查天气", OpenWeather, null, "W");
            Add(menu, "看山的小知识", delegate { RequestKnowledge(true); });
            Add(menu, PhoneActive ? "收起手机" : "看看手机", TogglePhone).IsEnabled = !prefs.Sleeping && !panel.WaitingForReply;
            menu.Items.Add(MotionPreviewMenu());
            Add(menu, "打开知乎热榜", delegate { panel.OpenZhihuBrowser(ZhihuBrowserWindow.HotUrl); });
            Add(menu, "允许她自己看知乎", ToggleReading, prefs.AllowZhihuReading);
            Add(menu, "阅读手帐", delegate { OpenPage("reading"); });
            Add(menu, "待机时分享小知识", delegate
            {
                try { panel.SetKnowledgeAllowed(prefs.MuteKnowledge); }
                catch (IOException) { ReportSaveFailure(); }
                catch (UnauthorizedAccessException) { ReportSaveFailure(); }
            }, !prefs.MuteKnowledge);
            Add(menu, "模型、人格与记忆", delegate { OpenPage("settings"); });
            menu.Items.Add(new Separator());
            var size = new MenuItem { Header = "桌宠大小" };
            foreach (double factor in new[] { .80, 1.0, 1.25 })
            {
                double target = factor;
                Add(size, factor == 1 ? "标准" : factor < 1 ? "小巧" : "放大", delegate
                {
                    prefs.Size = target; SizePet(); PlacePet(new Point(Left, Top)); Persist();
                }, prefs.Size == factor);
            }
            menu.Items.Add(size);
            Add(menu, "始终置顶", ToggleTopmost, prefs.Topmost);
            Add(menu, prefs.Sleeping ? "叫醒她" : "让她休息", ToggleSleep, null, "Z");
            Add(menu, "暂时收起到托盘", HideToTray);
            Add(menu, "退出桌宠", ExitApp);
            return menu;
        }

        static MenuItem Add(ItemsControl menu, string title, Action action, bool? check = null, string keyHint = "")
        {
            var item = new MenuItem { Header = title, InputGestureText = keyHint, FontFamily = Paper.Face };
            if (check.HasValue) { item.IsCheckable = true; item.IsChecked = check.Value; }
            item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }

        void ToggleSleep()
        {
            CancelGesture();
            previewing = false;
            prefs.Sleeping = !prefs.Sleeping;
            if (!prefs.Sleeping) panel.NoteDesktopInput();
            UpdateSpeakingAvailability();
            sleepLabel.Text = prefs.Sleeping ? "叫醒" : "休息";
            var sleepButton = (Button)keyLabels['Z'].Tag;
            sleepButton.Tag = sleepLabel.Text;
            AutomationProperties.SetName(sleepButton, sleepLabel.Text + "，快捷键 Z");
            PaintKeyHints();
            RefreshFigureMotion();
            ShowBubble(prefs.Sleeping ? "好，我和看山眯一会儿。" : "我醒啦。刚才聊到哪了？", 5);
            Persist();
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            DelayKnowledge();
            BeginFigurePress(e.ClickCount);
            pressing = true; dragged = false;
            if (shortcuts != null) shortcuts.SetActive(false);
            downScreen = PointToScreen(e.GetPosition(this));
            downWindow = new Point(Left, Top);
            figure.CaptureMouse();
            e.Handled = true;
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (!pressing || e.LeftButton != MouseButtonState.Pressed) return;
            e.Handled = MoveWithPointer(PointToScreen(e.GetPosition(this)));
        }

        bool MoveWithPointer(Point screen)
        {
            Vector delta = ToLogical(screen - downScreen);
            if (!dragged) {
                if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return false;
                dragged = true;
                playbackTime.Stop();
                motionClock.Stop();
            }
            PlacePet(downWindow + delta);
            return true;
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!pressing) return;
            Point onFigure = e.GetPosition(figure);
            figure.ReleaseMouseCapture();
            pressing = false;
            CompleteFigurePress(HitsCurrentKanshan(onFigure, figure.RenderSize), dragged);
            if (!dismissUntilLeave && CanUseShortcuts() && shortcuts != null) shortcuts.SetActive(true);
            e.Handled = true;
        }

        Vector ToLogical(Vector physical)
        {
            var source = PresentationSource.FromVisual(this);
            return source == null ? physical : source.CompositionTarget.TransformFromDevice.Transform(physical);
        }

        Rect CurrentWorkArea()
        {
            var source = PresentationSource.FromVisual(this);
            if (source == null) return SystemParameters.WorkArea;
            var screen = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
            return ToScreenDips(screen, source.CompositionTarget.TransformFromDevice);
        }

        static Rect ToScreenDips(System.Drawing.Rectangle bounds, Matrix fromDevice)
        {
            return new Rect(fromDevice.Transform(new Point(bounds.Left, bounds.Top)),
                fromDevice.Transform(new Point(bounds.Right, bounds.Bottom)));
        }

        Rect BodyInWindow()
        {
            double scale = prefs.Size;
            double pixel = figure.Height * scale / Art.Figure.PixelHeight;
            var ink = PetPlacement.ArtworkPixels;
            return new Rect((scene.Width - figure.Width) * scale / 2 + ink.X * pixel,
                (scene.Height - figure.Margin.Bottom - figure.Height) * scale + ink.Y * pixel,
                ink.Width * pixel, ink.Height * pixel);
        }

        Point PlacePet(Point origin)
        {
            var source = PresentationSource.FromVisual(this);
            var fromDevice = source.CompositionTarget.TransformFromDevice;
            var screens = Forms.Screen.AllScreens.Select(s => ToScreenDips(s.Bounds, fromDevice)).ToArray();
            Point position = PetPlacement.Constrain(origin, BodyInWindow(), screens);
            Left = position.X; Top = position.Y;
            return position;
        }

        void SizePet() { Width = scene.Width * prefs.Size; Height = scene.Height * prefs.Size; }

        void RestorePosition()
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 14; Top = area.Bottom - Height - 8;
            if (!prefs.Left.HasValue || !prefs.Top.HasValue) return;
            var point = new Point(prefs.Left.Value, prefs.Top.Value);
            if (Double.IsNaN(point.X) || Double.IsNaN(point.Y) || Double.IsInfinity(point.X) || Double.IsInfinity(point.Y)) return;
            // The monitor DPI transform is available once the native window exists. Re-clamp if a display was removed.
            SourceInitialized += delegate
            {
                PlacePet(point);
            };
        }


        internal void OpenPage(string route)
        {
            panel.NoteDesktopInput();
            DelayKnowledge();
            DismissTools();
            if (prefs.Sleeping && route != "notices") ToggleSleep();
            CloseCompactWeather();
            if (route == "chat" || route == "agenda" || route == "focus")
            {
                if (!IsVisible) Show();
                UpdateLayout();
                if (route == "chat") panel.OpenMiniChat(CurrentWorkArea(), FigureBounds());
                else panel.OpenPocket(route, CurrentWorkArea(), FigureBounds());
                return;
            }
            var area = CurrentWorkArea();
            double x = Left + Width * .26 - panel.Width - 8;
            if (x < area.Left) x = Left + Width * .75 + 8;
            panel.ShowJournal(area, new Point(x, Top + Height - panel.Height), !panel.IsVisible, delegate {
                if (route == "reading") panel.OpenSettingsPart(route);
                else if (route == "notices") panel.OpenAgendaNotices();
                else panel.Navigate(route == "journal" ? panel.DesktopPrefs.LastJournalPage : route == "history" ? "chat" : route);
            });
        }

        Rect FigureBounds()
        {
            // Child coordinates are in the unscaled scene. Transform into window DIPs first.
            Rect bounds = figure.TransformToAncestor(this).TransformBounds(
                new Rect(0, 0, figure.ActualWidth, figure.ActualHeight));
            bounds.Offset(Left, Top);
            return bounds;
        }

        void ReanchorTools()
        {
            if (!IsLoaded || cleaned) return;
            Rect area = CurrentWorkArea();
            FitOverlaysToWorkArea(area);
            if (!panel.IsMiniChatVisible && !panel.IsPocketVisible &&
                (weather == null || !weather.IsVisible || !weather.IsCompact)) return;
            Rect anchor = FigureBounds();
            if (panel.IsMiniChatVisible) panel.ReanchorMiniChat(area, anchor);
            if (panel.IsPocketVisible) panel.ReanchorPocket(area, anchor);
            if (weather != null && weather.IsCompact) weather.FollowPet(area, anchor);
        }

        void FitOverlaysToWorkArea(Rect area)
        {
            // These controls live inside the transparent pet HWND. Lay them out within the part
            // of its unscaled scene that can actually be seen above the taskbar.
            double scale = prefs.Size;
            double left = Math.Max(0, (area.Left - Left) / scale);
            double right = Math.Max(0, (Left + Width - area.Right) / scale);
            double top = Math.Max(0, (area.Top - Top) / scale);
            double bottom = Math.Max(0, (Top + Height - area.Bottom) / scale);
            double available = Math.Max(0, scene.Width - left - right);
            var visible = new Thickness(left, top, right, bottom);
            knowledgeCard.Margin = visible;
            knowledgeCard.Width = Math.Min(258, available);
            dock.Margin = new Thickness(left, top, right, bottom + 1);
            // At an upper or side edge, give the text its full wrapping height.
            bool wrapAtEdge = top > 0 || left > 0 || right > 0;
            bubble.VerticalAlignment = wrapAtEdge ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            double spaceBelow = wrapAtEdge ? bottom : Math.Max(bottom, 278);
            if (!wrapAtEdge && activeReminder != null)
            {
                var content = bubble.Child as FrameworkElement;
                double width = Math.Min(bubble.MaxWidth, available - 12) - bubble.Padding.Left - bubble.Padding.Right - 2;
                if (content != null && width > 0)
                {
                    content.Measure(new Size(width, Double.PositiveInfinity));
                    double height = content.DesiredSize.Height + bubble.Padding.Top + bubble.Padding.Bottom + 2;
                    spaceBelow = Math.Max(bottom, Math.Min(spaceBelow, scene.Height - height - top - 1));
                }
            }
            bubble.Margin = new Thickness(left + 6, top, right + 6, spaceBelow);
        }

        void CloseCompactWeather()
        {
            if (weather != null && weather.IsCompact) weather.Close();
        }

        void OpenWeather()
        {
            if (weather == null)
            {
                AttachWeather(new WeatherWindow(dataDir, panel.Permissions));
            }
            ShowWeatherPocket();
        }

        internal void AttachWeather(WeatherWindow window)
        {
            weather = window;
            window.CompactRequested += ShowWeatherPocket;
            window.Closed += delegate {
                window.CompactRequested -= ShowWeatherPocket;
                if (weather == window) weather = null;
            };
        }

        private void ShowWeatherPocket()
        {
            DelayKnowledge();
            DismissTools();
            panel.HideCompacts();
            if (panel.IsVisible) panel.Hide();
            if (!IsVisible) Show();
            UpdateLayout();
            if (weather.WindowState == WindowState.Minimized) weather.WindowState = WindowState.Normal;
            weather.ShowCompact(CurrentWorkArea(), FigureBounds());
        }

        private void HideToTray()
        {
            if (cleaned || exiting || !IsVisible) return;
            bool registered = tray.CanRecoverFromTray();
            if (!registered && !EnsureTrayRecovery()) { ShowTrayUnavailable(); return; }
            panel.CloseZhihuBrowser();
            if (panel.IsVisible) panel.Hide();
            if (weather != null && !weather.IsCompact) weather.Close();
            Hide();
        }

        private void ShowTrayUnavailable()
        {
            ShowBubble("系统托盘暂时不可用，我先留在桌面。", 8);
        }

        private bool EnsureTrayRecovery()
        {
            if (trayRecovery != null) return trayRecovery.IsVisible;
            var window = new Window {
                Title = "知乎娘 · 点此叫回", Icon = Icon, ShowInTaskbar = true, ShowActivated = false,
                Width = 240, Height = 110, WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanMinimize, WindowState = WindowState.Minimized
            };
            window.Content = Paper.Button("叫她回来", Recall);
            window.StateChanged += delegate {
                if (ReferenceEquals(window, trayRecovery) && window.WindowState != WindowState.Minimized)
                    Dispatcher.BeginInvoke(new Action(delegate { window.WindowState = WindowState.Minimized; OpenNotificationOrRecall(); }));
            };
            window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (ReferenceEquals(window, trayRecovery)) { e.Cancel = true; Dispatcher.BeginInvoke(new Action(Recall)); }
            };
            try
            {
                window.Show();
                if (!window.IsVisible || new WindowInteropHelper(window).Handle == IntPtr.Zero) { window.Close(); return false; }
                trayRecovery = window;
                if (unreadLetters + unreadReminders > 0) UpdateAttention();
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        private void CloseTrayRecovery()
        {
            var old = trayRecovery;
            trayRecovery = null;
            if (old != null) old.Close();
            if (old != null && !cleaned && !exiting && unreadLetters + unreadReminders > 0) UpdateAttention();
        }

        internal void Recall()
        {
            if (cleaned || exiting) return;
            panel.NoteDesktopInput();
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            PlacePet(new Point(Left, Top));
            Activate();
            ShowOpeningGreeting(4);
        }

        void Persist()
        {
            prefs.Left = Left; prefs.Top = Top;
            try { prefs.Save(dataDir); }
            catch (IOException) { ReportSaveFailure(); }
            catch (UnauthorizedAccessException) { ReportSaveFailure(); }
        }

        void ReportSaveFailure()
        {
            if ((DateTime.UtcNow - lastAttempt).TotalSeconds > 15)
                ShowBubble("桌宠位置和偏好暂时无法保存。", 5);
            lastAttempt = DateTime.UtcNow;
        }

        internal void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            Cleanup();
            panel.ShutdownPanel();
            Application.Current.Shutdown();
        }

        internal void Cleanup()
        {
            if (cleaned) return;
            cleaned = true;
            UpdatePetMusicVisibility();
            if (achievementNotices!=null) achievementNotices.Dispose();
            CloseArcades();
            StopReminders();
            panel.CompanionNotice -= OnNotice;
            panel.FirstMeetingFinished -= QueueFirstGreeting;
            panel.ReplyBubbleReceived -= OnReplyBubble;
            panel.NoticeViewChanged -= ClearViewedNotifications;
            panel.IsVisibleChanged -= SyncTaskbarAttention;
            StopUnreadAttention();
            CloseTrayRecovery();
            if (stacking != null) stacking.Dispose();
            RefreshFigureMotion();
            StopKnowledge();
            if (shortcuts != null) shortcuts.Dispose();
            Persist();
            shortcutTimer.Stop(); bubbleTimer.Stop(); hideDock.Stop();
            if (weather != null) { weather.Close(); weather = null; }
            tray.Dispose();
        }
    }
}
