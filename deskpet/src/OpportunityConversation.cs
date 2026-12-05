using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class LetterMaterialReceipt
    {
        internal readonly ChatEntry Receipt=new ChatEntry {Content=""};
        internal readonly List<ChatSource> Observed=new List<ChatSource>();
        internal ChatSource Reference, Enclosure;
        internal ChatImageAttachment Picture;
        internal DesktopPreferences Settings;
        internal readonly WeatherAccessReceipt WeatherAccess=new WeatherAccessReceipt();
        internal int AccountRevision;
        internal bool HasAttachment { get { return Picture!=null || Receipt.Artwork!=null; } }
        internal bool Scoped { get { return Receipt.ProfilePermissions!=null || Receipt.ReadingScope!=null; } }
        internal bool CanKeepWaitReason(WaitingAssessment wait)
        {
            if (WeatherAccess.UsedDeviceLocation || wait.WeatherAccess.UsedDeviceLocation) return false;
            if (Receipt.ReadingScope!=null && Receipt.ReadingScope!=wait.Binding) return false;
            var required=Receipt.ProfilePermissions??new string[0];
            if (required.Length==0) return true;
            return wait.Access!=null && wait.Access.Sources!=null && required.All(wait.Access.Sources.Contains) &&
                (Receipt.ProfileWebOwner==null || Receipt.ProfileWebOwner==wait.Access.WebOwner);
        }
        internal void SelectSources(Dictionary<string,object> row)
        {
            object url;
            if (row.TryGetValue("link_url",out url)) Enclosure=Observed.FirstOrDefault(s=>s.Url==(url as string));
            if (row.TryGetValue("reference_url",out url)) Reference=Observed.FirstOrDefault(s=>s.Url==(url as string));
            Reference=Reference??Enclosure;
        }
        internal bool Current(DesktopPreferences p)
        {
            return WeatherAccess.Current && p!=null && p.ModelInitiative && !p.MuteLetters && p.MuteWeatherLetters==Settings.MuteWeatherLetters &&
                p.MuteTimeLetters==Settings.MuteTimeLetters && p.MuteAgendaLetters==Settings.MuteAgendaLetters &&
                p.ModelProfile==Settings.ModelProfile && p.SearchGrade==Settings.SearchGrade && p.ImageGrade==Settings.ImageGrade &&
                p.AllowPublicBrowsing==Settings.AllowPublicBrowsing && p.ReadingGrade==Settings.ReadingGrade;
        }
    }

    public sealed partial class CompanionService
    {
        internal async Task<string> WriteOpportunityAsync(QuietLetterSeed seed,ReplyExposure exposure,DateTime now,string instructions,
            Func<ModelTaskProfile,string,string,int,CancellationToken,Task<string>> model,CancellationToken token)
        {
            var state=Access(s=>s);
            var owner=state.Character(state.PersonaId);
            var prefs=DesktopPreferences.Load(DataDirectory);
            var material=new LetterMaterialReceipt {Settings=prefs,AccountRevision=Zhihu.Revision};
            seed.Media=material;
            if (!CurrentSeed(state,seed)) throw new OperationCanceledException();
            var api=state.Api(state.ApiId);
            string scope=Zhihu.ReadingScope;
            var lengths=exposure==null ? null : exposure.For(owner,scope);
            using (var tools=new ChatToolConversation(this,state,owner,material.AccountRevision,prefs,lengths,true)) {
                tools.WeatherAccess=material.WeatherAccess;
                tools.OpportunityCurrent=()=>IsQuietLetterCurrent(seed);
                var timeline=new ChatTemporalContext(now);
                var history=new ConversationHistoryLines();
                var permissions=new HashSet<string>(StringComparer.Ordinal);
                bool scoped;
                var latest=owner.Turns.LastOrDefault(t=>t.Role=="user" && !t.ForwardedQuote && CanReplayArchiveEntry(owner,t,scope));
                var scene=latest==null ? "" : Clip(latest.Content,240);
                SharedMoment shared=null;
                var context=Context(owner,scene,Zhihu.IsConnected,scope,new List<MemoryNode>(),out scoped,
                    previousVisibleLengths:lengths,requestedProfilePermissions:permissions,forwardedQuote:false,timeline:timeline,sentAtUtc:now,
                    usingRelationship:m=>shared=m,historyLines:history,proactive:true);
                context.RemoveAt(context.Count-1); // The wake-up is not a message from the user.
                var receipt=material.Receipt;
                receipt.ReadingScope=scoped ? scope : null;
                receipt.ProfilePermissions=permissions.Count==0 ? null : permissions.ToArray();
                receipt.ConversationSourceIds=new List<string>(history.SummarySources);
                var letters=(owner.Letters??new List<ChatLetter>()).Where(l=>!l.DiaryForgotten && VisibleLetter(l,scope) &&
                    !(l.Binding==null && DesktopOccasion.Receipt.IsMatch(l.Receipt)) &&
                    NotebookNotes(owner).Any(n=>n.Id==l.MemoryId && !n.DiarySuperseded && n.Text==Clip(l.Body,MaxMemoryText)))
                    .Reverse().Take(6).Reverse().ToList();
                foreach (var letter in letters) {
                    if (letter.DiaryMessageId!=null) receipt.ConversationSourceIds.Add(letter.DiaryMessageId);
                    if (letter.Binding!=null) receipt.ReadingScope=letter.Binding;
                    if (letter.ReadAccess!=null) {
                        permissions.UnionWith(letter.ReadAccess.Sources??new string[0]);
                        receipt.ProfileWebOwner=letter.ReadAccess.WebOwner??receipt.ProfileWebOwner;
                    }
                    var source=letter.Reference??LetterLink(letter);
                    if (source!=null) material.Observed.Add(source);
                }
                if (permissions.Count!=0) receipt.ProfilePermissions=(receipt.ProfilePermissions??new string[0]).Concat(permissions).Distinct().ToArray();
                if (ZhihuAccountService.UsesWebProfile(receipt.ProfilePermissions)) receipt.ProfileWebOwner=Zhihu.ProfileWebOwner;
                context[0]["content"]+=BeijingTime.ForConversation(now)+timeline.Describe("",false,"")+tools.Guide+"\n"+instructions;
                if (prefs.MuteTimeLetters) context[0]["content"]+="\n时间可用于理解先后。这次已关闭时间话题，不单因为几点、星期几而搭话。";
                AddLiveAgenda(context,true,material.WeatherAccess);
                var waiting=seed.WaitingDecision;
                var facts=Serializer().Serialize(new {occasion="桌宠在线，本轮由你先开口",situation=DescribeLetterSituation(owner,now),
                    shared_moment=shared==null ? null : new {time=timeline.Stamp(shared.AtUtc),entry=shared.Title,detail=shared.Detail},
                    recent_letters=letters.Select(l=>new {said=l.Body,time=timeline.Stamp(l.SentAtUtc),link_was_sent=LetterLink(l)!=null,
                        source=l.Reference??LetterLink(l),question=new ReadingEntry{Url=(l.Reference??LetterLink(l)??new ChatSource()).Url}.QuestionKey,
                        response="结合后来的原话判断；仅打开或未读不能证明是否接话。"}),
                    waiting=waiting==null ? null : Serializer().DeserializeObject(waiting.Context)});
                context.Add(Message("user","【程序提供的开口机会，无新增用户发言】\n"+facts+"\n"+OpportunityOutput));
                var world=BuildDiaryWorld(owner);
                var inner=BringCloseDiaryPages(owner,null,world);
                string innerText=CloseDiaryContext(inner,true);
                context[0]["content"]+=innerText;
                var catalog=FitOpportunityAgreements(owner,world,context,history,scene,now,prefs.AgreementBudgetTokens,
                    ContextWindowBudget.InputLimit(api)-ToolAllowance(prefs,owner));
                catalog.InnerPages=inner;
                catalog.InnerText=innerText;
                catalog.PermissionRevision=material.AccountRevision;
                var ids=inner.Concat(catalog.Pages).Select(p=>p.Id).Concat(history.Where(l=>l.Entry!=null)
                    .SelectMany(l=>l.Entry.DiaryPageIds??new List<string>())).Distinct().ToArray();
                catalog.Access=DiaryReceipt(owner,ids);
                seed.Agreements=catalog;
                tools.ShowDiaryPages(inner.Concat(catalog.Pages),null);
                MergeDiaryReceipt(receipt,catalog.Access);
                receipt.ConversationSourceIds=receipt.ConversationSourceIds.Concat(history.Where(l=>l.EvidenceId!=null).Select(l=>l.EvidenceId))
                    .Concat(history.Where(l=>l.Entry!=null).SelectMany(l=>l.Entry.ConversationSourceIds??new List<string>())).Distinct().ToList();
                foreach (var line in history.Where(l=>l.Entry!=null && l.Entry.Role=="assistant" && l.Message["content"].Contains("【随这条回复附上的来源链接和摘录】")))
                    material.Observed.AddRange(ChatSource.Displayed(line.Entry.Sources));
                var raw=model==null ? await tools.ReplyAsync(CompletionEndpoint(api.BaseUrl),api,UnprotectKey(api.ProtectedKey),context,true,()=>false,token).ConfigureAwait(false)
                    : await model(seed.Model,instructions,Serializer().Serialize(context),1024,token).ConfigureAwait(false);
                if (model==null && !tools.CorrectedLetter && !tools.ValidDecision(raw))
                    raw=await tools.FinishLetter(CompletionEndpoint(api.BaseUrl),api,UnprotectKey(api.ProtectedKey),context,raw,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                tools.Attach(receipt);
                tools.RecordDiaryUse(catalog);
                material.Observed.AddRange(tools.LetterSources());
                material.Picture=tools.SentImage;
                return raw;
            }
        }

        internal static AgreementSelection FitOpportunityAgreements(StoredPersona owner,DiaryWorldSnapshot world,
            List<Dictionary<string,string>> context,ConversationHistoryLines history,string scene,DateTime now,int agreementBudget,int available)
        {
            // This trim applies only to this request. A removed quotation may need its saved agreement back.
            string system=context[0]["content"];
            while (true) {
                var catalog=PickAgreements(world,AgreementScene(scene,"",history),now,agreementBudget,VisibleDiaryWords(history),owner.AgreementLastShown);
                context[0]["content"]=system+catalog.Text;
                int excess=ContextWindowBudget.MeasureMessages(context)-available;
                if (excess<=0) return catalog;
                if (history.Count==0) throw new InvalidOperationException("本轮来信的资料超过当前模型窗口。");
                int count=0;
                do {
                    int end=history[count].EndIndex;
                    do {
                        excess-=MessageCost(history[count].Message);
                        count++;
                    } while (count<history.Count && history[count].EndIndex==end);
                } while (excess>0 && count<history.Count);
                var removed=new HashSet<Dictionary<string,string>>(history.Take(count).Select(l=>l.Message));
                context.RemoveAll(removed.Contains);
                history.RemoveRange(0,count);
            }
        }

        internal static ChatSource LetterLink(ChatLetter l)
        { return l.Enclosure??(l.Url==null ? null : new ChatSource {Title=l.Title,Url=l.Url}); }

        private const string OpportunityOutput="这是来信决定，最后只回一个 JSON 对象。想发时形如 {\"choice\":\"continue\",\"text\":\"第一条\\n第二条\",\"link_url\":null,\"reference_url\":null,\"self\":null}，想安静时用 {\"choice\":\"quiet\"}。需要判等待心情时在同一个对象上填 mood、rapport 等字段。";

        private sealed partial class ChatToolConversation
        {
            internal Func<bool> OpportunityCurrent;
            internal bool CorrectedLetter;
            internal bool ValidDecision(string raw)
            {
                var row=OwnSpeechFeeling.Parse(ZhihuReadingService.ModelJson(raw));
                object value;
                if (row==null || !row.TryGetValue("choice",out value)) return false;
                if (Equals(value,"quiet")) return true;
                if (!Equals(value,"continue")) return false;
                string body=row.TryGetValue("text",out value) ? value as string : null;
                return LetterDraft(body)!=null || String.IsNullOrWhiteSpace(body) && (SentImage!=null || sentArtwork!=null);
            }

            internal async Task<string> FinishLetter(Uri endpoint,StoredApi api,string key,List<Dictionary<string,string>> context,string draft,CancellationToken token)
            {
                CorrectedLetter=true;
                CheckCurrent(token);
                var prompt=new List<Dictionary<string,string>>(context);
                prompt[0]=MessageForFinish(context[0]["content"],draft);
                var payload=new Dictionary<string,object>{{"model",api.Model},{"messages",prompt.Cast<object>().Concat(transcript).ToArray()},
                    {"stream",false},{"response_format",new {type="json_object"}}};
                DeepSeekThinking.Apply(payload,endpoint,api.Model,api.ThinkingMode,null);
                if (Used) FitToolContinuation(api,prompt,payload);
                string raw=null;
                try { raw=await SendCompletionAsync(endpoint,api.Model,key,payload,visualMessages.Count>0,token).ConfigureAwait(false); }
                catch (IncompatibleToolResponseFormatException) {
                    payload.Remove("response_format");
                    CheckCurrent(token);
                }
                if (raw==null) raw=await SendCompletionAsync(endpoint,api.Model,key,payload,visualMessages.Count>0,token).ConfigureAwait(false);
                CheckCurrent(token);
                return ReadAnswer(raw,true);
            }

            private static Dictionary<string,string> MessageForFinish(string guide,string draft)
            {
                return CompanionService.Message("system",guide+"\n这次工具已经关闭，保留实际取得的回执。按眼下的决定重新填结果，可选择沉默。"+
                    OpportunityOutput+(String.IsNullOrWhiteSpace(draft) ? "" : "\n上次未寄出的草稿（仅供参考）："+Clip(draft,900)));
            }
            internal IEnumerable<ChatSource> LetterSources()
            { return receipts.SelectMany(r=>ChatSource.Displayed(r.Sources)).Concat(visits.Where(v=>v.HasUsableLink)); }
        }
    }
}
