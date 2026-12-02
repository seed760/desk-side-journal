using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private DispatcherTimer replyCadence;
        private string[] replyParts;
        private string replyOwner, replyContent;
        private DateTime? replyStamp;
        private int revealedParts;
        private int[] desktopVisibleLengths;

        // The compact bubble can show only a prefix and can be suppressed by a reminder.
        internal void ReportDesktopReply(int length)
        {
            if (desktopVisibleLengths != null && revealedParts > 0)
                desktopVisibleLengths[revealedParts - 1] = length;
        }

        internal ReplyExposure CurrentReplyExposure()
        {
            ReplyExposure view = null;
            if (replyParts != null && replyStamp.HasValue)
            {
                int[] lengths = miniMode ? desktopVisibleLengths.ToArray() : replyParts.Select((p, i) => i < revealedParts ? -1 : 0).ToArray();
                if (lengths.Any(n => n != -1))
                    view = new ReplyExposure { Owner = replyOwner, SentAt = replyStamp.Value, FullText = replyContent, Lengths = lengths };
            }
            return view;
        }

        private ReplyExposure InterruptReplyPresentation()
        {
            var view = CurrentReplyExposure();
            StopReplyTimer();
            return view;
        }

        private void PresentReply(ChatEntry answer, string persona)
        {
            StopReplyPresentation();
            replyParts = ChatReplyBubbles.Read(answer);
            desktopVisibleLengths = new int[replyParts.Length];
            replyOwner = persona; replyStamp = answer.SentAtUtc; replyContent = answer.Content;
            if (replyParts.Length > 1)
            {
                replyCadence = new DispatcherTimer();
                replyCadence.Tick += RevealNextReply;
            }
            RevealNextReply(null, EventArgs.Empty);
        }

        private void RevealNextReply(object sender, EventArgs args)
        {
            if (replyParts == null || revealedParts >= replyParts.Length || quitting || (revealedParts > 0 && !service.IsLatestReply(replyOwner,replyStamp,replyContent)))
            { StopReplyPresentation(); return; }
            string part = replyParts[revealedParts++];
            var callback = ReplyBubbleReceived;
            if (revealedParts == replyParts.Length) StopReplyTimer();
            else
            {
                replyCadence.Interval = TimeSpan.FromMilliseconds(Math.Min(4500, 1100 + part.Length * 75));
                replyCadence.Start();
            }
            if (callback != null) callback(part);
            if (currentPage == "chat" && !miniMode && conversationList != null) FillConversation();
        }

        private void StopReplyTimer()
        {
            if (replyCadence != null)
            {
                replyCadence.Stop(); replyCadence.Tick -= RevealNextReply; replyCadence = null;
            }
        }

        private void StopReplyPresentation()
        {
            StopReplyTimer();
            replyParts = null; replyOwner = replyContent = null; replyStamp = null; revealedParts = 0;
            desktopVisibleLengths = null;
        }

        private void ApplyReplyPresentation(List<ChatEntry> history, string persona)
        {
            if (replyParts == null || replyOwner != persona || !replyStamp.HasValue) return;
            // The local serializer records UTC milliseconds. A trailing letter may have arrived since this answer.
            int first = history.FindLastIndex(t => t.Role == "user") + 1;
            int at = history.FindIndex(first, t => t.Role == "assistant" && t.SentAtUtc.HasValue &&
                t.SentAtUtc.Value.Ticks / TimeSpan.TicksPerMillisecond == replyStamp.Value.Ticks / TimeSpan.TicksPerMillisecond);
            if (at >= 0 && at + replyParts.Length <= history.Count)
                history.RemoveRange(at + revealedParts, replyParts.Length - revealedParts);
        }
    }
}
