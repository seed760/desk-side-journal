using System;
using System.Collections.Generic;

namespace ZhihuPet
{
    internal static class ContextWindowBudget
    {
        internal const int ImageAllowance = 1600;
        internal const int CompatibilityWindow = 32768;

        internal static bool OfficialWindow(StoredApi api)
        {
            Uri endpoint;
            return api != null && Uri.TryCreate(api.BaseUrl,UriKind.Absolute,out endpoint) && DeepSeekThinking.Supported(endpoint,api.Model);
        }

        internal static int Capacity(StoredApi api)
        {
            if (api != null && api.ContextWindowTokens >= 4096 && api.ContextWindowTokens <= 16000000)
                return api.ContextWindowTokens;
            return OfficialWindow(api) ? 1000000 : CompatibilityWindow;
        }

        internal static int InputLimit(StoredApi api) { return Capacity(api) * 85 / 100; }
        internal static int Target(StoredApi api) { return Capacity(api) * 60 / 100; }

        // A language-aware estimate only. A real provider receipt supersedes it for the submitted request.
        internal static int Estimate(string text)
        {
            if (String.IsNullOrEmpty(text)) return 0;
            long quarters=0;
            foreach(char c in text) {
                if (c < 128) quarters += Char.IsLetterOrDigit(c) || c == ' ' ? 1 : 3;
                else quarters += 5;
            }
            return (int)Math.Min(Int32.MaxValue,(quarters+3)/4);
        }

        internal static int MeasureMessages(IEnumerable<Dictionary<string,string>> messages)
        {
            long count=3;
            foreach(var message in messages) count += 6L + Estimate(message["content"]);
            return (int)Math.Min(Int32.MaxValue,count);
        }

    }
}
