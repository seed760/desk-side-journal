using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        internal const string FirstGreeting="你好吖，和我聊聊天吧。";
        private const string FirstMeetingReceipt="first-meeting";
        private const string FirstMeetingSource="与知乎娘的初识";

        internal bool NeedsFirstMeeting { get { return Access(s=>s.AwaitingFirstMeeting && !s.FirstMeetingUtc.HasValue); } }

        // The date survives erasing memories or chat. A replay must never restore erased words.
        internal bool CompleteFirstMeeting()
        {
            string persona=Access(s=>{
                if (s.FirstMeetingUtc.HasValue) return null;
                var now=DateTime.UtcNow;
                var owner=s.Character(s.PersonaId);
                var note=new MemoryNode {Id=Guid.NewGuid().ToString("N"),Kind=MemoryKind.Letter,
                    Text=FirstGreeting,Source=FirstMeetingSource,UpdatedUtc=now};
                owner.Memories.Add(note);
                if (owner.Letters==null) owner.Letters=new List<ChatLetter>();
                owner.Letters.Add(new ChatLetter {Receipt=FirstMeetingReceipt,DiaryMessageId=NewDiaryId("l"),MemoryId=note.Id,
                    Body=FirstGreeting,SentAtUtc=now,AfterRound=Math.Max(owner.CompletedRounds,owner.Turns.Count/2)});
                s.FirstMeetingUtc=now;
                s.FirstMeetingMusicPending=s.AwaitingFirstMeeting;
                s.AwaitingFirstMeeting=false;
                s.PendingFirstGreetingFor=owner.Id;
                s.ConversationRevision++;
                AwardAchievement(s,"first_meeting");
                return owner.Id;
            },true,id=>id!=null);
            if (persona==null) return false;
            var changed=LetterDelivered;
            if (changed!=null) changed(persona);
            ScheduleMemoryLearning();
            return true;
        }

        internal bool PendingFirstGreeting(bool consume)
        {
            return Access(s=>{
                if (s.PendingFirstGreetingFor!=s.PersonaId) return false;
                if (consume) s.PendingFirstGreetingFor=null;
                return true;
            },consume,found=>found);
        }

        internal bool TakeFirstMeetingMusic()
        {
            return Access(s=>{
                bool pending=s.FirstMeetingMusicPending;
                s.FirstMeetingMusicPending=false;
                return pending;
            },true,pending=>pending);
        }

        internal ApiProfile FirstMeetingModel()
        {
            var active=ActiveProfile;
            return Profiles.OrderByDescending(p=>p.Id==active.Id).FirstOrDefault(p=>
                String.Equals(p.BaseUrl.TrimEnd('/'),DeepSeekBaseUrl,StringComparison.OrdinalIgnoreCase) ||
                String.Equals(p.BaseUrl.TrimEnd('/'),DeepSeekBaseUrl+"/v1",StringComparison.OrdinalIgnoreCase));
        }

        internal string FirstMeetingConnectionHint()
        {
            var active=ActiveProfile;
            var endpoint=ParseEndpoint(active.BaseUrl);
            string current="留空将沿用「"+active.Name+"」的 "+active.Model+"（"+endpoint.Authority+"）。";
            if (active.HasKey) return current+"此接口已保存密钥。";
            if (IsLocal(endpoint)) return current+"此本机接口将以免密方式请求。";
            return current+"此接口尚未填写密钥，补填后才能聊天。";
        }
    }

    public partial class DeskPanel
    {
        internal event Action FirstMeetingFinished;
        internal bool PendingFirstGreeting(bool consume) { return service.PendingFirstGreeting(consume); }
    }
}
