using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        internal CharacterAffect MoodJournalFor(string personaId, DateTime now)
        {
            return Access(s => {
                var owner = s.Character(personaId);
                var mood = CharacterAffect.At(owner, now);
                if (!mood.Enabled) return mood;
                DescribeWaiting(owner,mood,now);
                string scope = Zhihu.ReadingScope;
                for (int i = owner.Turns.Count - 1; i >= 1; i -= 2) {
                    var answer = owner.Turns[i];
                    var question = owner.Turns[i - 1];
                    if (answer.Role != "assistant" || question.Role != "user" || !question.SentAtUtc.HasValue ||
                        answer.ExcludeFromContext || question.ExcludeFromContext || answer.Silent ||
                        question.SentAtUtc.Value <= owner.FeelingClearedUtc.GetValueOrDefault() ||
                        !CanUseProfileEntry(answer,scope) || HiddenReadingEvidence(owner,answer)) continue;
                    string reason;
                    switch (answer.MoodReview) {
                        case "recorded": reason = "已记下一次感受"; break;
                        case "settled": reason = "这轮没有新的感受"; break;
                        case "unconfirmed": reason = "未取得能核对的感受"; break;
                        case "skipped": reason = "这轮只接话，未判读心情"; break;
                        case "unchanged": reason = "已核对，本轮未新增记录"; break;
                        default: continue;
                    }
                    mood.LastChatReview = "聊天判读  " + BeijingTime.FromUtc(question.SentAtUtc.Value).ToString("MM-dd HH:mm") + " · " + reason;
                    mood.CanClear = true;
                    break;
                }
                return mood;
            });
        }
    }

    internal sealed class MoodJournalCard : Border
    {
        private readonly CompanionService service;
        private readonly string personaId;
        private readonly CheckBox enabled;
        private readonly Button clear;
        private readonly TextBlock feeling, evidence;
        private readonly StackPanel meters;
        private readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private DeskPanel journal;

        internal MoodJournalCard(CompanionService service, string personaId, Action<bool> change, Action clearMood)
        {
            this.service = service;
            this.personaId = personaId;
            Background = Paper.Cream; BorderBrush = Paper.Line; BorderThickness = new Thickness(1);
            Padding = new Thickness(13, 9, 13, 10); CornerRadius = new CornerRadius(9);
            Margin = new Thickness(0, 0, 0, 12);
            var page = new StackPanel();
            Child = page;
            var header = new DockPanel();
            enabled = new CheckBox { Content = "延续心情", Foreground = Paper.Soft, FontFamily = Paper.Face,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = "让这份人设记住当下的感受和约好再聊的事" };
            AutomationProperties.SetName(enabled, "延续这份人设的心情");
            enabled.Click += delegate { change(enabled.IsChecked == true); };
            DockPanel.SetDock(enabled, Dock.Right);
            header.Children.Add(enabled);
            header.Children.Add(Paper.Text("此刻的心情", 18, Paper.Ink, true));
            page.Children.Add(header);
            feeling = Paper.Text("", 15, Paper.Blue, true);
            feeling.Margin = new Thickness(0, 5, 0, 3);
            page.Children.Add(feeling);
            meters = new StackPanel { Margin = new Thickness(0, 1, 0, 3) };
            page.Children.Add(meters);
            evidence = Paper.Text("", 12, Paper.Soft);
            page.Children.Add(evidence);
            clear = Paper.Button("把这页暂时放下", clearMood);
            clear.HorizontalAlignment = HorizontalAlignment.Left;
            clear.Margin = new Thickness(0, 5, 0, 0);
            page.Children.Add(clear);

            clock.Tick += delegate { Refresh(); };
            Loaded += delegate {
                service.MemoriesLearned += OnMemoriesLearned;
                service.RelationshipChanged += OnMemoriesLearned;
                journal = Window.GetWindow(this) as DeskPanel;
                if (journal != null) journal.ReplyReceived += OnReply;
                Refresh();
            };
            Unloaded += delegate {
                clock.Stop();
                service.MemoriesLearned -= OnMemoriesLearned;
                service.RelationshipChanged -= OnMemoriesLearned;
                if (journal != null) journal.ReplyReceived -= OnReply;
                journal = null;
            };
            IsVisibleChanged += delegate { if (!IsVisible) clock.Stop(); else if (IsLoaded) Refresh(); };
        }

        private void OnReply(string unused) { if (IsVisible) Refresh(); }
        private void OnMemoriesLearned(string owner)
        {
            if (owner == personaId && !Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(delegate { if (IsVisible && IsLoaded) Refresh(); }));
        }

        internal void Refresh()
        {
            // Another running copy can update this portable store without raising this window's events.
            // Recheck even while the visible card is still at its initial values.
            if (IsVisible && IsLoaded) clock.Start(); else clock.Stop();
            CharacterAffect state;
            try { state = service.MoodJournalFor(personaId, DateTime.UtcNow); }
            catch (Exception error) {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                feeling.Text = "暂时读不到心情记录";
                meters.Visibility = clear.Visibility = evidence.Visibility = Visibility.Collapsed;
                enabled.IsEnabled = false;
                return;
            }
            enabled.IsEnabled = true;
            enabled.IsChecked = state.Enabled;
            if (!state.Enabled) feeling.Text = "心情延续已关闭";
            else if (!String.IsNullOrEmpty(state.First))
                feeling.Text = state.First + (String.IsNullOrEmpty(state.Second) ? "" : " · " + state.Second);
            else if (state.HasActiveContribution) feeling.Text = "最近的心情还有余温";
            else if (state.LatestContributionUtc.HasValue) feeling.Text = "平常 · 上次的心情已平复";
            else feeling.Text = "平常 · 暂无已记录的心情";
            meters.Children.Clear();
            if (state.Enabled) {
                AddMeter("愉快", state.Joy, "#81A78E");
                AddMeter("精力", state.Energy, "#B9915E");
                AddMeter("好奇", state.Curiosity, "#709EC1");
                AddMeter("无聊", state.Boredom, "#9C94B0");
                AddMeter("挂心", state.Concern, "#B48088");
            }
            meters.Visibility = state.Enabled ? Visibility.Visible : Visibility.Collapsed;
            evidence.Text = state.Status ?? "";
            if (state.LatestContributionUtc.HasValue)
                evidence.Text += (evidence.Text.Length == 0 ? "" : "\n") + "最近一次变化  " +
                    BeijingTime.FromUtc(state.LatestContributionUtc.Value).ToString("yyyy-MM-dd HH:mm");
            if (state.LastChatReview != null)
                evidence.Text += (evidence.Text.Length == 0 ? "" : "\n") + state.LastChatReview;
            evidence.Visibility = state.Enabled && evidence.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = state.Enabled && state.CanClear ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddMeter(string label, int value, string color)
        {
            var line = new Grid { Height = 19 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(43) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            line.Children.Add(Paper.Text(label, 12, Paper.Soft));
            var track = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center,
                Background = Paper.Muted, ToolTip = label + "  " + value + " / 100" };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - value, GridUnitType.Star) });
            track.Children.Add(new Border { Background = Paper.ColorOf(color), CornerRadius = new CornerRadius(2) });
            Grid.SetColumn(track, 1); line.Children.Add(track);
            var score = Paper.Text(value.ToString(), 12, Paper.Ink);
            score.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(score, label + " " + value + " / 100");
            Grid.SetColumn(score, 2); line.Children.Add(score);
            meters.Children.Add(line);
        }
    }
}
