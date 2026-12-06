using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhihuPet
{
    internal sealed partial class ContextCompactionWindow : Window
    {
        private readonly CompanionService service;
        private readonly TextBox keep;
        private readonly TextBlock counts, savings, message;
        private readonly Button execute, dismiss;
        private CancellationTokenSource running;
        private CompactionPreview preview;
        private int version;
        private bool closed, retry;

        internal ContextCompactionWindow(CompanionService service, string personaId = null)
        {
            this.service = service;
            topicPersona = personaId ?? service.ActivePersona.Id;
            Title = "上下文压缩";
            Width = Math.Min(410, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Background = Paper.Cream;
            var sheet = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            sheet.Children.Add(Paper.Text("整理较早的对话", 23, Paper.Ink, true));
            var description = Paper.Text("她会给较早的对话写短记，再对照前后文回看有效约定和刚发现的约定。最近保留的原话也能用来更正约定，之后聊天时仍能看到。", 13, Paper.Soft);
            description.Margin = new Thickness(0, 5, 0, 16); sheet.Children.Add(description);

            var choice = new StackPanel { Orientation = Orientation.Horizontal };
            var label = Paper.Text("最近保留", 14, Paper.Ink, true);
            choice.Children.Add(label);
            keep = Paper.Input(); keep.Width = 64; keep.Text = "4";
            keep.HorizontalContentAlignment = HorizontalAlignment.Center;
            keep.Margin = new Thickness(8, 0, 8, 0);
            AutomationProperties.SetName(keep, "保留最近几轮原话");
            choice.Children.Add(keep); choice.Children.Add(Paper.Text("轮原话", 14, Paper.Ink));
            sheet.Children.Add(choice);

            var details = new StackPanel();
            counts = Paper.Text("正在读取这份手记…", 15, Paper.Ink, true);
            savings = Paper.Text("", 13, Paper.Soft); savings.Margin = new Thickness(0, 5, 0, 0);
            details.Children.Add(counts); details.Children.Add(savings);
            var card = Paper.Card(details, new Thickness(13, 11, 13, 11), Paper.White, Paper.Line, 9);
            card.Margin = new Thickness(0, 14, 0, 8); sheet.Children.Add(card);
            message = Paper.Text("", 12, Paper.Soft);
            sheet.Children.Add(message);
            topicButton = Paper.Button("查看已整理的话题", OpenTopicShelf);
            topicButton.Margin = new Thickness(0, 9, 0, 0); topicButton.HorizontalAlignment = HorizontalAlignment.Left;
            topicButton.Visibility = Visibility.Collapsed;
            AutomationProperties.SetName(topicButton, "查看已整理的话题");
            sheet.Children.Add(topicButton);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 15, 0, 0) };
            dismiss = Paper.Button("关闭", Close);
            dismiss.Margin = new Thickness(0, 0, 8, 0);
            AutomationProperties.SetName(dismiss, "关闭压缩预览");
            execute = Paper.Button("开始整理", RunCompaction, true);
            AutomationProperties.SetName(execute, "开始整理");
            execute.IsEnabled = false;
            actions.Children.Add(dismiss); actions.Children.Add(execute); sheet.Children.Add(actions);
            overview = sheet;
            viewport = new ScrollViewer { Content = sheet, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 60 };
            Content = viewport;
            Loaded += delegate {
                service.ContextUsageChanged += TopicAccessChanged; service.Zhihu.Changed += TopicAccessChanged;
                UpdatePreview(); RefreshTopicShelf();
            };
            Activated += delegate { if (IsLoaded && browsingTopics) RefreshTopicShelf(); };
            keep.TextChanged += delegate { UpdatePreview(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs args) {
                if (args.Key == Key.Escape) { args.Handled = true; Close(); }
            };
            Closed += delegate {
                closed = true; ++version; ++topicVersion;
                service.ContextUsageChanged -= TopicAccessChanged; service.Zhihu.Changed -= TopicAccessChanged;
                if (running != null) running.Cancel();
            };
        }

        private async void UpdatePreview()
        {
            if (closed || running != null) return;
            int current = ++version, rounds;
            preview = null; retry = false; execute.IsEnabled = false; execute.Content = "开始整理";
            AutomationProperties.SetName(execute, "开始整理");
            counts.Text = "正在估算…"; savings.Text = ""; message.Text = "";
            if (!Int32.TryParse(keep.Text, NumberStyles.None, CultureInfo.InvariantCulture, out rounds) || rounds < 1) {
                counts.Text = "请填至少 1 轮的整数。"; return;
            }
            try {
                // A burst of keystrokes should read a long archive only after the user finishes typing.
                await Task.Delay(160);
                if (current != version) return;
                var next = await Task.Run(() => service.PreviewCompaction(rounds));
                if (current != version) return;
                preview = next;
                counts.Text = next.ReviewOnly ? "保留当前 " + next.KeepRounds + " 轮原话" :
                    "整理较早的 " + next.CompactRounds + " 轮，保留最近 " + next.KeepRounds + " 轮原话";
                savings.Text = next.ReviewOnly ? "本次无需压短对话。有待复核的约定时，可以单独核对。" :
                    "原话换成短记，预计少送约 " + Amount(next.EstimatedSavedTokens) + " 个输入 token。约定目录和工具的实际变化另计。";
                if (next.ReviewOnly && next.CanCompact) {
                    execute.Content="只复核约定"; AutomationProperties.SetName(execute,"只复核约定");
                }
                message.Text = next.Reason ?? (next.ReviewOnly ? "点「只复核约定」才会调用模型。复核时她会结合近期原话判断哪些约定仍然有效。" :
                    "这是本机估算。点「开始整理」才会调用模型，长对话可能分几次整理。费用还取决于缓存命中情况。");
                execute.IsEnabled = next.CanCompact;
            }
            catch (Exception ex) {
                if (current == version) ShowRetry("暂时无法预览。", ex.Message);
            }
        }

        private static string Amount(int tokens)
        { return tokens.ToString("N0", CultureInfo.InvariantCulture); }

        private async void RunCompaction()
        {
            if (running != null || closed) return;
            if (retry) { UpdatePreview(); return; }
            if (preview == null || !preview.CanCompact) return;
            var source = new CancellationTokenSource();
            running = source; keep.IsEnabled = execute.IsEnabled = false;
            dismiss.Content = "取消整理"; AutomationProperties.SetName(dismiss, "取消整理");
            counts.Text = preview.ReviewOnly ? "正在用近期原话复核生效约定…" : "正在整理 " + preview.CompactRounds + " 轮较早的问答…"; savings.Text = "";
            message.Text = preview.ReviewOnly ? "可以取消。复核完成后一起保存约定的变化。已送到接口的批次可能产生用量。" :
                "可以取消。整理完成后才保存新的短记和进度。已送到接口的批次可能产生用量。";
            try {
                var selected = preview;
                var result = await Task.Run(() => service.CompactConversationAsync(selected, source.Token));
                if (closed) return;
                string cost = result.Requests == 0 ? "" :
                    (result.Estimated ? "整理用量（含估算）" : "整理用量（接口实测）") + " · 输入 " + Amount(result.InputTokens) +
                    "，输出 " + Amount(result.OutputTokens) + " token，共 " + result.Requests + " 次调用。";
                if (result.Success) {
                    counts.Text = selected.ReviewOnly ? "约定复核完成，保留 " + selected.KeepRounds + " 轮原话" :
                        "已整理 " + selected.CompactRounds + " 轮，保留最近 " + selected.KeepRounds + " 轮原话";
                    savings.Text = selected.ReviewOnly ? "" : "原话换成这份短记，估计少送约 " + Amount(result.EstimatedSavedTokens) + " 个输入 token。约定目录和工具的实际变化另计。";
                    string agreements = "本次复核 " + result.ReviewedAgreementPages + " 页约定，写入或更新 " + result.UpdatedAgreements + " 处，其中 " + result.ActiveUpdatedAgreements + " 处当前生效。";
                    if (result.PendingAgreementSources > 0)
                        agreements += "还有 " + result.PendingAgreementSources + " 条可读原话待核对，可到「设置 → 用量」点「补查旧约定」。";
                    message.Text = agreements + "\n" + (result.Requests == 0 ? "本次整理没有调用模型，模型用量为 0。" : cost);
                    execute.Visibility = Visibility.Collapsed;
                    RefreshTopicShelf();
                } else ShowRetry(result.Message, cost);
            }
            catch (Exception ex) { if (!closed) ShowRetry("这次整理没有完成。", ex.Message); }
            finally {
                running = null; source.Dispose(); dismiss.Content = "关闭"; AutomationProperties.SetName(dismiss, "关闭压缩预览");
            }
        }

        private void ShowRetry(string title, string detail)
        {
            counts.Text = title; savings.Text = ""; message.Text = detail;
            retry = true; keep.IsEnabled = execute.IsEnabled = true;
            execute.Content = "重新预览"; AutomationProperties.SetName(execute, "重新预览");
        }
    }
}
