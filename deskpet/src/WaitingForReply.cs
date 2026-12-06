using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    public sealed class OwnSpeechFeeling
    {
        public string first { get; set; }
        public string strength { get; set; }
        public string quote { get; set; }
        private static readonly HashSet<string> labels=new HashSet<string>(CharacterAffect.FeelingNames.Split('、'));
        internal static bool Valid(string label,string level)
        { return label!=null && labels.Contains(label) && (level=="轻" || level=="明显" || level=="强"); }
        internal bool Applies(string words)
        { return Valid(first,strength) && !String.IsNullOrWhiteSpace(quote) && quote.Length<=96 && words!=null && words.Contains(quote); }
        internal const string Guide="另外，你自己说出口的哪句话让你此刻有所感受？比如你真想听后续，可选期待；随口分享也可以说完就放下。"+
            "可选字段 self 填 null 或 {\"first\":\"期待\",\"strength\":\"轻\",\"quote\":\"逐字摘你将发的正文\"}。感受从"+CharacterAffect.FeelingNames+"选，程度为轻、明显、强。";
        internal const string DraftGuide="用 JSON 返回 {\"text\":\"给对方的正文\",\"self\":null}。决定沉默时 text 填沉默。"+Guide;
        internal const string TagGuide="自己对刚说出口的话也真的有感受、还惦记后续时，可另起一行写 [[self:感受|程度|你正文中的连续原话]]。没有就省略。";
        internal static OwnSpeechFeeling Read(object data,string words)
        {
            var row=data as Dictionary<string,object>;
            if (row==null) return null;
            object label,level,quote;
            if (!row.TryGetValue("first",out label) || !row.TryGetValue("strength",out level) || !row.TryGetValue("quote",out quote)) return null;
            var note=new OwnSpeechFeeling{ first=label as string,strength=level as string,quote=quote as string };
            return note.Applies(words) ? note : null;
        }
        internal static string Draft(string raw,out OwnSpeechFeeling own)
        {
            own=null;
            string text=(raw??"").Trim();
            if (text.StartsWith("```")) text=Regex.Replace(text,@"\A```(?:json)?\s*|\s*```\z","",RegexOptions.IgnoreCase);
            if (!text.StartsWith("{")) return raw;
            var data=Parse(text); object body,field;
            if (data==null || !data.TryGetValue("text",out body) || !(body is string)) return null;
            if (data.TryGetValue("self",out field)) own=Read(field,(string)body);
            return (string)body;
        }
        internal static Dictionary<string,object> Parse(string text)
        {
            try { return new JavaScriptSerializer().DeserializeObject(text??"") as Dictionary<string,object>; }
            catch (ArgumentException) { return null; } catch (InvalidOperationException) { return null; }
        }
        internal static OwnSpeechFeeling TakeTag(ref string text)
        {
            var match=Regex.Match(text,@"(?im)^[ \t]*\[\[self[:：]([^\r\n]*)$");
            if (!match.Success) return null;
            text=Regex.Replace(text,@"(?im)^[ \t]*\[\[self[:：][^\r\n]*$","").Trim();
            var parts=match.Groups[1].Value.Trim();
            if (!parts.EndsWith("]]")) return null;
            var fields=parts.Substring(0,parts.Length-2).Split('|');
            if (fields.Length!=3) return null;
            var note=new OwnSpeechFeeling{first=fields[0].Trim(),strength=fields[1].Trim(),quote=fields[2].Trim()};
            return note.Applies(text) ? note : null;
        }
    }

    internal sealed class WaitingForReply
    {
        public string SourceId {get;set;}
        public DateTime AtUtc {get;set;}
        public long OnlineStart {get;set;}
        public long LastOnline {get;set;}
        public string ReviewId {get;set;}
        public string InitialFeeling {get;set;}
        public bool Closed {get;set;}
        public bool UnansweredBondRecorded {get;set;}
    }

    internal sealed class WaitReview
    {
        public string Id {get;set;}
        public bool IndependentSilence {get;set;}
        public string SourceId {get;set;}
        public string[] EvidenceIds {get;set;}
        public string Feeling {get;set;}
        public string Reason {get;set;}
        public string Response {get;set;}
        public string Action {get;set;}
        public DateTime AtUtc {get;set;}
        public long Online {get;set;}
    }

    internal sealed class WaitingAssessment
    {
        internal readonly string Id=Guid.NewGuid().ToString("N");
        internal readonly WeatherAccessReceipt WeatherAccess=new WeatherAccessReceipt();
        internal string SourceId,PreviousId,PreviousReviewId,Binding,Context,Text,Choice,Response,Reason;
        internal QuietLetterSeed QuietSeed;
        internal AgreementSelection Agreements;
        internal string LatestLetterId,LatestChatId;
        internal bool? Unread;
        internal bool Keep,BondEnabled,AlreadyChecked;
        internal string SourceWords;
        internal DateTime SourceAt;
        internal long Revision,Online;
        internal int AccountRevision;
        internal ReadingAccess Access;
        internal ReadingPersonaSnapshot Persona;
        internal ModelTaskProfile Model;
        internal long? UnansweredMinutes;
        internal OwnSpeechFeeling Mood,Outgoing;
        internal BondChange Bond;
        internal List<ChatEntry> Speakers;
        internal readonly HashSet<string> Evidence=new HashSet<string>();
    }

    public sealed partial class CompanionService
    {
        private long OnlineForLetters()
        { var prefs=DesktopPreferences.Read(DataDirectory); return prefs==null ? 0 : Math.Max(0,prefs.SpeechOnlineTicks); }

        private void RememberOwnSpeech(StoredPersona owner,string id,OwnSpeechFeeling own,string words,DateTime now)
        {
            if (owner.PauseEmotionalContinuity || id==null) return;
            if (own!=null && !own.Applies(words)) own=null;
            var pending=new WaitingForReply {SourceId=id,AtUtc=now.ToUniversalTime(),OnlineStart=OnlineForLetters(),
                InitialFeeling=own==null ? null : own.first};
            if (id.StartsWith("a")) owner.ChatWait=pending; else owner.Waiting=pending;
            CharacterAffect.RecordOwn(owner,"own/"+id,own,now);
        }

        private string WaitingWords(StoredPersona p,string id,out ChatLetter letter,Lazy<DiaryArchive> diary=null)
        {
            var delivered=(p.Letters??new List<ChatLetter>()).LastOrDefault(l=>l.DiaryMessageId==id);
            letter=delivered;
            if (delivered!=null)
                return !delivered.DiaryForgotten && VisibleLetter(delivered,Zhihu.ReadingScope) &&
                    (delivered.MemoryId==null || NotebookNotes(p).Any(n=>n.Id==delivered.MemoryId && !n.DiarySuperseded &&
                        (DesktopOccasion.Receipt.IsMatch(delivered.Receipt) || n.Text==Clip(delivered.Body,MaxMemoryText)))) ? delivered.Body : null;
            var answer=p.Turns.LastOrDefault(t=>t.Role=="assistant" && t.DiaryMessageId==id);
            if (answer==null || answer.Silent || answer.DiaryShown==null || OwnSpeechAccess(p,answer,diary)==null) return null;
            return ReplyExposure.Visible(answer,answer.DiaryShown);
        }

        private ChatEntry OwnSpeechAccess(StoredPersona p,ChatEntry answer,Lazy<DiaryArchive> diary=null)
        {
            string scope=Zhihu.ReadingScope;
            if (answer.DiarySuperseded || !CanReplayArchiveEntry(p,answer,scope)) return null;
            var origin=new ChatEntry{ReadingScope=answer.ReadingScope,ProfileWebOwner=answer.ProfileWebOwner,ProfilePermissions=answer.ProfilePermissions};
            if (answer.DiaryPageIds!=null && answer.DiaryPageIds.Count>0) {
                var receipt=diary==null ? DiaryReceipt(p,answer.DiaryPageIds) : MakeDiaryReceipt(p,diary.Value,answer.DiaryPageIds);
                if (receipt.ExcludeFromContext) return null;
                MergeDiaryReceipt(origin,receipt);
            }
            var permissions=new HashSet<string>(origin.ProfilePermissions??new string[0]);
            var ids=new HashSet<string>(answer.MemoryIds??new List<string>());
            if (origin.MemoryIds!=null) ids.UnionWith(origin.MemoryIds);
            if (ids.Count>0) {
                foreach (var note in NotebookNotes(p).Where(n=>ids.Contains(n.Id))) {
                    if (!NotebookAccessAllowed(note,scope,Zhihu)) return null;
                    ids.Remove(note.Id);
                    origin.ReadingScope=origin.ReadingScope??note.Binding;
                    if (note.ReadAccess==null) continue;
                    if (note.ReadAccess.Sources!=null) permissions.UnionWith(note.ReadAccess.Sources);
                    origin.ProfileWebOwner=origin.ProfileWebOwner??note.ReadAccess.WebOwner;
                }
                if (ids.Count>0) return null;
            }
            origin.ProfilePermissions=permissions.Count>0 ? permissions.ToArray() : null;
            return CanUseProfileEntry(origin,scope) ? origin : null;
        }

        private static WaitingForReply Pending(StoredPersona owner,string id)
        { return owner.Waiting!=null && owner.Waiting.SourceId==id ? owner.Waiting :
            owner.ChatWait!=null && owner.ChatWait.SourceId==id ? owner.ChatWait : null; }

        private static string WaitWords(string words)
        {
            // A promise to return later is evidence here even when it is unsuitable as a new topic.
            if (String.IsNullOrWhiteSpace(words) || PrivateDetails.IsMatch(words) || words.Contains("[[") ||
                Regex.IsMatch(words,@"file:|[a-z]:[\\/]|\\\\|://[^\s/]*@",RegexOptions.IgnoreCase)) return null;
            return Clip(Regex.Replace(words,@"https?://[^\s，。！？「」<>]+","（网址）",RegexOptions.IgnoreCase),250);
        }

        internal WaitingAssessment WaitingAt(DateTime now,QuietLetterSeed quietSeed=null)
        {
            return Access(s=>{
                var p=s.Character(s.PersonaId);
                var model=ConfiguredModel(s);
                if (p.PauseEmotionalContinuity || model==null || sendGate.CurrentCount==0 || !LetterDue(s,now) ||
                    quietSeed!=null && !CurrentSeed(s,quietSeed) ||
                    ConversationPause(p,now)!=LetterOutcome.None) return null;
                ChatLetter letter=null; WaitingForReply anchor=null; string words=null;
                ChatEntry origin=null;
                var diary=new Lazy<DiaryArchive>(()=>new DiaryArchive(this,p));
                foreach (var pending in new[]{p.Waiting,p.ChatWait}.Where(w=>w!=null && !w.Closed).OrderByDescending(w=>w.AtUtc)) {
                    ChatLetter found;
                    string visible=WaitingWords(p,pending.SourceId,out found,diary);
                    if (String.IsNullOrWhiteSpace(visible)) continue;
                    var access=found==null ? OwnSpeechAccess(p,p.Turns.Last(t=>t.DiaryMessageId==pending.SourceId),diary) : null;
                    // A general choice may have seen mixed account material. Its separate reflection uses only local conversation.
                    if (quietSeed!=null && (found!=null && (found.Binding!=null || found.ReadAccess!=null) ||
                        access!=null && (access.ReadingScope!=null || access.ProfilePermissions!=null) || WaitWords(visible)==null)) continue;
                    words=visible; anchor=pending; letter=found; origin=access; break;
                }
                long online=OnlineForLetters();
                if (p.LastWaitReview!=null && online-p.LastWaitReview.Online<MinimumLetterInterval.Ticks)
                    return new WaitingAssessment {AlreadyChecked=true};
                if (anchor==null && quietSeed==null) return null;
                var a=new WaitingAssessment {QuietSeed=quietSeed,SourceId=anchor==null ? null : anchor.SourceId,
                    PreviousId=anchor==null ? null : anchor.ReviewId,PreviousReviewId=p.LastWaitReview==null ? null : p.LastWaitReview.Id,
                    LatestLetterId=p.Waiting==null ? null : p.Waiting.SourceId,LatestChatId=p.ChatWait==null ? null : p.ChatWait.SourceId,
                    Online=online,SourceAt=anchor==null ? now : anchor.AtUtc,
                    AlreadyChecked=anchor!=null && anchor.ReviewId!=null && online-anchor.LastOnline<MinimumLetterInterval.Ticks,
                    SourceWords=words,Persona=new ReadingPersonaSnapshot {Persona=p.Snapshot(),Revision=s.PersonaRevision},
                    Model=model,Revision=s.ConversationRevision,AccountRevision=Zhihu.Revision,Binding=letter==null ? null : letter.Binding,
                    Access=letter==null ? null : letter.ReadAccess,Unread=letter==null ? (bool?)null : letter.Unread,
                    BondEnabled=DesktopPreferences.Load(DataDirectory).ModelBond};
                if (origin!=null) {
                    a.Binding=origin.ReadingScope;
                    if (origin.ProfilePermissions!=null || a.Binding!=null) a.Access=new ReadingAccess {
                        Sources=origin.ProfilePermissions??new string[0],PublicReading=origin.ProfilePermissions==null,WebOwner=origin.ProfileWebOwner};
                }
                if (a.AlreadyChecked) return a;
                if (a.SourceId!=null) a.Evidence.Add(a.SourceId);
                // A wait decision can quote only visible, first-person conversation. Other people's speech and
                // restricted turns are never repackaged as evidence about this relationship.
                var turns=new List<object>(); a.Speakers=new List<ChatEntry>(); int later=0;
                var originals=new Dictionary<string,string>(StringComparer.Ordinal);
                int afterIndex=anchor==null ? p.Turns.Count : letter==null ? p.Turns.FindLastIndex(t=>t.DiaryMessageId==anchor.SourceId)+1 :
                    (int)Math.Max(0,p.Turns.Count-2L*(Math.Max(p.CompletedRounds,p.Turns.Count/2)-letter.AfterRound));
                for (int i=p.Turns.Count-2;i>=0;i-=2) {
                    var q=p.Turns[i]; var r=p.Turns[i+1];
                    bool after=anchor!=null && (q.SentAtUtc.HasValue ? q.SentAtUtc.Value<=now &&
                        (q.SentAtUtc.Value>a.SourceAt || q.SentAtUtc.Value==a.SourceAt && i>=afterIndex) : i>=afterIndex);
                    if (after) later++;
                    if (!q.SentAtUtc.HasValue || q.SentAtUtc.Value>now) continue;
                    if (turns.Count>=12 && q.SentAtUtc.Value<=a.SourceAt) break;
                    if (turns.Count>=12 || q.DiarySuperseded || r.DiarySuperseded || q.ForwardedQuote || q.DiscussionExcerpt!=null ||
                        !CanReplayArchiveEntry(p,q,Zhihu.ReadingScope) || !CanReplayArchiveEntry(p,r,Zhihu.ReadingScope)) continue;
                    if (quietSeed!=null && (q.ReadingScope!=null || q.ProfilePermissions!=null || q.ProfileRequestKey!=null || q.ZhihuRead!=null ||
                        r.ZhihuRead!=null || r.ProfileRequestKey!=null || r.Sources!=null && r.Sources.Count>0 || r.BrowserVisits!=null && r.BrowserVisits.Count>0)) continue;
                    var permitted=OwnSpeechAccess(p,r,diary);
                    bool shareable=permitted!=null && (permitted.ReadingScope==null || permitted.ReadingScope==a.Binding) &&
                        (permitted.ProfilePermissions==null || a.Access!=null && a.Access.Sources!=null && permitted.ProfilePermissions.All(a.Access.Sources.Contains));
                    if (!shareable && !IndependentDiaryQuestion(p,q,r,Zhihu.ReadingScope)) continue;
                    string user=WaitWords(q.Content);
                    if (user==null) continue;
                    var shown=!shareable ? null : i+2<p.Turns.Count ? ReplyExposure.Visible(r,p.Turns[i+2].PreviousVisibleLengths??r.DiaryShown) :
                        r.DiaryShown==null ? null : ReplyExposure.Visible(r,r.DiaryShown);
                    string assistant=WaitWords(shown);
                    if (q.DiaryMessageId!=null) originals[q.DiaryMessageId]=user;
                    if (r.DiaryMessageId!=null) originals[r.DiaryMessageId]=assistant;
                    turns.Add(new {user=user,assistant=assistant,time=BeijingTime.FromUtc(q.SentAtUtc.Value).ToString("yyyy-MM-dd HH:mm"),
                        after=after});
                    a.Speakers.Add(q);
                    if (q.DiaryMessageId!=null) a.Evidence.Add(q.DiaryMessageId);
                    if (shown!=null && r.DiaryMessageId!=null) a.Evidence.Add(r.DiaryMessageId);
                }
                turns.Reverse();
                a.Agreements=LetterAgreements(p,(words??"")+" "+String.Join(" ",a.Speakers.Take(2).Select(q=>Clip(q.Content,120))),now,true,originals);
                a.Evidence.UnionWith(a.Agreements.Pages.Select(page=>page.Id));
                var memories=BringCloseDiaryPages(p,a.Agreements).Where(page=>{
                    var receipt=MakeDiaryReceipt(p,diary.Value,new[]{page.Id});
                    return !receipt.ExcludeFromContext && receipt.ReadingScope==null && receipt.ProfilePermissions==null;
                }).Select(page=>{a.Evidence.Add(page.NotebookSource==null ? page.Id : page.NotebookSource.Id);return CloseDiaryThought(page);}).ToList();
                string weather=AllowsOccasion("weather",automatic:true) ? LocalWeather.CachedContext(DataDirectory,now,a.WeatherAccess) : null;
                long? minutes=anchor==null ? (long?)null : Math.Max(0,(online-anchor.OnlineStart)/TimeSpan.TicksPerMinute);
                if (anchor!=null && minutes>0 && later==0 && !anchor.UnansweredBondRecorded) a.UnansweredMinutes=minutes;
                var last=p.LastWaitReview;
                a.Context=Serializer().Serialize(new {
                    source=anchor==null ? null : letter==null ? "聊天里已经显示的回复" : "已经投递的整封来信",
                    said=quietSeed==null ? words : WaitWords(words),sent_beijing=anchor==null ? null : BeijingTime.FromUtc(a.SourceAt).ToString("yyyy-MM-dd HH:mm"),
                    online_wait_minutes=minutes,opened=anchor==null ? null : letter==null ? "这部分已显示，是否仔细看了未知" : letter.Unread ? "是否看到未知" : "已打开手记，是否仔细看了未知",
                    messages_since=anchor==null ? (int?)null : later,conversation=turns,previous_feeling=anchor==null ? null : anchor.InitialFeeling,
                    last_review=last!=null && last.SourceId==a.SourceId ? new {last.Feeling,last.Reason,last.Response,last.Action,
                        time=BeijingTime.FromUtc(last.AtUtc).ToString("yyyy-MM-dd HH:mm")} : null,
                    situation=DescribeLetterSituation(p,now,a.Agreements),diary=memories,
                    agenda=AllowsOccasion("agenda",automatic:true) ? AgendaChat.Read(DataDirectory) : null,weather=weather
                });
                return a;
            });
        }

        private bool WaitingCurrent(CompanionState s,WaitingAssessment a)
        {
            if (!a.WeatherAccess.Current || !CurrentModel(s,a.Model) || !SameReadingPersona(s,a.Persona) || sendGate.CurrentCount==0 ||
                s.ConversationRevision!=a.Revision || Zhihu.Revision!=a.AccountRevision) return false;
            var p=s.Character(s.PersonaId);
            if (!CurrentAgreements(p,a.Agreements,DateTime.UtcNow)) return false;
            if (p.PauseEmotionalContinuity || a.LatestLetterId!=(p.Waiting==null ? null : p.Waiting.SourceId) ||
                a.LatestChatId!=(p.ChatWait==null ? null : p.ChatWait.SourceId) || a.PreviousReviewId!=(p.LastWaitReview==null ? null : p.LastWaitReview.Id) ||
                a.QuietSeed!=null && !CurrentSeed(s,a.QuietSeed)) return false;
            if (a.SourceId==null) return a.QuietSeed!=null;
            var w=Pending(p,a.SourceId); ChatLetter letter;
            return w!=null && !w.Closed && w.ReviewId==a.PreviousId &&
                a.SourceWords==WaitingWords(p,a.SourceId,out letter) && a.Unread==(letter==null ? (bool?)null : letter.Unread);
        }

        internal bool FinishWaiting(WaitingAssessment a,DateTime now,CancellationToken token)
        {
            var ok=Access(s=>{
                token.ThrowIfCancellationRequested();
                if (!WaitingCurrent(s,a)) return false;
                ApplyWaiting(s.Character(s.PersonaId),a,now);
                AwardFeelingMilestones(s,s.Character(s.PersonaId),now);
                return true;
            },true,changed=>changed);
            if (ok) NotifyRelationship(a.Persona.Persona.Id);
            return ok;
        }

        private void ApplyWaiting(StoredPersona p,WaitingAssessment a,DateTime now)
        {
            var w=Pending(p,a.SourceId);
            if (w!=null && a.QuietSeed==null) { w.LastOnline=a.Online; w.ReviewId=a.Id; w.Closed=!a.Keep; }
            var joy=CharacterAffect.At(p,now).Joy;
            CharacterAffect.RecordOwn(p,"wait/"+a.Id,a.Mood,now);
            if (a.BondEnabled && a.Bond!=null && DesktopPreferences.Load(DataDirectory).ModelBond) {
                if (a.Bond.WaitingEvidence) a.Bond.AtUtc=now.ToUniversalTime();
                DialogueBond.Record(p,a.Bond,joy);
                if (w!=null && a.Bond.WaitingEvidence) w.UnansweredBondRecorded=true;
            }
            p.LastWaitReview=new WaitReview {Id=a.Id,IndependentSilence=a.QuietSeed!=null,SourceId=a.SourceId,EvidenceIds=a.Evidence.ToArray(),AtUtc=now.ToUniversalTime(),Online=a.Online,Response=a.Response,Action=a.Choice,Reason=a.WeatherAccess.UsedDeviceLocation ? null : a.Reason,
                Feeling=a.Mood==null ? null : a.Mood.first};
        }

        private static void RetireWaitingEvidence(StoredPersona owner,string changedId)
        {
            var retired=new HashSet<string>(owner.Turns.Where(t=>t.ExcludeFromContext || t.DiarySuperseded).Select(t=>t.DiaryMessageId));
            retired.Add(changedId);
            var letters=owner.Letters??new List<ChatLetter>();
            var notes=NotebookNotes(owner).ToLookup(n=>n.Id);
            foreach (var l in letters) {
                if (l.WaitEvidenceIds!=null && l.WaitEvidenceIds.Any(retired.Contains)) {
                    l.DiaryForgotten=true; l.DiaryConsidered=true;
                    foreach (var n in notes[l.MemoryId]) n.DiarySuperseded=true;
                }
                if (l.DiaryForgotten || l.MemoryId==changedId || notes[l.MemoryId].Any(n=>n.DiarySuperseded))
                    retired.Add(l.DiaryMessageId);
            }
            var review=owner.LastWaitReview;
            if (review!=null && (review.SourceId!=null && retired.Contains(review.SourceId) || review.EvidenceIds!=null && review.EvidenceIds.Any(retired.Contains)))
                owner.LastWaitReview=null;
            if (owner.BondChanges!=null) owner.BondChanges.RemoveAll(c=>c.WaitingEvidence && retired.Contains(c.TurnId.Substring(5)));
        }

        private void DescribeWaiting(StoredPersona p,CharacterAffect mood,DateTime now)
        {
            var review=p.LastWaitReview;
            foreach (var w in new[]{p.Waiting,p.ChatWait}.Where(w=>w!=null && w.InitialFeeling!=null).OrderByDescending(w=>w.AtUtc)) {
                ChatLetter origin; string words=WaitingWords(p,w.SourceId,out origin);
                if (words==null || !MoodClock.Fresh(p,w.AtUtc,now,TimeSpan.FromHours(4))) continue;
                AppendStatus(mood,BeijingTime.FromUtc(w.AtUtc).ToString("MM-dd HH:mm")+" · "+(origin==null ? "聊天说完" : "来信寄出")+
                    " · "+w.InitialFeeling+"　「"+Clip(words.Replace('\n',' '),52)+"」");
                if ((p.Feeling==null || p.Feeling.AtUtc<=w.AtUtc) && (review==null || review.AtUtc<=w.AtUtc) &&
                    MoodClock.Fresh(p,w.AtUtc,now,TimeSpan.FromMinutes(25))) mood.First=w.InitialFeeling;
                break;
            }
            if (review==null) return;
            ChatLetter letter; string source=review.SourceId==null ? null : WaitingWords(p,review.SourceId,out letter);
            if (source==null && (review.SourceId!=null || !review.IndependentSilence)) return;
            string occasion=source==null ? "这次选择沉默" : "等待回话「"+Clip(source.Replace('\n',' '),52)+"」 · "+review.Response;
            AppendStatus(mood,BeijingTime.FromUtc(review.AtUtc).ToString("MM-dd HH:mm")+" · "+occasion+" · "+(review.Feeling??"心情未变")+" · "+
                (review.Action=="quiet" ? "留了安静" : review.Action=="other" ? "转去考虑别的话题" : "接着说了")+
                (String.IsNullOrEmpty(review.Reason) ? "" : "。"+review.Reason));
            if (review.Feeling!=null && (p.Feeling==null || p.Feeling.AtUtc<=review.AtUtc) &&
                (p.Waiting==null || p.Waiting.InitialFeeling==null || p.Waiting.AtUtc<=review.AtUtc) &&
                (p.ChatWait==null || p.ChatWait.InitialFeeling==null || p.ChatWait.AtUtc<=review.AtUtc) &&
                MoodClock.Fresh(p,review.AtUtc,now,TimeSpan.FromMinutes(25))) mood.First=review.Feeling;
        }
        private static void AppendStatus(CharacterAffect mood,string text)
        { mood.Status+=(String.IsNullOrEmpty(mood.Status) ? "" : "\n")+text; mood.CanClear=true; }

        internal static bool ReadWaiting(WaitingAssessment a,string raw)
        {
            var row=OwnSpeechFeeling.Parse(raw);
            if (row==null) return false;
            Func<string,object> field=k=>{object v;return row.TryGetValue(k,out v) ? v : null;};
            if (a.QuietSeed!=null && !row.ContainsKey("mood") && !row.ContainsKey("rapport")) return false;
            a.Choice=a.QuietSeed==null ? field("choice") as string : "quiet";
            if (a.Choice!="quiet" && a.Choice!="continue" && a.Choice!="other") return false;
            string reason=field("reason") as string;
            if (!String.IsNullOrWhiteSpace(reason) && reason.Length<=120 && !reason.Any(Char.IsControl)) a.Reason=reason;
            string response=field("response") as string,userQuote=field("user_quote") as string;
            var witness=String.IsNullOrWhiteSpace(userQuote) ? null : a.Speakers.FirstOrDefault(q=>WaitWords(q.Content).Contains(userQuote));
            a.Response=(response=="answered" || response=="other_topic") && witness!=null && witness.SentAtUtc>a.SourceAt ?
                (response=="answered" ? "接了上次的话" : "聊了别的话") : "没有确认接上话";
            a.Keep=field("keep_waiting") is bool && (bool)field("keep_waiting");
            var mood=field("mood") as Dictionary<string,object>;
            if (mood!=null) {
                object first,level,nestedReason;
                if (a.Reason==null && mood.TryGetValue("reason",out nestedReason) && nestedReason is string &&
                    ((string)nestedReason).Length<=120 && !((string)nestedReason).Any(Char.IsControl)) a.Reason=(string)nestedReason;
                if (mood.TryGetValue("first",out first) && mood.TryGetValue("strength",out level) &&
                    OwnSpeechFeeling.Valid(first as string,level as string))
                    a.Mood=new OwnSpeechFeeling{first=(string)first,strength=(string)level};
            }
            string direction=field("rapport") as string;
            if (a.BondEnabled && a.Binding==null && a.Access==null && (direction=="hurt" || direction=="closer")) {
                if (a.Choice=="quiet" && field("basis") as string=="unanswered") {
                    // Silence has no user quotation. Keep the observed wait distinct from the model's interpretation.
                    if (a.UnansweredMinutes.HasValue && direction=="hurt" && String.IsNullOrWhiteSpace(userQuote))
                        a.Bond=new BondChange {TurnId="wait/"+a.SourceId,AtUtc=a.SourceAt,Change=-1,
                            Quote="她的话送出后，桌宠在线等了 "+a.UnansweredMinutes.Value+" 分钟，期间未收到新消息。"};
                } else if (witness!=null && userQuote.Length<=96 && witness.PictureId==null &&
                    witness.ReadingScope==null && witness.ProfilePermissions==null && witness.ProfileRequestKey==null) {
                    // Reuse the originating dialogue receipt: re-reading one promise cannot move the score twice.
                    var q=new ChatEntry {Role="user",Content=witness.Content,LearningId=witness.LearningId??witness.DiaryMessageId,SentAtUtc=witness.SentAtUtc};
                    a.Bond=GroundBond(q,direction,userQuote);
                }
            }
            if (a.Choice=="continue") {
                a.Text=LetterDraft(field("text") as string);
                if (a.Text==null) return false;
                a.Outgoing=OwnSpeechFeeling.Read(field("self"),a.Text);
            }
            return true;
        }
    }
}
