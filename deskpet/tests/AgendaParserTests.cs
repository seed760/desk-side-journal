using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class AgendaParserTests
    {
        private static readonly DateTimeOffset Wednesday = new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.FromHours(8));
        private const string Example = "领导突然发来消息\n小陈啊 明天那个汇报ppt你准备一下 下班前给我 你那个桌宠项目 有个bug 你修一下 没时间叫同部门的小李去修 美术素材去找隔壁部门的小美做 做好之后你审核一下交给我 下星期一我要看到成果 还有bug修好后不要直接传到github上 先在本地的git上 让项目长的老王看来之后再交";

        private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
        private static AgendaParseResult Local(string s)
        { return AgendaParser.ParseAsync(null, s, Wednesday, CancellationToken.None).GetAwaiter().GetResult(); }
        private static string Time(AgendaDraft d) { return d.Due.Value.ToString("yyyy-MM-dd HH:mm"); }

        private static void ForwardedMessage(AgendaParseResult result)
        {
            Check(result.Items.Count == 3, "One draft per deliverable, got " + String.Join(" / ", result.Items.Select(i => i.Title)));
            var ppt = result.Items.Single(i => i.Title.IndexOf("PPT", StringComparison.OrdinalIgnoreCase) >= 0);
            var bug = result.Items.Single(i => i.Title.IndexOf("Bug", StringComparison.OrdinalIgnoreCase) >= 0);
            var art = result.Items.Single(i => i.Title.Contains("美术"));
            Check(Time(ppt) == "2026-11-26 18:00" && ppt.People.Contains("小陈"), "PPT deadline and assignee");
            Check(!bug.Due.HasValue && bug.People.Contains("小李") && bug.People.Contains("老王") && bug.Project == "桌宠项目" &&
                bug.Notes.Contains("本地") && bug.Notes.Contains("不要直接") && bug.Notes.Contains("github"), "Bug owner, handoff and review constraints retained");
            Check(Time(art) == "2026-11-30 00:00" && art.People.Contains("小美") && art.Notes.Contains("审核") &&
                art.Notes.Contains("隔壁部门"), "Art deadline, roles and acceptance");
        }

        private static object Proposed(string title, string anchor, string day, string clock, string people, string project, string notes)
        { return new { title = title, category = "工作", project = project, people = people, location = "", notes = notes, anchor = anchor, day = day, time = clock }; }

        private static async Task Model()
        {
            var serializer = new JavaScriptSerializer();
            string reply = serializer.Serialize(new { tasks = new[] {
                Proposed("准备汇报 PPT","汇报ppt","明天","下班前","小陈","", ""),
                Proposed("修复 Bug","有个bug","下星期一","","小陈、小李、老王","桌宠项目","检查完成后交付"),
                Proposed("准备美术素材","美术素材","下星期一","","小美、小陈","桌宠项目","隔壁部门小美制作，小陈审核并交回领导") } });
            int calls = 0;
            var result = await AgendaParser.ExtractAsync(Example, Wednesday, CancellationToken.None, (system, input, ct) => {
                calls++;
                var payload = serializer.Deserialize<System.Collections.Generic.Dictionary<string,string>>(input);
                Check(payload.Count == 2 && payload["source"] == Example && payload["reference_date"].StartsWith("2026-11-25"), "Only source and reference date are submitted");
                return Task.FromResult(reply);
            });
            ForwardedMessage(result);
            Check(calls == 1 && result.Notice.Contains("模型已整理"), "One model request, adjacent date corrected");
            string incomplete = serializer.Serialize(new { tasks = new[] { Proposed("准备汇报 PPT","汇报ppt","明天","下班前","小陈","","") } });
            result = await AgendaParser.ExtractAsync(Example, Wednesday, CancellationToken.None, (sys, input, ct) => Task.FromResult(incomplete));
            Check(result.Notice.Contains("改用本机"), "A well-formed response missing two deliverables falls back to full local drafts");
            ForwardedMessage(result);
            result = await AgendaParser.ExtractAsync(Example, Wednesday, CancellationToken.None, (sys, input, ct) => Task.FromResult("[]"));
            Check(result.Notice.Contains("改用本机"), "Unreadable model response goes to local review"); ForwardedMessage(result);
            result = await AgendaParser.ExtractAsync(Example, Wednesday, CancellationToken.None, (sys, input, ct) => Task.FromResult(reply.Replace("下星期一", "下星期三")));
            Check(result.Notice.Contains("改用本机"), "Fabricated due phrase fails closed");
            var lifetime = new CancellationTokenSource();
            try
            {
                await AgendaParser.ExtractAsync(Example, Wednesday, lifetime.Token, (sys, input, ct) => { lifetime.Cancel(); return Task.FromResult(reply); });
                throw new Exception("Cancelled analysis should not produce a preview");
            }
            catch (OperationCanceledException) { }
            finally { lifetime.Dispose(); }
        }

        public static void Main()
        {
            var example = Local(Example);
            ForwardedMessage(example);
            Check(example.Items.Any(i => i.Title == "制作、审核并交付美术素材"), "The local preview names all three art handoff steps.");
            var ordinary = Local("周五下午三点到图书馆和小周复习数学；明天取快递。月底有空再去体检").Items;
            Check(ordinary.Count == 3 && Time(ordinary[0]) == "2026-11-27 15:00" &&
                ordinary[0].Location == "图书馆" && ordinary[0].Category == "学习" && ordinary[0].People == "小周",
                "Free-form time, person, place and category");
            Check(Time(ordinary[1]) == "2026-11-26 00:00" && !ordinary[2].Due.HasValue, "Vague time stays open");
            var dated = Local("12月2日 16:30 到三楼会议室开会").Items;
            Check(dated.Count == 1 && Time(dated[0]) == "2026-12-02 16:30" && dated[0].Location == "三楼会议室", "Absolute date and spaced time prefix");
            Check(!AgendaDates.Read("2月30日 99:99", Wednesday).HasValue, "Invalid calendar date");
            Check(AgendaDates.Read("下周一", Wednesday.AddDays(5)).Value.Day == 7, "Next Monday from a Monday is seven days ahead");
            Model().GetAwaiter().GetResult();
            Console.WriteLine("Agenda parsing passed: forwarded assignments, private model request, local fallback, deadlines, handoffs and cancellation.");
        }
    }
}
