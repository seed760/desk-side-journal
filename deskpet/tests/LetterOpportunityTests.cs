using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class LetterOpportunityTests
    {
        private static void Check(bool condition, string reason)
        { if (!condition) throw new Exception(reason); }

        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static void Change(string dir, Action<StoredPersona> change)
        {
            string path = Path.Combine(dir, "companion.json");
            var state = Json.Deserialize<CompanionState>(File.ReadAllText(path));
            change(state.Character(state.PersonaId));
            File.WriteAllText(path, Json.Serialize(state));
        }

        private static void Exercise(string dir)
        {
            var now = DateTime.UtcNow;
            var pet = new CompanionService("安静地和认识的人来往", dir);
            pet.SaveProfile(null, "测试", "http://127.0.0.1:49831/v1", "local-letter", "", true);
            DateTime observed = now.AddMinutes(-15);
            const string detail = "第一次看见自己刻的海鸥印在信纸上";
            string turnId = Guid.NewGuid().ToString("N");
            Change(dir, p => {
                p.Turns.Add(new ChatEntry { Role = "user", Content = "我" + detail, SentAtUtc = observed, LearningId = turnId });
                p.Turns.Add(new ChatEntry { Role = "assistant", Content = "印出来的那一下，正好。", SentAtUtc = observed });
                p.CompletedRounds = 1;
                p.Feeling = new CharacterFeeling { AtUtc = observed, First = "惊喜", Second = "好奇", Quote = detail, TurnId = turnId };
            });
            var initial = pet.NextLetterInterval(now,.5);
            Check(initial < TimeSpan.FromMinutes(27.5), "A bright recent reaction brings the same draw closer.");
            Change(dir,p => p.Turns[0].ForwardedQuote=true);
            Check(pet.ReserveQuietLetter(now) == null,"Forwarded words cannot be reused as the owner's personal letter material.");
            Change(dir,p => p.Turns[0].ForwardedQuote=false);
            var moment = pet.ReserveQuietLetter(now);
            Check(moment.WitnessId == turnId && moment.Evidence == detail && moment.VoiceTexture.Length > 0 &&
                moment.Text == detail && moment.Feeling.Contains("惊喜"), "A real personal remark can prompt a letter before a star exists.");
            const string reply = "我倒喜欢印章刚揭开那一下。海鸥好像是那时才飞起来的。";
            Check(pet.DeliverLetter(moment.Persona,null,null,reply,moment.Receipt,now,moment) == LetterDelivery.Added,
                "A real observed moment delivers one note.");
            var later = now.AddMinutes(12);
            var reopened = new CompanionService("不要覆盖人设",dir);
            Check(reopened.Transcript.Last().Content == reply && reopened.NextLetterInterval(now,.5) > initial,
                "An unanswered note slows another approach across restart.");
            // Background learning may turn a just-mentioned detail into a star after a letter has been sent.
            Change(dir, p => {
                string id = Guid.NewGuid().ToString("N");
                p.Memories.Add(new MemoryNode { Id=id, Kind=MemoryKind.Shared, Text="我给海鸥刻过印章",
                    Source="主人聊天原话 · 聊天里的经历", Evidence=new[] { detail }, UpdatedUtc=now });
                p.Turns[0].MemoryIds = new System.Collections.Generic.List<string> { id };
            });
            Check(reopened.ReserveQuietLetter(later) == null, "A retired moment and current feelings alone cannot start another letter.");
            Change(dir,p => p.Memories.Add(new MemoryNode { Id=Guid.NewGuid().ToString("N"), Kind=MemoryKind.Interest,
                Text="我喜欢薄荷巧克力", Source="主人在聊天中提起", UpdatedUtc=later }));
            var second = reopened.ReserveQuietLetter(later);
            Check(second.NodeId != null && second.Text == "我喜欢薄荷巧克力" && second.Feeling == null &&
                second.RecentNotes == "留了一句话" && !second.RecentNotes.Contains("海鸥"),
                "A new topic keeps the old observation out and only uses the prior letter's shape.");
            Check(reopened.DeliverLetter(second.Persona,null,null,reply + "嗯。",second.Receipt,later,second) ==
                LetterDelivery.Withheld, "A new reason cannot restate the previous delivery.");
            const string next = "薄荷和巧克力，我会选那个有点凉的。";
            Check(reopened.DeliverLetter(second.Persona,null,null,next,second.Receipt,later,second) == LetterDelivery.Added,
                "A different source supports a personal thought.");
            now = later.AddMinutes(11);
            Check(reopened.ChooseLetterOpening(now,.2) == LetterOpening.Quiet &&
                reopened.ChooseLetterOpening(now,.95) == LetterOpening.Either, "Two unanswered notes allow an opportunity to pass locally.");
            Change(dir, p => { p.OpenTopic = new OpenConversation { Id = Guid.NewGuid().ToString("N"), Quote = "回头跟你说纸张的事",
                FromUtc = now.AddMinutes(-1), UntilUtc = now.AddDays(1) }; });
            Check(reopened.ChooseLetterOpening(now,.2) == LetterOpening.Personal, "An actual invitation takes priority over another post.");
            Change(dir,p => {
                p.Turns.Add(new ChatEntry { Role = "user", Content = "我想一个人静静，先不要给我发消息。", SentAtUtc=now.AddMinutes(-4) });
                p.Turns.Add(new ChatEntry { Role = "assistant", Content = "好。", SentAtUtc=now.AddMinutes(-4) });
            });
            Check(reopened.ChooseLetterOpening(now,.99) == LetterOpening.Quiet && reopened.ReserveQuietLetter(now) == null,
                "A requested pause suppresses both personal and article proposals, including an eligible invitation.");
            Change(dir,p => {
                p.Turns.Add(new ChatEntry { Role="user", Content="现在几点了", ExcludeFromContext=true, SentAtUtc=now.AddMinutes(-3) });
                p.Turns.Add(new ChatEntry { Role="assistant", Content="现在是北京时间 14:54。", ExcludeFromContext=true, SentAtUtc=now.AddMinutes(-3) });
            });
            Check(reopened.ChooseLetterOpening(now,.99) == LetterOpening.Quiet,
                "A local clock lookup must not cancel the user's preceding request for quiet");
            Change(dir,p => p.Turns.RemoveRange(p.Turns.Count-2,2));
            Change(dir,p => p.Turns[p.Turns.Count-2].ForwardedQuote=true);
            Check(reopened.ChooseLetterOpening(now,.99) == LetterOpening.Personal,
                "A forwarded request for quiet does not cancel the owner's invitation.");
            Change(dir,p => {
                p.OpenTopic = null; p.Feeling.Quote = "不属于原话的片段"; p.Feeling.TurnId = Guid.NewGuid().ToString("N");
                p.Turns.Add(new ChatEntry { Role = "user", Content = "聊聊吧。", SentAtUtc=now.AddMinutes(-3) });
                p.Turns.Add(new ChatEntry { Role = "assistant", Content = "行。", SentAtUtc=now.AddMinutes(-3) });
            });
            var invalid = reopened.ReserveQuietLetter(now);
            Check(invalid == null, "Unverified feeling text cannot become a topic.");
            reopened.SendAsync("记住：我的邮箱是 private@example.org",CancellationToken.None).GetAwaiter().GetResult();
            var privateSeed = reopened.ReserveQuietLetter(now.AddMinutes(11));
            Check(privateSeed == null,
                "An explicitly stored private detail still cannot go into an unsolicited message.");
            var calm = new CharacterAffect { Enabled = true };
            var tired = new CharacterAffect { Enabled = true, Joy=30, Energy=20, Curiosity=32, Concern=45 };
            Check(CompanionService.LetterInterval(.5, tired,0) > CompanionService.LetterInterval(.5,calm,0) &&
                CompanionService.LetterInterval(0,tired,3).TotalMinutes == 10 &&
                CompanionService.LetterInterval(1,tired,3).TotalMinutes == 45, "Mood tilts the existing ten-to-forty-five-minute window.");
            const string thought = "我更喜欢那一笔。";
            Check(CompanionService.LetterDraft(thought + "\r\n\r\n[[next]]\r\n像一只偏头的海鸥。") ==
                thought + "\n像一只偏头的海鸥。" && CompanionService.LetterDraft("（沉默）") == null,
                "Formatting does not turn a good thought into silence, or silence into a message.");
            const string bowl = "刚捏了第二只碗，给碗底压了个浅浅的梅花印，回头我再来告诉你它的名字。";
            const string takeover = "我给碗底起名叫“留个印”。你看，梅花印都压上了，回头真该给它取个好听的名字。";
            var invitedAt = now.AddMinutes(30);
            Change(dir,p => p.OpenTopic = new OpenConversation { Id=Guid.NewGuid().ToString("N"), Quote=bowl,
                FromUtc=invitedAt.AddMinutes(-10), UntilUtc=invitedAt.AddDays(1) });
            var invitation = reopened.ReserveQuietLetter(invitedAt);
            Check(invitation.TopicId != null && CompanionService.KnownBeforeInvitation(bowl) == "刚捏了第二只碗，给碗底压了个浅浅的梅花印",
                "The known detail and its future, user-owned outcome are separated.");
            Check(reopened.DeliverLetter(invitation.Persona,null,null,takeover,invitation.Receipt,invitedAt,invitation) ==
                LetterDelivery.Withheld && CompanionService.TakesOverInvitation("你记得把面试的结果告诉我。","回头跟你讲讲面试") &&
                !CompanionService.TakesOverInvitation("我还挺喜欢那朵藏在碗底的梅花。",bowl), "No naming the user's work or assigning follow-up homework.");
            const string appreciation = "梅花藏在碗底这点，我还挺喜欢。";
            Check(reopened.DeliverLetter(invitation.Persona,null,null,appreciation,invitation.Receipt,invitedAt,invitation) ==
                LetterDelivery.Added, "A withheld intrusive draft leaves the real invitation available.");
            const string exam = "晚点再跟你讲我的答辩。";
            var student = new StoredPersona { Turns=new System.Collections.Generic.List<ChatEntry>(), OpenTopic=new OpenConversation { Quote=exam, Id=Guid.NewGuid().ToString("N"),
                FromUtc=now.AddHours(1), UntilUtc=now.AddDays(3) } };
            student.Turns.Add(new ChatEntry {Role="user", Content=exam});
            student.Turns.Add(new ChatEntry {Role="assistant", Content="嗯。"});
            CompanionService.OnUserExperience(student,"我同学的答辩过了。",now);
            Check(student.OpenTopic != null,"Someone else's outcome cannot close the owner's invitation.");
            student.Turns.Add(new ChatEntry {Role="user", Content="我刚开始打游戏，卡在第三关了。"});
            student.Turns.Add(new ChatEntry {Role="assistant", Content="第三关呀。"});
            CompanionService.OnUserExperience(student,"过了！",now);
            Check(student.OpenTopic != null,"Passing a game level does not report an unrelated exam outcome.");
            student.Turns.Add(new ChatEntry {Role="user", Content="刚才提到的答辩，老师发通知了。"});
            student.Turns.Add(new ChatEntry {Role="assistant", Content="嗯？"});
            CompanionService.OnUserExperience(student,"过了！",now,true);
            CompanionService.OnUserExperience(student,"我的面试已经结束了。",now,true);
            CompanionService.OnUserExperience(student,"我室友的答辩过了。",now,true);
            CompanionService.OnUserExperience(student,"我看文中那场答辩已经结束了。",now,true);
            Check(student.OpenTopic != null,"A short, unrelated or attributed result with scoped history cannot cancel an invitation.");
            student.Turns[student.Turns.Count-2].ForwardedQuote=true;
            CompanionService.OnUserExperience(student,"过了！",now);
            Check(student.OpenTopic != null,"A forwarded line cannot supply the subject of the owner's short result.");
            student.Turns[student.Turns.Count-2].ForwardedQuote=false;
            CompanionService.OnUserExperience(student,"过了！",now);
            Check(student.OpenTopic == null,"A volunteered short result closes the matching invitation before it comes due.");
        }

        private static void WakeEvidence(string dir)
        {
            var old = new DateTime(2026,12,1,6,53,0,DateTimeKind.Utc);
            var now = old.AddMinutes(34);
            var pet = new CompanionService("喜欢安静。",dir);
            string who = pet.ActivePersona.Id;
            Change(dir,p => {
                p.Turns.Add(new ChatEntry {Role="user",Content="我去睡了",SentAtUtc=old});
                p.Turns.Add(new ChatEntry {Role="assistant",Content="晚安。",SentAtUtc=old});
            });
            LetterOutcome why;
            Check(pet.ChooseLetterOpening(now,.95,out why)==LetterOpening.Quiet && why==LetterOutcome.RecentGoodbye,
                "A recent goodbye can leave space while the desk remains open");
            Check(pet.ChooseLetterOpening(old.AddHours(3),.95)==LetterOpening.Either,"Time alone expires yesterday's plans");
            pet.NoteDesktopInput(now);
            Check(pet.ChooseLetterOpening(now,.95)==LetterOpening.Either,"Actually reopening the app retires an old goodbye");
            Change(dir,p=>p.Turns[0].Content="今天别打扰我");
            Check(pet.ChooseLetterOpening(now,.95,out why)==LetterOpening.Quiet && why==LetterOutcome.QuietRequest,
                "An explicit quiet request survives reopening");
            Change(dir,p=> {
                p.Turns[0].Content="我去睡了";
                p.Turns.Add(new ChatEntry {Role="user",Content="现在几点了",ExcludeFromContext=true,SentAtUtc=now});
                p.Turns.Add(new ChatEntry {Role="assistant",Content="15:27。",ExcludeFromContext=true,SentAtUtc=now});
            });
            var reopened = new CompanionService("测试",dir);
            Check(reopened.ChooseLetterOpening(now.AddMinutes(3),.95)==LetterOpening.Either,
                "A later factual chat establishes activity even when its contents stay private");
            Change(dir,p=> {
                p.Turns.RemoveRange(2,2); p.Turns[0].Content="嗯 那就好"; p.Turns[1].Content="我在这待着，不吵你。";
            });
            Check(reopened.ChooseLetterOpening(now,.95)==LetterOpening.Either,"The assistant's own speculation cannot set quiet time");
            Check(reopened.LetterStatusForChat("今天怎么不主动说话啦 不开心吗",who).Contains("还没有记录") &&
                reopened.LetterStatusForChat("午睡刚醒",who)=="","Only a direct question about letters gets a status");
            reopened.RecordLetterCheck(who,old,LetterOutcome.NoMaterial);
            var loaded=new CompanionService("重开",dir);
            Check(loaded.LastLetterSummary(who).Contains("14:53") && loaded.LastLetterSummary(who).Contains("没有找到"),
                "The actual Beijing timestamp and outcome survive restart");
            string other=loaded.SavePersona(null,"另一位","喜欢下棋");
            loaded.SelectPersona(other);
            loaded.RecordLetterCheck(who,now,LetterOutcome.Declined);
            Check(loaded.LastLetterSummary(other).Contains("还没有记录") && loaded.LastLetterSummary(who).Contains("没有找到"),
                "Late callbacks cannot write an outcome for a different persona");
        }

        internal static void Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pet-initiative-" + Guid.NewGuid().ToString("N"));
            try { Exercise(dir); WakeEvidence(Path.Combine(dir,"wake")); Console.WriteLine("Letter opportunities passed: mood, silence, recent app input vs goodbyes, persisted outcomes, quoted moments, pacing and privacy."); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
