using System;
using System.IO;
using System.Linq;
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
            foreach (string sound in new[] { "pencil-tap.wav", "turn-page.wav" })
            {
                using (var wav = new BinaryReader(Art.Open("notebook." + sound)))
                {
                    Check(Encoding.ASCII.GetString(wav.ReadBytes(4)) == "RIFF", "RIFF sound " + sound);
                    wav.BaseStream.Position = 8;
                    Check(Encoding.ASCII.GetString(wav.ReadBytes(4)) == "WAVE", "PCM soundtrack");
                    wav.BaseStream.Position = 20;
                    Check(wav.ReadInt16() == 1 && wav.ReadInt16() == 1 && wav.ReadInt32() == 22050, "Mono PCM format");
                    wav.BaseStream.Position = 40;
                    int samples = wav.ReadInt32() / 2;
                    Check(samples > 1000 && samples < 8000, "Short UI cue");
                    var values = Enumerable.Range(0, samples).Select(_ => Math.Abs((int)wav.ReadInt16())).ToList();
                    Check(values.Max() > 800 && values.Max() < 14000, "Audible, unclipped waveform");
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

        private static void Picker(ComboBox combo, PasswordBox password)
        {
            if (SystemParameters.HighContrast) return;
            var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
            var arrow = (ToggleButton)combo.Template.FindName("DropButton", combo);
            var automation = (IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(combo)
                .GetPattern(PatternInterface.ExpandCollapse);
            var toggle = (IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(arrow).GetPattern(PatternInterface.Toggle);
            toggle.Toggle(); Pump(50);
            Check(combo.IsDropDownOpen && popup.IsOpen && automation.ExpandCollapseState == ExpandCollapseState.Expanded &&
                PresentationSource.FromVisual(popup.Child) != null, "Dropdown button opens the native popup");
            string second = (string)((ComboBoxItem)combo.Items[1]).Content;
            var row = (ComboBoxItem)combo.ItemContainerGenerator.ContainerFromIndex(1);
            var select = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseUpEvent };
            row.RaiseEvent(select); Pump(40);
            Check(combo.SelectedIndex == 1 && combo.Text == second && !combo.IsDropDownOpen,
                "Clicking a popup option commits the selected profile and collapses");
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
            JournalFeedback.Install(settings); JournalFeedback.Install(settings);
            var sound = JournalFeedback.SoundButton(settings, directory);
            var editor = Paper.Input(); var readOnly = new TextBox { IsReadOnly = true };
            var password = Paper.Secret();
            var choice = Paper.Choice(); choice.Width = 110; choice.HorizontalAlignment = HorizontalAlignment.Left;
            choice.Items.Add("日常");
            choice.Items.Add(new ComboBoxItem { Content = "另一个需要在窄窗口中省略的模型名称" });
            choice.SelectedIndex = 0;
            int actions = 0;
            var button = Paper.Button("写一笔", delegate { actions++; });
            var root = new StackPanel();
            foreach (var item in new UIElement[] { sound, editor, readOnly, password, button, choice }) root.Children.Add(item);
            var win = new Window { Content = root, Width = 280, Height = 240, Left = -2000, Top = -2000,
                WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                win.Show(); win.UpdateLayout();
                sound.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settings.MuteInterfaceSounds && DesktopPreferences.Load(directory).MuteInterfaceSounds &&
                    AutomationProperties.GetName(sound) == "开启手记音效", "Mute control survives a restart: " + sound.ToolTip);
                Pump(450);
                Picker(choice, password);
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
                Console.WriteLine("Journal feedback passed: native cursors, pencil hotspot, click animation, PCM cues, mute, popup mouse/keyboard/automation, and secure password input.");
            }
            finally
            {
                win.Close();
                string preferenceFile = Path.Combine(directory, "desktop.json");
                if (File.Exists(preferenceFile)) File.Delete(preferenceFile);
                if (Directory.Exists(directory)) Directory.Delete(directory);
                app.Shutdown();
            }
        }
    }
}
