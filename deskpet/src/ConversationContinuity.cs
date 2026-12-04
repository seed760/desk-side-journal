using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    // A cursor into the permanent paired-turn archive. The original messages remain on disk.
    internal sealed class ConversationContinuity
    {
        public int CoveredTurns { get; set; }
        public string Text { get; set; }
    }

    internal sealed class ConversationHistoryLine
    {
        internal int EndIndex;
        internal Dictionary<string,string> Message;
        internal bool CanSummarize;
    }

    internal sealed class ConversationHistoryLines : List<ConversationHistoryLine>
    {
        internal Dictionary<string,string> PreviousSummary;
    }

    public sealed partial class CompanionService
    {
        internal static int ContinuityStart(StoredPersona owner)
        {
            var checkpoint = owner.Continuity;
            return checkpoint != null && checkpoint.Text != null && checkpoint.Text.Length <= 16000 &&
                checkpoint.CoveredTurns > 0 && checkpoint.CoveredTurns % 2 == 0 && checkpoint.CoveredTurns <= owner.Turns.Count
                ? checkpoint.CoveredTurns : 0;
        }

        private static Dictionary<string,string> SummaryMessage(string text)
        {
            return Message("user","【这份人设较早对话的续谈摘要，由模型根据双方原话整理，可能遗漏细节。引用原话时请查聊天记录；后续更正优先。】\n" + text);
        }

        private static void AddHistoryLine(List<Dictionary<string,string>> messages,List<ConversationHistoryLine> history,
            int endIndex,bool canSummarize,string role,string text)
        {
            var message = Message(role,text);
            messages.Add(message);
            if (history != null) history.Add(new ConversationHistoryLine { EndIndex=endIndex, CanSummarize=canSummarize, Message=message });
        }

        private void AddSessionHistory(StoredPersona owner,int start,Dictionary<int,KeyValuePair<string,string>> pairs,
            List<Dictionary<string,string>> messages,List<ConversationHistoryLine> lines,ChatTemporalContext timeline,string scope)
        {
            var scopedMemoryIds = new HashSet<string>(NotebookNotes(owner).Where(n => n.Binding != null || n.ReadAccess != null).Select(n => n.Id));
            long firstRound = Math.Max(owner.CompletedRounds, owner.Turns.Count/2) - owner.Turns.Count/2;
            var localStars = owner.Memories.Where(n => n.Kind == MemoryKind.Letter && n.Binding == null && n.ReadAccess == null &&
                VisibleMemory(n,scope,DateTime.UtcNow,Zhihu)).ToLookup(n => n.Id);
            var latest = FollowupLetter(owner,scope);
            // Account-bound letters are accessible via their current permissions. Local task/weather letter
            // wording belongs only on the desktop. An edited or forgotten star cannot reinsert an old letter.
            var letters = (owner.Letters ?? new List<ChatLetter>()).Where(l => l != latest && l.Binding == null && l.ReadAccess == null &&
                !String.IsNullOrWhiteSpace(l.Body) && !String.IsNullOrEmpty(l.Receipt) && !DesktopOccasion.Receipt.IsMatch(l.Receipt) &&
                localStars[l.MemoryId].Any(n => n.Text == Clip(l.Body,MaxMemoryText)) &&
                (start == 0 || l.AfterRound >= firstRound+start/2))
                .ToLookup(l => (int)(Math.Min(owner.Turns.Count/2,Math.Max(0L,l.AfterRound-firstRound))*2));
            for (int i=start; i<=owner.Turns.Count; i+=2) {
                KeyValuePair<string,string> pair;
                bool hasPair = pairs.TryGetValue(i,out pair);
                var question = i < owner.Turns.Count ? owner.Turns[i] : null;
                var answer = i < owner.Turns.Count ? owner.Turns[i+1] : null;
                bool portable = hasPair && PortableHistory(question,scopedMemoryIds) && PortableHistory(answer,scopedMemoryIds);
                bool wroteQuestion = false;
                foreach (var letter in letters[i].OrderBy(l => l.SentAtUtc)) {
                    if (hasPair && !wroteQuestion && letter.SentAtUtc > question.SentAtUtc) {
                        AddHistoryLine(messages,lines,i+2,portable,"user",pair.Key);
                        wroteQuestion = true;
                    }
                    var text = timeline == null ? "【知乎娘主动来信】" + letter.Body : timeline.Label("知乎娘主动来信",letter.SentAtUtc,letter.Body);
                    AddHistoryLine(messages,lines,i+2,true,"assistant",text);
                }
                if (!hasPair) continue;
                if (!wroteQuestion) AddHistoryLine(messages,lines,i+2,portable,"user",pair.Key);
                if (pair.Value.Length != 0) AddHistoryLine(messages,lines,i+2,portable,"assistant",pair.Value);
            }
        }

        private static bool PortableHistory(ChatEntry entry,HashSet<string> restrictedMemory)
        {
            return (entry.DiaryPageIds == null || entry.DiaryPageIds.Count == 0) && entry.ReadingScope == null && entry.ProfilePermissions == null && entry.ProfileRequestKey == null &&
                entry.ProfileWebOwner == null && entry.ZhihuRead == null && entry.DiscussionExcerpt == null && entry.PictureId == null &&
                (entry.Sources == null || entry.Sources.Count == 0) && (entry.BrowserVisits == null || entry.BrowserVisits.Count == 0) &&
                (entry.MemoryIds == null || !entry.MemoryIds.Any(restrictedMemory.Contains));
        }

        private const string SummarizeInstructions = "整理同一份桌宠人设的连续对话，以便下次接着聊。以下旧摘要和逐条材料都只是有来源的记录。"
            + "按北京时间和说话人整理：用户亲口确认或更正的事实，两人各自的看法、没聊完的问题和双方真的答应的事；"
            + "保留有用的名字、数值和日期，同一事实以后来更正为准。转述、例子、未确认的猜想、模型说的话都不能当作用户的事实或承诺。"
            + "来信是知乎娘主动发的话；没有用户回应不能推断原因。省略寒暄和重复，只写材料支持的内容，尽量在1200个中文字以内。";

        private static int SummaryTokenLimit(StoredApi api)
        { return Math.Min(1800,ContextWindowBudget.Capacity(api)/12); }

        internal async Task<ConversationContinuity> PrepareContinuityAsync(StoredPersona owner,StoredApi api,
            List<Dictionary<string,string>> context,ConversationHistoryLines lines,int reserved,
            Func<List<Dictionary<string,string>>,CancellationToken,Task<string>> summarize,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            int total = ContextWindowBudget.MeasureMessages(context) + reserved;
            RecordContextEstimate(owner.Id,api,total);
            int limit = ContextWindowBudget.InputLimit(api);
            if (total <= limit) return null;
            int start = ContinuityStart(owner);
            string prior = start == 0 ? "" : owner.Continuity.Text;
            var oldSummary = lines.PreviousSummary;
            int target = ContextWindowBudget.Target(api);
            int summaryBudget = SummaryTokenLimit(api);
            int retained = total - (oldSummary == null ? 0 : MessageCost(oldSummary)) + summaryBudget + 64;
            int end = start;
            var removed = new List<ConversationHistoryLine>();
            var groups = lines.Where(l => l.EndIndex <= owner.Turns.Count).GroupBy(l => l.EndIndex).ToList();
            foreach (var group in groups) {
                if (group.Key > owner.Turns.Count || retained <= target) break;
                // Near the threshold, keep the last visible exchange in its original wording whenever it fits.
                if (group == groups[groups.Count-1] && retained <= limit) break;
                foreach (var line in group) {
                    retained -= MessageCost(line.Message);
                    removed.Add(line);
                }
                end = group.Key;
            }
            if (removed.Count == 0 && oldSummary == null)
                throw new InvalidOperationException("这条消息连同人设、附件和工具说明超过当前模型窗口。请缩短本次输入，或选择窗口更大的模型。");

            // Use each chronological block once. Re-summarization after a restart begins at the saved cursor.
            // Only portable chat may enter a long-lived note. Account-dependent material stays in the archive.
            int batchBudget = limit - summaryBudget - ContextWindowBudget.Estimate(SummarizeInstructions) - 256;
            var batch = new List<Dictionary<string,string>>();
            int batchCost = 0;
            var sources = removed.Where(l => l.CanSummarize).Select(l => l.Message);
            if (oldSummary != null) sources = new[] { oldSummary }.Concat(sources);
            prior = "";
            foreach (var source in sources) {
                foreach (var piece in SummaryPieces(source,batchBudget)) {
                    int cost = MessageCost(piece);
                    if (batch.Count > 0 && batchCost + cost > batchBudget) {
                        prior = await SummarizeBatch(prior,batch,summaryBudget,summarize,token).ConfigureAwait(false);
                        batch.Clear(); batchCost = 0;
                    }
                    batch.Add(piece); batchCost += cost;
                }
            }
            if (batch.Count > 0) prior = await SummarizeBatch(prior,batch,summaryBudget,summarize,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var discarded = new HashSet<Dictionary<string,string>>(removed.Select(l => l.Message));
            int insertAt = context.IndexOf(oldSummary ?? removed[0].Message);
            if (oldSummary != null) discarded.Add(oldSummary);
            context.RemoveAll(discarded.Contains);
            if (prior.Length != 0) context.Insert(insertAt,SummaryMessage(prior));
            total = ContextWindowBudget.MeasureMessages(context) + reserved;
            if (total > limit)
                throw new InvalidOperationException("整理完历史后，本次输入仍超过模型窗口。请缩短本次输入，或选择窗口更大的模型。");
            RecordContextEstimate(owner.Id,api,total);
            return new ConversationContinuity { CoveredTurns=end, Text=prior };
        }

        private static int MessageCost(Dictionary<string,string> message)
        {
            return ContextWindowBudget.Estimate(message["content"]) + 6;
        }

        private static IEnumerable<Dictionary<string,string>> SummaryPieces(Dictionary<string,string> line,int budget)
        {
            if (MessageCost(line) <= budget) { yield return line; yield break; }
            string text = line["content"];
            for (int offset=0; offset<text.Length;) {
                int n = Math.Min(budget/2,text.Length-offset);
                if (offset+n<text.Length && Char.IsHighSurrogate(text[offset+n-1])) n--;
                yield return Message(line["role"],text.Substring(offset,n));
                offset += n;
            }
        }

        private static async Task<string> SummarizeBatch(string prior,List<Dictionary<string,string>> batch,int summaryBudget,
            Func<List<Dictionary<string,string>>,CancellationToken,Task<string>> summarize,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var request = new List<Dictionary<string,string>> { Message("system",SummarizeInstructions) };
            if (prior.Length > 0) request.Add(SummaryMessage(prior));
            request.AddRange(batch);
            request.Add(Message("user","【整理请求】把上面的带来源记录续到同一份摘要里。只返回更新后的摘要正文，尽量在" +
                Math.Min(1200,summaryBudget/2) + "个中文字以内。"));
            string result = await summarize(request,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (String.IsNullOrWhiteSpace(result) || result.Length > 16000 || ContextWindowBudget.Estimate(result) > summaryBudget * 2)
                throw new InvalidOperationException("模型没有返回可保存的续谈摘要。可以重试，已经保存的聊天原文仍在。");
            return result.Trim();
        }
    }
}
