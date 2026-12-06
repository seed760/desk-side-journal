using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZhihuPet
{
    public sealed class ChatContextReceipt
    {
        public string ProfileKey { get; set; }
        public int Tokens { get; set; }
        public int? ChatContextChoices { get; set; }
        public long Revision { get; set; }
    }

    internal sealed class ContextUsageSnapshot
    {
        internal int UsedTokens, CapacityTokens, CoveredRounds, LastReplyTokens;
        internal bool IsEstimated, CapacityIsEstimated, IsSending;
        internal int Percent { get { return (int)Math.Min(100,Math.Round(100.0 * UsedTokens / CapacityTokens)); } }
    }

    public sealed partial class CompanionService
    {
        internal event Action ContextUsageChanged;
        private readonly object usageLock = new object();
        private string liveContextPersona, liveContextProfile;
        private int liveContextTokens;
        private bool liveContextEstimate;
        private sealed class MeterBase
        {
            internal string Persona, Profile, Stamp;
            internal int Capacity, Preview, Tools, Reported, CoveredRounds;
            internal bool CompatibilityWindow, SameChoices;
        }
        private MeterBase meterBase;

        private int ToolAllowance(DesktopPreferences usage,StoredPersona owner)
        {
            var definitions=ChatToolConversation.DefinitionsFor(usage,Zhihu.WebsiteBrowsingEnabled,HasReadingArchive,HasConversationTopics(owner),HasAgreements(owner),HasInnerDiary(owner));
            return ContextWindowBudget.Estimate(Serializer().Serialize(definitions));
        }

        private static string MeterProfile(StoredApi api)
        {
            return String.Join("\n",api.Id,api.BaseUrl,api.Model,ContextWindowBudget.Capacity(api).ToString());
        }

        private void NotifyContextUsage()
        {
            var handler=ContextUsageChanged;
            if (handler!=null) handler();
        }

        internal void RecordContextEstimate(string personaId,StoredApi api,int estimatedTokens)
        {
            SetLiveContext(personaId,api,estimatedTokens,true);
        }

        private void SetLiveContext(string personaId,StoredApi api,int tokens,bool estimated)
        {
            lock(usageLock) {
                liveContextPersona=personaId; liveContextProfile=MeterProfile(api);
                liveContextTokens=tokens; liveContextEstimate=estimated;
            }
            NotifyContextUsage();
        }

        private void EndLiveContext()
        {
            lock(usageLock) { liveContextPersona=null; }
            NotifyContextUsage();
        }

        private string MeterStamp()
        {
            return File.GetLastWriteTimeUtc(primaryPath).Ticks + "/" +
                (recoveryPath == null ? 0L : File.GetLastWriteTimeUtc(recoveryPath).Ticks) + "/" +
                File.GetLastWriteTimeUtc(Path.Combine(DataDirectory,"desktop.json")).Ticks + "/" +
                File.GetLastWriteTimeUtc(Path.Combine(DataDirectory,"agenda.json")).Ticks + "/" + Zhihu.Revision;
        }

        internal ContextUsageSnapshot GetContextUsage(string draft)
        {
            return PreviewContextUsage(draft,false,null);
        }

        internal ContextUsageSnapshot PreviewContextUsage(string draft,bool hasImage,string postExcerpt)
        {
            string stamp=MeterStamp();
            MeterBase basis;
            lock(usageLock) basis=meterBase;
            if (basis == null || basis.Stamp != stamp) {
                var state=Access(s=>s);
                var owner=state.Character(state.PersonaId);
                var api=state.Api(state.ApiId);
                bool scoped;
                var timeline=new ChatTemporalContext(DateTime.UtcNow);
                var history=new ConversationHistoryLines();
                var context=Context(owner,"",Zhihu.IsConnected,Zhihu.ReadingScope,new List<MemoryNode>(),out scoped,timeline:timeline,historyLines:history);
                var prefs=DesktopPreferences.Load(DataDirectory);
                var agreements=AgreementsFor(owner,"",DateTime.UtcNow,prefs.AgreementBudgetTokens,history);
                TurnNotes(context)["content"]+=CloseDiaryContext(BringCloseDiaryPages(owner,agreements,prefs:prefs))+agreements.Text;
                TurnNotes(context)["content"] += BeijingTime.ForConversation(DateTime.UtcNow);
                AddLiveAgenda(context);
                var last=owner.Turns.LastOrDefault();
                var receipt=last==null ? null : last.ContextReceipt;
                var key=MeterProfile(api);
                basis=new MeterBase { Stamp=stamp, Persona=owner.Id, Profile=key, Capacity=ContextWindowBudget.Capacity(api),
                    CoveredRounds=ContinuityStart(owner)/2,
                    CompatibilityWindow=api.ContextWindowTokens==0 && !ContextWindowBudget.OfficialWindow(api),
                    Preview=ContextWindowBudget.MeasureMessages(context),
                    Tools=api.Snapshot().HasKey || IsLocal(CompletionEndpoint(api.BaseUrl)) ? ToolAllowance(prefs,owner) : 0,
                    Reported=receipt!=null && receipt.Revision==state.ConversationRevision && receipt.ProfileKey==key ? receipt.Tokens : 0,
                    // Earlier versions always attached all three sources.
                    SameChoices=receipt!=null && (receipt.ChatContextChoices??7)==prefs.ChatContextChoices };
                lock(usageLock) meterBase=basis;
            }
            var result=new ContextUsageSnapshot { CapacityTokens=basis.Capacity, CapacityIsEstimated=basis.CompatibilityWindow,
                CoveredRounds=basis.CoveredRounds, LastReplyTokens=basis.Reported };
            lock(usageLock) {
                if (sendGate.CurrentCount==0 && liveContextPersona==basis.Persona && liveContextProfile==basis.Profile && liveContextTokens>0) {
                    result.UsedTokens=liveContextTokens; result.IsEstimated=liveContextEstimate; result.IsSending=true;
                    return result;
                }
            }
            bool hasPost=postExcerpt!=null;
            result.IsEstimated=basis.Reported<=0 || !basis.SameChoices || !String.IsNullOrEmpty(draft) || hasImage || hasPost;
            result.UsedTokens=result.IsEstimated ? basis.Preview+ContextWindowBudget.Estimate(draft)+
                (hasImage ? ContextWindowBudget.ImageAllowance : hasPost ? ContextWindowBudget.Estimate(postExcerpt) : basis.Tools) : basis.Reported;
            return result;
        }

        private sealed class TokenEnvelope { public TokenCounts usage { get; set; } }
        private sealed class TokenCounts { public int prompt_tokens { get; set; } public int? completion_tokens { get; set; } }

        internal static void ReportPromptTokens(string json,Action<int> report)
        {
            if (report==null) return;
            int tokens=0;
            try {
                var response=Serializer().Deserialize<TokenEnvelope>(json);
                if (response!=null && response.usage!=null) tokens=Math.Max(0,response.usage.prompt_tokens);
            }
            catch (ArgumentException) {}
            catch (InvalidOperationException) {}
            report(tokens);
        }
    }
}
