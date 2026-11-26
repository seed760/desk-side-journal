using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ZhihuPet
{
    internal static class InteractionPreferenceTests
    {
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

        private static ChatEntry Capture(StoredPersona owner, string text)
        {
            var user = new ChatEntry { Role = "user", Content = text };
            CompanionService.CaptureConversationMemory(owner, user);
            return user;
        }

        private static List<MemoryNode> Recall(StoredPersona owner, string input)
        { return CompanionService.RecallMemories(owner, input, null, DateTime.UtcNow); }

        private static void OrdinaryChat()
        {
            var owner = new StoredPersona();
            const string listening = "我吐槽的时候，先听我讲完";
            var message = Capture(owner, listening + "。");
            var preference = owner.Memories.Single();
            Check(CompanionService.IsInteractionPreference(preference) && preference.Kind == MemoryKind.Shared &&
                !preference.Pinned && preference.Text == listening && preference.Evidence.Single() == listening &&
                message.MemoryIds.Contains(preference.Id), "A conditional preference retains its exact wording and evidence");
            Check(Recall(owner, "又卡在百分之九十九了").Single() == preference, "Recall a conversation habit without topical overlap");
            Capture(owner, listening);
            Check(owner.Memories.Count == 1, "Repeating an explicit preference updates the same star");
            foreach (var input in new[] { "今天先听我讲完", "这次你先给结论", "我希望你先说结论", "我希望你告诉我原因", "我喜欢玩游戏", "我同学说「以后你先给结论」",
                "以后你帮我念一段台词「先听我讲完」", "我希望你先给结论吗？", "以后你去看这个电影的结尾",
                "以后你玩游戏的时候少用道具", "我看电影的时候，主角总爱反问", "我喜欢你昨天说过的那句「先听我讲完」" })
                Capture(owner, input);
            Check(owner.Memories.Count(CompanionService.IsInteractionPreference) == 1 &&
                !owner.Memories.Any(n => n.Text.Contains("昨天") || n.Text.Contains("告诉我原因")), "One-off, quotes, questions and unrelated interests stay out");
            Capture(owner, "以后聊天少用「综上所述」");
            var language = owner.Memories.Single(n => n.Text.Contains("综上所述"));
            Check(CompanionService.IsInteractionPreference(language), "Quoted term inside a direct language request is retained");
            const string onGames = "我喜欢你聊游戏时先给我结论";
            Capture(owner, onGames);
            Check(Recall(owner, "聊游戏").Any(n => n.Text == onGames && CompanionService.IsInteractionPreference(n)),
                "Recognize a topic-specific preference expressed without a command");
            Capture(owner, "我喜欢摄影");
            Capture(owner, "我喜欢拍胶片");
            Capture(owner, "我喜欢冲洗照片");
            var mixed = Recall(owner, "我喜欢什么？");
            Check(mixed.Count == 3 && mixed.Count(CompanionService.IsInteractionPreference) == 1,
                "Two topical recalls and at most one conversation habit fit the original memory budget");
            Check(Recall(owner, "听我讲完这件小事").Contains(preference), "A relevant habit takes priority over newer unrelated ones");
            preference.UpdatedUtc = DateTime.UtcNow.AddDays(-121);
            Check(!Recall(owner, "听我讲完").Contains(preference), "An expired habit no longer enters context");
        }

        private static void Lifecycle(string path)
        {
            var service = new CompanionService("测试角色", path);
            string who = service.ActivePersona.Id;
            const string explicitOnly = "我希望你先说结论";
            service.SendAsync("记住：" + explicitOnly, CancellationToken.None).GetAwaiter().GetResult();
            var explicitNode = service.GetMemoryNodes(who).Single(CompanionService.IsInteractionPreference);
            Check(explicitNode.Pinned && explicitNode.Text == explicitOnly, "A memory command makes the owner's request persistent");
            service.DeleteMemory(who, explicitNode.Id);
            const string request = "以后回答时先给结论";
            service.SendAsync("记住：" + request, CancellationToken.None).GetAwaiter().GetResult();
            var resumed = new CompanionService("另一个默认设定", path);
            var node = resumed.GetMemoryNodes(who).Single(CompanionService.IsInteractionPreference);
            Check(node.Pinned && node.Text == request && node.Evidence.Single() == request, "Explicitly saved habit survives restart");
            resumed.SetMemoryPinned(who, node.Id, false);
            resumed.EditMemory(who, node.Id, "以后回答时先说重点");
            node = resumed.GetMemoryNodes(who).Single(CompanionService.IsInteractionPreference);
            Check(!node.Pinned && node.Text.Contains("重点") && node.Evidence == null, "Corrections replace old evidence");
            string other = resumed.SavePersona(null, "角色乙", "其他角色");
            resumed.SelectPersona(other);
            Check(!resumed.GetReadingPersona().Memory.Any(CompanionService.IsInteractionPreference), "Preferences belong to their persona");
            resumed.SelectPersona(who);
            resumed.EditMemory(who, node.Id, "我喜欢红茶");
            Check(!resumed.GetMemoryNodes(who).Any(CompanionService.IsInteractionPreference), "A new subject loses its cross-topic status");
            resumed.DeleteMemory(who, node.Id);
            Check(!resumed.GetMemoryNodes(who).Any(n => n.Id == node.Id), "A forgotten preference is removed");
            var legacy = new MemoryNode { Kind = MemoryKind.Shared, Text = request, Source = "主人在聊天中要求记住" };
            Check(CompanionService.IsInteractionPreference(legacy), "Recognize an older user-authored note");
            legacy.Binding = "account";
            Check(!CompanionService.IsInteractionPreference(legacy), "Account-sourced material stays scoped");
            legacy.Binding = null; legacy.Source = "主人聊天原话 · 聊天里的经历"; legacy.LearningKind = "shared";
            Check(!CompanionService.IsInteractionPreference(legacy), "A generated summary alone cannot become a standing request");
        }

        public static void Main()
        {
            OrdinaryChat();
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-interaction-" + Guid.NewGuid().ToString("N"));
            try { Lifecycle(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            Console.WriteLine("Interaction preferences passed: own words, conditional recall, bounded context and star lifecycle.");
        }
    }
}
