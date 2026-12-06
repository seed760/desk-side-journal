using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    internal sealed class FirstMeetingFilmWindow : Window
    {
        internal const string FileName = "intro.mp4";
        internal bool PlaybackFailed { get; private set; }

        internal FirstMeetingFilmWindow(Window owner, string path)
        {
            Owner = owner;
            Title = "桌边手记 · 宣传片";
            var area = SystemParameters.WorkArea;
            Width = Math.Min(1100, area.Width); Height = Math.Min(690, area.Height);
            MinWidth = Math.Min(350, area.Width); MinHeight = Math.Min(250, area.Height);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.Black;

            var player = new MediaElement { LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform };
            var message = Paper.Text("正在打开宣传片…", 13, Paper.Soft);
            bool paused = false;
            var toggle = Paper.Button("暂停", null); toggle.IsEnabled = false;
            toggle.Click += delegate {
                if (paused) player.Play(); else player.Pause();
                paused = !paused;
                toggle.Content = paused ? "继续播放" : "暂停";
            };
            var enter = Paper.Button("跳过并继续", delegate { DialogResult = true; });
            var bar = new DockPanel { Background = Paper.Cream, LastChildFill = true };
            var buttons = Paper.Buttons(toggle, enter);
            buttons.Margin = new Thickness(6);
            DockPanel.SetDock(buttons, Dock.Right); bar.Children.Add(buttons);
            message.Margin = new Thickness(12, 4, 4, 4); bar.Children.Add(message);
            var shell = new DockPanel();
            DockPanel.SetDock(bar, Dock.Bottom); shell.Children.Add(bar); shell.Children.Add(player);
            Content = shell;

            player.MediaOpened += delegate { message.Text = ""; toggle.IsEnabled = true; };
            player.MediaEnded += delegate { if (IsVisible) DialogResult = true; };
            player.MediaFailed += delegate {
                PlaybackFailed = true;
                message.Text = "无法播放宣传片。可以跳过，或关闭窗口重试。";
                toggle.IsEnabled = false;
            };
            Loaded += delegate { player.Source = new Uri(path, UriKind.Absolute); player.Play(); };
            Closed += delegate { player.Close(); };
        }
    }
}
