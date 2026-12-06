using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private bool musicPetVisible;

        internal void SetMusicPetVisible(bool visible)
        {
            musicPetVisible = visible;
            UpdateMusicScene();
        }

        private void UpdateMusicScene()
        {
            Music.SetSceneAvailable((DesktopPrefs.MusicWhenJournalOpen && IsVisible) ||
                (DesktopPrefs.MusicWhenPetVisible && musicPetVisible));
        }

        private void SaveMusicSettings()
        {
            try { DesktopPrefs.Save(service.DataDirectory); }
            catch (Exception ex) {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                if (settingsFeedback != null) {
                    settingsFeedback.Text = "当前音乐设置已生效，暂时无法保存。";
                    settingsFeedback.Foreground = Paper.Coral; settingsFeedback.Visibility = Visibility.Visible;
                }
                if (musicButton != null) musicButton.ToolTip = "当前音乐设置已生效，暂时无法保存。";
            }
        }

        private Button musicButton;
        private Button MusicButton()
        {
            var button = musicButton = Paper.Button("", delegate {
                if (Music.PreviewTrack != null) Music.StopPreview();
                else if (!Music.Tracks.Any(Music.Selected)) OpenSettingsPart("sound");
                else { Music.SetEnabled(!DesktopPrefs.MusicEnabled); SaveMusicSettings(); }
            });
            AutomationProperties.SetAutomationId(button, "JournalMusic");
            button.Width = button.Height = 28; button.MinHeight = 0; button.Padding = new Thickness(4);
            button.Background = Brushes.Transparent; button.BorderThickness = new Thickness(0);
            var note = new System.Windows.Shapes.Path { Width = 17, Height = 17, Stretch = Stretch.Uniform,
                Data = Geometry.Parse("M6,4 L17,2 17,13.1 C17,16.2 11.3,17.2 11.3,14.4 C11.3,12.9 13.5,11.6 15.5,11.8 L15.5,5.3 7.6,6.9 7.6,15.1 C7.6,18.2 2,19.2 2,16.4 C2,14.9 4.2,13.6 6,13.8 Z") };
            button.Content = note;
            var menu = new ContextMenu();
            var settings = new MenuItem { Header = "背景音乐设置" };
            settings.Click += delegate { OpenSettingsPart("sound"); };
            menu.Items.Add(settings); button.ContextMenu = menu;
            Action refresh = delegate {
                bool playing = Music.PreviewTrack != null || (Music.SceneAvailable && Music.CurrentTrack != null && DesktopPrefs.MusicEnabled);
                note.Fill = playing ? Paper.Blue : Paper.Soft; note.Opacity = playing ? 1 : .72;
                var action = Music.PreviewTrack != null ? "停止试听" : !Music.Tracks.Any(Music.Selected) ? "选择背景音乐" :
                    DesktopPrefs.MusicEnabled ? "暂停背景音乐" : "播放背景音乐";
                AutomationProperties.SetName(button, action);
                string track = Music.PreviewTrack ?? (playing ? Music.CurrentTrack : null);
                button.ToolTip = action + (track == null ? "" : " · " + track) + "\n右键打开音乐设置";
            };
            Music.Changed += refresh; refresh();
            return button;
        }

        private static Slider AudioSlider(string label, int value)
        {
            var slider = new Slider { Minimum = 0, Maximum = 100, Value = value, Height = 28,
                SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
            if (!SystemParameters.HighContrast) slider.Template = (ControlTemplate)Stationery.Resources["VolumeTrack"];
            AutomationProperties.SetName(slider, label);
            return slider;
        }

        private void BuildMusicSettings(Panel form)
        {
            var body = new StackPanel();
            var top = new DockPanel();
            var toggle = Paper.Button("", delegate {
                Music.SetEnabled(!DesktopPrefs.MusicEnabled); SaveMusicSettings();
            });
            toggle.MinHeight = 25; toggle.Padding = new Thickness(8, 2, 8, 2);
            DockPanel.SetDock(toggle, Dock.Right); top.Children.Add(toggle);
            top.Children.Add(Paper.Text("背景音乐", 18, Paper.Ink, true)); body.Children.Add(top);
            var status = Paper.Text("", 12, Paper.Soft);
            status.Margin = new Thickness(0, 4, 0, 8); body.Children.Add(status);
            var gain = AudioSlider("音乐总音量", DesktopPrefs.MusicVolume);
            var level = Paper.Text("", 13, Paper.Blue, true);
            body.Children.Add(level); body.Children.Add(gain);

            body.Children.Add(Paper.Text("自动播放场景", 13, Paper.Ink, true));
            var scenes = new WrapPanel { Margin = new Thickness(0, 3, 0, 4) };
            var journal = MusicSceneChoice("手记打开时", "手记被其他窗口盖住或最小化时也会继续播放。", DesktopPrefs.MusicWhenJournalOpen);
            var desktop = MusicSceneChoice("知乎娘在桌面上时", "知乎娘收起到托盘时，这个条件会暂停。", DesktopPrefs.MusicWhenPetVisible);
            RoutedEventHandler changeScene = delegate {
                DesktopPrefs.MusicWhenJournalOpen = journal.IsChecked == true;
                DesktopPrefs.MusicWhenPetVisible = desktop.IsChecked == true;
                UpdateMusicScene(); SaveMusicSettings();
            };
            journal.Click += changeScene; desktop.Click += changeScene;
            scenes.Children.Add(journal); scenes.Children.Add(desktop); body.Children.Add(scenes);
            body.Children.Add(Paper.Text("满足任一勾选项即可轮播。手记在后台或最小化也算打开。", 12, Paper.Soft));

            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            Action saveVolume = delegate {
                if (!settle.IsEnabled) return;
                settle.Stop(); SaveMusicSettings();
            };
            settle.Tick += delegate { saveVolume(); };
            Action adjust = delegate {
                Music.UpdateVolume();
                settle.Stop(); settle.Start();
            };
            Action updateLevel = delegate { level.Text = "音乐总音量  " + DesktopPrefs.MusicVolume + "%"; };
            updateLevel();
            gain.ValueChanged += delegate { DesktopPrefs.MusicVolume = (int)Math.Round(gain.Value); updateLevel(); adjust(); };

            var pick = new DockPanel { Margin = new Thickness(0, 6, 0, 2) };
            var selectAll = Paper.Button("全选", delegate { Music.SelectTracks(Music.Tracks, true); SaveMusicSettings(); });
            var selectNone = Paper.Button("全不选", delegate { Music.SelectTracks(Music.Tracks, false); SaveMusicSettings(); });
            var actions = Paper.Buttons(selectAll, selectNone);
            foreach (Button button in actions.Children) {
                button.MinHeight = 24; button.Padding = new Thickness(7, 2, 7, 2);
                button.Margin = new Thickness(4, 0, 0, 0); button.IsEnabled = Music.Tracks.Length > 0;
            }
            DockPanel.SetDock(actions, Dock.Right); pick.Children.Add(actions);
            var count = Paper.Text("", 13, Paper.Ink, true);
            count.VerticalAlignment = VerticalAlignment.Center;
            pick.Children.Add(count); body.Children.Add(pick);

            var updates = new List<Action>();
            foreach (string track in Music.Tracks) {
                var row = new StackPanel();
                var strip = new DockPanel();
                var preview = Paper.Button("", delegate { Music.TogglePreview(track); });
                preview.MinHeight = 24; preview.Padding = new Thickness(7, 2, 7, 2);
                DockPanel.SetDock(preview, Dock.Right); strip.Children.Add(preview);
                var check = new CheckBox { Content = track, VerticalContentAlignment = VerticalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = Paper.Ink, FontSize = 14 };
                Paper.FontRole(check, "Body");
                AutomationProperties.SetName(check, "轮播 " + track);
                check.Click += delegate { Music.SelectTracks(new[] { track }, check.IsChecked == true); SaveMusicSettings(); };
                strip.Children.Add(check); row.Children.Add(strip);
                var volume = new DockPanel();
                var value = Paper.Text(Music.TrackVolume(track) + "%", 11, Paper.Soft);
                value.MinWidth = 35; value.TextAlignment = TextAlignment.Right; value.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(value, Dock.Right); volume.Children.Add(value);
                var slider = AudioSlider(track + " 音量", Music.TrackVolume(track));
                slider.Margin = new Thickness(16, 0, 2, 0);
                slider.ValueChanged += delegate {
                    int percent = (int)Math.Round(slider.Value);
                    DesktopPrefs.TrackVolumes[track] = percent; value.Text = percent + "%"; adjust();
                };
                volume.Children.Add(slider); row.Children.Add(volume);
                var rule = new Border { Child = row, BorderBrush = Paper.Line, BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 6, 0, 1) };
                body.Children.Add(rule);
                updates.Add(delegate {
                    check.IsChecked = Music.Selected(track);
                    bool isPreview = Music.PreviewTrack == track;
                    preview.Content = isPreview ? "停止" : "试听";
                    preview.ToolTip = isPreview ? "结束试听" : "试听 20 秒，随后回到之前的播放位置";
                    AutomationProperties.SetName(preview, (isPreview ? "停止试听 " : "试听 ") + track);
                });
            }
            Action refresh = delegate {
                int selected = Music.Tracks.Count(Music.Selected);
                count.Text = "播放列表  " + selected + " / " + Music.Tracks.Length;
                toggle.IsEnabled = selected > 0;
                toggle.Content = DesktopPrefs.MusicEnabled ? "暂停" : "播放";
                AutomationProperties.SetName(toggle, DesktopPrefs.MusicEnabled ? "暂停轮播" : "开始轮播");
                status.Text = Music.PlaybackError ?? (Music.Tracks.Length == 0 ? "未找到随桌宠提供的音乐文件。" :
                    Music.PreviewTrack != null ? "正在试听 · " + Music.PreviewTrack : selected == 0 ? "选一首歌加入轮播。" :
                    !DesktopPrefs.MusicEnabled ? "轮播已暂停" :
                    !Music.SceneAvailable ? "等待所选播放场景" :
                    Music.CurrentTrack != null ? "正在播放 · " + Music.CurrentTrack : "等待播放");
                foreach (var update in updates) update();
            };
            refresh();
            body.Loaded += delegate { Music.Changed += refresh; refresh(); };
            body.Unloaded += delegate { Music.Changed -= refresh; saveVolume(); Music.StopPreview(); };
            body.IsVisibleChanged += delegate { if (!body.IsVisible) { saveVolume(); Music.StopPreview(); } };
            var card = Paper.Card(body, new Thickness(14, 12, 14, 10), Paper.White, Paper.Line, 6);
            card.Margin = new Thickness(0, 3, 0, 6); form.Children.Add(card);
        }

        private static CheckBox MusicSceneChoice(string label, string hint, bool selected)
        {
            var choice = new CheckBox { Content = label, IsChecked = selected, ToolTip = hint, Foreground = Paper.Ink,
                FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(2, 2, 8, 2),
                Margin = new Thickness(0, 0, 8, 0) };
            Paper.FontRole(choice, "Body");
            AutomationProperties.SetName(choice, label);
            return choice;
        }
    }
}
