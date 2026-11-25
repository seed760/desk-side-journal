using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class LetterTimelineTests
    {
        private static void Check(bool pass, string message)
        { if (!pass) throw new InvalidOperationException(message); }

        internal static void Main()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-letters-" + Guid.NewGuid().ToString("N"));
            try
            {
                var account = new ZhihuAccountService(dir, new ZhihuOfficialClient((uri, credential, ct) =>
                    Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
                var service = new CompanionService("人设", dir, account);
                account.ConnectAsync("timeline-fixture", CancellationToken.None).GetAwaiter().GetResult();
                var persona = service.GetReadingPersona();
                var scope = account.ReadingScope;
                var post = new ZhihuPost { Title = "星星", Url = "https://www.zhihu.com/question/123/answer/456" };
                string key = ZhihuOfficialClient.PostKey(post.Url);
                string body = "这颗星让我想起接近日出时的天色。";
                DateTime now = DateTime.UtcNow;
                int notices = 0;
                service.LetterDelivered += id => { Check(id == persona.Persona.Id, "Delivery notification identity"); notices++; };
                service.SendAsync("记住：我们周末看海", CancellationToken.None).GetAwaiter().GetResult();
                Check(service.DeliverLetter(persona, scope, post, body, key, now) == LetterDelivery.Added, "Delivery failed");
                service.SendAsync("记住：我喜欢观星", CancellationToken.None).GetAwaiter().GetResult();
                Check(service.Transcript.Select(t => t.Role).SequenceEqual(new[] {"user","assistant","letter","user","assistant"}),
                    "Letter must stay between two real rounds");
                var delivery = service.Transcript[2];
                Check(delivery.Content == body && delivery.Sources.Single().Url == post.Url && service.History.Count == 4,
                    "Full chat letter and source retained; underlying chat stays paired");
                Check(service.GetMemoryNodes(persona.Persona.Id).Single(n => n.Kind == MemoryKind.Letter).Text.Length <=
                    CompanionService.MaxMemoryText, "The separate star has a bounded copy");
                Check(service.DeliverLetter(persona, scope, post, body, key, now) == LetterDelivery.Existing && notices == 1, "Retry is idempotent");
                var restart = new CompanionService("人设", dir, account);
                Check(restart.Transcript[2].Content == body, "Durable timeline order");
                string path = Path.Combine(dir, "companion.json");
                var json = new JavaScriptSerializer();
                var legacy = json.Deserialize<CompanionState>(File.ReadAllText(path));
                string oldBody = body + new string('星', 333);
                legacy.LastLetterUtcTicks = 0;
                legacy.Character(legacy.PersonaId).Letters[0].Body = oldBody;
                File.WriteAllText(path, json.Serialize(legacy));
                Check(restart.Transcript[2].Content == oldBody && !restart.CanDeliverLetter(now.AddHours(2)),
                    "Existing v0.7 long letter is intact and its original dated star sets the upgrade cooldown");
                var otherPost = new ZhihuPost { Title = "另一篇", Url = "https://zhuanlan.zhihu.com/p/987" };
                Check(restart.DeliverLetter(persona, scope, otherPost, oldBody, ZhihuOfficialClient.PostKey(otherPost.Url),
                    now.AddDays(2)) == LetterDelivery.Withheld, "Only old delivered text can exceed the new length limit");
                service.ClearHistory();
                Check(service.Transcript.Count == 0 && service.GetMemoryNodes(persona.Persona.Id).Any(n => n.Kind == MemoryKind.Letter),
                    "Clearing the transcript preserves the separate star");
                Check(service.DeliverLetter(persona, scope, post, body, key, now) == LetterDelivery.Existing && service.Transcript.Count == 0 && notices == 1,
                    "An interrupted journal retry cannot republish a cleared letter");
                account.Disconnect();
                Check(service.DeliverLetter(persona, scope, post, body, key, now) == LetterDelivery.Unavailable &&
                    !service.GetMemoryNodes(persona.Persona.Id).Any(n => n.Kind == MemoryKind.Letter), "Scope revoked");
                QuietLetters(Path.Combine(dir, "quiet")).GetAwaiter().GetResult();
                Console.WriteLine("Letter timeline passed: legacy, brief posts, quiet notes, shared cooldown, scope, receipt and context.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().FullName + ": " + ex.Message + "\n" + ex.StackTrace);
                Environment.ExitCode = 1;
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        private static async Task QuietLetters(string dir)
        {
            var token = CancellationToken.None;
            var account = new ZhihuAccountService(dir, new ZhihuOfficialClient((uri, credential, ct) =>
                Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var service = new CompanionService("人设保持沉默", dir, account);
            string persona = service.ActivePersona.Id;
            DateTime now = DateTime.Today.AddHours(11).ToUniversalTime();
            int calls = 0;
            string output = "沉默";
            Func<ModelTaskProfile,string,string,int,CancellationToken,Task<string>> model = (profile, system, input, budget, ct) => {
                calls++;
                Check(profile.PersonaId == persona && system.Contains("按你自己的人设") &&
                    !input.Contains("https") && budget == 96, "Only the bounded grounded quiet-letter task uses this model");
                return Task.FromResult(output);
            };
            using (var reader = new ZhihuReadingService(service, () => now, model))
            {
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 0, "Keyless service cannot generate text letters");
                service.SaveProfile(null, "回环验证", "http://127.0.0.1:54991/v1", "quiet-fixture", "", true);
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 0, "No memory means no text request");
                await service.SendAsync("记住：我们周末一起看海", token);
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 1 && !service.Transcript.Any(t => t.Role == "letter"),
                    "The model can choose silence");
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 1, "Suppressed attempts cannot repeatedly charge");
                now = now.AddHours(7);
                var original = service.GetMemoryNodes(persona).Single(n => n.Kind == MemoryKind.Shared);
                output = "还记得上次你说的海。那种蓝，我也想看看。";
                var stale = await reader.PrepareQuietLetterAsync(token);
                Check(stale != null && stale.Entry == null && service.Transcript.Count == 2, "A source-free draft is not added until delivered");
                service.EditMemory(persona, original.Id, "我们上周提起过夜里的海");
                Check(!reader.MarkShown(stale), "A generated remark about an outdated memory cannot enter chat");
                now = now.AddHours(7);
                output = "你上次提到的夜海，我还想着。";
                var prepared = await reader.PrepareQuietLetterAsync(token);
                Check(prepared != null && reader.MarkShown(prepared) && !reader.MarkShown(prepared) &&
                    !service.History.Any(t => t.Role == "letter"), "Source-free letters use the same paired history and exactly-once delivery");
                var sent = service.Transcript.Last();
                var star = service.GetMemoryNodes(persona).Single(n => n.Kind == MemoryKind.Letter);
                Check(sent.Role == "letter" && sent.Content == output && sent.Sources == null && sent.ReadingScope == null &&
                    star.Text == output && star.Pinned && star.Url == null && star.Binding == null,
                    "One unscoped chat message and one unscoped star persist without a source");
            }
            await account.ConnectAsync("quiet-first", token);
            var restart = new CompanionService("人设", dir, account);
            var post = new ZhihuPost { Title = "另一个话题", Url = "https://www.zhihu.com/question/631/answer/987" };
            var next = restart.SavePersona(null, "第二人设", "人设二");
            restart.SelectPersona(next);
            Check(restart.DeliverLetter(restart.GetReadingPersona(), account.ReadingScope, post, "这句话我读了两遍。",
                ZhihuOfficialClient.PostKey(post.Url), now.AddHours(8)) == LetterDelivery.Withheld &&
                restart.Transcript.Count == 0, "Switching persona, account and restarting cannot bypass shared delivery cooldown");
            restart.SelectPersona(persona);
            Check(restart.Transcript.Last().Content == output, "Changing account leaves quiet letters visible only to their original persona");
            now = now.ToLocalTime().Date.AddHours(23).ToUniversalTime();
            Check(!restart.CanDeliverLetter(now) && restart.CanDeliverLetter(now.AddHours(2)), "Local day boundary and the minimum interval are both required");
            restart.ClearHistory();
            now = now.AddHours(3);
            using (var reader = new ZhihuReadingService(restart, () => now, model))
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 3 && restart.Transcript.Count == 0,
                    "Quiet receipt survives restart and clear to stop recycling the same chat memory");
        }
    }
}
