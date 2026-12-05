using System;
using System.Collections.Generic;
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
                int notices = 0;
                service.LetterDelivered += id => { Check(id == persona.Persona.Id, "Delivery notification identity"); notices++; };
                service.SendAsync("记住：我们周末看海", CancellationToken.None).GetAwaiter().GetResult();
                DateTime now = DateTime.UtcNow;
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
                var storedLetter = restart.Transcript[2];
                Check(storedLetter.Content == body && storedLetter.SentAtUtc.HasValue &&
                    storedLetter.SentAtUtc.Value.Kind == DateTimeKind.Utc && now - storedLetter.SentAtUtc.Value < TimeSpan.FromMilliseconds(1) &&
                    storedLetter.SentAtUtc <= now, "Durable letter order and actual delivery time");
                string path = Path.Combine(dir, "companion.json");
                var json = new JavaScriptSerializer();
                var legacy = json.Deserialize<CompanionState>(File.ReadAllText(path));
                string oldBody = body + new string('星', 333);
                legacy.LastLetterUtcTicks = 0;
                legacy.Character(legacy.PersonaId).Letters[0].Body = oldBody;
                legacy.Character(legacy.PersonaId).Letters[0].SentAtUtc = null;
                File.WriteAllText(path, json.Serialize(legacy));
                Check(restart.Transcript[2].Content == oldBody && restart.Transcript[2].SentAtUtc == null && !restart.CanDeliverLetter(now.AddMinutes(9)) &&
                    restart.CanDeliverLetter(now.AddMinutes(10)),
                    "Existing v0.7 long letter is intact and its original dated star starts the new 10-minute cooldown");
                var otherPost = new ZhihuPost { Title = "另一篇", Url = "https://zhuanlan.zhihu.com/p/987" };
                Check(restart.DeliverLetter(persona, scope, otherPost, oldBody, ZhihuOfficialClient.PostKey(otherPost.Url),
                    now.AddDays(2)) == LetterDelivery.Withheld, "Only old delivered text can exceed the new length limit");
                service.ClearHistory();
                Check(service.Transcript.Count == 0 && service.GetMemoryNodes(persona.Persona.Id).Any(n => n.Kind == MemoryKind.Letter),
                    "Clearing the transcript preserves the separate star");
                Check(service.DeliverLetter(persona, scope, post, body, key, now) == LetterDelivery.Existing && service.Transcript.Count == 0 && notices == 1,
                    "An interrupted journal retry cannot republish a cleared letter");
                string[] fragments = { "看山也看到了","嗯","靠近一点","是不是","有个小尖儿","我想起来了","上回那把勺","弯弯的","很像","你觉得呢？" };
                string multi = String.Join("\n",fragments);
                Check(!CompanionService.BriefLetter("甲\n\n乙") && !CompanionService.BriefLetter(multi + "\n多出来的第十一条") &&
                    service.DeliverLetter(persona, scope, otherPost, multi, ZhihuOfficialClient.PostKey(otherPost.Url), now.AddMinutes(10)) == LetterDelivery.Added,
                    "A deliberate ten-part letter can include one-character messages");
                var group = new CompanionService("重开", dir, account).Transcript;
                Check(group.Select(m => m.Content).SequenceEqual(multi.Split('\n')) && group.All(m => m.Role == "letter") &&
                    group.Take(9).All(t=>t.Sources==null) && group.Last().Sources.Single().Url == otherPost.Url &&
                    notices == 2 && service.GetMemoryNodes(persona.Persona.Id).Count(n => n.Text == multi) == 1 &&
                    service.CountUnreadLetters(false)==1 && !service.CanDeliverLetter(now.AddMinutes(19)) && service.CanDeliverLetter(now.AddMinutes(20)),
                    "All ten bubbles share one attachment, notification, memory, unread badge and cooldown across restart");
                var full = String.Join("\n","甲乙丙丁戊己庚辛壬癸".Select(c=>new string(c,CompanionService.MaxLetterLength)));
                var nextPost = new ZhihuPost { Title="另一张星图", Url="https://zhuanlan.zhihu.com/p/995" };
                Check(CompanionService.LetterDraft(full)==full &&
                    service.DeliverLetter(persona,scope,nextPost,full,ZhihuOfficialClient.PostKey(nextPost.Url),now.AddMinutes(20))==LetterDelivery.Added,
                    "A full-length ten-part letter is accepted without cutting its last part");
                var final = new CompanionService("重开",dir,account);
                Check(final.Transcript.Count==20 && final.Transcript.Last().Content.Length==CompanionService.MaxLetterLength &&
                    final.GetMemoryNodes(persona.Persona.Id).Single(n=>n.Url==nextPost.Url).Text.Length==CompanionService.MaxMemoryText,
                    "Full letter stays in the notebook while its separate memory uses the existing memory budget");
                bool scoped;
                var context=final.Context(CompanionService.ReadState(path).Character(persona.Persona.Id),"最后一句呢？",true,scope,
                    new List<MemoryNode>(),out scoped);
                Check(scoped && context.Last()["content"].Contains(new string('癸',CompanionService.MaxLetterLength)),
                    "Following up on the tenth bubble of a long letter retains its actual final words");
                account.Disconnect();
                Check(service.DeliverLetter(persona, scope, post, body, key, now) == LetterDelivery.Unavailable &&
                    !service.GetMemoryNodes(persona.Persona.Id).Any(n => n.Kind == MemoryKind.Letter), "Scope revoked");
                LetterDuringLookup(Path.Combine(dir, "overlap")).GetAwaiter().GetResult();
                QuietLetters(Path.Combine(dir, "quiet")).GetAwaiter().GetResult();
                Console.WriteLine("Letter timeline passed: legacy, same-day letters, 10-minute bounds, silence, grounded letters and receipts.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetType().FullName + ": " + ex.Message + "\n" + ex.StackTrace);
                Environment.ExitCode = 1;
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        private static async Task LetterDuringLookup(string dir)
        {
            var requested = new TaskCompletionSource<bool>();
            var completeLookup = new TaskCompletionSource<string>();
            var account = new ZhihuAccountService(dir, new ZhihuOfficialClient((uri, key, token) => {
                if (uri.AbsolutePath.EndsWith("/zhihu_search"))
                {
                    requested.SetResult(true);
                    return completeLookup.Task;
                }
                return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
            }));
            var service = new CompanionService("人设", dir, account);
            await account.ConnectAsync("overlap-fixture", CancellationToken.None);
            new DesktopPreferences { SearchGrade=UsageGrade.Quick }.Save(dir);
            DateTime sent = DateTime.UtcNow.Date.AddHours(-1);
            var pending = service.SendAsync("搜知乎 阅读", CancellationToken.None, sent);
            Check(requested.Task == await Task.WhenAny(requested.Task, pending, Task.Delay(5000)), "A real lookup is pending");
            var post = new ZhihuPost { Title = "夜读", Url = "https://www.zhihu.com/question/11/answer/22" };
            DateTime delivered = sent.AddMinutes(10);
            Check(service.DeliverLetter(service.GetReadingPersona(), account.ReadingScope, post, "这句话我想留给你。",
                ZhihuOfficialClient.PostKey(post.Url), delivered) == LetterDelivery.Added, "A letter arrives during the lookup");
            completeLookup.SetResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
            await pending;
            var transcript = new CompanionService("人设", dir, account).Transcript;
            Check(transcript.Select(t => t.Role).SequenceEqual(new[] { "user", "letter", "assistant" }) &&
                transcript[0].SentAtUtc == sent && transcript[1].SentAtUtc == delivered && transcript[2].SentAtUtc > delivered,
                "Slow Zhihu lookup, intervening letter and actual answer retain message order after restart");
        }

        private static async Task QuietLetters(string dir)
        {
            var token = CancellationToken.None;
            var account = new ZhihuAccountService(dir, new ZhihuOfficialClient((uri, credential, ct) =>
                Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
            var service = new CompanionService("人设保持沉默", dir, account);
            string persona = service.ActivePersona.Id;
            DateTime now = DateTime.UtcNow.Date.AddDays(1).AddHours(10);
            int calls = 0;
            int silentReviews = 0;
            string output = "沉默";
            Dictionary<string,object> inputSeen = null;
            Func<ModelTaskProfile,string,string,int,CancellationToken,Task<string>> model = (profile, system, input, budget, ct) => {
                if (system.Contains("【沉默后的感受】")) {
                    silentReviews++;
                    return Task.FromResult("{\"mood\":null,\"rapport\":null}");
                }
                calls++;
                inputSeen = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(input);
                Check(profile.PersonaId == persona && system.Contains("按你自己的人设") &&
                    !input.Contains("https") && budget == ZhihuReadingService.LetterOutputTokens, "Only the bounded persona-aware quiet-letter task uses this model");
                return Task.FromResult(output);
            };
            using (var reader = new ZhihuReadingService(service, () => now, model))
            {
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 0, "Keyless service cannot generate text letters");
                service.SaveProfile(null, "回环验证", "http://127.0.0.1:54991/v1", "quiet-fixture", "", true);
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 0 &&
                    service.Transcript.Count == 0, "Persona alone never triggers an unsolicited draft or model charge");
                const string preference = "以后回复我时先说结论";
                await service.SendAsync("记住：" + preference, token);
                now = now.AddMinutes(10);
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 0, "A way of talking alone cannot become a letter topic");
                await service.SendAsync("记住：我们周末一起看海", token);
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 1 && silentReviews == 1 &&
                    Equals(inputSeen["chat_memory"],"我们周末一起看海"), "With a real shared detail the model may still choose silence");
                now = now.AddMinutes(10).AddTicks(-1);
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 1 && silentReviews == 1, "A declined attempt cannot charge again inside the cooldown");
                now = now.AddTicks(1);
                var original = service.GetMemoryNodes(persona).Single(n => n.Text == "我们周末一起看海");
                output = "还记得上次你说的海。那种蓝，我也想看看。";
                var stale = await reader.PrepareQuietLetterAsync(token);
                Check(stale != null && stale.Entry == null && service.Transcript.Count == 4 && calls == 2 &&
                    Equals(inputSeen["chat_memory"],original.Text) && Equals(inputSeen["interaction_preference"],preference),
                    "A fresh opportunity can use the memory at 10 minutes and does not deliver during drafting");
                service.EditMemory(persona, original.Id, "我们上周提起过夜里的海");
                Check(!reader.MarkShown(stale), "A generated remark about an outdated memory cannot enter chat");
                now = now.AddMinutes(10);
                output = "你上次提到的夜海，我还想着。";
                var prepared = await reader.PrepareQuietLetterAsync(token);
                Check(prepared != null && reader.MarkShown(prepared) && !reader.MarkShown(prepared) &&
                    !service.History.Any(t => t.Role == "letter"), "Source-free letters use the same paired history and exactly-once delivery");
                var sent = service.Transcript.Last();
                var star = service.GetMemoryNodes(persona).Single(n => n.Kind == MemoryKind.Letter);
                Check(sent.Role == "letter" && sent.Content == output && sent.Sources == null && sent.ReadingScope == null && sent.SentAtUtc == now &&
                    star.Text == output && !star.Pinned && !star.NotebookScore.HasValue && star.Url == null && star.Binding == null,
                    "One unscoped chat message and one unscoped star persist without a source");
            }
            await account.ConnectAsync("quiet-first", token);
            var restart = new CompanionService("人设", dir, account);
            var post = new ZhihuPost { Title = "另一个话题", Url = "https://www.zhihu.com/question/631/answer/987" };
            var next = restart.SavePersona(null, "第二人设", "人设二");
            restart.SelectPersona(next);
            Check(restart.DeliverLetter(restart.GetReadingPersona(), account.ReadingScope, post, "这句话我读了两遍。",
                ZhihuOfficialClient.PostKey(post.Url), now.AddMinutes(10).AddTicks(-1)) == LetterDelivery.Withheld &&
                restart.Transcript.Count == 0, "Switching persona, account and restarting cannot bypass shared delivery cooldown");
            now = now.AddMinutes(10);
            Check(restart.DeliverLetter(restart.GetReadingPersona(), account.ReadingScope, post, "这句话我读了两遍。",
                ZhihuOfficialClient.PostKey(post.Url), now) == LetterDelivery.Added, "A second letter may arrive 10 minutes later on the same day");
            restart.SelectPersona(persona);
            Check(restart.Transcript.Last().Content == output, "Changing account leaves quiet letters visible only to their original persona");
            now = now.AddMinutes(10);
            using (var reader = new ZhihuReadingService(restart, () => now, model))
            {
                Check(await reader.PrepareQuietLetterAsync(token) == null && calls == 3,
                    "An exhausted memory, a speech preference and a persona do not trigger another draft");
                // Existing releases generated source-free notes. Keep the old note and receipt readable.
                string path = Path.Combine(dir,"companion.json");
                var json = new JavaScriptSerializer();
                var state = json.Deserialize<CompanionState>(File.ReadAllText(path));
                var owner = state.Character(persona);
                output = "我一直觉得，留白也算一种回答。";
                string oldId = Guid.NewGuid().ToString("N");
                owner.Letters.Add(new ChatLetter { Receipt="aside:" + new string('a',64), Body=output, MemoryId=oldId,
                    SentAtUtc=now, AfterRound=owner.CompletedRounds });
                owner.Memories.Add(new MemoryNode { Id=oldId, Kind=MemoryKind.Letter, Source="知乎娘来信 · 随想", Text=output,
                    Pinned=true, UpdatedUtc=now });
                File.WriteAllText(path,json.Serialize(state));
                var reopened = new CompanionService("占位人设", dir, account);
                Check(reopened.Transcript.Last().Content == output && reopened.Transcript.Last().Sources == null &&
                    reopened.GetMemoryNodes(persona).Any(n => n.Text == output && n.Source == "知乎娘来信 · 随想"),
                    "A legacy persona-only letter and its unscoped star survive reopening");
                restart.ClearHistory();
                now = now.AddMinutes(10);
                var repeat = await reader.PrepareQuietLetterAsync(token);
                Check(repeat == null && calls == 3 && restart.Transcript.Count == 0 && restart.CanDeliverLetter(now),
                    "Clearing chat cannot recycle old notes or consume an opportunity");
            }
        }
    }
}
