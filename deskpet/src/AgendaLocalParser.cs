using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class AgendaLocalParser
    {
        // Split clauses first, then attach hand-off instructions and time-only clauses to their task.
        private static readonly Regex Parts = new Regex(@"[^。；;，,！？!？\r\n]+?(?=[。；;，,！？!？\r\n]|\s+(?:[\u3400-\u9fff])|$)");
        private static readonly Regex Topic = new Regex(@"(?<slides>汇报\s*PPT|PPT|幻灯片)|(?<bug>bug|缺陷|程序错误)|(?<art>美术素材|美术资源|插画素材|设计素材)", RegexOptions.IgnoreCase);
        private static readonly Regex ProjectName = new Regex(@"(?<name>[\u3400-\u9fffA-Za-z0-9]{1,12}项目)");
        private static readonly Regex Names = new Regex(@"[小老][\u3400-\u9fff](?=[啊呀去来在做给把和到修负处审看帮要的同或开核复一交取见、，。\s]|$)");
        private static readonly Regex Address = new Regex(@"^\s*(?<person>(?:小|老)[\u3400-\u9fff])(?:啊|呀|同学|[，,：:\s])");
        private static readonly Regex FollowUp = new Regex(@"^(?:你(?:修|准备|负责|审核)|没时间|来不及|有空|如果|做好|完成后|之后|然后|记得|先在|先让|不要|别直接|让.+(?:看|审)|交给|给我|再交|否则|由|请他|请她)");
        private static readonly Regex Objective = new Regex(@"(?:开会|会议|见面|交(?:方案|作业|材料|报告)|提交|整理|写|取快递|取件|买|采购|复习|上课|考试|去.+(?:接|见)|开药|还书|打球|预约|体检|列清单|发送|准备)");
        private static readonly Regex Places = new Regex(@"(?:在|到|去|地点[：:为]?)(?<place>[A-Za-z0-9\u3400-\u9fff·-]{0,15}?(?:会议室|图书馆|办公室|教室|体育馆|食堂|车站|医院|礼堂|公园|咖啡馆|超市|操场)[A-Za-z0-9-]*)");

        private sealed class Group
        {
            internal string Key, Project;
            internal readonly List<string> Clauses = new List<string>();
            internal List<AgendaDraft> Scheduled;
        }

        internal static List<AgendaDraft> Extract(string source, DateTimeOffset reference)
        {
            var groups = new List<Group>();
            string raw = source;
            source = Regex.Replace(source, @"^\s*(?:领导|老师|同事|老板|朋友)(?:突然)?(?:发来|发了)(?:一条)?消息[：:\s]+", "");
            var greeting = Address.Match(source);
            if (greeting.Success) source = source.Substring(greeting.Length);
            string owner = greeting.Groups["person"].Value;
            var whole = Scheduled(source, reference, owner);
            if (whole != null) return whole;
            var projectPhrase = ProjectName.Match(source);
            string project = projectPhrase.Success ? Regex.Replace(projectPhrase.Value, @"^(?:你那个|咱们的|我们的|这个|那个|关于|负责的)", "") : null;
            Group current = null;
            bool pendingHeading = false;
            foreach (Match part in Parts.Matches(source))
            {
                string clause = part.Value.Trim();
                if (clause.Length == 0) continue;
                var scheduled = Scheduled(clause, reference, owner);
                if (scheduled != null)
                {
                    groups.Add(new Group { Scheduled = scheduled });
                    current = null;
                    pendingHeading = false;
                    continue;
                }
                var signal = Topic.Match(clause);
                string key = signal.Groups["slides"].Success ? "slides" : signal.Groups["bug"].Success ? "bug" : signal.Groups["art"].Success ? "art" : null;
                if (key == null && project != null && clause.EndsWith(project, StringComparison.Ordinal) && clause.Length <= project.Length + 5)
                { pendingHeading = true; continue; }
                DateTimeOffset elapsed; string action;
                bool timedAction = (AgendaDates.ElapsedReminder(clause, reference, out elapsed, out action) && action.Length > 0) ||
                    (AgendaDates.MentionsTime(clause) && Regex.IsMatch(clause, @"提醒(?:一下我|我)?\s*[^\s]"));
                bool continuation = !timedAction && (FollowUp.IsMatch(clause) || (AgendaDates.MentionsTime(clause) && !Objective.IsMatch(clause) && !signal.Success));
                if (key != null)
                {
                    if (current == null || current.Key != key || (!ContinuationTopic(clause) && AgendaDates.MentionsTime(clause)))
                    {
                        // A reference back to a previous deliverable can carry a later review constraint.
                        current = ContinuationTopic(clause) ? groups.LastOrDefault(g => g.Key == key) : null;
                        if (current == null) { current = new Group { Key = key }; groups.Add(current); }
                    }
                }
                else if (current == null || (!continuation && (timedAction || (!TimePrefix(current) && (Objective.IsMatch(clause) || IsNewSentence(part, source))))))
                { current = new Group(); groups.Add(current); }
                if (pendingHeading || (project != null && clause.Contains(project))) current.Project = project;
                else if (key == "art" && current.Project == null && groups.Any(g => g.Project == project)) current.Project = project;
                pendingHeading = false;
                current.Clauses.Add(clause);
            }
            if (groups.Count == 0) groups.Add(new Group { Clauses = { raw.Trim() } });
            return groups.SelectMany(g => g.Scheduled ?? new List<AgendaDraft> { Make(g, reference, owner) }).ToList();
        }

        private static List<AgendaDraft> Scheduled(string source, DateTimeOffset reference, string owner)
        {
            string action;
            var times = AgendaDates.SharedTimes(source, reference, out action);
            if (times == null) return null;
            return times.Select(time => {
                var draft = Make(new Group { Clauses = { action } }, reference, owner);
                draft.Notes = source;
                draft.Due = time.Value;
                draft.ScheduleTime = time.Key;
                return draft;
            }).ToList();
        }

        private static bool IsNewSentence(Match part, string text)
        { return part.Index > 0 && "。；;\r\n！？!?".Contains(text[part.Index - 1]); }

        private static bool TimePrefix(Group group)
        { return group.Key == null && group.Clauses.Count == 1 && group.Clauses[0].Length <= 18 &&
            AgendaDates.MentionsTime(group.Clauses[0]) && !Objective.IsMatch(group.Clauses[0]); }

        private static bool ContinuationTopic(string clause)
        { return Regex.IsMatch(clause, @"修好后|修完后|完成后|做好后|提交前|改好后|不要直接|别直接"); }

        // Grouping is conservative. Use only a unique, recognizable deliverable to disambiguate a date
        // from a neighbouring assignment; free-form tasks continue to use the model's quoted anchor.
        internal static bool IsDeliverable(string title) { return Topic.IsMatch(title); }

        internal static AgendaDraft FindEvidence(string title, string anchor, List<AgendaDraft> local)
        {
            var exact = local.Where(i => (i.Notes.Length == 0 ? i.Title : i.Notes).IndexOf(anchor, StringComparison.Ordinal) >= 0).Take(2).ToArray();
            var match = Topic.Match(title);
            if (!match.Success) return exact.Length == 1 ? exact[0] : null;
            string kind = match.Groups["bug"].Success ? "bug" : match.Groups["slides"].Success ? "slides" : "art";
            if (exact.Length == 1 && Topic.Match(exact[0].Title).Groups[kind].Success) return exact[0];
            var choices = local.Where(i => Topic.Match(i.Title).Groups[kind].Success).Take(2).ToArray();
            return choices.Length == 1 ? choices[0] : null;
        }

        private static AgendaDraft Make(Group group, DateTimeOffset reference, string owner)
        {
            string original = String.Join("，", group.Clauses);
            string title;
            switch (group.Key)
            {
                case "slides": title = original.Contains("汇报") ? "准备汇报 PPT" : "准备幻灯片"; break;
                case "bug": title = (Regex.IsMatch(original, "修|排查|解决|改好") ? "修复" : "跟进") + (group.Project ?? "") + " Bug"; break;
                case "art":
                    bool review = Regex.IsMatch(original, "审核|审阅|检查");
                    bool handoff = Regex.IsMatch(original, "交给|交付|交回");
                    string steps = review && handoff ? "制作、审核并交付" : review ? "制作并审核" : handoff ? "制作并交付" : "制作";
                    title = steps + "美术素材";
                    break;
                default:
                    DateTimeOffset elapsed; string action;
                    title = AgendaDates.ElapsedReminder(original, reference, out elapsed, out action) && action.Length > 0 ? action : original;
                    if (title.Length > 110) title = title.Substring(0,110) + "…";
                    break;
            }
            var people = Names.Matches(original).Cast<Match>().Select(m => m.Value).Distinct().ToList();
            if (owner.Length > 0 && !people.Contains(owner)) people.Insert(0, owner);
            if (Regex.IsMatch(original, "给我|我要看到") && !people.Contains("发信人")) people.Add("发信人");
            var location = Places.Match(original);
            string category = group.Key != null || Regex.IsMatch(original, "会议|开会|同事|客户|汇报|方案") ? "工作" :
                Regex.IsMatch(original, "作业|复习|考试|课程|上课|课本|背单词") ? "学习" :
                Regex.IsMatch(original, "快递|买|体检|医院|超市|打球|取件|还书") ? "生活" : "待分类";
            return new AgendaDraft { Title = title, Category = category, Project = group.Project ?? "",
                People = String.Join("、", people), Location = location.Groups["place"].Value,
                Notes = original == title ? "" : original, Due = AgendaDates.Read(original, reference) };
        }
    }
}
