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

        private static void AffectAndMemory(CompanionService service)
        {
            Check(CompanionService.InTurnFeeling.Contains("不诊断成因") && CompanionService.StructuredFeeling.Contains("不诊断成因"),
                "Both model protocols distinguish sharing a setback from requesting repair instructions.");
            var owner = new StoredPersona { Id = "quiet", Prompt = "我说话一向克制，只用书面语。", Turns = new List<ChatEntry>() };
            Check(Request(service,owner,"我把杯子放好了。",new List<MemoryNode>())[0]["content"].Contains("人设卡明确写的经历"),
                "A role's interests and emotional colours cannot grant it a personal history.");
            var notes = new List<MemoryNode>();
            Func<string,string> system = text => Request(service, owner, text, notes)[0]["content"];
            const string turn = "再聊两句吧。";
            const string label = "【这句的口气】";
            string calm = system(turn);
            Check(calm.Contains(ConversationVoice.EverydayTone(0)) && calm.StartsWith(owner.Prompt), "Even a neutral turn gets a conversational entry point within the selected card.");
            owner.CompletedRounds = 1;
            Check(system(turn).Contains(ConversationVoice.EverydayTone(1)) && system(turn) != calm, "Neutral delivery changes at the next completed turn.");
            owner.CompletedRounds = 0;
            string good = system("我试了十回，终于把指针修好了！");
            string bad = system("我把表针弄丢了。");
            Check(good.Contains(ConversationVoice.EventTone("开心",0)) && bad.Contains(ConversationVoice.EventTone("惋惜",0)) && good.StartsWith(owner.Prompt),
                "A first turn offers distinct directions for earned joy and a setback without overriding the persona.");
            Check(system("我终于把表针装上了，偏偏最后装反了。").Contains(ConversationVoice.EventTone("犹豫",0)) &&
                system("你挑的那个红色表盘我喜欢。").Contains(ConversationVoice.EventTone("感动",0)),
                "A mixed result and a compliment to this companion have their own cadence.");
            owner.Feeling = new CharacterFeeling { First = "被逗乐", Second = "好奇", Quote = "钟摆撞上了铃铛", TurnId = "clock", AtUtc = DateTime.UtcNow.AddMinutes(-1) };
            string amused = system("后来那个铃铛也响了。");
            Check(amused.Contains("一本正经地说好笑的") && !amused.Contains(owner.Feeling.Quote),
                "A matching follow-up gets the adapted MIT dry-humour cue. Original words do not enter system policy.");
            owner.CompletedRounds++;
            string next = system("后来那个铃铛也响了。");
            Check(next.Contains("顺着再走半步") && next == system("后来那个铃铛也响了。"),
                "Delivered turns rotate within a feeling while previews and retries are repeatable.");
            owner.CompletedRounds++;
            Check(system("后来那个铃铛也响了。").Contains(ConversationVoice.EventTone("好奇",2)), "A secondary feeling can colour the same topic.");
            foreach (string value in new[] { "请帮我算下午三点提前二十分钟是几点", "完整翻译这句话", "我想静静。", "作者说“我把表针弄丢了”。", "你理解错了。", "这句原样发给我" })
                Check(!system(value).Contains(label), "Protect the current intent: " + value);
            Check(system("我家里有人住院了，我好害怕。").Contains("把自己的兴致先搁下") &&
                !system("我家里有人住院了，我好害怕。").Contains(label), "A serious moment takes priority over playful recent feelings.");
            bool scoped;
            Check(!service.Context(owner, turn,false,null,notes,out scoped,true)[0]["content"].Contains(label) &&
                !service.Context(owner, turn,false,null,notes,out scoped,imageAttached:true)[0]["content"].Contains(label),
                "Article discussions and image questions retain their own speaking situation.");
            owner.Feeling = null;
            var related = new MemoryNode { Id = "clock", Kind = MemoryKind.Shared, Source = "聊天", Text = "上次修钟摆时，齿轮曾卡住。", Topic = "修理钟摆" };
            notes.Add(new MemoryNode { Id = "generic", Kind = MemoryKind.Shared, Source = "聊天", Text = "我今天终于走路回家。", Topic = "回家" });
            notes.Add(related);
            string matched = system("我今天终于把钟摆的齿轮装进去了。");
            Check(matched.Contains("本地记忆的第2条") && !matched.Contains(related.Text), "A related old detail is selected as source data.");
            Pair(owner, "前情", "回答");
            owner.Turns[1].MemoryIds = new List<string> { related.Id };
            Check(!system("我今天终于把钟摆的齿轮装进去了。").Contains("本地记忆的第"), "Recent memories and overlapping conversational filler do not force a callback.");
            owner.Turns.Clear();
            related.Binding = "private-reading";
            Check(!system("钟摆的齿轮").Contains("本地记忆的第"), "A scoped reading cannot be promoted to a shared moment.");
            related.Binding = null;
            owner.PauseEmotionalContinuity = true;
            Check(!system("我试了十回，终于把指针修好了！").Contains(label) && !system("钟摆的齿轮").Contains("本地记忆的第"),
                "Pausing the feature silences both the style palette and its optional memory tie-in.");
            var snapshot = new CharacterAffect { Enabled = true };
            Check(ConversationVoice.AffectTone(snapshot,0,false) == "", "Baseline has no mood cue.");
            var sounds = new HashSet<string>();
            foreach (var feeling in CharacterAffect.FeelingNames.Split('、')) {
                snapshot.First = feeling;
                string hint = ConversationVoice.AffectTone(snapshot,0,true);
                Check(hint.Length > 0 && hint.Length <= 88, "Every supported feeling has a short expression cue: " + feeling);
                sounds.Add(hint);
            }
            Check(sounds.Count >= 15, "Use different speaking choices for meaningfully different emotions.");
            snapshot.First = null;
            snapshot.Boredom += 11;
            Check(ConversationVoice.AffectTone(snapshot,0,false).Contains("小岔题"), "Boredom shifts ordinary chat without asking the user to look after the companion.");
            snapshot.Boredom = CharacterAffect.RestBoredom;
            snapshot.Curiosity += 4; snapshot.HasActiveContribution = true;
            Check(ConversationVoice.AffectTone(snapshot,0,false).Contains(ConversationVoice.EventTone("好奇",0)), "Even a light, still-active contribution can colour the next topic.");
            snapshot.HasActiveContribution = false;
            Check(ConversationVoice.AffectTone(snapshot,0,false) == "", "No phantom label is produced for a resting character.");
        }

        private static void SameSituation(CompanionService service)
        {
            var owner = new StoredPersona { Id = "own", Prompt = "你说话温和，习惯用自己的话。", Turns = new List<ChatEntry>() };
            const string input = "我把两张书签放在一起了。你看。";
            var directions = new HashSet<string>();
            var shapes = new HashSet<string>();
            var notes = new List<MemoryNode>();
            foreach (string feeling in "雀跃、期待、被逗乐、得意、好奇、挂心、放心、感激、害羞、失落、委屈、气恼、无聊、困倦、意外、犹豫".Split('、'))
            {
                owner.Feeling = new CharacterFeeling { First = feeling, Quote = "折角的书签夹在书里", AtUtc = DateTime.UtcNow.AddMinutes(-1) };
                for (int round = 0; round < 2; round++)
                {
                    owner.CompletedRounds = round;
                    string system = Request(service,owner,input,notes)[0]["content"];
                    string plan = ConversationVoice.EventTone(feeling,round);
                    Check(system.Contains(plan) && directions.Add(plan) && !system.Contains(owner.Feeling.Quote),
                        "The same outgoing prompt uses each feeling's own attention and own sentence delivery: " + feeling);
                    string detailed = ConversationVoice.EventTone(feeling,round,input);
                    Check(system.Contains(detailed) && detailed.Length > plan.Length && detailed.Contains("只借节奏") &&
                        system.Contains("【文字分享】") && system.Contains("物件照他的原称呼"),
                        "Only the current rhythm example and a text-grounding direction reach the active chat.");
                    if (round == 0)
                        Check(shapes.Add(detailed.Substring(detailed.IndexOf("只借节奏",StringComparison.Ordinal))),
                            "Each group has an independent rhythm cue.");
                }
            }
            owner.Feeling.First = "困倦";
            const string shortReply = "正文只写一句短话";
            Check(Request(service,owner,input,notes)[0]["content"].Contains(shortReply) &&
                !Request(service,owner,"我把书签放在一起了。多聊一点吧。",notes)[0]["content"].Contains(shortReply) &&
                !Request(service,owner,"我把书签放在一起了。说说你喜欢哪个。",notes)[0]["content"].Contains(shortReply) &&
                !Request(service,owner,"我把书签放在一起了。分两条回。",notes)[0]["content"].Contains(shortReply),
                "Only a sleepy, simple text share selects a single sentence; the user's actual request wins.");
            bool scoped;
            Check(!service.Context(owner,input,false,null,notes,out scoped,imageAttached:true)[0]["content"].Contains("【文字分享】"),
                "A real attached picture does not receive the text-only warning.");
            Check(ConversationVoice.EventTone("好奇",1,input).Contains("窄问题") &&
                ConversationVoice.EventTone("委屈",1,input).Contains("没有明确冒犯") &&
                ConversationVoice.EventTone("气恼",0,input).Contains("不假定对方做错") &&
                ConversationVoice.EventTone("感动",1,input).Contains("不替他补出赠礼"),
                "The active writing decisions distinguish curiosity from accusations or imagined gifts.");
            owner.Feeling = new CharacterFeeling { First = "挂心", Quote = "小猫今天还没有回家", AtUtc = DateTime.UtcNow.AddMinutes(-1) };
            Check(Request(service,owner,input,notes)[0]["content"].Contains("新话题只承接"), "A new topic may take the pace of an active feeling without reviving its source.");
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
            string system = messages[0]["content"];
            Check(system.Contains("反复用了先立一层") && system.Contains("最想说的一句话") && messages.Count == 2 &&
                !messages.Any(m => m["content"].Contains("海鸟") || m["content"].Contains("云就散了")),
                "A topic switch can vary visible cadence without replaying account data in any message.");
            Check(!Request(service,owner,"我送了你一枝花，多聊一点吧。",notes)[0]["content"].Contains("最想说的一句话") &&
                !Request(service,owner,"这回分两条说。",notes)[0]["content"].Contains("最想说的一句话"),"Explicit length and bubble requests take priority.");
            Check(!Request(service,owner,"帮我计算三点减去十分钟。",notes)[0]["content"].Contains(label), "A task or precise format stays outside style variation.");

            owner.Turns[2].PreviousVisibleLengths = new[]{0};
            Check(!Request(service,owner,input,notes)[0]["content"].Contains(label),"A reply that was never seen cannot count as a repeated delivery.");
            owner.Turns[2].PreviousVisibleLengths = null;
            owner.Turns[1].ReadingScope = "unavailable";
            Check(!Request(service,owner,input,notes)[0]["content"].Contains(label),"Reading revocation also excludes style evidence.");
            owner.Turns[1].ReadingScope = "my-shelf"; owner.Turns[0].ExcludeFromContext = true;
            Check(!Request(service,owner,input,notes)[0]["content"].Contains(label),"An excluded pair is absent from style evidence.");
            owner.Turns.Clear();
            Pair(owner,"甲","原来是这样。你猜呢？");
            Pair(owner,"乙","原来是你。要等吗？");
            system = Request(service,owner,input,notes)[0]["content"];
            Check(system.Contains("同一开头") && system.Contains("提问收尾"),"An actual repeated opening and question ending receive specific alternatives.");
            Pair(owner,"丙","我想留住蓝色。");
            Check(!Request(service,owner,input,notes)[0]["content"].Contains(label),"Once the latest visible delivery changes, the warning drops immediately.");
            Check(ConversationVoice.VaryRecentDelivery(new[] {"不妨从书架挑。","你可以看看窗外。"},input).Contains("都出了主意"),
                "Repeated unsolicited advice is distinguishable from repeated cadence.");
            owner.PauseEmotionalContinuity = true;
            Pair(owner,"丁","原来是红的？"); Pair(owner,"戊","原来是黄的？");
            Check(!Request(service,owner,input,notes)[0]["content"].Contains(label),"Paused continuity suppresses adaptive phrasing.");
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
                string system = Request(service, owner, "等了五天，第一张终于印出来了！", notes)[0]["content"];
                Check(system.StartsWith(original, StringComparison.Ordinal) && system.Contains("虚构的节奏示例") &&
                    system.Contains("知乎账号尚未连接"), "Stock persona, examples and current capability compose one system message.");

                Pair(owner, "等了五天，第一张终于印出来了！", "你先印的哪一张？");
                Check(Request(service, owner, "总算贴上去了。", notes)[0]["content"].Contains(ConversationVoice.LastQuestionHint),
                    "After a single follow-up the companion can give the next speaker room.");
                Check(!Request(service, owner, "总算贴上去了。", notes)[0]["content"].Contains("虚构的节奏示例"),
                    "The fixed first-chat example no longer anchors every subsequent answer to one phrasing.");
                Pair(owner, "先印的封面，可边上多了条白线。", "白线在预览里也有吗?");
                Pair(owner, "旧账号里的猜测", "旧账号里的答复。", scope: "other-shelf");
                Pair(owner, "已遗忘的问题", "已遗忘的答复。", excluded: true);

                const string next = "出现在纸上。请给出完整排查步骤，并原样引用「很高兴为你解答」。";
                const string detail = "用户在一本书中看到「还有什么可以帮你的吗」。";
                notes.Add(new MemoryNode { Source = "读书记录", Text = detail });
                var request = Request(service, owner, next, notes, true);
                system = request[0]["content"];
                Check(system.Contains(ConversationVoice.LastQuestionHint) && system.Contains("知乎账号已配置") &&
                    !system.Contains(detail) && !system.Contains("旧账号里的答复"), "Pacing uses only replayed answers. Notes stay out of system.");
                Check(request.Count == 6 && request[2]["content"] == owner.Turns[1].Content &&
                    request[4]["content"] == owner.Turns[3].Content, "Actual chat history is included verbatim without invented turns.");
                string current = request.Last()["content"];
                Check(current.Contains(detail) && current.EndsWith(next, StringComparison.Ordinal),
                    "The user request and cited wording survive the chat style guidance.");
                Pair(owner, next, "试试先检查打印预览。");
                Check(!Request(service, owner, "这里能看到了。", notes)[0]["content"].Contains(ConversationVoice.LastQuestionHint),
                    "The pacing reminder expires as soon as a declarative answer intervenes.");

                const string editor = "你是严谨的校对员，答复使用书面语。";
                owner.Prompt = editor;
                system = Request(service, owner, "帮我校对", notes)[0]["content"];
                Check(system.StartsWith(editor, StringComparison.Ordinal) && !system.Contains(original) && !system.Contains("虚构的节奏示例"),
                    "Editing the original persona takes effect without borrowing the stock character's examples.");
                owner.Id = "another"; owner.Prompt = original;
                Check(!Request(service, owner, "在吗", notes)[0]["content"].Contains("虚构的节奏示例"),
                    "An independently created profile owns its voice.");
                AffectAndMemory(service);
                SameSituation(service);
                RepeatedDelivery(service);
                Console.WriteLine("Conversation voice passed: scene and affect cues, cadence rotation, bounded memory callbacks, serious situations and persona isolation.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
