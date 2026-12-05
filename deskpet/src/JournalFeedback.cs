using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ZhihuPet
{
    internal static class JournalFeedback
    {
        private static DesktopPreferences preferences;
        private static bool installed;
        private static Cursor arrow, pencil;
        private static Action<string, int> playback = InterfaceAudio.Play;
        private static WeakReference blankPress;
        private static Point pressPosition;
        private const string MuteId = "JournalSoundSwitch";
        private static readonly DependencyProperty ButtonSound = DependencyProperty.RegisterAttached(
            "ButtonSound", typeof(bool), typeof(JournalFeedback), new PropertyMetadata(false));

        internal static void UseButtonSound(ButtonBase button)
        { button.SetValue(ButtonSound, true); }

        internal static void Install(DesktopPreferences settings, Action<string, int> soundOutput = null)
        {
            preferences = settings;
            playback = soundOutput ?? InterfaceAudio.Play;
            if (installed) return;
            installed = true;
            arrow = NotebookCursor.Load("paper-arrow.cur", Cursors.Arrow);
            pencil = NotebookCursor.Load("pencil.cur", Cursors.IBeam);
            EventManager.RegisterClassHandler(typeof(Window), Mouse.QueryCursorEvent, new QueryCursorEventHandler(QueryCursor), true);
            EventManager.RegisterClassHandler(typeof(Window), Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnMouseDown), true);
            EventManager.RegisterClassHandler(typeof(Window), Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnMouseUp), true);
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(OnButtonClick), true);
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler(OnMenuClick), true);
            EventManager.RegisterClassHandler(typeof(Hyperlink), Hyperlink.ClickEvent, new RoutedEventHandler(OnLinkClick), true);
            // A dropdown lives in its own HWND; ComboBoxItem commits on release without raising ButtonBase.Click.
            EventManager.RegisterClassHandler(typeof(ComboBoxItem), Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnChoiceRelease), true);
        }

        private static void OnMenuClick(object sender, RoutedEventArgs args)
        { if (sender == args.OriginalSource && ((MenuItem)sender).IsEnabled) Play("mouse-click"); }

        private static void OnLinkClick(object sender, RoutedEventArgs args)
        { if (sender == args.OriginalSource && ((Hyperlink)sender).IsEnabled) Play("mouse-click"); }

        private static void OnChoiceRelease(object sender, MouseButtonEventArgs args)
        {
            var row = (ComboBoxItem)sender;
            var combo = ItemsControl.ItemsControlFromItemContainer(row) as ComboBox;
            if (args.ChangedButton == MouseButton.Left && row.IsEnabled && combo != null && combo.IsDropDownOpen &&
                PointerSurface(args.OriginalSource as DependencyObject) == row)
                Play("mouse-click");
        }

        internal static void ConnectTrayMenu(System.Windows.Forms.ContextMenuStrip menu)
        {
            foreach (System.Windows.Forms.ToolStripItem item in menu.Items)
                if (item is System.Windows.Forms.ToolStripMenuItem)
                    item.Click += delegate { Play("mouse-click"); };
        }

        private static void QueryCursor(object sender, QueryCursorEventArgs args)
        {
            if (SystemParameters.HighContrast || Mouse.OverrideCursor != null) return;
            var native = args.Cursor;
            if (native != null && native != Cursors.Arrow && native != Cursors.Hand && native != Cursors.IBeam) return;
            for (var node = args.OriginalSource as DependencyObject; node != null; )
            {
                var input = node as TextBoxBase;
                if (input != null)
                {
                    if (input.IsReadOnly || !input.IsEnabled) return;
                    args.Cursor = pencil; args.Handled = true; return;
                }
                var password = node as PasswordBox;
                if (password != null && password.IsEnabled) { args.Cursor = pencil; args.Handled = true; return; }
                var content = node as FrameworkContentElement;
                node = content != null ? content.Parent : node is Visual ? VisualTreeHelper.GetParent(node) : null;
            }
            if (native != Cursors.IBeam) { args.Cursor = arrow; args.Handled = true; }
        }

        private static void OnMouseDown(object sender, MouseButtonEventArgs args)
        {
            if (args.ChangedButton != MouseButton.Left) return;
            var window = (Window)sender;
            blankPress = PointerSurface(args.OriginalSource as DependencyObject) == window ? new WeakReference(window) : null;
            if (blankPress != null) pressPosition = args.GetPosition(window);
            if (!AllowMotion) return;
            var root = window.Content as FrameworkElement;
            if (root != null && root.IsVisible) ShowSpark(root, args.GetPosition(root));
        }

        private static DependencyObject PointerSurface(DependencyObject source)
        {
            bool editor = false;
            for (var node = source; node != null; )
            {
                if (node is Window || node is ButtonBase || node is RangeBase || node is Thumb || node is MenuItem ||
                    node is Hyperlink || node is ComboBoxItem) return node;
                if (node is TextBoxBase || node is PasswordBox) editor = true;
                if (!editor && (node is Selector || node is DatePicker)) return node;
                var content = node as FrameworkContentElement;
                node = content != null ? content.Parent : node is Visual ? VisualTreeHelper.GetParent(node) : null;
            }
            return null;
        }

        private static void OnMouseUp(object sender, MouseButtonEventArgs args)
        {
            if (args.ChangedButton != MouseButton.Left) return;
            var candidate = blankPress == null ? null : blankPress.Target as Window;
            blankPress = null;
            if (candidate != sender || PointerSurface(args.OriginalSource as DependencyObject) != candidate) return;
            var travel = args.GetPosition(candidate) - pressPosition;
            if (Math.Abs(travel.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(travel.Y) < SystemParameters.MinimumVerticalDragDistance) Play("mouse-click");
        }

        internal static bool AllowMotion { get { return SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast; } }

        private static void OnButtonClick(object sender, RoutedEventArgs args)
        {
            var button = (ButtonBase)sender;
            if (button != args.OriginalSource || !button.IsEnabled || !button.IsVisible) return;
            string id = AutomationProperties.GetAutomationId(button);
            if (id == "JournalBookmark")
            {
                Play(String.IsNullOrEmpty(AutomationProperties.GetItemStatus(button)) ? "paper-page" : "mouse-click");
            }
            else if (id != MuteId && !(button is RepeatButton))
                Play((bool)button.GetValue(ButtonSound) ? "button-tap" : "mouse-click");
            if (!AllowMotion) return;
            var window = Window.GetWindow(button);
            var root = window == null ? null : window.Content as FrameworkElement;
            if (!button.IsMouseOver && root != null && root.IsAncestorOf(button))
                ShowSpark(root, button.TranslatePoint(new Point(button.ActualWidth * .65, button.ActualHeight * .45), root));
            // The page itself animates a bookmark. Other button templates pulse within their layout bounds.
            if (id != "JournalBookmark") Pulse(button);
        }

        private static void Pulse(ButtonBase button)
        {
            if (VisualTreeHelper.GetChildrenCount(button) == 0) return;
            var face = VisualTreeHelper.GetChild(button, 0) as UIElement;
            if (face == null || face.RenderTransform != Transform.Identity ||
                face.ReadLocalValue(UIElement.RenderTransformProperty) != DependencyProperty.UnsetValue) return;
            var scale = new ScaleTransform(1, 1, button.ActualWidth * .5, button.ActualHeight * .5);
            var pulse = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(150) };
            pulse.KeyFrames.Add(new LinearDoubleKeyFrame(.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(26))));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)),
                new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            pulse.Completed += delegate { if (ReferenceEquals(face.RenderTransform, scale)) face.ClearValue(UIElement.RenderTransformProperty); };
            face.SetCurrentValue(UIElement.RenderTransformProperty, scale);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }

        private static void ShowSpark(FrameworkElement root, Point at)
        {
            var layer = AdornerLayer.GetAdornerLayer(root);
            if (layer == null || at.X < 0 || at.Y < 0 || at.X >= root.ActualWidth || at.Y >= root.ActualHeight) return;
            var feedback = new PencilSpark(root, layer, at);
            feedback.Start();
        }

        internal static void Play(string cue)
        {
            if (preferences == null || preferences.MuteInterfaceSounds || preferences.InterfaceVolume == 0) return;
            playback(cue, preferences.InterfaceVolume);
        }

        internal static Button SoundButton(DesktopPreferences settings, string directory)
        {
            var button = Paper.Button("", null);
            AutomationProperties.SetAutomationId(button, MuteId);
            button.Width = 28; button.Height = 28; button.MinHeight = 0;
            button.Padding = new Thickness(5); button.Background = Brushes.Transparent;
            button.BorderThickness = new Thickness(0); button.VerticalAlignment = VerticalAlignment.Center;
            Action refresh = delegate {
                bool muted = settings.MuteInterfaceSounds;
                string label = muted ? "开启手记音效" : "静音手记音效";
                AutomationProperties.SetName(button, label); button.ToolTip = label;
                var icon = new DrawingGroup();
                var pen = new Pen(Paper.Soft, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                using (var dc = icon.Open())
                {
                    dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 20, 20));
                    dc.DrawGeometry(Paper.BlueTint, pen, Geometry.Parse("M2,8 L5,8 10,4 10,16 5,12 2,12 Z"));
                    dc.DrawGeometry(null, pen, Geometry.Parse(muted ? "M13,8 L17,12 M17,8 L13,12" :
                        "M13,7 Q16,10 13,13 M16,4.5 Q21,10 16,15.5"));
                }
                var image = new DrawingImage(icon); image.Freeze();
                button.Content = new Image { Source = image, Width = 17, Height = 17 };
            };
            refresh();
            button.Click += delegate {
                settings.MuteInterfaceSounds = !settings.MuteInterfaceSounds;
                try { settings.Save(directory); }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    settings.MuteInterfaceSounds = !settings.MuteInterfaceSounds;
                    button.ToolTip = "无法保存音效设置"; return;
                }
                refresh();
                if (!settings.MuteInterfaceSounds) Play("mouse-click");
            };
            return button;
        }
    }

    // A finite WPF animation paints in the existing window without creating another HWND or capturing input.
    internal sealed class PencilSpark : Adorner
    {
        private readonly FrameworkElement root;
        private readonly AdornerLayer layer;
        private readonly Point at;
        private static readonly Brush[] Colors = { Paper.ColorOf("#78A8D1"), Paper.ColorOf("#D6A858"), Paper.ColorOf("#86ABBD") };
        private static readonly DependencyProperty Progress = DependencyProperty.Register("Progress", typeof(double),
            typeof(PencilSpark), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

        internal PencilSpark(FrameworkElement root, AdornerLayer layer, Point at) : base(root)
        {
            this.root = root; this.layer = layer; this.at = at;
            IsHitTestVisible = false; Focusable = false; ClipToBounds = true;
        }

        internal void Start()
        {
            layer.Add(this);
            root.IsVisibleChanged += VisibilityChanged;
            var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(310));
            animation.Completed += delegate { Stop(); };
            BeginAnimation(Progress, animation);
        }

        private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
        { if (!root.IsVisible) Stop(); }

        private void Stop()
        {
            root.IsVisibleChanged -= VisibilityChanged;
            BeginAnimation(Progress, null);
            layer.Remove(this);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double t = (double)GetValue(Progress);
            double travel = 1 - (1 - t) * (1 - t);
            double radius = 3 + travel * 15;
            dc.PushOpacity((1 - t) * .93);
            for (int i = 0; i < 6; i++)
            {
                double angle = i * Math.PI / 3 - .66;
                double distance = i % 2 == 0 ? radius : radius * .71;
                var p = new Point(at.X + Math.Cos(angle) * distance, at.Y + Math.Sin(angle) * distance + t * t * 3);
                double size = (1 - t * .62) * (i % 2 == 0 ? 3.2 : 1.65);
                var brush = Colors[i % Colors.Length];
                if (i % 2 != 0) dc.DrawEllipse(brush, null, p, size, size);
                else
                {
                    dc.PushTransform(new TranslateTransform(p.X, p.Y));
                    dc.PushTransform(new ScaleTransform(size, size));
                    dc.DrawGeometry(brush, null, Star);
                    dc.Pop(); dc.Pop();
                }
            }
            dc.Pop();
        }

        private static readonly Geometry Star = MakeStar();
        private static Geometry MakeStar()
        {
            var star = Geometry.Parse("M0,-1.15 Q.1,-.16 .85,0 Q.11,.12 0,1.15 Q-.13,.13 -.85,0 Q-.12,-.13 0,-1.15 Z");
            star.Freeze(); return star;
        }
    }
}
