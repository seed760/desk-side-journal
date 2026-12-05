using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ZhihuPet
{
    internal sealed partial class ContextCompactionWindow
    {
        private const int TopicsPerPage = 8, OriginalsPerPage = 4;
        private readonly string topicPersona;
        private readonly ScrollViewer viewport;
        private readonly StackPanel overview;
        private readonly Button topicButton;
        private int topicVersion, listOffset, originalOffset;
        private bool browsingTopics;
        private string topicId;

        private void TopicAccessChanged()
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(RefreshTopicShelf));
        }

        private void OpenTopicShelf()
        {
            browsingTopics = true; topicId = null; listOffset = 0;
            RefreshTopicShelf();
        }

        private void BackFromTopic()
        {
            if (topicId != null) topicId = null;
            else { browsingTopics = false; viewport.Content = overview; }
            RefreshTopicShelf(); viewport.ScrollToTop();
        }

        private StackPanel TopicSheet(string heading)
        {
            var page = new StackPanel { Margin = new Thickness(20, 14, 20, 16) };
            string backLabel = topicId == null ? "返回压缩预览" : "返回话题列表";
            var back = Paper.Button(backLabel, BackFromTopic);
            AutomationProperties.SetName(back, backLabel);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            back.Margin = new Thickness(0, 0, 0, 10);
            page.Children.Add(back); page.Children.Add(Paper.Text(heading, 22, Paper.Ink, true));
            return page;
        }

        private async void RefreshTopicShelf()
        {
            if (closed) return;
            int current = ++topicVersion;
            string selected = topicId;
            bool opened = browsingTopics;
            if (opened) viewport.Content = TopicSheet("正在翻手记…");
            else topicButton.Visibility = Visibility.Collapsed;
            // Several local writes can arrive together. Replace obsolete reads before opening the archive.
            await Task.Delay(60);
            if (current != topicVersion) return;
            try {
                if (selected == null) {
                    int offset = opened ? listOffset : 0;
                    var directory = await Task.Run(() => service.GetConversationTopicDirectory(
                        topicPersona, offset, opened ? TopicsPerPage : 1));
                    if (current != topicVersion) return;
                    if (!opened) {
                        topicButton.Visibility = directory != null && directory.Total > 0 ? Visibility.Visible : Visibility.Collapsed;
                        return;
                    }
                    if (directory != null && directory.Total > 0 && offset >= directory.Total) {
                        listOffset = ((directory.Total - 1) / TopicsPerPage) * TopicsPerPage;
                        RefreshTopicShelf(); return;
                    }
                    var page = TopicSheet("已整理的话题");
                    if (directory == null || directory.Total == 0) page.Children.Add(Paper.Text("当前人设没有可查看的话题短记。", 14, Paper.Soft));
                    else {
                        foreach (var topic in directory.Topics) {
                            string id = topic.Id;
                            var button = Paper.Button(topic.Title, delegate { topicId = id; originalOffset = 0; RefreshTopicShelf(); });
                            AutomationProperties.SetName(button, "查看话题 " + topic.Title);
                            button.HorizontalContentAlignment = HorizontalAlignment.Left;
                            button.Content = Paper.Text(topic.Title, 14, Paper.Ink);
                            button.Margin = new Thickness(0, 6, 0, 0);
                            page.Children.Add(button);
                        }
                        AddTopicPaging(page, listOffset, TopicsPerPage, directory.Total);
                    }
                    viewport.Content = page;
                } else {
                    int offset = originalOffset;
                    var detail = await Task.Run(() => service.GetConversationTopicDetail(topicPersona, selected, offset, OriginalsPerPage));
                    if (current != topicVersion) return;
                    if (detail != null && detail.Total > 0 && offset >= detail.Total) {
                        originalOffset = ((detail.Total - 1) / OriginalsPerPage) * OriginalsPerPage;
                        RefreshTopicShelf(); return;
                    }
                    var page = TopicSheet(detail == null ? "这篇短记已不可用" : detail.Topic.Title);
                    if (detail != null) {
                        var summary = Paper.Card(Paper.Text(detail.Topic.Text, 15),
                            new Thickness(12, 9, 12, 9), Paper.BlueTint, Paper.Line, 8);
                        summary.Margin = new Thickness(0, 8, 0, 14); page.Children.Add(summary);
                        page.Children.Add(Paper.Text("当时的原话", 15, Paper.Ink, true));
                        foreach (var original in detail.Originals) {
                            string speaker = original.Role == "user" ? "你" : original.Role == "letter" ? "知乎娘来信" : "知乎娘";
                            string time = original.AtUtc.HasValue ? BeijingTime.FromUtc(original.AtUtc.Value)
                                .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "（北京）" : "未记录时间";
                            var label = Paper.Text(speaker + "  ·  " + time, 12, Paper.Soft, true);
                            label.Margin = new Thickness(0, 9, 0, 2); page.Children.Add(label);
                            page.Children.Add(Paper.Text(original.Text, 14));
                        }
                        AddTopicPaging(page, originalOffset, OriginalsPerPage, detail.Total);
                    }
                    viewport.Content = page;
                }
                viewport.ScrollToTop();
            }
            catch (Exception ex) {
                if (current == topicVersion && opened) {
                    var page = TopicSheet("暂时读不到手记");
                    page.Children.Add(Paper.Text(ex.Message, 13, Paper.Soft)); viewport.Content = page;
                }
            }
        }

        private void AddTopicPaging(StackPanel page, int offset, int size, int total)
        {
            if (total <= size) return;
            var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0) };
            Action<int> move = next => {
                if (topicId == null) listOffset = next; else originalOffset = next;
                RefreshTopicShelf();
            };
            var previous = Paper.Button("上一页", () => move(offset - size));
            var nextPage = Paper.Button("下一页", () => move(offset + size));
            previous.IsEnabled = offset > 0; nextPage.IsEnabled = offset + size < total;
            var position = Paper.Text((offset / size + 1) + " / " + ((total - 1) / size + 1), 12, Paper.Soft);
            position.Margin = new Thickness(9, 0, 9, 0);
            nav.Children.Add(previous); nav.Children.Add(position); nav.Children.Add(nextPage); page.Children.Add(nav);
        }
    }
}
