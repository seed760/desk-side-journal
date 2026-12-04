using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal enum MemoryKind { Identity, Interest, Shared, Reading, Letter }

    internal sealed class MemoryNode
    {
        public bool DiarySuperseded { get; set; }
        public string SupersededByDiaryPage { get; set; }
        public string Id { get; set; }
        public MemoryKind Kind { get; set; }
        public string Text { get; set; }
        public string Source { get; set; }
        public string Url { get; set; }
        public string Binding { get; set; }
        public ReadingAccess ReadAccess { get; set; }
        public bool Pinned { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public string LearningKind { get; set; }
        public string Topic { get; set; }
        public string NotebookTitle { get; set; }
        public string LearnedWith { get; set; }
        public string LearnedProfileId { get; set; }
        public string[] Evidence { get; set; }
        [ScriptIgnore]
        public double Strength { get; set; }
    }

    internal sealed class ReadingPersonaSnapshot
    {
        public PersonaProfile Persona { get; set; }
        public long Revision { get; set; }
        public List<MemoryNode> Memory { get; set; }
    }

    internal sealed class ChatMemoryCommand
    {
        public string Action, Target, Replacement;
        private const string Prefix = @"^(?:请(?:你)?|帮我|麻烦(?:你)?)?\s*";
        private static readonly Regex Correction = new Regex(Prefix +
            @"(?:更正(?:记忆)?|修正(?:记忆)?|修改记忆|纠正(?:记忆)?)\s*[：:，,]?\s*(?:把)?(.+?)\s*(?:改(?:成|为)|[→]|->)\s*(.+)$");
        private static readonly Regex Command = new Regex(Prefix +
            @"(?<action>记住|记下|别忘了|请牢记|牢记|忘记|忘掉|删除记忆)\s*(?:这(?:件事|一点|条记忆))?\s*[：:，,]?\s*(?<target>.+)$");

        internal static ChatMemoryCommand Parse(string input)
        {
            string text = (input ?? "").Trim().TrimEnd('。','！','!').Trim();
            if (text.EndsWith("?") || text.EndsWith("？") || Regex.IsMatch(text, @"(?:了吗|了么|了没|了吗呀)$")) return null;
            var match = Correction.Match(text);
            if (match.Success) return new ChatMemoryCommand { Action = "correct", Target = Clean(match.Groups[1].Value),
                Replacement = Clean(match.Groups[2].Value) };
            match = Command.Match(text);
            if (!match.Success) return null;
            string verb = match.Groups["action"].Value;
            string target = Clean(match.Groups["target"].Value);
            if (target.Length == 0 || target == "了" || target == "吗") return null;
            bool remove = verb == "忘掉" || verb == "忘记" || verb == "删除记忆";
            if (remove) target = Regex.Replace(target, @"(?:的那条记忆|这件事|这条记忆)$", "").Trim();
            return new ChatMemoryCommand { Action = remove ? "forget" : "remember", Target = target };
        }

        private static string Clean(string text) { return text.Trim(' ', '\t', '「','」','“','”','。'); }
    }

    public sealed partial class CompanionService
    {
        internal const int MaxMemoryText = 320;
        internal const int MaxRecall = 3;
        private const int MaxOrdinaryMemories = 120;
        private static readonly Regex InterestStatement = new Regex(@"^我(?:最近|平时|一直|特别|很|最|比较|也|挺|非常)*" +
            @"(?:(?:喜欢|热爱).+|对.{1,60}?感兴趣|的?(?:爱好|兴趣)(?:是|包括|有|[：:])?.+)$");
        private static readonly Regex SharedStatement = new Regex(@"^(?:(?:今天|昨天|刚刚|刚才)[，, ]*)?(?:我们|咱们)(?:刚刚|刚才|终于)?一起.+(?:了|成功|通关|完成|拿到|赢得)");
        private static readonly Regex QuestionOrHypothesis = new Regex(@"[？?]|(?:吗|么|呢)$|(?:还是|比如说|如果|假如|怎么办|不知道|是不是|要不要|会不会|不代表|才怪|开玩笑)");
        private static readonly Regex OwnerName = new Regex(@"^(?:我(?:叫|的(?:名字|昵称|小名)是)|(?:以后)?(?:请)?叫我).{1,32}$");
        private const string InteractionKind = "interaction";
        private static readonly Regex HabitualRequest = new Regex(
            @"^(?:(?:以后|今后|往后)(?:[，, ]*(?:你|请|跟我|和我|咱们|我们|我|聊天|回复|回答|说话|说正事|问技术|讲代码|讨论原帖|先|别|不要|少用|别用))|" +
            @"你(?:以后|今后|往后)|我(?:一直|平时|通常|一般)(?:都)?(?:希望你|喜欢你|习惯你)|我希望你(?:以后|今后|每次)|" +
            @"我(?:更|比较|很|不)*(?:喜欢你|习惯你)|" +
            @"(?:每次|每当)?我(?:在)?(?:吐槽|抱怨|倾诉|说心事|说话|讲事情|问你|求助|让你选)[^，,。！？!?]{0,12}?(?:的时候|时[，,])|" +
            @"(?:(?:跟我|和我|我们|咱们)?聊天|回我|回答我)(?:的时候|时)|" +
            @"我(?:喜欢|习惯|更愿意)自己(?:拿主意|做主|决定|拿.{1,15}的主意))");
        private static readonly Regex DirectRequest = new Regex(@"^(?:请|麻烦|(?:我)?希望|跟我|和我|你|先|别|不要|少用|别用|说话|回复|回答|聊天)");
        private static readonly Regex InteractionAction = new Regex(
            @"听我(?:说|讲|吐槽)|我(?:说|讲)完|给(?:我)?建议|(?:给我?|说明|说|讲|告诉我)(?:一下)?(?:结论|重点|理由|原因|步骤|你的选择)|" +
            @"(?:反问|追问|连续提问|问号|安慰我|叫我|称呼我)|(?:别|不要|不喜欢|不用).{0,6}(?:逗我|开玩笑|笑话我|调侃我|打趣我)|(?:说话|语气|回答|回复|解释).{0,10}(?:简短|简单|直接|具体|详细|温柔|客气|正式)|" +
            @"(?:少用|别用|别说|不要说|不用).{0,10}(?:这个词|那种句式|口头禅|套话|「|“|『|‘)|自己(?:拿主意|做主|决定|拿.{1,15}的主意)");
        private static readonly Regex TemporaryOrReported = new Regex(
            @"今天|这次|这一次|这回|现在|暂时|刚才|明天|这几天|这段时间|以前|曾经|本来|别人|朋友说|举例|比如|假如|如果|据说|这句话|" +
            @"密码|密钥|验证码|身份证|https?://|[。！？!；;].|[\r\n？?]|(?:吗|么|呢)[。！!]?$");
        private static readonly Regex QuotedSpeech = new Regex("“[^”]*”|「[^」]*」|『[^』]*』|‘[^’]*’|\"[^\"]*\"");

        private static bool InteractionStatement(string text, bool explicitlySaved)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 140 || TemporaryOrReported.IsMatch(text)) return false;
            // Keep quoted vocabulary for the star, but never treat a quoted speaker's request as the owner's.
            string outsideQuotes = QuotedSpeech.Replace(text, "「词」");
            return (HabitualRequest.IsMatch(outsideQuotes) || NoTeasing.IsMatch(outsideQuotes) || (explicitlySaved && DirectRequest.IsMatch(outsideQuotes))) &&
                InteractionAction.IsMatch(outsideQuotes);
        }

        internal static bool IsInteractionPreference(MemoryNode node)
        {
            if (node == null || !String.IsNullOrEmpty(node.Binding) ||
                (node.Kind != MemoryKind.Shared && node.Kind != MemoryKind.Interest)) return false;
            if (node.LearningKind == InteractionKind) return true;
            // Earlier versions kept explicit user notes verbatim. A model summary alone is insufficient.
            return node.LearningKind == null &&
                (node.Source == "主人在聊天中要求记住" || node.Source == "主人在聊天中提起") &&
                InteractionStatement(node.Text, node.Source == "主人在聊天中要求记住");
        }

        internal static bool IsPostMemory(MemoryKind kind) { return kind == MemoryKind.Reading || kind == MemoryKind.Letter; }

        private static bool ValidStoredMemory(MemoryNode node)
        {
            return node != null && !String.IsNullOrWhiteSpace(node.Id) && node.Id != "identity" &&
                !String.IsNullOrWhiteSpace(node.Text) && node.Text.Length <= MaxMemoryText &&
                !String.IsNullOrWhiteSpace(node.Source) && Enum.IsDefined(typeof(MemoryKind), node.Kind) &&
                node.Kind != MemoryKind.Identity && node.UpdatedUtc != default(DateTime) &&
                (!IsPostMemory(node.Kind) || (ZhihuOfficialClient.IsPostUrl(node.Url) &&
                    (!String.IsNullOrEmpty(node.Binding) || (node.Kind == MemoryKind.Reading && node.LearningKind == "discussion"))) ||
                    (node.Kind == MemoryKind.Letter && node.Source == OccasionLetterSource && node.Binding != null &&
                        node.ReadAccess != null && ZhihuOfficialClient.IsChatSourceUrl(node.Url)) ||
                    (node.Kind == MemoryKind.Letter && node.Source == QuietLetterSource && node.Binding != null &&
                        node.ReadAccess != null && node.ReadAccess.PublicReading && node.Url == null) ||
                    (node.Kind == MemoryKind.Letter && node.Url == null && node.Binding == null &&
                    (node.Source == QuietLetterSource || node.Source == PersonaLetterSource || node.Source == TopicLetterSource || node.Source == OccasionLetterSource)));
        }

        internal static double MemoryStrength(MemoryNode node, DateTime now)
        {
            if (node.Pinned || node.Kind == MemoryKind.Identity) return 1;
            double lifetime = node.LearningKind == "focus" ? 30 : node.Kind == MemoryKind.Reading ? 45 : node.Kind == MemoryKind.Interest ? 90 :
                node.Kind == MemoryKind.Letter ? 180 : 120;
            double age = Math.Max(0, (now.ToUniversalTime() - node.UpdatedUtc.ToUniversalTime()).TotalDays);
            return Math.Max(0, 1 - age / lifetime);
        }

        private static void PruneMemories(StoredPersona owner, DateTime now)
        {
            var ordinary = owner.Memories.Where(n => !n.Pinned).OrderByDescending(n => MemoryStrength(n, now)).ToList();
            var shelved = ordinary.Where((n,index) => index >= MaxOrdinaryMemories || MemoryStrength(n,now) <= 0).ToList();
            if (shelved.Count == 0) return;
            if (owner.NotebookArchive == null) owner.NotebookArchive = new List<MemoryNode>();
            owner.NotebookArchive.AddRange(shelved);
            var retired = new HashSet<MemoryNode>(shelved);
            owner.Memories.RemoveAll(retired.Contains);
        }

        private static bool VisibleMemory(MemoryNode n, string binding, DateTime now, ZhihuAccountService account = null)
        { return NotebookAccessAllowed(n,binding,account) && MemoryStrength(n, now) > 0; }

        private List<MemoryNode> MemorySnapshot(StoredPersona owner, string binding, DateTime now)
        {
            var nodes = owner.Memories.Where(n => VisibleMemory(n, binding, now, Zhihu)).OrderByDescending(n => n.UpdatedUtc).ToList();
            foreach (var node in nodes) node.Strength = MemoryStrength(node, now);
            nodes.Insert(0, new MemoryNode { Id = "identity", Text = owner.Prompt, Kind = MemoryKind.Identity,
                Source = "当前启用的人设 · " + owner.Name, Pinned = true, Strength = 1 });
            return nodes;
        }

        internal List<MemoryNode> GetMemoryNodes(string personaId)
        { return Access(s => MemorySnapshot(s.Character(personaId), Zhihu.ReadingScope, DateTime.UtcNow)); }

        internal ReadingPersonaSnapshot GetReadingPersona()
        {
            return Access(s => {
                var owner = s.Character(s.PersonaId);
                return new ReadingPersonaSnapshot { Persona = owner.Snapshot(), Revision = s.PersonaRevision,
                    Memory = MemorySnapshot(owner, Zhihu.ReadingScope, DateTime.UtcNow) };
            });
        }

        private static bool SameReadingPersona(CompanionState state, ReadingPersonaSnapshot snapshot)
        { return snapshot != null && snapshot.Persona != null && state.PersonaId == snapshot.Persona.Id && state.PersonaRevision == snapshot.Revision; }

        internal bool IsReadingPersonaCurrent(ReadingPersonaSnapshot snapshot)
        { return Access(s => SameReadingPersona(s, snapshot)); }

        private static MemoryNode RememberDiscussion(StoredPersona owner, ZhihuPost post, string question, string scope)
        {
            string key = ZhihuOfficialClient.PostKey(post.Url);
            var note = owner.Memories.Find(n => n.Kind == MemoryKind.Reading && n.LearningKind == "discussion" &&
                n.Binding == scope && ZhihuOfficialClient.PostKey(n.Url) == key);
            if (note != null) return note;
            string title = Clip(post.Title, 120);
            note = new MemoryNode { Id = Guid.NewGuid().ToString("N"), Kind = MemoryKind.Reading, LearningKind = "discussion",
                Binding = scope, Url = post.Url, Source = "一起看知乎 · " + title, UpdatedUtc = DateTime.UtcNow,
                Text = Clip("一起聊了《" + title + "》。主人问：" + question, MaxMemoryText) };
            owner.Memories.Add(note);
            PruneMemories(owner, DateTime.UtcNow);
            return note;
        }

        internal bool RecordPostMemory(ReadingPersonaSnapshot snapshot, MemoryKind kind, ZhihuPost post, string text, string binding,
            ReadingAccess access = null)
        {
            if (!IsPostMemory(kind)) throw new ArgumentException("请选择阅读记忆或来信。");
            if (post == null || !ZhihuOfficialClient.IsPostUrl(post.Url) || String.IsNullOrWhiteSpace(post.Title) ||
                String.IsNullOrWhiteSpace(text) || String.IsNullOrEmpty(binding)) return false;
            return Access(s => {
                if (!SameReadingPersona(s, snapshot) || Zhihu.ReadingScope != binding || !ReadingAccess.Allowed(access,Zhihu)) return false;
                var owner = s.Character(s.PersonaId);
                string key = ZhihuOfficialClient.PostKey(post.Url);
                if (owner.Memories.Any(n => n.Kind == kind && n.Binding == binding && ReadingAccess.Allowed(n.ReadAccess,Zhihu) && ZhihuOfficialClient.PostKey(n.Url) == key)) return false;
                owner.Memories.Add(new MemoryNode { Id = Guid.NewGuid().ToString("N"), Kind = kind, Text = Clip(text.Trim(), MaxMemoryText),
                    Source = (kind == MemoryKind.Letter ? "知乎娘来信 · " : "读到的知乎摘要 · ") + Clip(post.Title, 100), Url = post.Url,
                    Binding = binding, ReadAccess = access, Pinned = kind == MemoryKind.Letter, UpdatedUtc = DateTime.UtcNow });
                return true;
            }, true, inserted => inserted);
        }

        internal bool RecordPostMemory(string personaId, MemoryKind kind, ZhihuPost post, string text)
        {
            var owner = GetReadingPersona();
            return owner.Persona.Id == personaId && RecordPostMemory(owner, kind, post, text, Zhihu.ReadingScope);
        }

        private MemoryNode MutableNode(StoredPersona owner,string id,MemoryNode expected)
        {
            if (id == "identity") throw new InvalidOperationException("核心人设请在「人设」中编辑。");
            var node = NotebookNotes(owner).FirstOrDefault(n => n.Id == id && NotebookAccessAllowed(n,Zhihu.ReadingScope,Zhihu));
            if (expected != null && (node==null || node.UpdatedUtc!=expected.UpdatedUtc || node.Pinned!=expected.Pinned ||
                node.Text!=expected.Text || node.NotebookTitle!=expected.NotebookTitle)) return null;
            if (node == null) throw new InvalidOperationException("这条手记已经变化。");
            return node;
        }

        internal bool SetMemoryPinned(string personaId, string nodeId, bool pinned, MemoryNode expected=null)
        {
            bool changed=Access(s => {
                if (s.PersonaId!=personaId) return false;
                var owner=s.Character(personaId);
                var node = MutableNode(owner,nodeId,expected);
                if (node==null) return false;
                if (node.Pinned != pinned) {
                    node.Pinned = pinned; node.UpdatedUtc = DateTime.UtcNow;
                    if (pinned && owner.NotebookArchive!=null && owner.NotebookArchive.Remove(node)) owner.Memories.Add(node);
                }
                return true;
            }, true, ok=>ok);
            if (changed) NotifyDiaryWorld(personaId);
            return changed;
        }

        internal bool EditMemory(string personaId,string nodeId,string text,MemoryNode expected=null,string title=null)
        {
            text = Required(text, "记忆", MaxMemoryText);
            bool changed=Access(s => {
                if (s.PersonaId!=personaId) return false;
                var owner = s.Character(personaId);
                var node = MutableNode(owner,nodeId,expected);
                if (node==null) return false;
                if (node.Text!=text) {
                    RetireFromContext(owner,node);
                    ApplyCorrection(node,text);
                }
                if (title!=null) node.NotebookTitle=title;
                s.ConversationRevision++;
                return true;
            }, true, ok=>ok);
            if (changed) { NotifyRelationship(personaId); NotifyDiaryWorld(personaId); }
            return changed;
        }

        internal bool DeleteMemory(string personaId,string nodeId,MemoryNode expected=null)
        {
            bool changed=Access(s => {
                if (s.PersonaId!=personaId) return false;
                var owner = s.Character(personaId);
                var node = MutableNode(owner,nodeId,expected);
                if (node==null) return false;
                RetireFromContext(owner, node);
                owner.Memories.Remove(node);
                if (owner.NotebookArchive!=null) owner.NotebookArchive.Remove(node);
                s.ConversationRevision++;
                return true;
            }, true, ok=>ok);
            if (changed) { NotifyRelationship(personaId); NotifyDiaryWorld(personaId); }
            return changed;
        }

        // The transcript is still available to its owner. Stop replaying turns that captured or used a superseded fact.
        private static void RetireFromContext(StoredPersona owner, MemoryNode node)
        {
            // A model may have paraphrased the retired fact. Rebuild from the remaining
            // permitted turns on the next long chat instead of trying a literal substitution.
            owner.Continuity = null;
            // A personal letter inspired by this star got a separate memory when delivered.
            // Retire that wording and its dependants too, while keeping the user's transcript intact.
            if (owner.Letters != null) {
                var derived = new HashSet<string>(owner.Letters.Where(l => l.Receipt == "quiet:" + node.Id)
                    .Select(l => l.MemoryId));
                foreach (var star in NotebookNotes(owner).Where(n => n != node && n.Kind == MemoryKind.Letter && derived.Contains(n.Id)).ToList()) {
                    owner.Memories.Remove(star);
                    if (owner.NotebookArchive!=null) owner.NotebookArchive.Remove(star);
                    RetireFromContext(owner,star);
                }
            }
            var affected = RelationshipPages(owner).Where(m => m.MemoryId == node.Id || m.Detail == node.Text ||
                (node.Evidence!=null && node.Evidence.Contains(m.Detail))).ToList();
            foreach (var moment in affected) owner.SharedMoments.Remove(moment);
            if (node.LearningKind != null && !String.IsNullOrWhiteSpace(node.Topic)) RememberRemovedLearningTopic(owner, node.Topic);
            foreach (var turn in owner.Turns)
                if (affected.Any(m => turn.RelationshipKey==m.Key) || (turn.MemoryIds != null && turn.MemoryIds.Contains(node.Id)) ||
                    turn.Content.IndexOf(node.Text, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (node.Evidence != null && node.Evidence.Any(q => turn.Content.IndexOf(q, StringComparison.Ordinal) >= 0)) ||
                    (node.Topic != null && turn.Role == "user" && turn.Content.IndexOf(node.Topic, StringComparison.OrdinalIgnoreCase) >= 0))
                    turn.ExcludeFromContext = true;
            if (owner.BondChanges != null) {
                var retired = new HashSet<string>(owner.Turns.Where(t => t.Role=="user" && t.ExcludeFromContext)
                    .Select(t => t.LearningId));
                owner.BondChanges.RemoveAll(c => retired.Contains(c.TurnId) || c.Quote == node.Text ||
                    (node.Evidence != null && node.Evidence.Any(q => q != null && q.Contains(c.Quote))));
            }
            RetireWaitingEvidence(owner,node.Id);
        }

        private static MemoryNode SaveUserNote(StoredPersona owner, MemoryKind kind, string text, bool pinned)
        {
            bool interaction = InteractionStatement(text, pinned);
            if (interaction) kind = MemoryKind.Shared;
            var note = owner.Memories.Find(n => (n.Kind == kind || (interaction && IsInteractionPreference(n))) &&
                String.Equals(n.Text, text, StringComparison.OrdinalIgnoreCase));
            if (note == null)
            {
                note = new MemoryNode { Id = Guid.NewGuid().ToString("N"), Kind = kind, Text = text };
                owner.Memories.Add(note);
            }
            note.Pinned |= pinned;
            note.Source = note.Pinned ? "主人在聊天中要求记住" : "主人在聊天中提起";
            if (interaction)
            {
                note.Kind = kind;
                note.LearningKind = InteractionKind;
                note.Source = "主人聊天原话 · 相处偏好";
                note.Evidence = new[] { text };
            }
            note.UpdatedUtc = DateTime.UtcNow;
            return note;
        }

        private static bool IsStatedInterest(string text)
        { return !QuestionOrHypothesis.IsMatch(text) && InterestStatement.IsMatch(text); }

        internal static void CaptureConversationMemory(StoredPersona owner, ChatEntry message)
        {
            string text = message.Content.TrimEnd('。','！','!');
            if (InteractionStatement(text, false))
            {
                var preference = SaveUserNote(owner, MemoryKind.Shared, text, NoTeasing.IsMatch(text));
                AssociateMemory(message, preference.Id);
                return;
            }
            if (NameGiven.IsMatch(text) && !PrivateDetails.IsMatch(text)) {
                AssociateMemory(message,SaveUserNote(owner,MemoryKind.Shared,text,false).Id);
                return;
            }
            if (text.StartsWith("我喜欢你", StringComparison.Ordinal) && (TemporaryOrReported.IsMatch(text) ||
                QuotedSpeech.IsMatch(text))) return;
            if (text.Length > 100 || QuestionOrHypothesis.IsMatch(text)) return;
            int boundary = text.IndexOfAny(new[] { '，', ',', '。', '；', ';', '！', '!', '\r', '\n' });
            string fact = boundary < 0 ? text : text.Substring(0, boundary).Trim();
            MemoryKind kind;
            if (IsStatedInterest(fact)) kind = MemoryKind.Interest;
            else if (SharedStatement.IsMatch(text)) { kind = MemoryKind.Shared; fact = text; }
            else return;
            var note = SaveUserNote(owner, kind, fact, false);
            message.MemoryIds = new List<string> { note.Id };
        }

        private string ApplyMemoryCommand(StoredPersona owner, ChatMemoryCommand command, string binding)
        {
            if (command.Action == "remember")
            {
                string text = Required(command.Target, "要记住的内容", MaxMemoryText);
                var saved=SaveUserNote(owner, IsStatedInterest(text) ? MemoryKind.Interest : MemoryKind.Shared, text, true);
                if (NameGiven.IsMatch(text) && !PrivateDetails.IsMatch(text))
                    SaveMoment(owner,"name",text,saved.UpdatedUtc,saved.Id);
                return "我记住了。点我的头像就能找到这条手记。";
            }
            var visible = NotebookNotes(owner).Where(n => NotebookAccessAllowed(n,binding,Zhihu)).ToList();
            var matches = visible.Where(n => String.Equals(n.Text, command.Target, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0 && command.Target.Length > 0)
                matches = visible.Where(n => n.Text.IndexOf(command.Target, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (matches.Count == 0) return "我在这份人设的长期记忆里没找到这条。你可以点我的头像，查查以前的手记。";
            if (matches.Count > 1) return "这几个字能对上好几条记忆。你可以说得具体一点，或者去星图里选中那颗星。";
            var note = matches[0];
            RetireFromContext(owner, note);
            if (command.Action == "forget") {
                owner.Memories.Remove(note);
                if (owner.NotebookArchive!=null) owner.NotebookArchive.Remove(note);
                return "这条已经从我的长期记忆里移除了。";
            }
            int index = note.Text.IndexOf(command.Target, StringComparison.OrdinalIgnoreCase);
            string corrected = note.Text.Remove(index, command.Target.Length).Insert(index, command.Replacement);
            ApplyCorrection(note, Required(corrected, "更正后的记忆", MaxMemoryText));
            return "我已经把那条记忆改成了「" + note.Text + "」。";
        }

        private static void ApplyCorrection(MemoryNode node, string corrected)
        {
            bool interaction = IsInteractionPreference(node);
            node.Text = corrected; node.UpdatedUtc = DateTime.UtcNow;
            if (interaction)
            {
                node.LearningKind = InteractionStatement(corrected, true) ? InteractionKind : null;
                node.Source = node.LearningKind == InteractionKind ? "主人更正 · 相处偏好" : "主人更正的聊天记忆";
                node.Topic = null; node.Evidence = null;
                node.LearnedWith = null; node.LearnedProfileId = null;
                return;
            }
            if (node.LearningKind == null) return;
            node.Source = "主人更正的聊天记忆";
            node.Evidence = null; node.Topic = null;
            node.LearnedWith = null; node.LearnedProfileId = null;
        }

        private static HashSet<string> Terms(string text)
        {
            var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match word in Regex.Matches(text, @"[A-Za-z0-9]+|[\u3400-\u9fff]+"))
            {
                if (word.Value[0] < 128) { terms.Add(word.Value); continue; }
                for (int i = 1; i < word.Length; i++) terms.Add(word.Value.Substring(i - 1, 2));
            }
            return terms;
        }

        internal static List<MemoryNode> RecallMemories(StoredPersona owner, string input, string binding, DateTime now, ZhihuAccountService account = null,
            bool userNotesOnly=false)
        {
            var terms = Terms(input);
            var ranked = new List<KeyValuePair<MemoryNode,double>>();
            MemoryNode preference = null;
            int preferenceMatches = -1;
            bool asksInterest = Regex.IsMatch(input, @"兴趣|爱好|喜欢什么|我喜欢");
            bool asksLetter = Regex.IsMatch(input, @"来信|写给我|寄给我");
            bool asksReading = ReadingQuestion.AboutReadingNotes(input);
            bool asksMemory = Regex.IsMatch(input, @"还记得|记不记得|以前说过|上次|回忆|记得我");
            bool asksName = Regex.IsMatch(input, @"我是谁|我叫什么|我的(?:名字|昵称|小名)|怎么称呼我|叫我什么|怎么叫我");
            foreach (var note in owner.Memories.Where(n => VisibleMemory(n, binding, now, account)))
            {
                if (userNotesOnly && (IsPostMemory(note.Kind) || !note.Pinned && !(note.Source??"").StartsWith("主人更正",StringComparison.Ordinal))) continue;
                int matches = Terms(note.Text + " " + note.Topic + (IsPostMemory(note.Kind) ? " " + note.Source : "")).Count(terms.Contains);
                if (IsInteractionPreference(note))
                {
                    if (preference == null || matches > preferenceMatches || (matches == preferenceMatches && note.UpdatedUtc > preference.UpdatedUtc))
                    { preference = note; preferenceMatches = matches; }
                    continue;
                }
                bool category = (asksInterest && note.Kind == MemoryKind.Interest) || (asksLetter && note.Kind == MemoryKind.Letter) ||
                    (asksReading && note.Kind == MemoryKind.Reading) || (asksName && note.Kind == MemoryKind.Shared && OwnerName.IsMatch(note.Text));
                if (!category && !asksMemory && matches == 0) continue;
                double score = Math.Min(matches, 12) + (category ? 5 : 0) + MemoryStrength(note, now) * 0.8;
                ranked.Add(new KeyValuePair<MemoryNode,double>(note, score));
            }
            var recalled = ranked.OrderByDescending(pair => pair.Value).ThenByDescending(pair => pair.Key.UpdatedUtc)
                .Take(preference == null ? MaxRecall : MaxRecall - 1).Select(pair => pair.Key).ToList();
            if (preference != null) recalled.Add(preference);
            return recalled;
        }
    }
}
