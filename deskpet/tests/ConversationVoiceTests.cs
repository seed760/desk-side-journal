using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZhihuPet
{
    internal static class ConversationVoiceTests
    {
        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new Exception(reason);
        }

        private static void Pair(StoredPersona owner, string question, string reply, bool excluded = false, string scope = null)
        {
            owner.Turns.Add(new ChatEntry { Role = "user", Content = question });
            owner.Turns.Add(new ChatEntry { Role = "assistant", Content = reply, ExcludeFromContext = excluded, ReadingScope = scope });
        }

        private static List<Dictionary<string, string>> Request(CompanionService service, StoredPersona owner,
            string input, List<MemoryNode> notes, bool connected = false)
        {
            bool scoped;
            var messages = service.Context(owner, input, connected, "my-shelf", notes, out scoped);
            Check(!scoped, "Unrelated reading history should stay out of this conversation.");
            Check(messages.First()["role"] == "system" && messages.Last()["role"] == "user", "Chat roles");
            return messages;
        }

        internal static void Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-voice-" + Guid.NewGuid().ToString("N"));
            try
            {
                const string original = "我是这个桌宠。";
                var service = new CompanionService(original, dir);
                var owner = new StoredPersona { Id = "default", Prompt = original, Turns = new List<ChatEntry>() };
                var notes = new List<MemoryNode>();
                string system = Request(service, owner, "等了五天，第一张终于印出来了！", notes)[0]["content"];
                Check(system.StartsWith(original, StringComparison.Ordinal) && system.Contains("虚构的节奏示例") &&
                    system.Contains("知乎账号尚未连接"), "Stock persona, examples and current capability compose one system message.");

                Pair(owner, "等了五天，第一张终于印出来了！", "你先印的哪一张？");
                Check(Request(service, owner, "总算贴上去了。", notes)[0]["content"].Contains(ConversationVoice.LastQuestionHint),
                    "After a single follow-up the companion can give the next speaker room.");
                Pair(owner, "先印的封面，可边上多了条白线。", "白线在预览里也有吗?");
                Pair(owner, "旧账号里的猜测", "旧账号里的答复。", scope: "other-shelf");
                Pair(owner, "已遗忘的问题", "已遗忘的答复。", excluded: true);

                const string next = "出现在纸上。请给出完整排查步骤，并原样引用「很高兴为你解答」。";
                const string detail = "用户在一本书中看到「还有什么可以帮你的吗」。";
                notes.Add(new MemoryNode { Source = "读书记录", Text = detail });
                var request = Request(service, owner, next, notes, true);
                system = request[0]["content"];
                Check(system.Contains(ConversationVoice.LastQuestionHint) && system.Contains("知乎账号已配置") &&
                    !system.Contains(detail) && !system.Contains("旧账号里的答复"), "Pacing uses only replayed answers. Notes stay out of system.");
                Check(request.Count == 6 && request[2]["content"] == owner.Turns[1].Content &&
                    request[4]["content"] == owner.Turns[3].Content, "Actual chat history is included verbatim without invented turns.");
                string current = request.Last()["content"];
                Check(current.Contains(detail) && current.EndsWith(next, StringComparison.Ordinal),
                    "The user request and cited wording survive the chat style guidance.");
                Pair(owner, next, "试试先检查打印预览。");
                Check(!Request(service, owner, "这里能看到了。", notes)[0]["content"].Contains(ConversationVoice.LastQuestionHint),
                    "The pacing reminder expires as soon as a declarative answer intervenes.");

                const string editor = "你是严谨的校对员，答复使用书面语。";
                owner.Prompt = editor;
                system = Request(service, owner, "帮我校对", notes)[0]["content"];
                Check(system.StartsWith(editor, StringComparison.Ordinal) && !system.Contains(original) && !system.Contains("虚构的节奏示例"),
                    "Editing the original persona takes effect without borrowing the stock character's examples.");
                owner.Id = "another"; owner.Prompt = original;
                Check(!Request(service, owner, "在吗", notes)[0]["content"].Contains("虚构的节奏示例"),
                    "An independently created profile owns its voice.");
                Console.WriteLine("Conversation voice passed: scenario guidance, chronological pacing, original quotes, memory and persona isolation.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
