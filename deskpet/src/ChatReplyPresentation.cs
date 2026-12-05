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
        private string diaryAnswerId;
        private int[] diaryVisibleLengths, diarySavedLengths;

        // The compact bubble can show only a prefix and can be suppressed by a reminder.
        internal void ReportDesktopReply(int length)
        {
            if (desktopVisibleLengths != null && revealedParts > 0)
            {
                desktopVisibleLengths[revealedParts - 1] = length;
                if (diaryVisibleLengths != null && diaryVisibleLengths[revealedParts-1] != -1)
                    diaryVisibleLengths[revealedParts-1] = length;
            }
        }

        internal ReplyExposure CurrentReplyExposure()
        {
            ReplyExposure view = null;
            if (replyParts != null && replyStamp.HasValue)
            {
                int[] lengths = diaryVisibleLengths != null ? diaryVisibleLengths.ToArray() :
                    miniMode ? desktopVisibleLengths.ToArray() : replyParts.Select((p, i) => i < revealedParts ? -1 : 0).ToArray();
                if (lengths.Any(n => n != -1))
                    view = new ReplyExposure { Owner = replyOwner, SentAt = replyStamp.Value, FullText = replyContent, Lengths = lengths };
            }
            return view;
        }

        private ReplyExposure InterruptReplyPresentation()
        {
            var view = CurrentReplyExposure();
            SaveDiaryExposure();
            StopReplyTimer();
            return view;
        }

        private void PresentReply(ChatEntry answer, string persona)
        {
            StopReplyPresentation();
            replyParts = ChatReplyBubbles.Read(answer);
            desktopVisibleLengths = new int[replyParts.Length];
            diaryAnswerId=answer.DiaryMessageId;
            diaryVisibleLengths=String.IsNullOrEmpty(diaryAnswerId) ? null : new int[replyParts.Length];
            diarySavedLengths=null;
            replyOwner = persona; replyStamp = answer.SentAtUtc; replyContent = answer.Content;
            if (replyParts.Length > 1)
            {
                replyCadence = new DispatcherTimer();
                replyCadence.Tick += RevealNextReply;
            }
            RevealNextReply(null, EventArgs.Empty);
        }

        internal bool IsPresentedReplyCurrent()
        {
            return replyParts!=null && revealedParts>0 && service.IsLatestReply(replyOwner,replyStamp,replyContent);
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
            if(revealedParts==replyParts.Length) SaveDiaryExposure();
        }

        // The journal can show a whole bubble whose desktop preview was clipped or suppressed.
        private void SeeDiaryInJournal(List<ChatEntry> history, int first, int end)
        {
            if(diaryVisibleLengths==null || !IsVisible || WindowState==System.Windows.WindowState.Minimized ||
                currentPage!="chat" || miniMode || chatPagePersona!=replyOwner) return;
            int start=history.FindIndex(x=>x.DiaryMessageId==diaryAnswerId);
            if(start<0) return;
            for(int i=Math.Max(first,start);i<Math.Min(end,start+revealedParts);i++)
                if(history[i].DiaryMessageId==diaryAnswerId) diaryVisibleLengths[i-start]=-1;
            if(revealedParts==replyParts.Length) SaveDiaryExposure();
        }
        private void SaveDiaryExposure()
        {
            if(diaryVisibleLengths==null || diarySavedLengths!=null && diarySavedLengths.SequenceEqual(diaryVisibleLengths)) return;
            var seen=diaryVisibleLengths.ToArray();
            try {
                service.ConfirmDiaryExposure(replyOwner,diaryAnswerId,seen.All(n=>n==-1) ? null:seen);
                diarySavedLengths=seen;
            } catch(System.IO.IOException) { } catch(UnauthorizedAccessException) { }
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
            SaveDiaryExposure(); diaryAnswerId=null; diaryVisibleLengths=null; diarySavedLengths=null;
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
