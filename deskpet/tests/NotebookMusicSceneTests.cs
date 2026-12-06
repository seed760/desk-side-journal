using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class NotebookMusicSceneTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Children<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static void Change(DeskPanel panel, string name, bool enabled)
        {
            var box = Children<CheckBox>(panel).Single(c => AutomationProperties.GetName(c) == name);
            Check(box.IsChecked != enabled, "Each scene change must use the current setting.");
            box.IsChecked = enabled;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }

        private static MediaPlayer Background(NotebookMusic music)
        {
            return (MediaPlayer)typeof(NotebookMusic).GetField("background", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(music);
        }

        private static void Wait(Func<bool> ready, string message)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed < TimeSpan.FromSeconds(15)) {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
                Thread.Sleep(15);
            }
            Check(ready(), message);
        }

        private static void Pump(int milliseconds)
        {
            var watch = Stopwatch.StartNew();
            Wait(() => watch.ElapsedMilliseconds >= milliseconds, "Dispatcher stopped.");
        }

        private static void Moving(MediaPlayer player)
        {
            var start = player.Position;
            Wait(() => player.NaturalDuration.HasTimeSpan && player.Position > start + TimeSpan.FromMilliseconds(100),
                "The selected scene should advance the actual MP3.");
        }

        private static void Still(MediaPlayer player)
        {
            Pump(90);
            var start = player.Position;
            Pump(180);
            Check(Math.Abs((player.Position - start).TotalMilliseconds) < 40, "An inactive scene must pause the media clock.");
        }

        [STAThread] internal static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string dir = Path.Combine(Path.GetTempPath(), "deskpet-scene-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            PetWindow pet = null;
            try {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "desktop.json"), "{\"MusicEnabled\":true,\"MusicVolume\":0}");
                panel = new DeskPanel(new CompanionService("测试人设", dir)) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                pet = new PetWindow(panel, dir, delegate { return true; }, hwnd => true) { Opacity = 0, ShowActivated = false, Topmost = false };
                var music = panel.Music;
                Check(panel.DesktopPrefs.MusicWhenJournalOpen && panel.DesktopPrefs.MusicWhenPetVisible &&
                    panel.DesktopPrefs.MusicEnabled && !music.SceneAvailable && Background(music) == null,
                    "Previous saves keep their play switch and wait until the pet or journal is actually shown.");
                panel.Show(); panel.OpenSettingsPart("sound"); panel.UpdateLayout();
                var player = Background(music);
                Moving(player);
                Change(panel, "知乎娘在桌面上时", false);
                panel.WindowState = WindowState.Minimized;
                Check(music.SceneAvailable, "A minimized open journal is a background journal.");
                Moving(player);
                Wait(() => player.Position >= TimeSpan.FromSeconds(2), "The track must advance far enough to distinguish resume from restart.");
                panel.WindowState = WindowState.Normal;
                panel.Close();
                Check(!panel.IsVisible && !music.SceneAvailable && panel.DesktopPrefs.MusicEnabled,
                    "Closing the journal suspends this scene without clearing the user's play switch.");
                Still(player);
                var atClose = player.Position;
                pet.Show(); pet.UpdateLayout();
                Check(!music.SceneAvailable, "Journal-only playback stays paused when only the pet is visible.");
                var sinceReopen = Stopwatch.StartNew();
                panel.Show(); panel.UpdateLayout();
                Check(Background(music) == player, "Reopening the journal keeps the current song.");
                // WPF can briefly report zero immediately after Play. A genuine restart can
                // never get ahead of time elapsed since reopening at normal playback speed.
                Wait(() => player.Position >= atClose - TimeSpan.FromMilliseconds(40) &&
                    player.Position > sinceReopen.Elapsed + TimeSpan.FromMilliseconds(500),
                    "Reopening the journal resumes the paused position after the media clock is ready.");
                Change(panel, "知乎娘在桌面上时", true);
                Change(panel, "手记打开时", false);
                panel.Hide();
                Check(music.SceneAvailable, "Desktop pet playback continues with the journal hidden.");
                Moving(player);
                pet.WindowState = WindowState.Minimized;
                Check(!music.SceneAvailable, "A minimized pet is no longer on the desktop.");
                Still(player);
                pet.WindowState = WindowState.Normal;
                panel.Show(); panel.UpdateLayout();
                Change(panel, "知乎娘在桌面上时", false);
                var saved = DesktopPreferences.Load(dir);
                Check(!saved.MusicWhenPetVisible && !saved.MusicWhenJournalOpen && !music.SceneAvailable,
                    "Two disabled conditions persist even while both windows are visible.");
                music.TogglePreview(music.Tracks[0]);
                Check(music.PreviewTrack != null, "An explicit preview is available with automatic playback disabled.");
                music.StopPreview();
                Still(player);
                Change(panel, "知乎娘在桌面上时", true);
                var menu = pet.OpenMenu();
                menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "暂时收起到托盘")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                Check(!pet.IsVisible && !panel.IsVisible && !music.SceneAvailable, "Stowing the pet suspends the playlist.");
                Still(player);
                pet.Recall();
                Check(music.SceneAvailable && Background(music) == player, "Tray recall resumes the same player.");
                Moving(player);
                music.SetEnabled(false);
                pet.Hide(); pet.Recall(); panel.Show();
                Still(player);
                Check(!panel.DesktopPrefs.MusicEnabled, "Returning to a scene always respects a manual pause.");
                Console.WriteLine("Music scenes passed: open/background journal, visible pet, tray and recall, independent choices, transport and preview.");
                return 0;
            } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally {
                if (pet != null) { pet.Hide(); pet.Cleanup(); }
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
