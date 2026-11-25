using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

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
                string body = "这颗星让我想起接近日出时的天色。" + new string('星', 333);
                int notices = 0;
                service.LetterDelivered += id => { Check(id == persona.Persona.Id, "Delivery notification identity"); notices++; };
                service.SendAsync("记住：我们周末看海", CancellationToken.None).GetAwaiter().GetResult();
                Check(service.DeliverReadingLetter(persona, scope, post, body, key), "Delivery failed");
                service.SendAsync("记住：我喜欢观星", CancellationToken.None).GetAwaiter().GetResult();
                Check(service.Transcript.Select(t => t.Role).SequenceEqual(new[] {"user","assistant","letter","user","assistant"}),
                    "Letter must stay between two real rounds");
                var delivery = service.Transcript[2];
                Check(delivery.Content == body && delivery.Sources.Single().Url == post.Url && service.History.Count == 4,
                    "Full chat letter and source retained; underlying chat stays paired");
                Check(service.GetMemoryNodes(persona.Persona.Id).Single(n => n.Kind == MemoryKind.Letter).Text.Length <=
                    CompanionService.MaxMemoryText, "The separate star has a bounded copy");
                Check(service.DeliverReadingLetter(persona, scope, post, body, key) && notices == 1, "Retry is idempotent");
                var restart = new CompanionService("人设", dir, account);
                Check(restart.Transcript[2].Content == body, "Durable timeline order");
                service.ClearHistory();
                Check(service.Transcript.Count == 0 && service.GetMemoryNodes(persona.Persona.Id).Any(n => n.Kind == MemoryKind.Letter),
                    "Clearing the transcript preserves the separate star");
                Check(service.DeliverReadingLetter(persona, scope, post, body, key) && service.Transcript.Count == 0 && notices == 1,
                    "An interrupted journal retry cannot republish a cleared letter");
                account.Disconnect();
                Check(!service.DeliverReadingLetter(persona, scope, post, body, key) &&
                    !service.GetMemoryNodes(persona.Persona.Id).Any(n => n.Kind == MemoryKind.Letter), "Scope revoked");
                Console.WriteLine("Letter timeline passed: ordering, full source, independent memory, notification, restart, clear and retry.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
