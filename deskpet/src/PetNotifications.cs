using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private int unreadLetters, unreadReminders;
        private bool lastWasLetter, updatingBadge;
        private Window notificationEntry;
        private ReadingShare bubbleLetter;
        private string[] letterParts;
        private int nextPart;

        private void ShowLetterNotification(ReadingShare share)
        {
            var parts = CompanionService.LetterSegments(share.Text);
            // A due-date reminder can arrive while a letter is being shown. Keep the
            // reminder's own viewing time and then display the letter on the desktop.
            if (activeReminder == null)
            {
                PaintLetterBubble(parts[0], parts.Length > 1);
                nextPart = 1;
            }
            else nextPart = 0;
            bubbleLetter = share; letterParts = parts;
            SetUnread(true);
        }

        private void PaintLetterBubble(string text, bool more)
        {
            ShowBubble(text, more ? 4 : 16, true);
            bubbleOpensHistory = true;
            bubble.ToolTip = "点开聊天，回她一句";
            AutomationProperties.SetName(bubble, "知乎娘来信，点开聊天");
        }

        private void NextLetterBubble()
        {
            if (activeReminder != null) return;
            var share = bubbleLetter; var parts = letterParts; int index = nextPart;
            StopLetterBubbles();
            if (parts == null || index >= parts.Length || prefs.MuteLetters || awakeSession == null || !panel.Reader.CanContinueLetter(share)) return;
            PaintLetterBubble(parts[index], index + 1 < parts.Length);
            bubbleLetter = share; letterParts = parts; nextPart = index + 1;
        }

        private void StopLetterBubbles() { letterParts = null; bubbleLetter = null; nextPart = 0; }

        private void SetUnread(bool letter)
        {
            lastWasLetter = letter;
            ClearViewedNotifications();
        }

        private void ClearViewedNotifications()
        {
            if (cleaned || exiting || updatingBadge) return;
            updatingBadge = true;
            try
            {
                int letters = panel.UpdateUnreadLetters(), reminders = panel.UpdateUnreadReminders();
                if (unreadLetters > letters && panel.ViewingLetters) StopLetterBubbles();
                if (unreadReminders < reminders) lastWasLetter = false;
                unreadLetters = letters; unreadReminders = reminders;
                UpdateAttention();
                SyncReminderQueue();
            }
            finally { updatingBadge = false; }
        }

        private void SyncTaskbarAttention(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!cleaned && !exiting && unreadLetters + unreadReminders > 0) UpdateAttention();
        }

        private void UpdateAttention()
        {
            int count = unreadLetters + unreadReminders;
            tray.SetUnreadCount(count);
            SetTaskbarBadge(panel, count);
            SetTaskbarBadge(trayRecovery, count);
            if (count == 0) { CloseNotificationEntry(); return; }
            Window target;
            if (panel.IsVisible && panel.ShowInTaskbar) target = panel;
            else if (trayRecovery != null && trayRecovery.IsVisible) target = trayRecovery;
            else target = GetNotificationEntry();
            if (target != notificationEntry) CloseNotificationEntry();
            if (target != null)
            {
                if (target == notificationEntry) target.Title = (OpenLettersFirst ? "知乎娘来信" : "知乎娘提醒") + " · " + count + " 条未读";
                SetTaskbarBadge(target, count);
            }
        }

        private bool OpenLettersFirst { get { return unreadLetters > 0 && (lastWasLetter || unreadReminders == 0); } }

        private static void SetTaskbarBadge(Window target, int count)
        {
            if (target == null) return;
            var icon = UnreadBadge.WindowIcon(count);
            if (target.Icon != icon) target.Icon = icon;
            // Grouped and pinned buttons can use Explorer's cached application image instead of
            // the HWND icon. Give those buttons the same number through the shell overlay API.
            if (target.TaskbarItemInfo == null && (count == 0 || !target.IsVisible || !target.ShowInTaskbar)) return;
            // Attaching this object installs WPF callbacks that call ITaskbarList.HrInit again
            // when the window is shown. Keep shell-free desktops on the HWND icon alone.
            if (!DesktopTray.HasDesktopTaskbar()) return;
            if (target.TaskbarItemInfo == null) target.TaskbarItemInfo = new TaskbarItemInfo();
            target.TaskbarItemInfo.Overlay = UnreadBadge.ShellOverlay(count);
            target.TaskbarItemInfo.Description = count > 0 ? "知乎娘 · " + count + " 条未读" : "";
        }

        private Window GetNotificationEntry()
        {
            if (notificationEntry != null) return notificationEntry;
            var entry = new Window { Title = lastWasLetter ? "知乎娘来信" : "知乎娘提醒", Icon = Icon,
                Width = 230, Height = 90, ShowInTaskbar = true, ShowActivated = false, WindowState = WindowState.Minimized,
                ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            entry.Content = Paper.Button("查看消息", OpenNotificationOrRecall);
            entry.StateChanged += delegate {
                if (notificationEntry == entry && entry.WindowState != WindowState.Minimized)
                    Dispatcher.BeginInvoke(new Action(delegate { if (notificationEntry == entry) OpenNotificationOrRecall(); }));
            };
            entry.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (notificationEntry == entry && !cleaned && !exiting) {
                    e.Cancel = true;
                    Dispatcher.BeginInvoke(new Action(delegate { if (notificationEntry == entry) OpenNotificationOrRecall(); }));
                }
            };
            notificationEntry = entry;
            try { entry.Show(); }
            catch (System.ComponentModel.Win32Exception) { notificationEntry = null; }
            catch (InvalidOperationException) { notificationEntry = null; }
            return notificationEntry;
        }

        private void CloseNotificationEntry()
        {
            var old = notificationEntry; notificationEntry = null;
            if (old != null) old.Close();
        }

        private void OpenNotificationOrRecall()
        {
            if (cleaned || exiting) return;
            if (OpenLettersFirst) OpenPage("history");
            else if (unreadReminders > 0) OpenPage("notices");
            else Recall();
        }

        private void StopUnreadAttention()
        {
            if (tray != null) tray.SetUnreadCount(0);
            SetTaskbarBadge(panel, 0); SetTaskbarBadge(trayRecovery, 0);
            CloseNotificationEntry();
        }
    }
}
