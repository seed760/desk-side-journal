using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal sealed partial class PetWindow : Window
    {
        readonly DeskPanel panel;
        readonly string dataDir;
        readonly DesktopPreferences prefs;
        readonly Grid scene = new Grid();
        readonly Image figure = new Image();
        readonly RotateTransform tilt = new RotateTransform();
        readonly Border bubble = new Border();
        readonly TextBlock bubbleText = new TextBlock();
        readonly Border dock = new Border();
        readonly Dictionary<int, TextBlock> keyLabels = new Dictionary<int, TextBlock>();
        TextBlock sleepLabel;
        HoverShortcuts shortcuts;
        bool dismissUntilLeave, menuOpen, bubbleOpensHistory, bubbleOpensAgenda;
        readonly DispatcherTimer bubbleTimer = new DispatcherTimer();
        readonly DispatcherTimer hideDock = new DispatcherTimer();
        readonly DispatcherTimer roamTimer = new DispatcherTimer();
        readonly Random random = new Random();
        DesktopTray tray;
        Window trayRecovery, reminderPopup;
        WeatherWindow weather;
        SpeechSynthesizer voice;
        Point downScreen, downWindow, lastPoint, velocity;
        DateTime lastMove, nextRoam, lastAttempt;
        bool pressing, dragged, cleaned, exiting;
        string activity = "idle";
        static readonly string[] ShortNames = { "聊天", "待办", "专注", "下棋", "天气", "休息", "收起" };

        internal PetWindow(DeskPanel toolPanel, string dataDirectory, DesktopTray.ShellOperation shell = null,
            Func<IntPtr, bool> locateTray = null)
        {
            panel = toolPanel;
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
                UpdateStacking();
                if (!cleaned)
                {
                    tray.SetStowed(!IsVisible, Title + "  v" + ReleaseInfo.Version);
                    if (IsVisible) { CloseTrayRecovery(); roamTimer.Start(); }
                    else roamTimer.Stop();
                }
                if (!IsVisible) { EndHover(); panel.HideCompacts(); CloseCompactWeather(); }
                RefreshFigureMotion();
            };
            LocationChanged += delegate { ReanchorTools(); };
            SizeChanged += delegate { ReanchorTools(); };
            panel.CompanionNotice += OnNotice;
            panel.AgendaReminder += OnAgendaReminder;
            panel.NoticeViewChanged += ClearViewedNotifications;
            panel.IsVisibleChanged += SyncTaskbarAttention;
            panel.ActivityChanged += delegate(string value) { activity = value; ScheduleRoam(); DelayKnowledge(); };
            panel.ReplyBubbleReceived += OnReplyBubble;
            panel.ReplyReceived += SpeakReply;
            bubbleTimer.Tick += delegate { bubbleTimer.Stop(); bubble.Visibility = Visibility.Hidden; NextLetterBubble(); };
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
            ScheduleRoam();
            roamTimer.Interval = TimeSpan.FromMilliseconds(75);
            roamTimer.Tick += TickMovement;
            Loaded += delegate
            {
                ReanchorTools();
                RefreshFigureMotion();
                ShowBubble(prefs.Sleeping ? "我再眯一会儿。点我就醒。" : "我在这儿。点我聊天，右键还有别的玩法。", 7);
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
                case 0x1B: DismissTools(); bubble.Visibility = Visibility.Hidden; HideKnowledge(); break;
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
            figure.RenderTransformOrigin = new Point(.5, .97);
            figure.RenderTransform = tilt;
            RenderOptions.SetBitmapScalingMode(figure, BitmapScalingMode.HighQuality);
            figure.Cursor = Cursors.Hand;
            AutomationProperties.SetName(figure, "知乎娘，单击聊天，双击摸头，点击看山互动并看小知识，拖动换位置");
            figure.MouseLeftButtonDown += OnDown;
            figure.MouseMove += OnMove;
            figure.MouseLeftButtonUp += OnUp;
            figure.LostMouseCapture += delegate { pressing = false; };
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
                bubble.Visibility = Visibility.Hidden;
                if (bubbleOpensAgenda) OpenPage("notices");
                else if (bubbleOpensHistory) OpenPage("history");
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
                b.Width = 35; b.Height = 33; b.MinHeight = 0; b.Padding = new Thickness(0);
                b.Background = Brushes.Transparent; b.BorderThickness = new Thickness(0);
                var stack = new StackPanel();
                var name = Paper.Text(key == 'Z' && prefs.Sleeping ? "叫醒" : label, 11.5, Paper.Ink, true);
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
            menu.Items.Add("三子棋", null, delegate { OpenPage("game"); });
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

        void ShowBubble(string text, double seconds, bool reply = false)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            StopLetterBubbles();
            HideKnowledge();
            DelayKnowledge();
            bubble.Background = DesktopBalloon.Speech;
            bubble.BorderBrush = DesktopBalloon.Outline;
            string compact = String.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            int clip = compact.Length > 35 ? 34 : compact.Length;
            if (clip > 0 && char.IsHighSurrogate(compact[clip - 1]) && clip < compact.Length) clip--;
            bubbleOpensHistory = reply && clip < compact.Length;
            bubbleOpensAgenda = false;
            bubbleText.Text = clip < compact.Length ? compact.Substring(0, clip) + "…" : compact;
            if (bubbleOpensHistory) bubbleText.Text += "  ↗";
            bubble.ToolTip = bubbleOpensHistory ? "点击阅读完整回复" : (reply ? "点击收起" : text);
            AutomationProperties.SetName(bubble, bubbleOpensHistory ? "阅读完整回复" : "收起气泡");
            bubble.Visibility = Visibility.Visible;
            bubbleTimer.Stop();
            bubbleTimer.Interval = TimeSpan.FromSeconds(seconds);
            bubbleTimer.Start();
        }

        void OnNotice(string text)
        {
            ShowBubble(text, 9);
            if (!panel.IsActive) tray.ShowNotice("知乎娘", text);
        }

        void OnAgendaReminder(string text)
        {
            if (cleaned || exiting) return;
            SetUnread(false);
            if (IsVisible)
            {
                var interrupted = bubbleLetter;
                var remaining = letterParts;
                int part = nextPart;
                ShowBubble(text, 10);
                if (remaining != null && part < remaining.Length)
                {
                    bubbleLetter = interrupted; letterParts = remaining; nextPart = part;
                }
                bubbleOpensAgenda = true;
                bubble.Background = DesktopBalloon.Reminder; bubble.BorderBrush = DesktopBalloon.Outline;
                bubble.ToolTip = "打开知乎娘提醒"; AutomationProperties.SetName(bubble, "打开知乎娘提醒");
            }
            else ShowReminderPopup(text);
        }

        private void ShowReminderPopup(string text)
        {
            if (reminderPopup != null) reminderPopup.Close();
            var window = new Window { Title = "知乎娘提醒", Width = 268, SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            var body = new StackPanel { Margin = new Thickness(12,9,12,10) };
            var header = new DockPanel();
            var close = Paper.Button("×", window.Close); close.MinHeight = 20; close.Padding = new Thickness(5,0,5,0);
            AutomationProperties.SetName(close,"关闭提醒"); DockPanel.SetDock(close,Dock.Right); header.Children.Add(close);
            header.Children.Add(Paper.Text("知乎娘提醒",15,Paper.Ink,true)); body.Children.Add(header);
            var open = Paper.Button("", delegate { window.Close(); OpenPage("notices"); });
            open.HorizontalContentAlignment = HorizontalAlignment.Left; open.Margin = new Thickness(0,5,0,0);
            open.Content = Paper.Text(text,13,Paper.Ink); AutomationProperties.SetName(open,"打开知乎娘提醒"); body.Children.Add(open);
            var noticeCard = Paper.Card(body, new Thickness(0), DesktopBalloon.Reminder, DesktopBalloon.Outline, 12);
            DesktopBalloon.Lettering((TextBlock)open.Content);
            window.Content = noticeCard;
            var area = CurrentWorkArea();
            window.ContentRendered += delegate { window.Left = area.Right - window.ActualWidth - 10; window.Top = area.Bottom - window.ActualHeight - 10; };
            window.Left = area.Right - window.Width - 10; window.Top = area.Bottom - 125;
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timeout.Tick += delegate { window.Close(); };
            window.Closed += delegate { timeout.Stop(); if (reminderPopup == window) reminderPopup = null; };
            reminderPopup = window; window.Show(); timeout.Start();
        }

        void OnReplyBubble(string text)
        {
            if (cleaned || exiting || prefs.Sleeping || !IsVisible || (bubble.IsVisible && bubbleOpensAgenda)) return;
            ShowBubble(text, 8, true);
        }

        void SpeakReply(string text)
        {
            if (cleaned || exiting || prefs.Sleeping || !IsVisible || !prefs.Speak) return;
            try
            {
                if (voice == null) voice = new SpeechSynthesizer();
                var chosen = voice.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "zh");
                if (chosen == null) { prefs.Speak = false; Persist(); ShowBubble("这台电脑还没有安装中文朗读语音。", 6); return; }
                voice.SelectVoice(chosen.VoiceInfo.Name);
                voice.SpeakAsyncCancelAll();
                voice.SpeakAsync(text.Length > 1200 ? text.Substring(0, 1200) : text);
            }
            catch (Exception) { ShowBubble("语音暂时不可用，可以在聊天里读到回复。", 6); }
        }

        void OpenMenu()
        {
            menuOpen = true;
            DismissTools();
            var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint, FontSize = 14,
                FontFamily = Paper.Face, Background = Paper.White, Foreground = Paper.Ink, BorderBrush = Paper.Line };
            menu.Closed += delegate { menuOpen = false; if (stacking != null) stacking.QueueRefresh(); };
            Add(menu, "打开桌边手记", delegate { OpenPage("journal"); });
            Add(menu, "聊聊", delegate { OpenPage("chat"); }, null, "L");
            Add(menu, "学习待办", delegate { OpenPage("agenda"); }, null, "D");
            Add(menu, "知乎娘提醒", delegate { OpenPage("notices"); });
            Add(menu, "专注计时", delegate { OpenPage("focus"); }, null, "F");
            Add(menu, "一起下三子棋", delegate { OpenPage("game"); }, null, "G");
            Add(menu, "查天气", OpenWeather, null, "W");
            Add(menu, "看山的小知识", delegate { RequestKnowledge(true); });
            Add(menu, PhoneActive ? "收起手机" : "看看手机", TogglePhone).IsEnabled = !prefs.Sleeping && !panel.WaitingForReply;
            Add(menu, "打开知乎热榜", delegate { panel.OpenZhihuBrowser(ZhihuBrowserWindow.HotUrl); });
            Add(menu, "允许她自己看知乎", ToggleReading, prefs.AllowZhihuReading);
            Add(menu, "阅读手帐", delegate { OpenPage("reading"); });
            Add(menu, "记忆星图", delegate { OpenPage("memory"); });
            Add(menu, "待机时分享小知识", delegate
            {
                prefs.MuteKnowledge = !prefs.MuteKnowledge;
                HideKnowledge(); DelayKnowledge(); Persist();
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
            Add(menu, "空闲时散步", delegate { prefs.Roam = !prefs.Roam; ScheduleRoam(); Persist(); }, prefs.Roam);
            Add(menu, "朗读聊天回复", delegate { prefs.Speak = !prefs.Speak; if (!prefs.Speak && voice != null) voice.SpeakAsyncCancelAll(); Persist(); }, prefs.Speak);
            Add(menu, prefs.Sleeping ? "叫醒她" : "让她休息", ToggleSleep, null, "Z");
            Add(menu, "暂时收起到托盘", HideToTray);
            Add(menu, "退出桌宠", ExitApp);
            menu.IsOpen = true;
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
            prefs.Sleeping = !prefs.Sleeping;
            UpdateSpeakingAvailability();
            velocity = new Point();
            if (prefs.Sleeping && voice != null) voice.SpeakAsyncCancelAll();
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
            pressing = true; dragged = false; velocity = new Point();
            if (shortcuts != null) shortcuts.SetActive(false);
            downScreen = PointToScreen(e.GetPosition(this));
            downWindow = new Point(Left, Top);
            lastPoint = downWindow;
            lastMove = DateTime.UtcNow;
            figure.CaptureMouse();
            e.Handled = true;
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (!pressing || e.LeftButton != MouseButtonState.Pressed) return;
            Point screen = PointToScreen(e.GetPosition(this));
            Vector delta = ToLogical(screen - downScreen);
            if (!dragged && Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
            dragged = true;
            Point current = PlacePet(downWindow + delta);
            DateTime now = DateTime.UtcNow;
            double ms = Math.Max((now - lastMove).TotalMilliseconds, 8);
            velocity = new Point(Math.Max(-26, Math.Min(26, (current.X-lastPoint.X)*40/ms)),
                Math.Max(-26, Math.Min(26, (current.Y-lastPoint.Y)*40/ms)));
            lastPoint = current; lastMove = now;
            tilt.Angle = Math.Max(-7, Math.Min(7, velocity.X / 4));
            e.Handled = true;
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!pressing) return;
            Point onFigure = e.GetPosition(figure);
            figure.ReleaseMouseCapture();
            pressing = false;
            tilt.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(tilt.Angle, 0, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
            tilt.Angle = 0;
            if (dragged)
            {
                PlacePet(new Point(Left, Top));
                if ((DateTime.UtcNow - lastMove).TotalMilliseconds > 100) velocity = new Point();
                Persist();
            }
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

        void ScheduleRoam() { nextRoam = DateTime.UtcNow.AddSeconds(random.Next(25, 55)); }

        void TickMovement(object sender, EventArgs e)
        {
            if (shortcuts != null) shortcuts.Refresh();
            if (pressing || !IsVisible) return;
            if (Math.Abs(velocity.X) + Math.Abs(velocity.Y) > 1)
            {
                Point desired = new Point(Left + velocity.X, Top + velocity.Y);
                Point position = PlacePet(desired);
                if (position.X != desired.X) velocity.X = 0;
                if (position.Y != desired.Y) velocity.Y = 0;
                velocity.X *= .77; velocity.Y *= .77;
                if (Math.Abs(velocity.X) + Math.Abs(velocity.Y) <= 1) Persist();
            }
            else if (prefs.Roam && !prefs.Sleeping && !IsMouseOver && !panel.IsVisible && !panel.IsMiniChatVisible &&
                !panel.IsPocketVisible && (weather == null || !weather.IsVisible) &&
                activity != "focus" && DateTime.UtcNow >= nextRoam)
            {
                ScheduleRoam();
                velocity = new Point(random.Next(2) == 0 ? -15 : 15, 0);
            }
        }

        internal void OpenPage(string route)
        {
            HideKnowledge(); DelayKnowledge();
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
                if (route == "reading" || route == "memory") panel.OpenSettingsPart(route);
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
            bubble.Margin = new Thickness(left + 6, top, right + 6, wrapAtEdge ? bottom : Math.Max(bottom, 278));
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
            HideKnowledge(); DelayKnowledge();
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
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            PlacePet(new Point(Left, Top));
            Activate();
            ShowBubble(prefs.Sleeping ? "我在这儿。点一下就醒。" : "在呢。", 4);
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
            if (reminderPopup != null) reminderPopup.Close();
            panel.CompanionNotice -= OnNotice;
            panel.ReplyBubbleReceived -= OnReplyBubble;
            panel.ReplyReceived -= SpeakReply;
            panel.AgendaReminder -= OnAgendaReminder;
            panel.NoticeViewChanged -= ClearViewedNotifications;
            panel.IsVisibleChanged -= SyncTaskbarAttention;
            StopUnreadAttention();
            CloseTrayRecovery();
            if (stacking != null) stacking.Dispose();
            RefreshFigureMotion();
            StopKnowledge();
            if (shortcuts != null) shortcuts.Dispose();
            Persist();
            roamTimer.Stop(); bubbleTimer.Stop(); hideDock.Stop();
            if (weather != null) { weather.Close(); weather = null; }
            if (voice != null) { voice.SpeakAsyncCancelAll(); voice.Dispose(); }
            tray.Dispose();
        }
    }
}
