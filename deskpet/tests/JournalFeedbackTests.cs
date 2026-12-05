using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class JournalFeedbackTests
    {
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); }

        private static Cursor Query(UIElement target, Cursor initial)
        {
            var query = new QueryCursorEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.QueryCursorEvent, Cursor = initial };
            target.RaiseEvent(query);
            return query.Cursor;
        }

        private static void Pump(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start(); Dispatcher.PushFrame(frame);
        }

        private static void CheckResources()
        {
            var signatures = new HashSet<string>();
            foreach (string cue in new[] { "button-tap", "mouse-click", "paper-page" })
            {
                string resource = "notebook." + cue + ".wav";
                using (var wav = new BinaryReader(Art.Open(resource)))
                {
                    Check(Encoding.ASCII.GetString(wav.ReadBytes(4)) == "RIFF" &&
                        wav.ReadUInt32() + 8 == wav.BaseStream.Length &&
                        Encoding.ASCII.GetString(wav.ReadBytes(4)) == "WAVE", "Complete RIFF/WAVE file: " + resource);
                    bool format = false;
                    byte[] data = null;
                    while (wav.BaseStream.Position + 8 <= wav.BaseStream.Length)
                    {
                        string chunk = Encoding.ASCII.GetString(wav.ReadBytes(4));
                        int length = wav.ReadInt32();
                        long end = wav.BaseStream.Position + length;
                        Check(length >= 0 && end <= wav.BaseStream.Length, "Complete WAV chunk: " + resource);
                        if (chunk == "fmt ") {
                            format = length >= 16 && wav.ReadUInt16() == 1 && wav.ReadUInt16() == 1 &&
                                wav.ReadUInt32() == 22050 && wav.ReadUInt32() == 44100 &&
                                wav.ReadUInt16() == 2 && wav.ReadUInt16() == 16;
                        } else if (chunk == "data") data = wav.ReadBytes(length);
                        wav.BaseStream.Position = end + (length & 1);
                    }
                    Check(format && data != null && data.Length % 2 == 0, "22,050 Hz mono 16-bit PCM: " + resource);
                    double seconds = data.Length / 44100d;
                    var amplitudes = Enumerable.Range(0,data.Length / 2).Select(i => Math.Abs((int)BitConverter.ToInt16(data,i * 2))).ToArray();
                    double peak = amplitudes.Max() / 32768d;
                    int onset = Array.FindIndex(amplitudes,a => a >= 1000);
                    bool page = cue == "paper-page";
                    Check(seconds >= (page ? 1.35 : .17) && seconds <= (page ? 1.65 : .40), "Natural clip duration: " + resource + " " + seconds);
                    // Button and page were mixed down to 70% of their v0.14.1 amplitudes.
                    double expectedPeak = cue == "mouse-click" ? .800 : page ? .553 : .525;
                    Check(Math.Abs(peak - expectedPeak) < .005 && onset >= 0 && onset / 22050d <= .075,
                        "Audible recording with a prompt attack and headroom: " + resource);
                    using (var sha = SHA256.Create())
                        Check(signatures.Add(Convert.ToBase64String(sha.ComputeHash(data))), "Distinct recording: " + resource);
                }
            }
            foreach (string name in new[] { "paper-arrow.cur", "pencil.cur" })
            using (var cur = new BinaryReader(Art.Open("notebook." + name)))
            {
                Check(cur.ReadUInt16() == 0 && cur.ReadUInt16() == 2 && cur.ReadUInt16() == 3, "Three cursor resolutions");
                foreach (int size in new[] { 32, 48, 64 })
                {
                    Check(cur.ReadByte() == size && cur.ReadByte() == size, "Cursor dimensions");
                    cur.ReadUInt16();
                    int hotX = cur.ReadUInt16(), hotY = cur.ReadUInt16();
                    Check(hotX < size / 4 && (name == "pencil.cur" ? hotY > size * .8 : hotY < size / 4), "Cursor hotspot at the tip");
                    cur.ReadInt32(); cur.ReadInt32();
                }
            }
        }

        private static IEnumerable<T> Find<T>(DependencyObject node) where T : DependencyObject
        {
            if (node is T) yield return (T)node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
        }

        private static void MouseEvent(IInputElement target, RoutedEvent route, MouseButton button = MouseButton.Left)
        {
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button) { RoutedEvent = route });
        }

        private static void Tap(IInputElement down, IInputElement up, MouseButton button = MouseButton.Left)
        {
            MouseEvent(down, Mouse.PreviewMouseDownEvent, button);
            MouseEvent(up, Mouse.PreviewMouseUpEvent, button);
        }

        private static void SoundRoutes(DesktopPreferences settings, List<string> sounds, string directory, Panel root,
            TextBox editor, Button button)
        {
            var text = new TextBlock { Text = "书页边注" };
            var slider = new Slider();
            root.Children.Add(text); root.Children.Add(slider); root.UpdateLayout();
            var thumb = Find<Thumb>(slider).Single();
            var face = (UIElement)VisualTreeHelper.GetChild(button, 0);
            MouseEvent(root, Mouse.PreviewMouseDownEvent);
            Check(sounds.Count == 0, "A held pointer has not clicked the page.");
            MouseEvent(root, Mouse.PreviewMouseUpEvent);
            Tap(text, text); Tap(root, root, MouseButton.Right);
            Tap(editor, editor); Tap(thumb, thumb); Tap(face, face); Tap(root, face); Tap(face, root);
            Check(sounds.SequenceEqual(new[] { "mouse-click", "mouse-click", "mouse-click" }),
                "Background, margin text and editor clicks sound once; separate buttons and drag handles stay quiet.");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(sounds.Last() == "mouse-click" && sounds.Count == 4, "An ordinary button uses one mouse click sound for pointer or keyboard activation.");
            sounds.Clear();
            var run = new Run("帮助"); var link = new Hyperlink(run); text.Inlines.Add(link);
            Tap(run,run); link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
            Check(sounds.SequenceEqual(new[] { "mouse-click" }), "Inline hyperlink activation plays one mouse click.");
            var context = new ContextMenu(); var menuItem = new MenuItem { Header = "选择" };
            context.Items.Add(menuItem); context.PlacementTarget = button; context.IsOpen = true; Pump(25);
            Tap(menuItem,menuItem); menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            context.IsOpen = false;
            Check(sounds.SequenceEqual(new[] { "mouse-click","mouse-click" }), "Detached WPF menu has a single click route.");
            sounds.Clear();
            var closer = new Button { Content = "关闭" }; var closing = new Window { Content = closer, Width = 40, Height = 40,
                Left = -1900, Top = -2000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            closer.Click += delegate { closing.Close(); };
            closing.Show(); closing.UpdateLayout(); Tap(closer,closer);
            closer.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(!closing.IsVisible && sounds.SequenceEqual(new[] { "mouse-click" }), "Closing the window produces one mouse click.");
            sounds.Clear();
            using (var menu = new System.Windows.Forms.ContextMenuStrip())
            {
                var entry = menu.Items.Add("打开手记");
                JournalFeedback.ConnectTrayMenu(menu);
                entry.PerformClick();
                Check(sounds.SequenceEqual(new[] { "mouse-click" }), "Native notification menu uses the mouse recording once.");
            }
            sounds.Clear();
            new AgendaStore(directory).Add("音效测试", null, DateTimeOffset.UtcNow);
            var journal = new DeskPanel(new CompanionService("测试", directory)) {
                Left = -2000, Top = -2000, WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false, ShowActivated = false };
            try {
                journal.Show(); journal.UpdateLayout();
                var tabs = Find<Button>(journal).Where(b => AutomationProperties.GetAutomationId(b) == "JournalBookmark").ToList();
                var chat = tabs.Single(b => AutomationProperties.GetName(b) == "聊天");
                var agenda = tabs.Single(b => AutomationProperties.GetName(b) == "待办");
                chat.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                agenda.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); journal.UpdateLayout();
                agenda.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var bookmarkCues = new[] { "mouse-click", "paper-page", "mouse-click" };
                Check(sounds.SequenceEqual(bookmarkCues), "A changed bookmark turns a page and reselecting the current one plays a mouse click.");
                settings.MuteInterfaceSounds = true;
                Tap(text, text);
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); chat.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(sounds.SequenceEqual(bookmarkCues), "Mute covers mouse clicks, actions and page turns.");
                settings.MuteInterfaceSounds = false;
                JournalButtonSounds(journal, sounds);
            } finally { journal.ShutdownPanel(); }
            root.Children.Remove(text); root.Children.Remove(slider);
            Pump(480);
        }

        private static void JournalButtonSounds(DeskPanel journal, List<string> sounds)
        {
            Action<string, string> expectSound = delegate(string label, string cue) {
                journal.UpdateLayout();
                var button = Find<Button>(journal).Single(b => b.IsVisible && (Equals(b.Content, label) || AutomationProperties.GetName(b) == label));
                sounds.Clear();
                Tap(button, button);
                // The feedback class handler receives handled events. Skip actions such as opening a live website.
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent) { Handled = true });
                Check(sounds.SequenceEqual(new[] { cue }), label + " should play exactly one " + cue);
            };
            journal.Navigate("chat");
            expectSound("一起看知乎", "button-tap");
            journal.Navigate("agenda");
            expectSound("知乎娘提醒", "button-tap"); expectSound("批量管理", "button-tap");
            journal.Navigate("settings");
            foreach (string label in new[] { "接口", "用量", "知乎", "人设", "相处", "声音" })
                expectSound(label, "button-tap");
            journal.Navigate("game"); journal.UpdateLayout();
            var play = Find<Button>(journal).Single(b => AutomationProperties.GetName(b) == "打开三子棋");
            sounds.Clear(); play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(sounds.SequenceEqual(new[] { "mouse-click" }), "Opening a game plays one ordinary click.");
            expectSound("重新开局", "button-tap");
        }

        private static void VolumeSettings(string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "desktop.json");
            File.WriteAllText(path, "{\"InterfaceVolume\":270}");
            Check(DesktopPreferences.Load(directory).InterfaceVolume == 100, "Reject volume above the original gain.");
            File.WriteAllText(path, "{\"InterfaceVolume\":-5}");
            Check(DesktopPreferences.Load(directory).InterfaceVolume == 0, "Reject negative volume.");
            File.WriteAllText(path, "{\"MuteInterfaceSounds\":true}");
            var journal = new DeskPanel(new CompanionService("测试", directory)) {
                Left = -2000, Top = -2000, WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false, ShowActivated = false };
            var heard = new List<string>();
            JournalFeedback.Install(journal.DesktopPrefs, (cue, level) => heard.Add(cue + "/" + level));
            try
            {
                journal.Navigate("settings"); journal.Show(); journal.UpdateLayout();
                Find<Button>(journal).Single(b => Equals(b.Content, "声音")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                journal.UpdateLayout();
                var slider = Find<Slider>(journal).Single(s => AutomationProperties.GetName(s) == "界面音量");
                var range = (IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(slider).GetPattern(PatternInterface.RangeValue);
                Check(range.Value == 100 && range.Minimum == 0 && range.Maximum == 100 && heard.Count == 0,
                    "Opening sound settings preserves old volume/mute and exposes the native range.");
                range.SetValue(12); range.SetValue(37); Pump(450); journal.UpdateLayout();
                Check(DesktopPreferences.Load(directory).InterfaceVolume == 37 && heard.Count == 0 &&
                    Find<TextBlock>(journal).Any(t => t.Text == "37%"), "Adjustment while muted is saved and displayed silently.");
                var thumb = ((Track)slider.Template.FindName("PART_Track", slider)).Thumb;
                var position = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, 0), slider).X / slider.ActualWidth;
                Check(position > .34 && position < .4, "Slider thumb tracks the displayed value.");

                var mute = Find<Button>(journal).Single(b => AutomationProperties.GetAutomationId(b) == "JournalSoundSwitch");
                mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                range.SetValue(71); range.SetValue(54); Pump(450);
                Check(heard.SequenceEqual(new[] { "mouse-click/37", "mouse-click/54" }), "Unmute restores previous volume; rapid moves yield one preview.");
                string preview = Environment.GetEnvironmentVariable("DESKPET_VOLUME_PREVIEW");
                if (!String.IsNullOrWhiteSpace(preview))
                {
                    var root = (FrameworkElement)journal.Content;
                    var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    image.Render(root);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                    using (var file = File.Create(preview)) encoder.Save(file);
                }
                range.SetValue(0); Pump(430);
                JournalFeedback.Play("paper-page"); JournalFeedback.Play("mouse-click");
                Check(heard.Count == 2 && !DesktopPreferences.Load(directory).MuteInterfaceSounds, "Zero silences every cue independently of mute.");
                range.SetValue(23); JournalFeedback.Play("paper-page"); JournalFeedback.Play("mouse-click");
                journal.Hide(); Pump(430);
                Check(DesktopPreferences.Load(directory).InterfaceVolume == 23 &&
                    heard.Skip(2).SequenceEqual(new[] { "paper-page/23", "mouse-click/23" }), "All cues use new volume immediately; hiding saves without a preview.");
            }
            finally { journal.ShutdownPanel(); }
        }

        private static void Picker(ComboBox combo, PasswordBox password, List<string> sounds)
        {
            if (SystemParameters.HighContrast) return;
            var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
            var arrow = (ToggleButton)combo.Template.FindName("DropButton", combo);
            var automation = (IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(combo)
                .GetPattern(PatternInterface.ExpandCollapse);
            sounds.Clear();
            // Automation.Toggle only changes IsChecked. OnClick exercises the routed button click as well.
            MouseEvent(arrow,Mouse.PreviewMouseDownEvent);
            typeof(ToggleButton).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(arrow,null);
            MouseEvent(arrow,Mouse.PreviewMouseUpEvent); Pump(50);
            Check(combo.IsDropDownOpen && popup.IsOpen && automation.ExpandCollapseState == ExpandCollapseState.Expanded &&
                PresentationSource.FromVisual(popup.Child) != null, "Dropdown button opens the native popup");
            Check(sounds.SequenceEqual(new[] { "mouse-click" }), "Opening a dropdown plays one mouse click");
            string second = (string)((ComboBoxItem)combo.Items[1]).Content;
            var row = (ComboBoxItem)combo.ItemContainerGenerator.ContainerFromIndex(1);
            var content = (UIElement)VisualTreeHelper.GetChild(row,0);
            Tap(content,content);
            var select = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseUpEvent };
            row.RaiseEvent(select); Pump(40);
            Check(combo.SelectedIndex == 1 && combo.Text == second && !combo.IsDropDownOpen,
                "Clicking a popup option commits the selected profile and collapses");
            Check(sounds.SequenceEqual(new[] { "mouse-click","mouse-click" }), "The separately hosted option adds exactly one activation sound");
            var shown = (TextBlock)((DockPanel)VisualTreeHelper.GetChild(VisualTreeHelper.GetChild(combo, 0), 1)).Children[1];
            Check(shown.Text == second && shown.TextTrimming == TextTrimming.CharacterEllipsis && shown.ActualWidth < 100,
                "Long profile text uses the available width without covering the arrow");
            var source = PresentationSource.FromVisual(combo);
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Up) { RoutedEvent = Keyboard.KeyDownEvent };
            combo.RaiseEvent(key); Pump(40);
            Check(combo.SelectedIndex == 0, "Keyboard changes the native selection");
            automation.Expand(); Pump(20); automation.Collapse(); Pump(20);
            Check(!popup.IsOpen && automation.ExpandCollapseState == ExpandCollapseState.Collapsed,
                "Assistive technology can expand and collapse the field");
            password.Password = "fixture";
            var peer = UIElementAutomationPeer.CreatePeerForElement(password);
            Check(password.Template.FindName("PART_ContentHost", password) != null && peer.IsPassword() &&
                password.PasswordChar == '●' && password.SecurePassword.Length == 7,
                "Styled password field retains native secure input and password automation");
            password.Clear();
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try { Run(args.Length == 0 ? Path.GetTempPath() : args[0]); return 0; }
            catch (Exception ex)
            {
                for (var cause = ex; cause != null; cause = cause.InnerException)
                    Console.Error.WriteLine(cause.GetType().Name + " " + cause.Message + " " + cause.StackTrace);
                return 1;
            }
        }

        private static void Run(string fixtureRoot)
        {
            CheckResources();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string directory = Path.Combine(Path.GetFullPath(fixtureRoot), "ZhihuPet-feedback-" + Guid.NewGuid().ToString("N"));
            var settings = new DesktopPreferences();
            var sounds = new List<string>();
            Action<string, int> record = (cue, level) => sounds.Add(cue);
            JournalFeedback.Install(settings, record); JournalFeedback.Install(settings, record);
            var sound = JournalFeedback.SoundButton(settings, directory);
            var editor = Paper.Input(); var readOnly = new TextBox { IsReadOnly = true };
            var password = Paper.Secret();
            var choice = Paper.Choice(); choice.Width = 110; choice.HorizontalAlignment = HorizontalAlignment.Left;
            choice.Items.Add("日常");
            choice.Items.Add(new ComboBoxItem { Content = "另一个需要在窄窗口中省略的模型名称" });
            choice.SelectedIndex = 0;
            int actions = 0;
            // A different button with the same label as a featured one still gets the default sound.
            var button = Paper.Button("一起看知乎", delegate { actions++; });
            var root = new StackPanel();
            foreach (var item in new UIElement[] { sound, editor, readOnly, password, button, choice }) root.Children.Add(item);
            var win = new Window { Content = root, Width = 280, Height = 240, Left = -2000, Top = -2000,
                WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                win.Show(); win.UpdateLayout();
                SoundRoutes(settings, sounds, directory, root, editor, button); actions = 0;
                sound.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settings.MuteInterfaceSounds && DesktopPreferences.Load(directory).MuteInterfaceSounds &&
                    AutomationProperties.GetName(sound) == "开启手记音效", "Mute control survives a restart: " + sound.ToolTip);
                sounds.Clear(); Tap(root,root); sound.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!settings.MuteInterfaceSounds && sounds.SequenceEqual(new[] { "mouse-click" }), "Muting is silent and enabling sound previews it just once");
                Pump(450);
                Picker(choice, password, sounds);
                if (!SystemParameters.HighContrast)
                {
                    var arrow = Query(root, Cursors.Arrow);
                    var pencil = Query(editor, Cursors.IBeam);
                    Check(arrow != null && arrow != Cursors.Arrow && pencil != null && pencil != Cursors.IBeam && arrow != pencil,
                        "Actual routed cursor query selects custom arrow and pencil: arrow is stock=" + (arrow == Cursors.Arrow) +
                        ", pencil is stock=" + (pencil == Cursors.IBeam) + ", identical=" + (arrow == pencil));
                    Check(Query(password, Cursors.IBeam) == pencil && Query(readOnly, Cursors.IBeam) == Cursors.IBeam,
                        "Editable passwords use pencil; copied chat text retains its text-selection cursor");
                    Check(Query(root, Cursors.SizeAll) == Cursors.SizeAll, "Drag handles keep their move cursor");
                }
                var layer = AdornerLayer.GetAdornerLayer(root);
                Pump(480);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(actions == 1, "Click action delivered once");
                if (JournalFeedback.AllowMotion)
                {
                    var burst = layer.GetAdorners(root).OfType<PencilSpark>().Single();
                    Check(!burst.IsHitTestVisible && !burst.Focusable, "Particles do not intercept input");
                    Check(VisualTreeHelper.GetChild(button, 0) is UIElement &&
                        ((UIElement)VisualTreeHelper.GetChild(button, 0)).RenderTransform is ScaleTransform, "Button pulses");
                    Pump(480);
                    Check(layer.GetAdorners(root) == null || !layer.GetAdorners(root).OfType<PencilSpark>().Any(),
                        "Completed effects remove their adorners");
                    Check(((UIElement)VisualTreeHelper.GetChild(button, 0)).RenderTransform == Transform.Identity,
                        "Button returns to its original transform");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); win.Hide();
                    Check(layer.GetAdorners(root) == null || !layer.GetAdorners(root).OfType<PencilSpark>().Any(),
                        "Hiding the window stops unfinished effects immediately");
                }
                VolumeSettings(Path.Combine(directory, "volume"));
                Console.WriteLine("Journal feedback passed: native cursors, animation, PCM cues, mute, volume slider and persistence, popup automation, and secure input.");
            }
            finally
            {
                win.Close();
                string preferenceFile = Path.Combine(directory, "desktop.json");
                if (File.Exists(preferenceFile)) File.Delete(preferenceFile);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
                app.Shutdown();
            }
        }
    }
}
