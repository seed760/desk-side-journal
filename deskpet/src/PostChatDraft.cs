using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private sealed class ChatDraft
        {
            internal string Owner, Text;
            internal int AccountRevision;
            internal ZhihuPost Post;
            internal ChatImageAttachment Image;
            internal bool ReferenceExpired;
        }

        private readonly Dictionary<string, ChatDraft> postDrafts = new Dictionary<string, ChatDraft>();
        private readonly List<ChatDraft> retryDrafts = new List<ChatDraft>();
        private readonly Dictionary<string, int> draftCarets = new Dictionary<string, int>();
        private readonly Dictionary<string, int> clearedDrafts = new Dictionary<string, int>();

        private int DraftGeneration(string owner)
        {
            int number; clearedDrafts.TryGetValue(owner, out number); return number;
        }

        private void DiscardChatDraft(string owner)
        {
            drafts.Remove(owner); draftCarets.Remove(owner); postDrafts.Remove(owner); draftImages.Remove(owner);
            retryDrafts.RemoveAll(d => d.Owner == owner); clearedDrafts[owner] = DraftGeneration(owner) + 1;
        }

        private Task DiscussPostInJournal(ZhihuPost post)
        {
            if (quitting) return Task.FromResult(false);
            RememberDraft();
            ShowJournal(Rect.Empty, new Point(), false, delegate { Navigate("chat"); });
            var owner = (string)composer.Tag;
            if (DraftImage() != null)
            {
                if (!ConfirmDraftSwap("用这篇帖子替换草稿里的图片吗？")) return Task.FromResult(false);
                draftImages.Remove(owner);
            }
            RememberDraft();
            postDrafts[owner] = new ChatDraft { Owner = owner, AccountRevision = ZhihuAccount.Revision, Post = post };
            chatError = "";
            RefreshStage(); composer.Focus();
            return Task.FromResult(true);
        }

        private bool ConfirmDraftSwap(string prompt)
        {
            return MessageBox.Show(miniMode ? miniWindow : this, prompt, "聊天草稿", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private void AddPostArrow(Grid entry, TextBlock hint)
        {
            ChatDraft draft;
            string owner = (string)composer.Tag;
            if (!postDrafts.TryGetValue(owner, out draft)) return;
            entry.ColumnDefinitions.Add(Paper.Col());
            entry.ColumnDefinitions.Add(Paper.Col(true));
            Grid.SetColumn(composer, 1); Grid.SetColumn(hint, 1);
            var arrow = Paper.Button("↗", delegate {
                RememberDraft(); postDrafts.Remove(owner); RefreshStage(); composer.Focus();
            });
            arrow.FontFamily = new FontFamily("Segoe UI Symbol"); arrow.FontSize = 17;
            arrow.Foreground = Paper.Blue; arrow.Background = Brushes.Transparent; arrow.BorderThickness = new Thickness(0);
            arrow.Width = 25; arrow.MinHeight = 0; arrow.Height = 24; arrow.Padding = new Thickness(0);
            arrow.VerticalAlignment = VerticalAlignment.Top;
            arrow.ToolTip = draft.Post.Title + " · 点击取消引用";
            AutomationProperties.SetName(arrow, "取消帖子引用：" + draft.Post.Title);
            entry.Children.Add(arrow);
        }

        private void AddRetryButtons(Panel host)
        {
            string owner = (string)composer.Tag;
            foreach (var item in retryDrafts.Where(d => d.Owner == owner))
            {
                var draft = item;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                if (draft.ReferenceExpired)
                {
                    var text = new TextBox { Text = draft.Text, IsReadOnly = true, MaxWidth = 130,
                        ToolTip = "原帖引用已过期，可选中并复制原问题" };
                    AutomationProperties.SetName(text, "已过期引用的原问题"); row.Children.Add(text);
                }
                else
                {
                    var retry = Paper.Button("重试上一条", async delegate { await SendChatAsync(draft); });
                    retry.IsEnabled = sending == null; retry.ToolTip = draft.Text;
                    AutomationProperties.SetName(retry, "重试消息：" + draft.Text);
                    row.Children.Add(retry);
                }
                row.Children.Add(Paper.Button("移除", delegate { RememberDraft(); retryDrafts.Remove(draft); RefreshStage(); }));
                host.Children.Add(row);
            }
        }

        private void RestoreFailedDraft(ChatDraft draft)
        {
            if (draft.Post != null && draft.AccountRevision != ZhihuAccount.Revision)
            {
                draft.Post = null; draft.ReferenceExpired = true;
                if (draft.Owner == service.ActivePersona.Id) chatError = "知乎连接已变更，已移除原帖。请重新选择后再发送。";
                // Retain the question as editable text. A stale co-read must never become an automatic retry as plain chat.
                if (!retryDrafts.Contains(draft)) retryDrafts.Add(draft);
                return;
            }
            if (retryDrafts.Contains(draft)) return;
            string value;
            if ((drafts.TryGetValue(draft.Owner, out value) && !String.IsNullOrEmpty(value)) ||
                draftImages.ContainsKey(draft.Owner) || postDrafts.ContainsKey(draft.Owner))
            { retryDrafts.Add(draft); return; }
            drafts[draft.Owner] = draft.Text; draftCarets[draft.Owner] = draft.Text.Length;
            if (draft.Image != null) draftImages[draft.Owner] = draft.Image;
            if (draft.Post != null) postDrafts[draft.Owner] = draft;
        }

        private void ExpirePostDrafts()
        {
            int revision = ZhihuAccount.Revision;
            var owners = postDrafts.Where(d => d.Value.AccountRevision != revision).Select(d => d.Key).ToList();
            bool redraw = owners.Contains(service.ActivePersona.Id) ||
                retryDrafts.Any(d => d.Owner == service.ActivePersona.Id && d.Post != null && d.AccountRevision != revision);
            foreach (var owner in owners) postDrafts.Remove(owner);
            foreach (var old in retryDrafts.Where(d => d.Post != null && d.AccountRevision != revision))
            { old.Post = null; old.ReferenceExpired = true; }
            if (redraw && !quitting && currentPage == "chat")
            {
                RememberDraft(); chatError = "知乎连接已变更，请重新选择要讨论的帖子。"; RefreshStage();
            }
        }
    }
}
