using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class ModelTaskProfile
    {
        internal string Id, Model, PersonaId;
        internal long Revision, PersonaRevision;
    }

    public sealed partial class CompanionService
    {
        private static ModelTaskProfile ConfiguredModel(CompanionState state)
        {
            var api = state.Api(state.ApiId);
            if (String.IsNullOrEmpty(api.ProtectedKey) && !IsLocal(CompletionEndpoint(api.BaseUrl))) return null;
            return new ModelTaskProfile { Id = api.Id, Model = api.Model, Revision = state.ModelRevision,
                PersonaId = state.PersonaId, PersonaRevision = state.PersonaRevision };
        }

        internal ModelTaskProfile GetModelTaskProfile() { return Access(ConfiguredModel); }

        private static bool CurrentModel(CompanionState s, ModelTaskProfile p)
        {
            return p != null && p.Id == s.ApiId && p.Revision == s.ModelRevision && p.PersonaId == s.PersonaId &&
                p.PersonaRevision == s.PersonaRevision;
        }

        internal bool IsModelTaskCurrent(ModelTaskProfile profile) { return Access(s => CurrentModel(s, profile)); }

        internal async Task<string> RunModelTaskAsync(ModelTaskProfile profile, string system, string user,
            int maxTokens, CancellationToken token, bool includePersona = false, string personaId = null, bool diary = false,
            bool expandedContext=false, bool structuredOutput=false,string usageStep=null)
        {
            token.ThrowIfCancellationRequested();
            if (maxTokens < 1 || maxTokens > (diary && structuredOutput ? 6144 : diary ? 3600 : 1024)) throw new ArgumentOutOfRangeException("maxTokens");
            system = Required(system, "模型任务", 2200);
            user = Required(user, "模型任务素材", diary || expandedContext ? 64000 : 6500);
            var state = Access(s => s);
            if (!CurrentModel(state, profile)) throw new OperationCanceledException("模型或人设已经切换。");
            var api = state.Api(profile.Id);
            var endpoint = CompletionEndpoint(api.BaseUrl);
            CheckProviderModel(endpoint, api.Model);
            if (includePersona) system = state.Character(personaId ?? profile.PersonaId).Prompt + "\n\n" + system;
            var messages = new List<Dictionary<string,string>> { Message("system", system), Message("user", user) };
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                bool expressive = includePersona && DeepSeekThinking.Supported(endpoint,api.Model) && DeepSeekThinking.Mode(api.ThinkingMode)!="off";
                int seconds=expressive ? 90 : 45;
                timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
                string answer;
                // Other user-configured endpoints may accept the plain JSON instruction only.
                bool jsonMode=structuredOutput && endpoint.Host.Equals("api.deepseek.com",StringComparison.OrdinalIgnoreCase);
                try {
                    using (ModelUsageLedger.Ensure(DataDirectory,usageStep??"后台模型任务"))
                        answer=await RequestReply(endpoint,api.Model,UnprotectKey(api.ProtectedKey),messages,timeout.Token,maxTokens,jsonReply:jsonMode,
                            thinkingMode:includePersona ? api.ThinkingMode : "off",usageStep:usageStep).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("这次后台模型任务超过了 "+seconds+" 秒。");
                }
                token.ThrowIfCancellationRequested();
                if (!IsModelTaskCurrent(profile)) throw new OperationCanceledException("模型或人设已经切换。");
                return answer;
            }
        }
    }
}
