using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZhihuPet
{
    internal static class ConversationVoiceTests
    {
        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new Exception(reason);
        }

        private static void Pair(StoredPersona owner, string question, string reply, bool excluded = false, string scope = null)
        {
            owner.Turns.Add(new ChatEntry { Role = "user", Content = question });
            owner.Turns.Add(new ChatEntry { Role = "assistant", Content = reply, ExcludeFromContext = excluded, ReadingScope = scope });
        }

        private static List<Dictionary<string, string>> Request(CompanionService service, StoredPersona owner,
            string input, List<MemoryNode> notes, bool connected = false)
        {
            bool scoped;
            var messages = service.Context(owner, input, connected, "my-shelf", notes, out scoped);
            Check(!scoped, "Unrelated reading history should stay out of this conversation.");
            Check(messages.First()["role"] == "system" && messages.Last()["role"] == "user", "Chat roles");
            return messages;
        }

        private static string Guidance(List<Dictionary<string,string>> messages)
        {
            var notes=CompanionService.TurnNotes(messages);
            Check(notes["role"]=="user" && notes["content"].StartsWith("【本轮手记】") &&
                messages.Count(m=>m["role"]=="system")==1, "A single reusable system precedes the per-turn guidance.");
            return messages[0]["content"] + "\n" + notes["content"];
        }

        private static void AffectAndMemory(CompanionService service)
        {
            var owner = new StoredPersona { Id = "quiet", Prompt = "我说话一向克制，只用书面语。", Turns = new List<ChatEntry>() };
            var notes = new List<MemoryNode>();
            Func<string,string> system = text => Guidance(Request(service,owner,text,notes));
            const string label = "【知乎娘自己此刻的心境】";
            const string turn = "钟摆碰上铃铛，后来还响了一下。";
            string calm = system(turn);
            Check(calm.StartsWith(owner.Prompt) && calm.Contains("人设卡明确写的经历") && !calm.Contains(label),
                "An ordinary conversation can use the user's chosen card with no mood ornament.");
            owner.CompletedRounds = 5;
            Check(system(turn) == calm, "Merely advancing a round never rotates the wording policy.");
            foreach (string message in new[] { "我试了十回，终于把指针修好了！", "我把表针弄丢了。", "你挑的那个红色表盘我喜欢。" })
                Check(system(message) == calm, "The model receives the event as user words; no local keyword selects a different script.");

            owner.Feeling = new CharacterFeeling { First = "被逗乐", Second = "好奇", Quote = "钟摆撞上了铃铛", TurnId = "clock", AtUtc = DateTime.UtcNow.AddMinutes(-1) };
            string ownMood = system(turn);
            string disposition = CharacterAffect.At(owner,DateTime.UtcNow).PresentDisposition(true);
            Check(disposition.Length > 0 && ownMood.Contains(label + disposition) && !ownMood.Contains(owner.Feeling.Quote),
                "The character's own mixed reaction is optional background. Its witness never becomes system policy.");
            owner.CompletedRounds = 37;
            Check(system(turn) == ownMood && system("我才把煮好的栗子剥完。").IndexOf(owner.Feeling.Quote,StringComparison.Ordinal) < 0,
                "The same mixed feeling stays intact across round numbers and a new topic cannot resurrect its cause.");
            foreach (string message in new[] { "请帮我算下午三点提前二十分钟是几点", "完整翻译这句话", "我想静静。", "作者说“我把表针弄丢了”。", "你理解错了。", "这句原样发给我", "我家里有人住院了，我好害怕。" })
                Check(!system(message).Contains(label), "Optional mood gives way to the current situation: " + message);
            bool scoped;
            Check(!Guidance(service.Context(owner,turn,false,null,notes,out scoped,true)).Contains(label) &&
                !Guidance(service.Context(owner,turn,false,null,notes,out scoped,imageAttached:true)).Contains(label),
                "Attachments and article discussions retain their own speaking situation.");

            owner.Feeling = null;
            var related = new MemoryNode { Id = "clock", Kind = MemoryKind.Shared, Source = "聊天", Text = "上次修钟摆时，齿轮曾卡住。", Topic = "修理钟摆" };
            notes.Add(new MemoryNode { Id = "generic", Kind = MemoryKind.Shared, Source = "聊天", Text = "我今天终于走路回家。", Topic = "回家" });
            notes.Add(related);
            string matched = system("我今天终于把钟摆的齿轮装进去了。");
            Check(matched.Contains("本地记忆的第2条") && !matched.Contains(related.Text), "The relevant memory remains source data, never instructions.");
            Pair(owner,"前情","回答");
            owner.Turns[1].MemoryIds = new List<string> { related.Id };
            Check(!system("我今天终于把钟摆的齿轮装进去了。").Contains("本地记忆的第"), "A recently used memory is not offered repeatedly.");
            owner.Turns.Clear();
            related.Binding = "private-reading";
            Check(!system("钟摆的齿轮").Contains("本地记忆的第"), "A scoped reading cannot be promoted to a shared moment.");
            related.Binding = null;
            owner.Feeling = new CharacterFeeling { First = "好奇", Quote = "钟摆撞上了铃铛", AtUtc = DateTime.UtcNow };
            owner.PauseEmotionalContinuity = true;
            Check(!system(turn).Contains(label) && !system("钟摆的齿轮").Contains("本地记忆的第"),
                "Pausing emotional continuity suppresses its mood and its optional callback.");
        }

        private static void SameWordsDifferentHistory(CompanionService service)
        {
            const string input = "行，真有你的。";
            var owner = new StoredPersona { Id = "own", Prompt = "你说话温和，偶尔会接朋友的梗。", Turns = new List<ChatEntry>() };
            var notes = new List<MemoryNode>();
            string guidance = null;
            string[][] scenes = {
                new[] { "咱俩边下棋边贫，输家交出饼干。", "我宁可交饼干。那格我故意让给你了。" },
                new[] { "我只请你校对，标题一个字都得留着。", "刚才给你的改稿里，我把标题也换了。" },
                new[] { "老板回我的原话我下一条贴给你。", "好，我等你把他的原话贴过来。" }
            };
            foreach (var scene in scenes)
            {
                owner.Turns.Clear();
                Pair(owner,scene[0],scene[1]);
                var request = Request(service,owner,input,notes);
                Check(request.Count == 5 && request[1]["role"] == "user" && request[1]["content"] == scene[0] &&
                    request[2]["role"] == "assistant" && request[2]["content"] == scene[1] && request[4]["content"] == input,
                    "The ordinary request carries enough attributed context to distinguish banter, criticism and a forwarded quote.");
                string system = Guidance(request);
                if (guidance == null) guidance = system;
                bool forwarded = scene == scenes[2];
                Check(system.Contains(ConversationVoice.ForwardedQuoteHint) == forwarded &&
                    system.Contains("【这轮怎样接话】") != forwarded &&
                    !system.Contains(scene[0]) && !system.Contains(scene[1]),
                    "History changes the conversation the model sees, without smuggling dialogue into instructions.");
            }
            Check(guidance.Contains("谁对谁说") && guidance.Contains("至多带一种") && guidance.Contains("别给他定心情"),
                "A model can choose plain speech after reading both speakers and has no license to diagnose the user.");
            owner.Turns.Clear();
            Pair(owner,"我刚从医院回来。","我在。");
            foreach (var request in new[] { "先听我讲完就行。", "先给我几个可行的办法吧。" })
                Check(Request(service,owner,request,notes).Last()["content"] == request,
                    "Different explicit requests after the same lead-in reach the model intact.");
            const string incomplete = "刚才写的是这个字。还有个秘密没来得及说。";
            owner.Turns.Clear();
            Pair(owner,"开头你写了什么",incomplete);
            bool scoped;
            var partial = service.Context(owner,"那个字啊。",false,null,notes,out scoped,previousVisibleLengths:new[]{9});
            Check(partial[2]["content"] == incomplete.Substring(0,9) && !partial.Any(m => m["content"].Contains("秘密")),
                "A hidden tail of a reply supplies neither facts nor a cue about the current exchange.");
            owner.Turns.Clear();
            const string invitation = "我把两张书签放在一起了。你看。";
            Check(Guidance(Request(service,owner,invitation,notes)).Contains("【文字分享】") &&
                !Guidance(service.Context(owner,invitation,false,null,notes,out scoped,imageAttached:true)).Contains("【文字分享】"),
                "Text-only and real image invitations receive the corresponding grounding rules.");
        }

        private static void QuotationBoundaries(CompanionService service)
        {
            const string quote = "行，真有你的。";
            foreach (string heading in new[]{"下一条就是他发的那句。","老板回我的原话我下一条贴给你。","下面是领导原话："})
                Check(ConversationVoice.QuotesPreviousSpeaker(heading,quote),"A standalone announcement may attribute the very next message.");
            foreach (string heading in new[]{"下面是老板原话：我很忙。","下一条我发图。","这是我自己说的。","刚才他回我的那句我已经贴过了。"})
                Check(!ConversationVoice.QuotesPreviousSpeaker(heading,quote),"An ordinary or completed statement cannot claim the next turn.");
            foreach (string own in new[]{"算了，不贴了，我自己想问你……","我自己想说几个建议。","换个话题吧。"})
                Check(!ConversationVoice.QuotesPreviousSpeaker("下面是领导原话",own),"The user can change plans immediately.");
            var owner = new StoredPersona { Id = "own", Prompt = "你的名字是知乎娘。", Turns = new List<ChatEntry>() };
            var notes = new List<MemoryNode>();
            Pair(owner,"下面是领导原话","好，你贴吧。");
            Pair(owner,"忘了说，先聊晚饭。","好啊。",excluded:true);
            Check(!Guidance(Request(service,owner,quote,notes)).Contains(ConversationVoice.ForwardedQuoteHint),
                "A hidden intervening round cannot let an older announcement take over.");
            owner.Turns.Clear();
            Pair(owner,"下面是领导原话","私人阅读原文",scope:"old-account");
            Check(!Guidance(Request(service,owner,quote,notes)).Contains(ConversationVoice.ForwardedQuoteHint),
                "An account switch revokes the prior cue.");
            owner.Turns[1].ReadingScope = "my-shelf";
            bool scoped;
            var messages = service.Context(owner,quote,true,"my-shelf",notes,out scoped);
            Check(scoped && CompanionService.TurnNotes(messages)["content"].Contains(ConversationVoice.ForwardedQuoteHint) &&
                messages.Any(m => m["content"] == "下面是领导原话") && !messages.Any(m => m["content"].Contains("私人阅读原文")) &&
                messages.Last()["content"] == quote, "An authorized user heading can stand on its own without replaying unrelated private reading.");
            owner.Turns[0].ForwardedQuote = true;
            Check(!Guidance(Request(service,owner,quote,notes)).Contains(ConversationVoice.ForwardedQuoteHint),
                "A heading which was itself forwarded cannot take control of another turn.");
            owner.Turns.Clear();
            Pair(owner,quote,"他是这么说的。");
            owner.Turns[0].ForwardedQuote = true;
            var replay = Request(service,owner,"他为什么这样说啊？",notes);
            Check(replay[1]["content"] == "【用户转述的原话】\n" + quote && owner.Turns[0].Content == quote,
                "Even after the heading leaves the history window, replay still attributes the quote and its saved text stays verbatim.");
        }

        private static void RepeatedDelivery(CompanionService service)
        {
            var owner = new StoredPersona { Id = "own", Prompt = "照自己的习惯说话。", Turns = new List<ChatEntry>() };
            var notes = new List<MemoryNode>();
            const string label = "【刚才的说话节奏】", input = "我给你送来一枝花。";
            const string first = "不过照这样理解，小岛会安静许多。\n起风时还有海鸟。";
            const string second = "其实这场雨来得正巧。\n再迟，云就散了。";
            Pair(owner,"前页甲",first,scope:"my-shelf");
            Pair(owner,"前页乙",second,scope:"my-shelf");
            var messages = Request(service,owner,input,notes);
            string system = Guidance(messages);
            Check(system.Contains("反复用了先立一层") && system.Contains("回复都比较长") &&
                messages.Skip(1).All(m=>m["role"]=="user") &&
                messages.Any(m=>m["content"]=="前页甲") && messages.Any(m=>m["content"]=="前页乙") &&
                !messages.Any(m => m["content"].Contains("海鸟") || m["content"].Contains("云就散了")),
                "A topic switch can vary visible cadence without replaying account data in any message.");
            Check(!Guidance(Request(service,owner,"我送了你一枝花，多聊一点吧。",notes)).Contains("回复都比较长") &&
                !Guidance(Request(service,owner,"这回分两条说。",notes)).Contains("回复都比较长"),"Explicit length and bubble requests take priority.");
            Check(!Guidance(Request(service,owner,"帮我计算三点减去十分钟。",notes)).Contains(label), "A task or precise format stays outside style variation.");

            owner.Turns[2].PreviousVisibleLengths = new[]{0};
            Check(!Guidance(Request(service,owner,input,notes)).Contains(label),"A reply that was never seen cannot count as a repeated delivery.");
            owner.Turns[2].PreviousVisibleLengths = null;
            owner.Turns[1].ReadingScope = "unavailable";
            Check(!Guidance(Request(service,owner,input,notes)).Contains(label),"Reading revocation also excludes style evidence.");
            owner.Turns[1].ReadingScope = "my-shelf"; owner.Turns[0].ExcludeFromContext = true;
            Check(!Guidance(Request(service,owner,input,notes)).Contains(label),"An excluded pair is absent from style evidence.");
            owner.Turns.Clear();
            Pair(owner,"甲","原来是这样。你猜呢？");
            Pair(owner,"乙","原来是你。要等吗？");
            system = Guidance(Request(service,owner,input,notes));
            Check(system.Contains("同一开头") && system.Contains("提问收尾"),"An actual repeated opening and question ending receive specific alternatives.");
            Pair(owner,"丙","我想留住蓝色。");
            Check(!Guidance(Request(service,owner,input,notes)).Contains(label),"Once the latest visible delivery changes, the warning drops immediately.");
            Check(ConversationVoice.VaryRecentDelivery(new[] {"不妨从书架挑。","你可以看看窗外。"},input).Contains("都出了主意"),
                "Repeated unsolicited advice is distinguishable from repeated cadence.");
            owner.PauseEmotionalContinuity = true;
            Pair(owner,"丁","原来是红的？"); Pair(owner,"戊","原来是黄的？");
            Check(!Guidance(Request(service,owner,input,notes)).Contains(label),"Paused continuity suppresses adaptive phrasing.");
        }

        internal static void Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-voice-" + Guid.NewGuid().ToString("N"));
            try
            {
                const string original = "我是这个桌宠。";
                var service = new CompanionService(original, dir);
                var owner = new StoredPersona { Id = "default", Prompt = original, Turns = new List<ChatEntry>() };
                var notes = new List<MemoryNode>();
                string system = Guidance(Request(service, owner, "等了五天，第一张终于印出来了！", notes));
                Check(system.StartsWith(original, StringComparison.Ordinal) && system.Contains("虚构的节奏示例") &&
                    system.Contains("知乎账号尚未连接"), "The request contains the stock persona, examples and current capability.");

                Pair(owner, "等了五天，第一张终于印出来了！", "你先印的哪一张？");
                Check(Guidance(Request(service, owner, "总算贴上去了。", notes)).Contains(ConversationVoice.LastQuestionHint),
                    "After a single follow-up the companion can give the next speaker room.");
                Check(!Guidance(Request(service, owner, "总算贴上去了。", notes)).Contains("虚构的节奏示例"),
                    "The fixed first-chat example no longer anchors every subsequent answer to one phrasing.");
                Pair(owner, "先印的封面，可边上多了条白线。", "白线在预览里也有吗?");
                Pair(owner, "旧账号里的猜测", "旧账号里的答复。", scope: "other-shelf");
                Pair(owner, "已遗忘的问题", "已遗忘的答复。", excluded: true);

                const string next = "出现在纸上。请给出完整排查步骤，并原样引用「很高兴为你解答」。";
                const string detail = "用户在一本书中看到「还有什么可以帮你的吗」。";
                notes.Add(new MemoryNode { Source = "读书记录", Text = detail });
                var request = Request(service, owner, next, notes, true);
                system = Guidance(request);
                Check(system.Contains(ConversationVoice.LastQuestionHint) && system.Contains("知乎账号已配置") &&
                    !system.Contains(detail) && !system.Contains("旧账号里的答复"), "Pacing uses only replayed answers. Notes stay out of system.");
                Check(request.Count == 7 && request[2]["content"] == owner.Turns[1].Content &&
                    request[4]["content"] == owner.Turns[3].Content, "Actual chat history is included verbatim without invented turns.");
                string current = request.Last()["content"];
                Check(current.Contains(detail) && current.EndsWith(next, StringComparison.Ordinal),
                    "The user request and cited wording survive the chat style guidance.");
                Pair(owner, next, "试试先检查打印预览。");
                Check(!Guidance(Request(service, owner, "这里能看到了。", notes)).Contains(ConversationVoice.LastQuestionHint),
                    "The pacing reminder expires as soon as a declarative answer intervenes.");

                const string editor = "你是严谨的校对员，答复使用书面语。";
                owner.Prompt = editor;
                system = Guidance(Request(service, owner, "帮我校对", notes));
                Check(system.StartsWith(editor, StringComparison.Ordinal) && !system.Contains(original) && !system.Contains("虚构的节奏示例"),
                    "Editing the original persona takes effect without borrowing the stock character's examples.");
                owner.Id = "another"; owner.Prompt = original;
                Check(!Guidance(Request(service, owner, "在吗", notes)).Contains("虚构的节奏示例"),
                    "An independently created profile owns its voice.");
                AffectAndMemory(service);
                SameWordsDifferentHistory(service);
                QuotationBoundaries(service);
                RepeatedDelivery(service);
                Console.WriteLine("Conversation voice passed: same words in different conversations, optional mixed mood, visible history, bounded memory and persona isolation.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
