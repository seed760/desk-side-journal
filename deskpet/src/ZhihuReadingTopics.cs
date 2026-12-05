using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed class ReadingTopic
    {
        internal string Query, Source;
        internal string ProfileSource, ActivitySource;
        internal bool Personal;
        internal string Reason { get { return Source + " · " + Query; } }
    }

    internal static class ZhihuReadingTopics
    {
        // Only share short topic labels with the search API. Chat and persona prose
        // stay on the device. Saved titles already originate from this same source.
        private static readonly string[][] Vocabulary = {
            new[] {"游戏", "游戏", "通关", "关卡", "速通"}, new[] {"美食", "美食", "做饭", "烘焙", "热乎东西", "料理"},
            new[] {"天文", "天文", "星空", "星系", "观星"}, new[] {"摄影", "摄影", "相机", "拍照"},
            new[] {"画画", "画画", "绘画", "水彩", "插画"}, new[] {"野生动物", "野生动物", "动物观察", "观鸟"},
            new[] {"园艺", "园艺", "植物", "种花", "种菜"}, new[] {"音乐", "音乐", "吉他", "钢琴", "唱歌"},
            new[] {"数学", "数学", "几何", "数论"}, new[] {"物理", "物理", "力学", "量子"},
            new[] {"编程", "编程", "写代码", "程序设计"}, new[] {"人工智能", "人工智能", "机器学习", "大模型"},
            new[] {"AI创作", "AI创作", "AI 创作", "AI编程", "AI 编程", "GPT", "Claude", "生成式AI", "生成式 AI"},
            new[] {"手工", "手工", "编织", "陶艺"}, new[] {"文学", "文学", "诗歌", "小说"},
            new[] {"历史", "历史", "考古", "文物"}, new[] {"电影", "电影", "影评", "导演"},
            new[] {"运动", "运动", "跑步", "骑行", "健身"}, new[] {"登山", "登山", "远足", "徒步"},
            new[] {"学习方法", "学习方法", "笔记方法", "复习方法"}, new[] {"建筑", "建筑", "园林"},
            new[] {"自然观察", "自然观察", "生物观察", "博物学"}, new[] {"地理", "地理", "地质", "地貌"}
        };
        private static readonly Regex NamedInterest = new Regex(
            @"(?:喜欢|热爱|爱好[是：:]?|对|着迷于|兴趣[是：:])(?:研究|了解|学习|玩|看|听)?\s*([\u4e00-\u9fffA-Za-z][\u4e00-\u9fffA-Za-z ]{0,11}?)(?:很?感兴趣|[。，、,；;\r\n！!。]|$)");

        internal static List<ReadingTopic> Make(ReadingPersonaSnapshot persona, List<ZhihuPost> favorites)
        {
            var personal = new List<ReadingTopic>();
            var saved = new List<ReadingTopic>();
            var memories = new List<ReadingTopic>();
            string prompt = Regex.Split(persona.Persona.Prompt, @"(?m)^#{1,6}\s*[^\r\n]*(?:对白|对话|示例|例子)")[0];
            foreach (string line in Regex.Split(prompt, @"[。！？\n]"))
                if (Regex.IsMatch(line, @"喜欢|热爱|兴趣|爱好|痴迷|擅长|着迷|研究|很在意"))
                    AddInterests(personal, line, "我的人设", true);
            foreach (var node in persona.Memory.Where(n => (n.Kind == MemoryKind.Interest || n.LearningKind == "focus") &&
                !CompanionService.IsInteractionPreference(n))
                .OrderByDescending(n => n.Strength).Take(12))
            {
                string source = node.LearningKind == "focus" ? "主人的近期关注" : "主人的兴趣";
                string term = (node.Topic ?? "").Trim();
                if (term.Length >= 2 && term.Length <= 12 && Regex.IsMatch(term, @"\A[\u3400-\u9fffA-Za-z][\u3400-\u9fffA-Za-z0-9 +#.-]*\z") &&
                    !Regex.IsMatch(term, @"\d{4,}") &&
                    !Regex.IsMatch(term, "电话|住址|账号|密码|密钥|邮箱|身份证|家庭地址"))
                    Add(memories, term, source, true);
                else if (term.Length == 0)
                    AddInterests(memories, node.Text, source, true);
                else
                    AddInterests(memories, term, source, false);
            }
            foreach (var p in favorites.Take(16))
            {
                int before = saved.Count;
                AddInterests(saved, p.Title, "主人的收藏", false);
                if (before == saved.Count && p.Title.Length >= 2 && p.Title.Length <= 36 && !p.Title.Any(Char.IsControl))
                    Add(saved, p.Title, "主人的收藏", false);
            }
            foreach (var topic in saved) topic.ProfileSource = "favorites";
            // Interleave sources before topic rotation so a long list of saved posts
            // cannot crowd out the character's own preferences or remembered interests.
            var result = new List<ReadingTopic>();
            for (int i = 0; i < 8; i++)
                foreach (var list in new[] { personal, saved, memories })
                    if (i < list.Count && !result.Any(t => t.Query.Equals(list[i].Query, StringComparison.OrdinalIgnoreCase)))
                        result.Add(list[i]);
            if (result.Count == 0)
                foreach (var topic in new[] { "自然观察", "生活科普", "学习方法" }) Add(result, topic, "随手翻翻", false);
            // Offer at most one side topic from an actual reading memory, after all
            // primary signals. Its presence alone never increases retention scores.
            const string prefix = "读到的知乎摘要 · ";
            foreach (var node in persona.Memory.Where(n => n.Kind == MemoryKind.Reading && n.Strength >= 0.5 &&
                (n.ReadAccess == null || n.ReadAccess.PublicReading) &&
                n.Source != null && n.Source.StartsWith(prefix, StringComparison.Ordinal)).OrderByDescending(n => n.Strength).Take(6))
            {
                string title = node.Source.Substring(prefix.Length);
                var topic = Vocabulary.FirstOrDefault(g => g.Skip(1).Any(word => title.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) &&
                    !result.Any(t => String.Equals(t.Query, g[0], StringComparison.OrdinalIgnoreCase)));
                if (topic == null) continue;
                Add(result, topic[0], "我记过的帖子", false);
                break;
            }
            return result;
        }

        private static void AddInterests(List<ReadingTopic> list, string text, string source, bool personal)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            foreach (var group in Vocabulary)
                if (group.Skip(1).Any(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) &&
                    !group.Skip(1).Any(word => Regex.IsMatch(text, "(?:不喜欢|不爱|讨厌|对.{0,2}没兴趣).{0,3}" + Regex.Escape(word))))
                    Add(list, group[0], source, personal);
            if (!personal) return;
            foreach (Match m in NamedInterest.Matches(text))
            {
                string term = m.Groups[1].Value.Trim();
                if ((m.Index > 0 && "不没".Contains(text[m.Index - 1])) ||
                    term.Length < 2 || term.Length > 10 || Regex.IsMatch(term, "[我你他她它的为什么怎样说]") ||
                    Vocabulary.Any(g => g.Any(term.Contains))) continue;
                Add(list, term, source, true);
            }
        }

        private static void Add(List<ReadingTopic> list, string query, string source, bool personal)
        {
            if (!list.Any(t => t.Query.Equals(query, StringComparison.OrdinalIgnoreCase)))
                list.Add(new ReadingTopic { Query = query, Source = source, Personal = personal });
        }

        internal static int Affinity(ZhihuPost post, IEnumerable<ReadingTopic> topics)
        {
            int score = 0;
            foreach (string term in topics.Where(t => t.Personal).Select(t => t.Query).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var terms = Vocabulary.FirstOrDefault(g => g[0] == term) ?? new[] { term };
                if (terms.Any(t => post.Title.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)) score += 2;
                if (terms.Any(t => post.Summary.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)) score++;
            }
            return score;
        }
    }
}
