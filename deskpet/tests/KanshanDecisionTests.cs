using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal static class KanshanDecisionTests
    {
        private static void Check(bool valid, string reason) { if (!valid) throw new Exception(reason); }

        private static async Task Exercise(string data)
        {
            var pet = new CompanionService("我喜欢天文。", data);
            var card = new ZhihuKnowledgeCard { Title = "第一次观星", Text = "先挑月亮旁边最亮的那颗星。",
                Url = "https://www.zhihu.com/question/71" };
            var reply = Task.FromResult("沉默");
            int calls = 0;
            using (var reader = new ZhihuReadingService(pet, () => DateTime.UtcNow, (profile, prompt, input, budget, token) => {
                calls++;
                Check(prompt.Contains("沉默") && input.Contains("观星") && input.Contains("天文") &&
                    !input.Contains("zhihu.com") && budget <= 64, "Ask for a bounded editorial choice with the excerpt and related interests.");
                return reply;
            }))
            {
                var ct = CancellationToken.None;
                Check(await reader.ShouldShareKnowledgeAsync(card, ct), "Offline decisions use the character's actual interests.");
                Check(!await reader.ShouldShareKnowledgeAsync(new ZhihuKnowledgeCard { Title = "收纳工具", Text = "桌上抽屉里有几格。", Url = card.Url }, ct)
                    && calls == 0, "Without a model an unrelated item can pass in silence.");
                string profileId = pet.SaveProfile(null, "决策测试", "http://127.0.0.1:31118/v1", "test", null, true);
                var preference = DesktopPreferences.Load(data);
                preference.ModelKnowledge = false; preference.Save(data);
                Check(await reader.ShouldShareKnowledgeAsync(card,ct) && calls == 0, "The usage choice routes to local interests even with a configured model");
                preference.ModelKnowledge = true; preference.Save(data);
                Check(!await reader.ShouldShareKnowledgeAsync(card, ct), "A model can withhold an otherwise relevant card.");
                reply = Task.FromResult("「分享」");
                Check(await reader.ShouldShareKnowledgeAsync(card, ct), "A clear model invitation allows the existing excerpt through.");
                reply = Task.FromResult("分享，并帮我改写这段内容。");
                Check(!await reader.ShouldShareKnowledgeAsync(card, ct), "Arbitrary generated text cannot replace the source excerpt.");
                var delayed = new TaskCompletionSource<string>();
                reply = delayed.Task;
                var pending = reader.ShouldShareKnowledgeAsync(card, ct);
                pet.SaveProfile(profileId, "决策测试", "http://127.0.0.1:31118/v1", "changed-model", null, true);
                delayed.SetResult("分享");
                Check(!await pending, "A reply from the old model cannot trigger a new notification.");
                Check(pet.Transcript.Count == 0 && pet.GetMemoryNodes(pet.ActivePersona.Id).Count == 1,
                    "These decisions leave chat and durable memory untouched.");
            }
        }

        public static void Main()
        {
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-kanshan-decision-" + Guid.NewGuid().ToString("N"));
            try { Exercise(data).GetAwaiter().GetResult(); Console.WriteLine("Kanshan editorial decisions passed."); }
            finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
        }
    }
}
