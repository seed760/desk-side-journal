using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class WorkshopRule
    {
        public string Guidance { get; set; }
        public string Sample { get; set; }
        public string Origin { get; set; }
        public bool Enabled { get; set; }
    }

    internal sealed class VoiceScene
    {
        internal readonly string Key, Label, Line, Condition;
        internal VoiceScene(string key, string label, string line, string condition)
        { Key = key; Label = label; Line = line; Condition = condition; }
        public override string ToString() { return Label; }
    }

    internal static class VoiceWorkshop
    {
        internal static readonly VoiceScene[] Scenes = {
            new VoiceScene("choice", "请她选一个", "湖蓝和墨绿两张封面，只让你留一张，你留哪个？", "每个候选都亲自选定一种，直接说出保留的颜色。可以说一句缘由，不把选择交还给对方。"),
            new VoiceScene("correction", "听错了，改个口", "刚才说漏字的是我，不是原帖作者。", "对方纠正你误解的细节"),
            new VoiceScene("post", "一起聊原帖", "作者说旧封面更好认，你认同这个理由吗？", "和对方讨论实际选中的知乎帖子"),
            new VoiceScene("listen", "听她讲一件事", "汇报翻错页了。偏偏是我练了好多遍的那页。", "对方在吐槽或希望有人听"),
            new VoiceScene("help", "一起办正事", "明晚交报告，剩两页还没写，先做什么好？", "对方主动要做法、解释或步骤"),
            new VoiceScene("closing", "说到这里", "我讲完了。今天先不复盘啦。", "对方想停一停或结束当前话题"),
            new VoiceScene("letter", "临时寄一封信", "朋友上次说午休要去给窗边的薄荷换盆。你们约好之后再聊。", "给对方写一封本来就适合寄出的主动来信")
        };
        internal static VoiceScene Scene(string key)
        {
            var value = Scenes.FirstOrDefault(s => s.Key == key);
            if (value == null) throw new ArgumentException("请重新选择试演场景。");
            return value;
        }

        // Only offer a saved habit in a plausible scene. The chat model can leave it unused.
        private static readonly Regex Quotes = new Regex("「[^」]*」|『[^』]*』|“[^”]*”|‘[^’]*’|\"[^\"\r\n]*\"");
        private static readonly Regex LiteralOutput = new Regex(@"原样|原封不动|逐字|(?:只|仅)(?:回|说|给|输出|列出|要答案)|一字不改|代码块|`{3}|~{3}|严格按|固定格式|JSON", RegexOptions.IgnoreCase);
        private static string SceneFor(string input, bool sharedPost)
        {
            string text = Quotes.Replace(input ?? "", "");
            if (Regex.IsMatch(text, "你(?:刚才)?(?:说反|理解反|听错|理解错|搞错|搞反|说错)|我(?:刚才)?(?:指的|说的)是|我不是那个意思|不是.{0,12}是我|刚才.{1,16}是我[，, ]+不是|你弄反")) return "correction";
            if (Regex.IsMatch(text, "不想复盘|先不复盘|晚安|不想再聊|今天不想聊|改天再聊|先说到这|先聊到这|想静一静")) return "closing";
            if (Regex.IsMatch(text, "怎么(?:做|弄|改|办|写|修|提交|准备|排查|解决|算|用)|(?:帮我|教我)(?:看|排|写|算|改|分析|做|整理|准备)|步骤|给.{0,3}(?:做法|建议)|先做什么|讲讲原理|(?:什么|哪些|列出|说说|给我)(?:证据|依据)")) return "help";
            if (sharedPost) return "post";
            if (Regex.IsMatch(text, "(?:你|会|要|只|该|更想)(?:想|来|会|只能|更喜欢)?(?:选|留|挑)哪|(?:^|[，,；; ])(?:选|留|挑)哪个|挑一个|选一个|二选一|你更喜欢哪|替我选")) return "choice";
            if (Regex.IsMatch(text, "我(?:想|只是想)?(?:吐槽|抱怨|发牢骚)|我.{0,6}(?:难受|不甘心|委屈|沮丧)|偏偏是我|听我(?:说|讲)|我今天搞砸了")) return "listen";
            return null;
        }

        internal static string ForChat(StoredPersona owner, string input, bool sharedPost, string lastOwnMessage)
        {
            if (owner.VoiceRules == null || owner.VoiceRules.Count == 0 || LiteralOutput.IsMatch(input)) return "";
            string scene = SceneFor(input,sharedPost);
            // A short follow-up can continue a request made one turn ago. Supply only
            // the approved habit, never the rehearsal or private material as evidence.
            if (scene == null && input.Length <= 24 && !String.IsNullOrEmpty(lastOwnMessage) &&
                !Quotes.IsMatch(input) && !Quotes.IsMatch(lastOwnMessage) && !LiteralOutput.IsMatch(lastOwnMessage))
                scene = SceneFor(lastOwnMessage,false);
            return Hint(owner,scene);
        }

        internal sealed class Suggestion
        {
            internal readonly string Key, SceneKey, Guidance;
            internal readonly Regex Feedback;
            internal Suggestion(string key, string scene, string guidance, string pattern)
            { Key = key; SceneKey = scene; Guidance = guidance; Feedback = new Regex(pattern); }
        }
        internal static readonly Suggestion[] Suggestions = {
            new Suggestion("less-questions", "listen", "我吐槽时，接住我说的那件小事，让我自己决定还要不要往下聊。",
                @"(?:你|可你|不过你).{0,4}(?:又|总|一直|老是|别再).{0,4}(?:追问|连问|一连问|反问)|(?:别|不要)(?:一直|老是|连续|每句都)(?:问|追问|反问)"),
            new Suggestion("answer-first", "help", "说正事时先给结论，接着再用需要的篇幅说明理由。",
                @"(?:你|请你|麻烦你).{0,6}(?:先说|先给我|先讲|先告诉我)(?:结论|重点)|(?:回答|答复|回复|解释).{0,4}先(?:说|给我?|讲)(?:结论|重点)"),
            new Suggestion("take-a-side", "choice", "我请你选时直接说出你的选择，用一个细节说明理由。",
                @"(?:你|请你|麻烦你).{0,6}(?:直接选|替我选|帮我选)(?:一个|一种)|(?:你|请你).{0,4}(?:别|不要)(?:把)?两个都(?:夸|选)")
        };
        internal static string[] FeedbackSources(StoredPersona owner, Suggestion suggestion)
        {
            var evidence = new List<string>();
            var turns = owner.Turns;
            for (int i = turns.Count - 2; i >= 0 && evidence.Count < 2; i -= 2)
            {
                var entry = turns[i]; var answer = turns[i+1];
                string text = entry.Content ?? "";
                if (text.Length > 140 || entry.ForwardedQuote || entry.ExcludeFromContext || answer.ExcludeFromContext ||
                    entry.PictureId != null || entry.DiscussionExcerpt != null || answer.ReadingScope != null || answer.ProfilePermissions != null ||
                    (answer.Sources != null && answer.Sources.Count > 0)) continue;
                string own = Quotes.Replace(text,"");
                if (Regex.IsMatch(own, @"今天|这次|现在|暂时|这一次|今晚|这回|别人|作者|朋友说|同学说|比如|如果|假设|以后|今后|密码|密钥|验证码|https?://|[？?]")) continue;
                if (suggestion.Feedback.IsMatch(own)) evidence.Add(text);
            }
            return evidence.ToArray();
        }

        internal static string Hint(StoredPersona owner, string sceneKey)
        {
            WorkshopRule rule;
            if (sceneKey == null || owner.VoiceRules == null || !owner.VoiceRules.TryGetValue(sceneKey, out rule) ||
                rule == null || !rule.Enabled || String.IsNullOrWhiteSpace(rule.Guidance)) return "";
            return "\n【本场景已确认的表达习惯】前后文仍属于这个场景、也合对方这句话的意思时，才可以用这条习惯。换了话题或换了要求就放下。\n" +
                new JavaScriptSerializer().Serialize(new { scene = Scene(sceneKey).Label, style = rule.Guidance });
        }

        internal sealed class Option
        {
            public string line { get; set; }
            public string habit { get; set; }
        }
        private sealed class Response { public Option[] options { get; set; } }
        internal static Option[] ParseOptions(string raw)
        {
            string text = (raw ?? "").Trim();
            text = Regex.Replace(text, @"\A`{3}(?:json)?\s*([\s\S]+?)\s*`{3}\z", "$1", RegexOptions.IgnoreCase);
            const string failure = "模型没有给出三种完整且不同的说法，可以重新试演或自己写一句。";
            if (text.Length > 4000 || !text.StartsWith("{") || !text.EndsWith("}")) throw new InvalidDataException(failure);
            Response parsed;
            try { parsed = new JavaScriptSerializer { RecursionLimit = 6 }.Deserialize<Response>(text); }
            catch (ArgumentException) { throw new InvalidDataException(failure); }
            catch (InvalidOperationException) { throw new InvalidDataException(failure); }
            if (parsed == null || parsed.options == null || parsed.options.Length != 3) throw new InvalidDataException(failure);
            var lines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var habits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Option o in parsed.options)
            {
                if (o == null || String.IsNullOrWhiteSpace(o.line) || String.IsNullOrWhiteSpace(o.habit)) throw new InvalidDataException(failure);
                o.line = o.line.Trim(); o.habit = o.habit.Trim();
                string words = Regex.Replace(o.line, @"[\s\p{P}]", "");
                string idea = Regex.Replace(o.habit, @"[\s\p{P}]", "");
                if (o.line.Length > 180 || o.habit.Length > 160 ||
                    words.Length == 0 || idea.Length == 0 || !lines.Add(words) || !habits.Add(idea)) throw new InvalidDataException(failure);
            }
            return parsed.options;
        }
    }

    public sealed partial class CompanionService
    {
        internal WorkshopRule WorkshopRuleFor(string personaId, string sceneKey)
        {
            VoiceWorkshop.Scene(sceneKey);
            return Access(s => {
                var owner = s.Character(personaId);
                WorkshopRule rule;
                return owner.VoiceRules != null && owner.VoiceRules.TryGetValue(sceneKey, out rule) ? rule : null;
            });
        }

        internal void SaveWorkshopRule(string personaId, string sceneKey, string guidance, string sample, bool enabled, string origin = "用户自写")
        {
            VoiceWorkshop.Scene(sceneKey);
            guidance = Required(guidance, "表达习惯", 160);
            sample = String.IsNullOrWhiteSpace(sample) ? "" : Required(sample, "试演样句", 180);
            Access(s => {
                var owner = s.Character(personaId);
                if (owner.VoiceRules == null) owner.VoiceRules = new Dictionary<string,WorkshopRule>();
                owner.VoiceRules[sceneKey] = new WorkshopRule { Guidance = guidance, Sample = sample, Enabled = enabled, Origin = origin };
                if (s.PersonaId == personaId) { s.ConversationRevision++; s.PersonaRevision++; }
                return true;
            }, true);
        }

        internal void RemoveWorkshopRule(string personaId, string sceneKey)
        {
            VoiceWorkshop.Scene(sceneKey);
            Access(s => {
                var owner = s.Character(personaId);
                WorkshopRule old;
                if (owner.VoiceRules == null || !owner.VoiceRules.TryGetValue(sceneKey, out old)) return false;
                if (old != null && old.Origin == "聊天反馈")
                    foreach (var suggestion in VoiceWorkshop.Suggestions.Where(sg => sg.SceneKey == sceneKey))
                        DismissSuggestion(owner, suggestion.Key);
                bool removed = owner.VoiceRules.Remove(sceneKey);
                if (removed && s.PersonaId == personaId) { s.ConversationRevision++; s.PersonaRevision++; }
                return removed;
            }, true, removed => removed);
        }

        internal string VoiceRuleForLetter(string personaId)
        { return Access(s => s.PersonaId == personaId ? VoiceWorkshop.Hint(s.Character(personaId), "letter") : ""); }

        internal string[] WorkshopSuggestionFor(string personaId, VoiceWorkshop.Suggestion suggestion)
        {
            return Access(s => {
                var owner = s.Character(personaId);
                if ((owner.VoiceRules != null && owner.VoiceRules.ContainsKey(suggestion.SceneKey)) ||
                    (owner.DismissedVoiceSuggestions != null && owner.DismissedVoiceSuggestions.Contains(suggestion.Key))) return new string[0];
                var evidence = VoiceWorkshop.FeedbackSources(owner,suggestion);
                return evidence.Length == 2 ? evidence : new string[0];
            });
        }

        internal void DismissWorkshopSuggestion(string personaId, VoiceWorkshop.Suggestion suggestion)
        {
            Access(s => DismissSuggestion(s.Character(personaId), suggestion.Key), true, changed => changed);
        }

        private static bool DismissSuggestion(StoredPersona owner, string key)
        {
            if (owner.DismissedVoiceSuggestions == null) owner.DismissedVoiceSuggestions = new List<string>();
            if (owner.DismissedVoiceSuggestions.Contains(key)) return false;
            owner.DismissedVoiceSuggestions.Add(key); return true;
        }

        internal async Task<VoiceWorkshop.Option[]> TryWorkshopSceneAsync(string personaId, string sceneKey, CancellationToken token)
        {
            var scene = VoiceWorkshop.Scene(sceneKey);
            var request = Access(s => new { Profile = ConfiguredModel(s), Prompt = s.Character(personaId).Prompt });
            if (request.Profile == null) throw new InvalidOperationException("请先在「设置 → 接口」配置聊天模型，也可以直接自写。");
            const string instruction = "与用户进行虚构的角色口吻试演。按当前人物设定为本题写三种可以真正说出口的中文回应。" +
                "三个候选会分别呈现。每句单独拿出来都要完整回应对方的要求：问了具体问题就给出答案，要求你做决定就给出自己的选择。三句在用词、态度或理由上有区别。不必为了凑出变化而反问。写信题是写一封简短信。" +
                "每种配一条简短的可迁移表达习惯，说明怎样说，别把试题细节当真实经历。" +
                "只返回一个 JSON 对象，options 有三个对象，每个对象的 line 是回应原句（限90字），habit 是表达习惯（限60字）。";
            string raw = await RunModelTaskAsync(request.Profile, instruction,
                Serializer().Serialize(new { scene = scene.Label, situation = scene.Condition, line = scene.Line }),
                600, token, true, personaId,usageStep:"口吻试演").ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!Access(s => s.Characters.Any(p => p.Id == personaId && p.Prompt == request.Prompt)))
                throw new OperationCanceledException("这份人设刚有变动，请重新试演。");
            return VoiceWorkshop.ParseOptions(raw);
        }
    }
}
