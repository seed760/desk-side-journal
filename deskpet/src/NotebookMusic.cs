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
        internal readonly string[] Tracks;
        private int current = -1;
        private MediaPlayer background, preview;
        private readonly DispatcherTimer previewLimit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        private bool disposed;
        internal string PreviewTrack { get; private set; }
        internal string PlaybackError { get; private set; }
        internal bool SceneAvailable { get; private set; }
        internal string CurrentTrack { get { return background == null ? null : Tracks[current]; } }
        internal event Action Changed;

        internal NotebookMusic(DesktopPreferences prefs, string directory)
        {
            this.prefs = prefs;
            this.directory = directory;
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

        private void Reconcile()
        {
            if (disposed) return;
            if (background != null && !Selected(CurrentTrack)) Close(ref background);
            if (preview != null || !prefs.MusicEnabled || !SceneAvailable) {
                if (background != null) background.Pause();
            } else if (background != null) background.Play();
            else {
                // One pass only: a directory full of broken files must not spin forever.
                for (int i = 0; i < Tracks.Length; i++) {
                    current = (current + 1) % Tracks.Length;
                    string track = Tracks[current];
                    if (!Selected(track) || failed.Contains(track)) continue;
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
