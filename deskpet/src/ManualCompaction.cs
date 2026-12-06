using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class CompactionPreview
    {
        internal int KeepRounds, CompactRounds, EstimatedSavedTokens, EstimatedRemainingTokens;
        internal bool CanCompact;
        internal string Reason;
        internal string ThinkingMode, Scope;
        internal ModelTaskProfile Model;
        internal long ConversationRevision, DiaryRevision, LastLetter;
        internal int PermissionRevision;
        internal CompanionService.CompactionPlan Plan;
    }

    internal sealed class CompactionResult
    {
        internal bool Success, Estimated;
        internal string Message;
        internal int InputTokens, OutputTokens, Requests, EstimatedSavedTokens;
        internal int ReviewedAgreementPages, UpdatedAgreements, ActiveUpdatedAgreements, PendingAgreementSources;
    }

    public sealed partial class CompanionService
    {
        private readonly SemaphoreSlim manualCompactionGate = new SemaphoreSlim(1, 1);
        private const string ChangedCompaction = "聊天、人设、模型或来源授权已变化。请重新预览。";

        internal CompactionPreview PreviewCompaction(int keepRounds)
        {
            if (keepRounds < 1) throw new ArgumentOutOfRangeException("keepRounds");
            int permission = Zhihu.Revision;
            string scope = Zhihu.ReadingScope;
            var state = Access(s => s);
            var owner = state.Character(state.PersonaId);
            var api = state.Api(state.ApiId);
            var plan = PlanCompaction(state, keepRounds);
            var preview = new CompactionPreview {
                Plan = plan, Model = ConfiguredModel(state), ThinkingMode = DeepSeekThinking.Mode(api.ThinkingMode), Scope = scope,
                PermissionRevision = permission, ConversationRevision = state.ConversationRevision,
                LastLetter = state.LastLetterUtcTicks, DiaryRevision = owner.Diary == null ? 0 : owner.Diary.Revision,
                KeepRounds = plan.KeepRounds, CompactRounds = Math.Max(0, (plan.End - plan.Start) / 2),
                EstimatedSavedTokens = Math.Max(0, plan.BeforeTokens - plan.AfterTokens), EstimatedRemainingTokens = plan.AfterTokens
            };
            if (permission != Zhihu.Revision) preview.Reason = ChangedCompaction;
            else if (sendGate.CurrentCount == 0) preview.Reason = "正在等聊天回复。回复完成后可以重新预览。";
            else if (preview.CompactRounds == 0) preview.Reason = "当前没有更早的问答可整理。可以减少保留的轮数，或再聊一段时间。";
            else if (preview.EstimatedSavedTokens == 0) preview.Reason = "这几轮原话很短，预计写成短记后省不下输入用量。";
            else if (preview.Model == null) preview.Reason = "请先在连接设置里填写当前模型的密钥。";
            preview.CanCompact = preview.Reason == null;
            return preview;
        }

        private bool CompactionCurrent(CompanionState state, CompactionPreview preview)
        {
            if (state.ConversationRevision != preview.ConversationRevision || !CurrentModel(state, preview.Model) ||
                DeepSeekThinking.Mode(state.Api(state.ApiId).ThinkingMode) != preview.ThinkingMode || state.LastLetterUtcTicks != preview.LastLetter ||
                Zhihu.Revision != preview.PermissionRevision || Zhihu.ReadingScope != preview.Scope || sendGate.CurrentCount == 0) return false;
            var owner = state.Character(state.PersonaId);
            return ContinuityStart(owner) == preview.Plan.Start && (owner.Diary == null ? 0 : owner.Diary.Revision) == preview.DiaryRevision;
        }

        internal async Task<CompactionResult> CompactConversationAsync(CompactionPreview preview, CancellationToken cancellation)
        {
            if (preview == null) throw new ArgumentNullException("preview");
            var result = new CompactionResult();
            if (!preview.CanCompact) { result.Message = preview.Reason; return result; }
            if (!await manualCompactionGate.WaitAsync(0, cancellation).ConfigureAwait(false)) {
                result.Message = "已经在整理这段对话。"; return result;
            }
            try {
                using (ModelUsageLedger.Begin(DataDirectory,"手动压缩"))
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
                    Action changed = delegate {
                        if (Zhihu.Revision == preview.PermissionRevision) return;
                        // A publisher may already have copied its delegate as this request closes.
                        try { linked.Cancel(); } catch (ObjectDisposedException) { }
                    };
                    Zhihu.Changed += changed;
                    try {
                        var state = Access(s => s);
                        if (!CompactionCurrent(state, preview)) { result.Message = ChangedCompaction; return result; }
                        var completed = await SummarizePlanAsync(state, preview.Plan, linked.Token, (input, output, estimated) => {
                            result.Requests++;
                            result.InputTokens += input;
                            result.OutputTokens += output;
                            result.Estimated |= estimated;
                            linked.Token.ThrowIfCancellationRequested();
                            if (!Access(s => CompactionCurrent(s, preview))) throw new InvalidOperationException(ChangedCompaction);
                        }).ConfigureAwait(false);
                        linked.Token.ThrowIfCancellationRequested();
                        int savings = preview.Plan.BeforeTokens - AfterCompactionTokens(state, preview.Plan, completed);
                        if (savings <= 0) { result.Message = "模型写出的短记和原话一样长或更长，已保留原来的续谈进度。"; return result; }
                        result.Success = Access(s => {
                            linked.Token.ThrowIfCancellationRequested();
                            if (!CompactionCurrent(s, preview)) return false;
                            var owner = s.Character(s.PersonaId);
                            InstallCompaction(s,owner,completed);
                            result.ReviewedAgreementPages = completed.ReviewedAgreementPages;
                            result.UpdatedAgreements = completed.AgreementEdits.Count;
                            var now = DateTime.UtcNow;
                            result.ActiveUpdatedAgreements = completed.AgreementEdits.Count(p => p.Agreement.InForce(now));
                            result.PendingAgreementSources = LegacyAgreementEvidence(owner,new DiaryArchive(this,owner)).Count;
                            s.ConversationRevision++;
                            return true;
                        }, true, saved => saved);
                        result.EstimatedSavedTokens = result.Success ? savings : 0;
                        if (result.Success && completed.AgreementEdits.Count>0) NotifyDiaryWorld(state.PersonaId);
                        result.Message = result.Success ? "已把较早的问答整理成话题短记。" : ChangedCompaction;
                        return result;
                    }
                    catch (OperationCanceledException) {
                        result.Message = cancellation.IsCancellationRequested ? "已取消整理。" :
                            Zhihu.Revision != preview.PermissionRevision ? ChangedCompaction : "整理超时，请重新预览后再试。";
                        return result;
                    }
                    catch (InvalidOperationException ex) { result.Message = ex.Message; return result; }
                    catch (TimeoutException ex) { result.Message = ex.Message; return result; }
                    catch (System.IO.IOException ex) { result.Message = ex.Message; return result; }
                    finally { Zhihu.Changed -= changed; }
                }
            }
            finally { manualCompactionGate.Release(); }
        }
    }
}
