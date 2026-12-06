using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class NotebookMusic : IDisposable
    {
        private readonly DesktopPreferences prefs;
        private readonly string directory;
        private readonly HashSet<string> failed = new HashSet<string>();
        private readonly HashSet<string> played = new HashSet<string>();
        private readonly Random random = new Random();
        private Func<bool> takeFirstMeetingMusic;
        internal const string FirstMeetingTrack = "在咖啡馆的早晨";
        internal readonly string[] Tracks;
        private string current;
        private MediaPlayer background, preview;
        private readonly DispatcherTimer previewLimit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        private bool disposed, filmPlaying;
        internal string PreviewTrack { get; private set; }
        internal string PlaybackError { get; private set; }
        internal bool SceneAvailable { get; private set; }
        internal string CurrentTrack { get { return background == null ? null : current; } }
        internal event Action Changed;

        internal NotebookMusic(DesktopPreferences prefs, string directory, Func<bool> takeFirstMeetingMusic = null)
        {
            this.prefs = prefs;
            this.directory = directory;
            this.takeFirstMeetingMusic = takeFirstMeetingMusic;
            previewLimit.Tick += delegate { StopPreview(); };
            try {
                Tracks = Directory.GetFiles(directory, "*.mp3").Select(Path.GetFileNameWithoutExtension)
                    .OrderBy(s => s, StringComparer.Ordinal).ToArray();
            } catch (IOException) { Tracks = new string[0]; }
            catch (UnauthorizedAccessException) { Tracks = new string[0]; }
            Reconcile();
        }

        internal bool Selected(string track) { return !prefs.ExcludedMusic.Contains(track); }
        internal void SetSceneAvailable(bool available)
        {
            if (SceneAvailable == available) return;
            SceneAvailable = available;
            Reconcile();
        }
        internal void SetFilmPlaying(bool playing)
        {
            filmPlaying = playing;
            if (playing) ClosePreview();
            Reconcile();
        }
        internal int TrackVolume(string track)
        {
            int value;
            return prefs.TrackVolumes.TryGetValue(track, out value) ? Math.Max(0, Math.Min(100, value)) : 100;
        }

        internal void SetEnabled(bool enabled)
        {
            prefs.MusicEnabled = enabled;
            ClosePreview();
            failed.Clear(); PlaybackError = null;
            Reconcile();
        }

        internal void SelectTracks(IEnumerable<string> tracks, bool selected)
        {
            foreach (var track in tracks) {
                if (selected) prefs.ExcludedMusic.Remove(track);
                else if (Selected(track)) prefs.ExcludedMusic.Add(track);
            }
            if (!Tracks.Any(Selected)) ClosePreview();
            failed.Clear(); PlaybackError = null;
            Reconcile();
        }

        internal void UpdateVolume()
        {
            // The shipped tracks already have 5x the old amplitude. WPF's linear
            // gain of 0.20 reproduces the original full level without clipping.
            if (background != null) background.Volume = prefs.MusicVolume * TrackVolume(CurrentTrack) / 10000.0;
            if (preview != null) preview.Volume = prefs.MusicVolume * TrackVolume(PreviewTrack) / 10000.0;
        }

        internal void TogglePreview(string track)
        {
            if (disposed || !Tracks.Contains(track)) return;
            bool stopping = track == PreviewTrack;
            ClosePreview();
            if (!stopping) {
                if (background != null) background.Pause();
                PreviewTrack = track;
                PlaybackError = null;
                var player = preview = new MediaPlayer();
                player.MediaOpened += delegate { if (player == preview) previewLimit.Start(); };
                player.MediaEnded += delegate { if (player == preview) StopPreview(); };
                player.MediaFailed += delegate { if (player == preview) PreviewFailed(track); };
                UpdateVolume();
                if (!Open(player, track)) { PreviewFailed(track); return; }
                Notify(); return;
            }
            Reconcile();
        }

        internal void StopPreview()
        {
            if (preview == null) return;
            ClosePreview(); Reconcile();
        }
        private void PreviewFailed(string track)
        {
            PlaybackError = "无法试听《" + track + "》。";
            StopPreview();
        }

        private string NextTrack()
        {
            var selected = Tracks.Where(t => Selected(t) && !failed.Contains(t)).ToList();
            if (selected.Count == 0) return null;
            if (takeFirstMeetingMusic != null) {
                var claim = takeFirstMeetingMusic;
                takeFirstMeetingMusic = null;
                // A temporarily locked journal should not stop the independent music player.
                try { if (claim() && selected.Contains(FirstMeetingTrack)) return FirstMeetingTrack; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            var remaining = selected.Where(t => !played.Contains(t)).ToList();
            if (remaining.Count == 0) {
                played.Clear();
                remaining = selected;
                if (remaining.Count > 1) remaining.Remove(current);
            }
            return remaining[random.Next(remaining.Count)];
        }

        private void Reconcile()
        {
            if (disposed) return;
            if (background != null && !Selected(CurrentTrack)) Close(ref background);
            if (preview != null || !prefs.MusicEnabled || !SceneAvailable || filmPlaying) {
                if (background != null) background.Pause();
            } else if (background != null) background.Play();
            else {
                // One pass only: a directory full of broken files must not spin forever.
                for (int i = 0; i < Tracks.Length; i++) {
                    string track = NextTrack();
                    if (track == null) break;
                    current = track;
                    played.Add(track);
                    var player = background = new MediaPlayer();
                    player.MediaEnded += delegate {
                        if (player != background) return;
                        Close(ref background); Reconcile();
                    };
                    player.MediaFailed += delegate {
                        if (player != background) return;
                        failed.Add(track); Close(ref background); Reconcile();
                    };
                    UpdateVolume();
                    if (Open(player, track)) break;
                    failed.Add(track); Close(ref background);
                }
                if (background == null && failed.Count > 0) PlaybackError = "所选音乐未能播放，请重新选择曲目或重试。";
            }
            Notify();
        }

        private bool Open(MediaPlayer player, string track)
        {
            try {
                player.Open(new Uri(Path.Combine(directory, track + ".mp3"), UriKind.Absolute));
                player.Play(); return true;
            } catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.Runtime.InteropServices.COMException) { return false; }
        }
        private void Notify() { var change = Changed; if (change != null) change(); }
        private static void Close(ref MediaPlayer slot)
        {
            var player = slot; slot = null;
            if (player != null) player.Close();
        }
        private void ClosePreview() { previewLimit.Stop(); PreviewTrack = null; Close(ref preview); }
        public void Dispose()
        {
            disposed = true; Changed = null;
            ClosePreview(); Close(ref background);
        }
    }
}
