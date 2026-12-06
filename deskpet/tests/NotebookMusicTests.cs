using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class NotebookMusicTests
    {
        private static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
        private static void Wait(Func<bool> done, string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.Elapsed < TimeSpan.FromSeconds(30)) {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {})); Thread.Sleep(12);
            }
            Check(done(), reason);
        }
        private static IEnumerable<T> Find<T>(DependencyObject owner) where T : DependencyObject
        {
            if (owner is T) yield return (T)owner;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(owner); i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(owner, i))) yield return child;
        }
        private static Button NamedButton(DeskPanel panel, string label)
        {
            return Find<Button>(panel).Single(b => b.IsVisible &&
                (AutomationProperties.GetName(b) == label || Equals(b.Content, label)));
        }
        private static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        private static MediaPlayer Player(NotebookMusic music, string field)
        {
            return (MediaPlayer)typeof(NotebookMusic).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(music);
        }
        private static bool Advancing(MediaPlayer player)
        { return player != null && player.NaturalDuration.HasTimeSpan && player.Position.TotalMilliseconds > 90; }

        private static void CheckFirstMeetingPlaylist(string dir)
        {
            var service = new CompanionService("初识音乐测试", dir);
            Check(service.NeedsFirstMeeting && !service.TakeFirstMeetingMusic(), "A new journal has no music cue before the meeting.");
            Check(service.CompleteFirstMeeting(), "The first meeting completes.");
            // Restart before the pet becomes visible, then enter via the normal journal player.
            var restarted = new CompanionService("初识音乐测试", dir);
            var panel = new DeskPanel(restarted);
            try {
                var music = panel.Music;
                panel.DesktopPrefs.MusicVolume = 0;
                Check(panel.DesktopPrefs.MusicEnabled && panel.DesktopPrefs.MusicWhenPetVisible && music.CurrentTrack == null,
                    "A fresh journal is ready to play music when the pet appears.");
                panel.SetMusicPetVisible(true);
                Check(music.CurrentTrack == NotebookMusic.FirstMeetingTrack, "The welcome opens the cafe recording.");
                var selected = music.Tracks.Where(music.Selected).ToList();
                var heard = new HashSet<string>();
                for (int i = 0; i < selected.Count; i++) {
                    string current = music.CurrentTrack;
                    Check(selected.Contains(current) && heard.Add(current), "Each enabled track is heard once in a shuffled round.");
                    var player = Player(music, "background");
                    Wait(() => Advancing(player), "The selected recording plays.");
                    player.Position = player.NaturalDuration.TimeSpan - TimeSpan.FromMilliseconds(160);
                    Wait(() => music.CurrentTrack != current, "Even at the round boundary, the next song is different.");
                }
                Check(!restarted.CompleteFirstMeeting() && !restarted.TakeFirstMeetingMusic(), "Replay never schedules another welcome song.");
            } finally { panel.ShutdownPanel(); }
        }

        private static void CheckPackagedMusic(string[] tracks, [CallerFilePath] string suite = null)
        {
            var source = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(suite), "..", "art", "bgm"));
            var expected = Directory.GetFiles(source, "*.mp3")
                .Select(Path.GetFileNameWithoutExtension).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            Check(tracks.SequenceEqual(expected), "The packaged playlist must include exactly the source tracks.");
            using (var sha = SHA256.Create()) {
                foreach (string track in expected) {
                    using (var input = File.OpenRead(Path.Combine(source, track + ".mp3")))
                    using (var output = File.OpenRead(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bgm", track + ".mp3")))
                        Check(sha.ComputeHash(input).SequenceEqual(sha.ComputeHash(output)), "Wrong audio for " + track);
                }
            }
            Check(expected.Length >= 2, "The playback and switching fixture needs at least two source MP3s.");
        }

        [STAThread] internal static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string dir = Path.Combine(Path.GetTempPath(), "deskpet-music-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            try {
                Directory.CreateDirectory(dir);
                CheckFirstMeetingPlaylist(Path.Combine(dir,"first-meeting"));
                var desktop = Path.Combine(dir, "desktop.json");
                foreach (int oldLevel in new[] { 0, 1, 25, 79, 100 }) {
                    File.WriteAllText(desktop, "{\"MusicVolume\":" + oldLevel + ",\"TrackVolumes\":{\"track\":74}}");
                    var restored = DesktopPreferences.Load(dir);
                    Check(restored.MusicVolume == (oldLevel + 2) / 5 && restored.TrackVolumes["track"] == 74,
                        "Migrate just the old master gain to the nearest point on the wider slider.");
                    restored.Save(dir);
                    Check(DesktopPreferences.Load(dir).MusicVolume == restored.MusicVolume, "A saved level is upgraded exactly once.");
                }
                File.WriteAllText(Path.Combine(dir, "desktop.json"), "{\"MuteInterfaceSounds\":true,\"InterfaceVolume\":83,\"MusicEnabled\":false}");
                panel = new DeskPanel(new CompanionService("音乐测试", dir)) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                panel.Show(); panel.OpenSettingsPart("sound"); panel.UpdateLayout();
                var music = panel.Music;
                var prefs = panel.DesktopPrefs;
                CheckPackagedMusic(music.Tracks);
                Check(music.Tracks.All(music.Selected) && !prefs.MusicEnabled &&
                    prefs.MusicVolume == 25 && music.Tracks.All(t => music.TrackVolume(t) == 100),
                    "Legacy saves start with every packaged track selected, playback paused and independent volume defaults.");
                Check(Player(music, "background") == null && Player(music, "preview") == null, "An upgrade starts quietly.");
                // Keep the fixture quiet, while verifying the real mixer values once playback has opened.
                var gain = Find<Slider>(panel).Single(s => AutomationProperties.GetName(s) == "音乐总音量");
                gain.Value = 0;
                var header = Find<Button>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "JournalMusic");
                Click(header);
                var bg = Player(music, "background");
                Wait(() => Advancing(bg), "The music icon played a real packaged MP3.");
                string first = music.CurrentTrack, second = music.Tracks.First(t => t != first);
                Check(music.Tracks.Contains(first) && prefs.MuteInterfaceSounds, "Music can play with muted interface sounds.");
                Click(NamedButton(panel, "试听 " + second));
                var preview = Player(music, "preview");
                Wait(() => Advancing(preview), "An independent real MP3 preview started.");
                var individual = Find<Slider>(panel).Single(s => AutomationProperties.GetName(s) == second + " 音量");
                individual.Value = 35; gain.Value = 20;
                Check(Math.Abs(preview.Volume - .07) < .0001 && Math.Abs(bg.Volume - .20) < .0001 && prefs.InterfaceVolume == 83,
                    "Music and track gains multiply live, independently of interface gain.");
                gain.Value = 0;
                var pos = bg.Position;
                preview.Position = preview.NaturalDuration.TimeSpan - TimeSpan.FromMilliseconds(180);
                Wait(() => music.PreviewTrack == null && bg.Position > pos + TimeSpan.FromMilliseconds(60),
                    "Preview end resumes the original track and position.");
                bg.Position = bg.NaturalDuration.TimeSpan - TimeSpan.FromMilliseconds(180);
                Wait(() => music.CurrentTrack != first && Advancing(Player(music, "background")), "The playlist advances on natural end.");
                Click(NamedButton(panel, "全不选"));
                Check(!music.Tracks.Any(music.Selected) && Player(music, "background") == null, "Empty selection immediately stops the playlist.");
                Click(NamedButton(panel, "试听 " + first));
                Wait(() => Advancing(Player(music, "preview")), "An unselected track can be previewed.");
                panel.Navigate("agenda"); panel.UpdateLayout();
                Wait(() => music.PreviewTrack == null, "Leaving the settings ends the preview.");
                header.ContextMenu.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                panel.UpdateLayout();
                Click(NamedButton(panel, "全选"));
                var check = Find<CheckBox>(panel).Single(c => AutomationProperties.GetName(c) == "轮播 " + first);
                check.IsChecked = false; check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Check(music.Tracks.Count(music.Selected) == music.Tracks.Length - 1 && !music.Selected(first),
                    "Individual and bulk selection agree.");
                var saved = DesktopPreferences.Load(dir);
                Check(saved.MusicEnabled && saved.ExcludedMusic.SequenceEqual(new[] { first }) &&
                    saved.TrackVolumes[second] == 35 && saved.MusicVolume == 0 && saved.MuteInterfaceSounds,
                    "Playlist, master gain, individual gain and transport survive restart.");
                Click(Find<Button>(panel).Single(b => AutomationProperties.GetAutomationId(b) == "JournalMusic"));
                Check(!DesktopPreferences.Load(dir).MusicEnabled, "A manual pause survives reopening the journal.");
                panel.ShutdownPanel(); panel = null;
                Check(Player(music, "background") == null && Player(music, "preview") == null, "Exiting releases both audio players.");

                var broken = Path.Combine(dir, "unplayable");
                Directory.CreateDirectory(broken);
                File.WriteAllText(Path.Combine(broken, "bad.mp3"), "not audio");
                File.WriteAllText(Path.Combine(broken, "wrong.mp3"), "not audio");
                using (var damaged = new NotebookMusic(saved, broken)) {
                    damaged.SetSceneAvailable(true);
                    Wait(() => damaged.PlaybackError != null, "All broken files stop with a visible error.");
                    Check(damaged.CurrentTrack == null, "No failed track is retried on a tight loop.");
                }
                Console.WriteLine("Notebook music passed: {0} MP3s verified against source, header and settings, independent live gain, preview/resume, playlist, persistence and failed tracks.", music.Tracks.Length);
                return 0;
            } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally {
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
