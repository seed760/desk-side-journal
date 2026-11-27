using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private bool SaveAppearance(Action change, Action undo)
        {
            change();
            try { DesktopPrefs.Save(service.DataDirectory); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                undo();
                settingsMessage = "外观设置保存失败，请检查数据目录是否可写。";
                settingsError = true; RefreshStage(); return false;
            }
            Stationery.Apply(DesktopPrefs);
            foreach (var button in menu.Values) ((UIElement)button.Content).InvalidateVisual();
            if (settingsError) { settingsMessage = ""; settingsFeedback.Visibility = Visibility.Collapsed; settingsError = false; }
            return true;
        }

        private void BuildAppearance(StackPanel form)
        {
            var heading = Paper.Text("手记装帧", 22, Paper.Ink, true);
            heading.Margin = new Thickness(0, 3, 0, 9); form.Children.Add(heading);
            var options = new WrapPanel();
            var status = Paper.Text("", 12, Paper.Soft);
            Action update = delegate { status.Text = "正在使用" + (DesktopPrefs.JournalButtons == "ticket" ? "「压纹纸签」" : "「素面圆角」"); };
            update();
            for (int i = 0; i < 2; i++)
            {
                string style = i == 0 ? "classic" : "ticket";
                var button = Paper.Button(i == 0 ? "素面圆角" : "压纹纸签", delegate {
                    var previous = DesktopPrefs.JournalButtons;
                    if (SaveAppearance(delegate { DesktopPrefs.JournalButtons = style; }, delegate { DesktopPrefs.JournalButtons = previous; }))
                        update();
                }, true);
                button.Template = Stationery.ButtonFace(style);
                button.MinWidth = 108;
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                button.Margin = new Thickness(0,0,9,0);
                button.ToolTip = "试用" + (string)button.Content;
                options.Children.Add(button);
            }
            form.Children.Add(options);
            status.Margin = new Thickness(1, 5, 0, 0); form.Children.Add(status);

            var fonts = Paper.Choice();
            foreach (var choice in Stationery.Fonts)
                fonts.Items.Add(new ComboBoxItem { Content = choice.Label, Tag = choice.Id,
                    FontFamily = choice.Family ?? Paper.Reading, FontSize = 15 });
            fonts.SelectedIndex = Array.IndexOf(Stationery.Fonts, Stationery.Font(DesktopPrefs.JournalFont));
            fonts.SelectionChanged += delegate {
                var selected = fonts.SelectedItem as ComboBoxItem;
                if (selected == null) return;
                var previous = DesktopPrefs.JournalFont;
                SaveAppearance(delegate { DesktopPrefs.JournalFont = (string)selected.Tag; },
                    delegate { DesktopPrefs.JournalFont = previous; });
            };
            AutomationProperties.SetName(fonts, "手记字体"); Paper.Labelled(form, "手记字体", fonts);
            var sample = Paper.Text("把今天的好点子，写在这一页。", 17, Paper.Blue);
            sample.Margin = new Thickness(6, 5, 0, 5); form.Children.Add(sample);

            var sounds = Paper.Choice();
            string[] palettes = { "paper", "pencil", "wood" };
            foreach (string name in new[] { "薄纸", "铅笔", "木桌" }) sounds.Items.Add(name);
            sounds.SelectedIndex = Math.Max(0, Array.IndexOf(palettes, DesktopPrefs.SoundPalette));
            sounds.SelectionChanged += delegate {
                if (sounds.SelectedIndex < 0) return;
                var previous = DesktopPrefs.SoundPalette;
                SaveAppearance(delegate { DesktopPrefs.SoundPalette = palettes[sounds.SelectedIndex]; },
                    delegate { DesktopPrefs.SoundPalette = previous; });
            };
            AutomationProperties.SetName(sounds, "交互音效"); Paper.Labelled(form, "交互音效", sounds);
            var play = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            var silent = Paper.Text("手记已静音，点右上角的喇叭即可试听。", 12, Paper.Soft);
            silent.Visibility = Visibility.Collapsed;
            string[] cues = { "page", "button", "blank" };
            string[] labels = { "听翻页", "听按钮", "听空白处" };
            for (int i = 0; i < cues.Length; ++i)
            {
                string cue = cues[i];
                var preview = Paper.Button(labels[i], delegate {
                    silent.Visibility = DesktopPrefs.MuteInterfaceSounds ? Visibility.Visible : Visibility.Collapsed;
                    JournalFeedback.Preview(DesktopPrefs.SoundPalette, cue);
                });
                AutomationProperties.SetAutomationId(preview, "JournalSoundPreview");
                preview.Padding = new Thickness(9,4,9,4); preview.Margin = new Thickness(0, 0, 6, 4);
                play.Children.Add(preview);
            }
            form.Children.Add(play);
            form.Children.Add(silent);
        }
    }
}
