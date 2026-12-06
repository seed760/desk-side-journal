using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class CompactionPreview
    {
        internal int KeepRounds, CompactRounds, EstimatedSavedTokens, EstimatedRemainingTokens;
        internal bool CanCompact, ReviewOnly, NoReviewPending;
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

        // Hash only the visible evidence and the effective agreements. A background mood change,
        // a diary visit or reopening the same copy should not buy another review of the same words.
        private string AgreementWindowStamp(StoredPersona owner,IEnumerable<DiaryPage> pages,
            IEnumerable<ConversationHistoryLine> history,DiaryArchive archive,int after)
        {
            var now=DateTime.UtcNow;
            var active=pages.Where(p=>!p.UserEdited && p.Agreement!=null && p.Agreement.InForce(now))
                .OrderBy(p=>p.Id,StringComparer.Ordinal).ToList();
            if (active.Count==0) return null;
            var portable=PortableSources(owner);
            var text=new StringBuilder();
            foreach (var row in history.Where(r=>r.EndIndex>after && r.EvidenceId!=null && portable.Contains(r.EvidenceId) &&
                archive.Evidence.ContainsKey(r.EvidenceId))) {
                text.AppendLine(Serializer().Serialize(new[]{row.EvidenceId,row.Message["content"]}));
            }
            if (text.Length==0) return null;
            foreach (var p in active)
                text.AppendLine(Serializer().Serialize(new {p.Id,p.Title,p.Agreement}));
            using (var hash=SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
        }

        internal CompactionPreview PreviewCompaction(int keepRounds)
        { return BuildCompactionPreview(keepRounds,false); }

        private CompactionPreview BuildCompactionPreview(int keepRounds,bool agreementsOnly)
        {
            if (keepRounds < 1) throw new ArgumentOutOfRangeException("keepRounds");
            int permission = Zhihu.Revision;
            string scope = Zhihu.ReadingScope;
            var state = Access(s => s);
            var owner = state.Character(state.PersonaId);
            var api = state.Api(state.ApiId);
            var plan = PlanCompaction(state, keepRounds);
            bool skipSummary=agreementsOnly || plan.Start==plan.End || plan.AfterTokens>=plan.BeforeTokens;
            if (skipSummary) {
                plan.End=plan.Start;
                plan.KeepRounds=(owner.Turns.Count-plan.Start)/2;
                plan.AfterTokens=plan.BeforeTokens;
            }
            var preview = new CompactionPreview {
                Plan = plan, Model = ConfiguredModel(state), ThinkingMode = DeepSeekThinking.Mode(api.ThinkingMode), Scope = scope,
                PermissionRevision = permission, ConversationRevision = state.ConversationRevision,
                LastLetter = state.LastLetterUtcTicks, DiaryRevision = owner.Diary == null ? 0 : owner.Diary.Revision,
                ReviewOnly=skipSummary, KeepRounds = plan.KeepRounds, CompactRounds = Math.Max(0, (plan.End - plan.Start) / 2),
                EstimatedSavedTokens = Math.Max(0, plan.BeforeTokens - plan.AfterTokens), EstimatedRemainingTokens = plan.AfterTokens
            };
            if (permission != Zhihu.Revision) preview.Reason = ChangedCompaction;
            else if (sendGate.CurrentCount == 0) preview.Reason = "正在等聊天回复。回复完成后可以重新预览。";
            else if (skipSummary) {
                var archive=new DiaryArchive(this,owner);
                string stamp=AgreementWindowStamp(owner,archive.World.Pages,plan.Lines,archive,plan.Start);
                preview.NoReviewPending=stamp==null || owner.Diary!=null && stamp==owner.Diary.ReviewedAgreementWindow;
                if (preview.NoReviewPending) {
                    if (owner.Turns.Count==0 && stamp==null) preview.Reason="当前没有更早的问答可整理，也没有需要对照近期原话复核的约定。";
                    else preview.Reason=stamp==null ? "目前没有需要对照近期原话复核的生效约定。" : "这段原话和生效约定已经一起复核过。";
                }
            }
            if (preview.Reason==null && preview.Model == null) preview.Reason = "请先在连接设置里填写当前模型的密钥。";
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
                using (ModelUsageLedger.Begin(DataDirectory,preview.ReviewOnly ? "复核生效约定" : "手动压缩"))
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
                        int savings = preview.ReviewOnly ? 0 : preview.Plan.BeforeTokens - AfterCompactionTokens(state, preview.Plan, completed);
                        if (!preview.ReviewOnly && savings <= 0) { result.Message = "模型写出的短记和原话一样长或更长，已保留原来的续谈进度。"; return result; }
                        result.Success = Access(s => {
                            linked.Token.ThrowIfCancellationRequested();
                            if (!CompactionCurrent(s, preview)) return false;
                            var owner = s.Character(s.PersonaId);
                            InstallCompaction(s,owner,completed,!preview.ReviewOnly);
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
                        result.Message = !result.Success ? ChangedCompaction : preview.ReviewOnly ? "已用近期原话复核现有约定，原话仍保留。" :
                            "已把较早的问答整理成话题短记。";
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
