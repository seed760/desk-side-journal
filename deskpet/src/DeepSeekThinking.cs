using System;
using System.Collections.Generic;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        internal void SetThinkingMode(string profileId, string mode)
        {
            string value = DeepSeekThinking.Mode(mode);
            Access(s => {
                var api = s.Api(profileId);
                if (DeepSeekThinking.Mode(api.ThinkingMode) == value) return false;
                api.ThinkingMode = value;
                return true;
            }, true, changed => changed);
        }
    }

    internal static class DeepSeekThinking
    {
        internal const string Default = "high";

        internal static string Mode(string value)
        {
            return value=="off" || value=="low" || value=="max" ? value : Default;
        }

        internal static bool Supported(Uri endpoint, string model)
        {
            if (endpoint==null || endpoint.Scheme!=Uri.UriSchemeHttps || !endpoint.IsDefaultPort ||
                !endpoint.Host.Equals("api.deepseek.com",StringComparison.OrdinalIgnoreCase)) return false;
            switch ((model ?? "").Trim().ToLowerInvariant()) {
                case "deepseek-flash": case "deepseek-v4-flash": case "deepseek-v4-flash-vision-exp": case "deepseek-v4-pro": return true;
                default: return false;
            }
        }

        // max_tokens includes both reasoning and the final text. A short JSON answer still needs room to think.
        internal static void Apply(Dictionary<string,object> payload, Uri endpoint, string model, string chosen, int? outputLimit)
        {
            if (!Supported(endpoint,model)) return;
            string mode=Mode(chosen);
            bool enabled=mode!="off";
            payload["thinking"]=new { type=enabled ? "enabled" : "disabled" };
            if (!enabled) return;
            payload["reasoning_effort"]=mode;
            if (outputLimit.HasValue) {
                int headroom=mode=="max" ? 16384 : mode=="low" ? 2048 : 8192;
                payload["max_tokens"]=outputLimit.Value+headroom;
            }
        }
    }
}
