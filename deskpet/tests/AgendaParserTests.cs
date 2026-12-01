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

        private static async Task SharedSchedules()
        {
            var stamp = new DateTimeOffset(2026, 11, 28, 23, 59, 21, TimeSpan.FromHours(8)).AddTicks(1234);
            const string days = "明天和后天的早上10点提醒我", elapsed = "一分钟和两分钟后分别提醒我一次";
            var day1 = new DateTimeOffset(2026, 11, 29, 10, 0, 0, stamp.Offset);
            var json = new JavaScriptSerializer();
            foreach (bool relative in new[] { false, true })
            {
                string source = relative ? elapsed : days;
                DateTimeOffset first = relative ? stamp.AddMinutes(1) : day1;
                DateTimeOffset second = relative ? stamp.AddMinutes(2) : day1.AddDays(1);
                object a = Proposed("定时提醒", "提醒我", relative ? "" : "明天", relative ? "一分钟" : "早上10点", "", "", "");
                object b = Proposed("定时提醒", "提醒我", relative ? "" : "后天", relative ? "两分钟后" : "早上10点", "", "", "");
                foreach (string mode in new[] { "offline", "complete", "omitted", "duplicate", "invalid", "timeout" })
                {
                    int calls = 0;
                    Func<string,string,CancellationToken,Task<string>> model = (system,input,ct) => {
                        calls++;
                        if (mode == "timeout") throw new TimeoutException();
                        if (mode == "invalid") return Task.FromResult("这不是 JSON");
                        return Task.FromResult(json.Serialize(new { tasks = mode == "complete" ? new[] { a, b } :
                            mode == "duplicate" ? new[] { a, a } : new[] { a } }));
                    };
                    var parsed = await AgendaParser.ExtractAsync(source, stamp, CancellationToken.None, mode == "offline" ? null : model);
                    Check(parsed.Items.Select(i => i.Due).SequenceEqual(new DateTimeOffset?[] { first, second }) &&
                        calls == (mode == "offline" ? 0 : 1) && parsed.Notice.Contains(mode == "complete" ? "模型已整理" :
                            mode == "offline" ? "本机" : "改用本机"), "Lost, duplicate or unverified times: " + source + "/" + mode);
                }
            }
            var numbers = await AgendaParser.ParseAsync(null, "提醒我1分钟、2分钟和5分钟后喝水", stamp, CancellationToken.None);
            Check(numbers.Items.All(i => i.Title == "喝水") && numbers.Items.Select(i => i.Due).SequenceEqual(
                new DateTimeOffset?[] { stamp.AddMinutes(1), stamp.AddMinutes(2), stamp.AddMinutes(5) }), "Shared action and Arabic durations");
            var prefixed = await AgendaParser.ParseAsync(null, "提醒我明天和后天早上10点喝水", stamp, CancellationToken.None);
            Check(prefixed.Items.Count == 2 && prefixed.Items.All(i => i.Title == "喝水") && prefixed.Items.Last().Due == day1.AddDays(1),
                "Leading reminder verb keeps the following shared action");
            var clocks = await AgendaParser.ParseAsync(null, "明天上午九点和下午三点提醒我吃药", stamp, CancellationToken.None);
            Check(clocks.Items.All(i => i.Title == "吃药") && clocks.Items.Select(i => i.Due).SequenceEqual(
                new DateTimeOffset?[] { day1.AddHours(-1), day1.AddHours(5) }), "Two clocks share a day but keep their periods");
            var mixed = await AgendaParser.ParseAsync(null, "明天和后天的早上10点提醒我喝水；五分钟后取快递", stamp, CancellationToken.None);
            Check(mixed.Items.Count == 3 && mixed.Items[0].Title == "喝水" && mixed.Items[1].Due == day1.AddDays(1) &&
                mixed.Items[2].Title == "取快递" && mixed.Items[2].Due == stamp.AddMinutes(5), "A neighbouring action stays independent");
            var separate = await AgendaParser.ParseAsync(null, "明天上午十点交报告，后天下午三点开会", stamp, CancellationToken.None);
            Check(separate.Items.Count == 2 && separate.Items[0].Title.Contains("交报告") && separate.Items[0].Due == day1 &&
                separate.Items[1].Title.Contains("开会") && separate.Items[1].Due == day1.AddDays(1).AddHours(5),
                "Separate actions retain their own dates and clocks");
            foreach (bool swapped in new[] { true, false })
            {
                var wrongTimes = json.Serialize(new { tasks = new[] {
                    Proposed("提交月报", "交报告", swapped ? "后天" : "", swapped ? "下午三点" : "", "", "", ""),
                    Proposed("部门例会", "开会", swapped ? "明天" : "后天", swapped ? "上午十点" : "下午三点", "", "", "") } });
                var corrected = await AgendaParser.ExtractAsync("明天上午十点交报告，后天下午三点开会", stamp,
                    CancellationToken.None, (sys, input, ct) => Task.FromResult(wrongTimes));
                Check(corrected.Items.Single(i => i.Title == "提交月报").Due == day1 &&
                    corrected.Items.Single(i => i.Title == "部门例会").Due == day1.AddDays(1).AddHours(5),
                    swapped ? "Swapped timestamps return to their own clauses" : "An omitted timestamp is restored without losing the model titles");
            }
            var stages = json.Serialize(new { tasks = new[] {
                Proposed("交付 PPT", "交付PPT", "明天", "下午三点", "", "", "") } });
            var reviewed = await AgendaParser.ExtractAsync("明天上午九点开始整理下午三点交付PPT", stamp,
                CancellationToken.None, (sys, input, ct) => Task.FromResult(stages));
            Check(reviewed.Items.Single().Due == day1.AddHours(5), "A deadline quoted from two clocks in one passage wins over its start time");
        }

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
                Check(payload.Count == 3 && payload["source"] == Example && payload["reference_date"].StartsWith("2026-11-25") &&
                    payload["time_zone"] == "北京时间 UTC+8", "Only source, reference date and its explicit time zone are submitted");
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
            string conditional = serializer.Serialize(new { tasks = new[] {
                Proposed("打电话", "给我打电话", "", "三分钟后", "", "", "") } });
            result = await AgendaParser.ExtractAsync("开会结束三分钟后给我打电话", Wednesday, CancellationToken.None,
                (sys,input,ct) => Task.FromResult(conditional));
            Check(!result.Items.Single().Due.HasValue, "A model quote keeps its original time anchor.");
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
            var instant = Wednesday.AddHours(14).AddMinutes(58).AddSeconds(23);
            string directory = Path.Combine(Path.GetTempPath(), "ZhihuPet-elapsed-" + Guid.NewGuid().ToString("N"));
            try {
                var store = new AgendaStore(directory);
                var abroad = new DateTimeOffset(2026,11,30,8,20,0,TimeSpan.FromHours(-8));
                var expected = new DateTimeOffset(2026,12,2,9,0,0,TimeSpan.FromHours(8));
                Check(AgendaDates.Read("明天上午九点",abroad) == expected &&
                    AgendaDates.Read("明天上午九点",abroad.ToUniversalTime()) == expected &&
                    AgendaDates.Read("三分钟后",abroad).Value.Offset == TimeSpan.FromHours(8),
                    "Relative calendar dates, durations and display offsets all use Beijing time regardless of caller's zone");
                string requestDate = null;
                var boundary = AgendaParser.ExtractAsync("明天上午九点整理资料",abroad,CancellationToken.None,
                    (sys, input, ct) => { requestDate = input; return Task.FromResult("{}"); }).GetAwaiter().GetResult();
                Check(requestDate != null && requestDate.Contains("2026-12-01") && requestDate.Contains("UTC+8") &&
                    boundary.Items.Single().Due == expected, "Model and offline interpretations use the same reference date across month boundaries");
                var draft = AgendaParser.ExtractAsync("提醒我3分钟后看电脑", instant, CancellationToken.None,
                    (s,u,c) => { throw new Exception("Direct countdown must work without using model tokens."); }).GetAwaiter().GetResult().Items.Single();
                Check(draft.Title == "看电脑" && draft.Due == instant.AddMinutes(3), "Countdown keeps seconds and crosses midnight.");
                var meeting = Local("提醒我三分钟后到图书馆和小周复习数学").Items.Single();
                Check(meeting.Category == "学习" && meeting.People == "小周" && meeting.Location == "图书馆",
                    "Offline countdown keeps the assignment's people, place and category.");
                store.AddRange(new[] { draft }, instant.AddSeconds(17));
                var alerts = new System.Collections.Generic.List<AgendaItem>();
                store.Advance(instant.AddMinutes(3).AddTicks(-1), alerts);
                Check(alerts.Count == 0, "Saving the draft does not restart its countdown or announce an earlier stage.");
                new AgendaStore(directory).Advance(instant.AddMinutes(3), alerts);
                Check(alerts.Count == 1 && alerts[0].AutoClosed && alerts[0].NoticeHours == 0, "A reopened store delivers the actual due reminder.");
                Check(Local("三分钟后提醒我看电脑").Items.Single().Due == Wednesday.AddMinutes(3) &&
                    AgendaDates.Read("一个半小时后", instant) == instant.AddMinutes(90) &&
                    AgendaDates.Read("半小时后", instant) == instant.AddMinutes(30) &&
                    AgendaDates.Read("1小时15分钟后", instant) == instant.AddMinutes(75), "Chinese, decimal fractions expressed in words and compound durations.");
                var two = Local("三分钟后喝水；十分钟后看电脑").Items;
                Check(two.Count == 2 && two[0].Due == Wednesday.AddMinutes(3) && two[1].Due == Wednesday.AddMinutes(10),
                    "Separate countdowns keep distinct actions and deadlines.");
                Check(!Local("开会结束三分钟后给我打电话").Items.Single().Due.HasValue,
                    "An unknown external event is not the current time.");
            } finally { if (Directory.Exists(directory)) Directory.Delete(directory,true); }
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
            SharedSchedules().GetAwaiter().GetResult();
            Console.WriteLine("Agenda parsing passed: shared days, clocks and countdowns, model coverage, local fallback, deadlines, handoffs and cancellation.");
        }
    }
}
