using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private sealed class KnowledgeNotice
        {
            internal ZhihuKnowledgeCard Card;
            internal bool Manual, Automatic, Shown;
            internal string Persona;
            internal TimeSpan Left = TimeSpan.FromSeconds(22);
        }

        private readonly List<KnowledgeNotice> waitingKnowledge = new List<KnowledgeNotice>();
        private KnowledgeNotice visibleKnowledge;
        private TimeSpan cardTimerStarted, typingUntil;

        private void ObserveKnowledgeInput(object sender, PreProcessInputEventArgs e)
        {
            var input = e.StagingItem.Input;
            if (input.RoutedEvent != Keyboard.PreviewKeyDownEvent && !(input is TextCompositionEventArgs)) return;
            var field = Keyboard.FocusedElement as TextBoxBase;
            if ((field != null && !field.IsReadOnly) || Keyboard.FocusedElement is PasswordBox)
                typingUntil = knowledgeTime.Elapsed.Add(TimeSpan.FromSeconds(5));
        }

        private string KnowledgeWait(bool manual)
        {
            if (!IsVisible || prefs.Sleeping || systemSuspended || panel.FocusSessionRunning) return "桌宠暂停";
            if (activeReminder != null) return "正在显示待办";
            if (bubbleLetter != null && letterParts != null) return "正在显示来信";
            if (manual) return null;
            if (knowledgeTime.Elapsed < typingUntil) return "正在输入";
            if (pressing || menuOpen || knowledgeTime.Elapsed < nextIdleCard) return "正在操作桌宠";
            if (bubble.Visibility == Visibility.Visible) return "正在显示聊天气泡";
            return null;
        }

        private void QueueKnowledge(ZhihuKnowledgeCard card, bool manual)
        {
            if (card == null || !ZhihuOfficialClient.IsPostUrl(card.Url)) return;
            if (manual && visibleKnowledge != null) HideKnowledge(); // Explicitly asked for the next card.
            var queued = waitingKnowledge.FirstOrDefault(n => n.Card.Url == card.Url);
            if (queued == null) queued = new KnowledgeNotice { Card = card, Persona = panel.LetterPersonaId };
            else waitingKnowledge.Remove(queued);
            queued.Automatic |= !manual;
            queued.Manual |= manual;
            if (queued.Manual) waitingKnowledge.Insert(0, queued);
            else waitingKnowledge.Add(queued);
            PresentWaitingKnowledge();
        }

        private void PresentWaitingKnowledge()
        {
            if (cleaned || exiting || knowledgeCard.IsVisible || waitingKnowledge.Count == 0) return;
            waitingKnowledge.RemoveAll(n => !n.Manual && (prefs.MuteKnowledge || n.Persona != panel.LetterPersonaId));
            if (waitingKnowledge.Count == 0) return;
            var notice = waitingKnowledge[0];
            string reason = KnowledgeWait(notice.Manual);
            if (reason != null) {
                panel.Knowledge.NoteEvent(notice.Manual, "等空位", reason, notice.Card.Url);
                return;
            }
            waitingKnowledge.RemoveAt(0);
            visibleKnowledge = notice;
            DisplayKnowledge(notice.Card);
            if (!notice.Shown) {
                notice.Shown = true;
                panel.Knowledge.Shown(notice.Card, notice.Manual);
                if (notice.Automatic && awakeSession != null) {
                    var now = knowledgeTime.Elapsed;
                    nextKnowledge = now + SpeechDelay(false);
                    SaveSpeechProgress(now);
                }
            }
        }

        private void StartKnowledgeTimer()
        {
            if (knowledgeHide.IsEnabled || !knowledgeCard.IsVisible) return;
            cardTimerStarted = knowledgeTime.Elapsed;
            knowledgeHide.Interval = visibleKnowledge == null ? TimeSpan.FromSeconds(22) : visibleKnowledge.Left;
            knowledgeHide.Start();
        }

        private void PauseKnowledgeTimer()
        {
            if (!knowledgeHide.IsEnabled) return;
            if (visibleKnowledge != null) {
                var left = visibleKnowledge.Left - (knowledgeTime.Elapsed - cardTimerStarted);
                visibleKnowledge.Left = left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
            knowledgeHide.Stop();
        }

        private void InterruptKnowledge()
        {
            PauseKnowledgeTimer();
            if (visibleKnowledge != null && visibleKnowledge.Left > TimeSpan.Zero)
                waitingKnowledge.Insert(0, visibleKnowledge);
            HideKnowledge();
        }
    }
}
