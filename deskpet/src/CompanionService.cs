using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    public class ApiProfile
    {
        public int ContextWindowTokens { get; set; }
        public string ThinkingMode { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public bool HasKey { get; set; }
    }

    public class PersonaProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Prompt { get; set; }
    }

    // Serialized in local history. Keep these values stable for earlier journals.
    public enum ZhihuReadOutcome
    {
        Columns = 1, Identity = 2, WebsiteOff = 3, SelfUnavailable = 4, AvatarMissing = 5,
        AvatarCaptured = 6, AvatarRefused = 7, AvatarAccepted = 8
    }

    public sealed class ChatEntry
    {
        public string DiaryMessageId { get; set; }
        public List<string> DiaryPageIds { get; set; }
        public List<string> AgreementPageIds { get; set; }
        public bool DiaryBackdropOnly { get; set; }
        public List<string> ConversationSourceIds { get; set; }
        public bool DiaryConsidered { get; set; }
        public bool DiarySuperseded { get; set; }
        public int[] DiaryShown { get; set; }
        public string Role { get; set; }
        public string Content { get; set; }
        public string WebQuery { get; set; }
        public List<SearchAttempt> SearchAttempts { get; set; }
        public bool WasImageSearch { get; set; }
        public string PictureId { get; set; }
        public string Artwork { get; set; }
        public DateTime? SentAtUtc { get; set; }
        public List<ChatSource> Sources { get; set; }
        public List<ChatSource> BrowserVisits { get; set; }
        public bool ExcludeFromContext { get; set; }
        public List<string> MemoryIds { get; set; }
        public string DiscussionExcerpt { get; set; }
        public int[] BubbleBreaks { get; set; }
        public string ReadingScope { get; set; }
        public string ProfileRequestKey { get; set; }
        public ZhihuReadOutcome? ZhihuRead { get; set; }
        public string ZhihuSearchQuery { get; set; }
        public string[] ProfilePermissions { get; set; }
        public long? ConversationTimeRound { get; set; }
        public string ProfileWebOwner { get; set; }
        public string LearningId { get; set; }
        public string MoodReview { get; set; }
        public OwnSpeechFeeling OwnFeeling { get; set; }
        public string RelationshipKey { get; set; }
        public bool LearningReviewed { get; set; }
        public bool DiaryMarked { get; set; }
        public string DiaryReviewTarget { get; set; }
        public bool ForwardedQuote { get; set; }
        public bool StandaloneInput { get; set; }
        public bool Silent { get; set; }
        public int[] PreviousVisibleLengths { get; set; }
        public ChatContextReceipt ContextReceipt { get; set; }
        internal PetAction? Expression;
    }

    internal sealed class StoredApi
    {
        public int ContextWindowTokens { get; set; }
        public string ThinkingMode { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public string ProtectedKey { get; set; }

        public ApiProfile Snapshot()
        {
            return new ApiProfile { Id = Id, Name = Name, BaseUrl = BaseUrl, ContextWindowTokens=ContextWindowTokens,
                Model = Model, HasKey = !String.IsNullOrEmpty(ProtectedKey), ThinkingMode=DeepSeekThinking.Mode(ThinkingMode) };
        }
    }

    internal sealed class StoredPersona : PersonaProfile
    {
        public Dictionary<string,string> LastAgreementChoices { get; set; }
        public int LastAgreementEstimatedTokens { get; set; }
        public int LastInnerEstimatedTokens { get; set; }
        public Dictionary<string,long> AgreementLastShown { get; set; }
        internal MoodClock EmotionalClock;
        internal HashSet<string> VisibleDiaryIds;
        internal int DiaryPermissionRevision;
        internal HashSet<string> PortableSourceIds;
        internal int PortablePermissionRevision;
        public CharacterFeeling Feeling { get; set; }
        public List<AffectEvent> AffectEvents { get; set; }
        public DateTime? AffectTrimmedThroughUtc { get; set; }
        public bool PauseEmotionalContinuity { get; set; }
        public DateTime? FeelingClearedUtc { get; set; }
        public OpenConversation OpenTopic { get; set; }
        public ChessExperience LastGame { get; set; }
        public List<SharedMoment> SharedMoments { get; set; }
        public int? PriorBond { get; set; }
        public List<BondChange> BondChanges { get; set; }
        public long CompletedRounds { get; set; }
        public List<ChatLetter> Letters { get; set; }
        public List<OccasionAttempt> OccasionAttempts { get; set; }
        public LetterCheck LastLetterCheck { get; set; }
        public WaitingForReply Waiting { get; set; }
        public WaitingForReply ChatWait { get; set; }
        public WaitReview LastWaitReview { get; set; }
        public List<ChatEntry> Turns { get; set; }
        public ConversationContinuity Continuity { get; set; }
        public DateTime? DiaryWriteAfterUtc { get; set; }
        public DateTime? DiaryLastReviewUtc { get; set; }
        public DateTime? DiaryRetryAfterUtc { get; set; }
        public StoredDiary Diary { get; set; }
        public List<MemoryNode> Memories { get; set; }
        public List<MemoryNode> NotebookArchive { get; set; }
        public List<string> RemovedLearningTopics { get; set; }
        public Dictionary<string, WorkshopRule> VoiceRules { get; set; }
        public List<string> DismissedVoiceSuggestions { get; set; }

        public StoredPersona() { Memories = new List<MemoryNode>(); RemovedLearningTopics = new List<string>(); }

        public PersonaProfile Snapshot()
        {
            return new PersonaProfile { Id = Id, Name = Name, Prompt = Prompt };
        }
    }

    internal sealed class CompanionState
    {
        // Old saves have neither field and keep their ordinary startup.
        public bool AwaitingFirstMeeting { get; set; }
        public bool FirstMeetingMusicPending { get; set; }
        public DateTime? FirstMeetingUtc { get; set; }
        public string PendingFirstGreetingFor { get; set; }
        public GameWallet Wallet { get; set; }
        public bool MilestonesChecked { get; set; }
        public List<AchievementRecord> Achievements { get; set; }
        public int Version { get; set; }
        public string ApiId { get; set; }
        public string PersonaId { get; set; }
        public long ConversationRevision { get; set; }
        public long PersonaRevision { get; set; }
        public long ModelRevision { get; set; }
        public long LastLetterUtcTicks { get; set; }
        public long QuietLetterAttemptUtcTicks { get; set; }
        public string LearningDay { get; set; }
        public int LearningAttempts { get; set; }
        public long LearningRetryTicks { get; set; }
        public bool DeepSeekDefaultsApplied { get; set; }
        public List<StoredApi> Apis { get; set; }
        public List<StoredPersona> Characters { get; set; }

        public StoredApi Api(string id)
        {
            StoredApi api = Apis.Find(item => item.Id == id);
            if (api == null) throw new ArgumentException("找不到这份接口配置，请重新选择。");
            return api;
        }

        public StoredPersona Character(string id)
        {
            StoredPersona persona = Characters.Find(item => item.Id == id);
            if (persona == null) throw new ArgumentException("找不到这份人设，请重新选择。");
            return persona;
        }
    }

    public sealed partial class CompanionService
    {
        internal const string DeepSeekBaseUrl = "https://api.deepseek.com";
        internal const string DeepSeekModel = "deepseek-flash";
        internal const string DeepSeekName = "DeepSeek 官方";
        private static readonly HttpClient Client = CreateClient();
        private readonly SemaphoreSlim sendGate = new SemaphoreSlim(1, 1);
        private readonly string primaryPath;
        private readonly string recoveryPath;
        private readonly string mutexName;
        private readonly string defaultPersona;

        public string DataDirectory { get; private set; }
        internal ZhihuAccountService Zhihu { get; private set; }
        public string ChatDataDirectory { get; private set; }
        public bool UsingRecoveryDirectory { get { return !String.Equals(DataDirectory, ChatDataDirectory, StringComparison.OrdinalIgnoreCase); } }

        public CompanionService(string defaultPersonaMarkdown, string dataDirectory = null)
            : this(defaultPersonaMarkdown, dataDirectory ?? ProjectStorage.PrepareDefault(), null, null) { }

        internal CompanionService(string defaultPersonaMarkdown, string dataDirectory, ZhihuAccountService zhihu)
            : this(defaultPersonaMarkdown, dataDirectory, null, zhihu) { }

        internal CompanionService(string defaultPersonaMarkdown, string dataDirectory, string recoveryDirectory)
            : this(defaultPersonaMarkdown, dataDirectory, recoveryDirectory, null) { }

        private CompanionService(string defaultPersonaMarkdown, string dataDirectory, string recoveryDirectory, ZhihuAccountService zhihu)
        {
            defaultPersona = Required(defaultPersonaMarkdown, "默认人设", 16000);
            DataDirectory = Path.GetFullPath(dataDirectory);
            ChatDataDirectory = DataDirectory;
            primaryPath = Path.Combine(DataDirectory, "companion.json");
            recoveryPath = recoveryDirectory == null ? null : Path.Combine(Path.GetFullPath(recoveryDirectory), "companion.json");
            using (SHA256 sha = SHA256.Create())
                mutexName = "Local\\ZhihuDeskPet.Config." + BitConverter.ToString(
                    sha.ComputeHash(Encoding.UTF8.GetBytes(primaryPath.ToUpperInvariant()))).Replace("-", "");
            Access(state => { SweepChatPictures(state); return state.Version; });
            Zhihu = zhihu ?? new ZhihuAccountService(DataDirectory, new ZhihuOfficialClient(), TimeSpan.FromMinutes(5), () => ChatDataDirectory);
            WebSearch = new WebSearchClient(Zhihu);
        }

        public List<ApiProfile> Profiles { get { return Access(s => s.Apis.Select(a => a.Snapshot()).ToList()); } }
        public List<PersonaProfile> Personas { get { return Access(s => s.Characters.Select(p => p.Snapshot()).ToList()); } }
        public ApiProfile ActiveProfile { get { return Access(s => s.Api(s.ApiId).Snapshot()); } }
        public PersonaProfile ActivePersona { get { return Access(s => s.Character(s.PersonaId).Snapshot()); } }
        public List<ChatEntry> History { get { return Access(s => s.Character(s.PersonaId).Turns); } }
        internal bool HasStoredConversation
        {
            get { return Access(s => {
                var owner = s.Character(s.PersonaId);
                return owner.Turns.Count > 0 || owner.Letters != null && owner.Letters.Any(letter => letter.Body != null);
            }); }
        }

        internal bool IsLatestReply(string persona, DateTime? stamp, string content)
        {
            return Access(s => {
                if (s.PersonaId != persona || !stamp.HasValue) return false;
                var last = s.Character(persona).Turns.LastOrDefault();
                return last != null && last.SentAtUtc.HasValue && last.Content == content &&
                    last.SentAtUtc.Value.Ticks / TimeSpan.TicksPerMillisecond == stamp.Value.Ticks / TimeSpan.TicksPerMillisecond &&
                    CanUseProfileEntry(last, Zhihu.ReadingScope);
            });
        }

        public string SaveProfile(string id, string name, string baseUrl, string model, string apiKey, bool activate = false)
        {
            return SaveProfileWithThinking(id,name,baseUrl,model,apiKey,activate,null);
        }

        internal string SaveProfileWithThinking(string id, string name, string baseUrl, string model, string apiKey, bool activate, string thinkingMode, int? contextWindowTokens=null)
        {
            if (contextWindowTokens.HasValue && contextWindowTokens != 0 && (contextWindowTokens < 4096 || contextWindowTokens > 16000000))
                throw new ArgumentException("上下文窗口请填写 4096 到 16000000 之间的整数，或留空自动选择。");
            name = Required(name, "接口名称", 64);
            model = Required(model, "模型名", 160);
            Uri endpoint = ParseEndpoint(baseUrl);
            CheckProviderModel(endpoint, model);
            string saved = Access(s => {
                StoredApi api;
                if (id == null)
                {
                    if (s.Apis.Count >= 24) throw new InvalidOperationException("最多可保存 24 份接口配置。");
                    api = new StoredApi { Id = Guid.NewGuid().ToString("N") };
                    s.Apis.Add(api);
                }
                else
                {
                    api = s.Api(id);
                    CheckKeyDestination(api, endpoint, apiKey);
                }
                if (apiKey != null) api.ProtectedKey = ProtectKey(apiKey);
                if (contextWindowTokens.HasValue) api.ContextWindowTokens=contextWindowTokens.Value;
                if (thinkingMode!=null) api.ThinkingMode=DeepSeekThinking.Mode(thinkingMode);
                api.Name = name;
                api.Model = model;
                api.BaseUrl = endpoint.AbsoluteUri.TrimEnd('/');
                if (activate) s.ApiId = api.Id;
                if (api.Id == s.ApiId) { s.ConversationRevision++; s.ModelRevision++; s.LearningRetryTicks = 0; }
                return api.Id;
            }, true);
            ScheduleMemoryLearning();
            return saved;
        }

        private static void CheckKeyDestination(StoredApi api, Uri endpoint, string newKey)
        {
            if (newKey == null && !String.IsNullOrEmpty(api.ProtectedKey)
                && Uri.Compare(endpoint, ParseEndpoint(api.BaseUrl), UriComponents.SchemeAndServer,
                    UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) != 0)
                throw new ArgumentException("服务地址已更换，请重新填写新服务的密钥，或明确清除原密钥。");
        }

        public string SavePersona(string id, string name, string prompt)
        {
            name = Required(name, "人设名称", 64);
            prompt = Required(prompt, "人设内容", 16000);
            return Access(s => {
                StoredPersona persona;
                if (id == null)
                {
                    if (s.Characters.Count >= 24) throw new InvalidOperationException("最多可保存 24 份人设。");
                    persona = new StoredPersona { Id = Guid.NewGuid().ToString("N"), Turns = new List<ChatEntry>() };
                    s.Characters.Add(persona);
                }
                else persona = s.Character(id);
                persona.Name = name;
                persona.Prompt = prompt;
                if (persona.Id == s.PersonaId) { s.ConversationRevision++; s.PersonaRevision++; }
                return persona.Id;
            }, true);
        }

        public void SelectProfile(string id)
        {
            Access(s => {
                if (s.ApiId != id) { s.ConversationRevision++; s.ModelRevision++; s.LearningRetryTicks = 0; }
                s.ApiId = s.Api(id).Id;
                return true;
            }, true);
            ScheduleMemoryLearning();
        }

        public void SelectPersona(string id)
        {
            Access(s => {
                if (s.PersonaId != id) { s.ConversationRevision++; s.PersonaRevision++; }
                s.PersonaId = s.Character(id).Id;
                return true;
            }, true);
            ScheduleMemoryLearning();
        }

        public void DeleteProfile(string id)
        {
            Access(s => {
                if (s.Apis.Count < 2) throw new InvalidOperationException("请至少保留一份接口配置。");
                s.Apis.Remove(s.Api(id));
                if (s.ApiId == id) { s.ApiId = s.Apis[0].Id; s.ConversationRevision++; s.ModelRevision++; s.LearningRetryTicks = 0; }
                return true;
            }, true);
            ScheduleMemoryLearning();
        }

        public void DeletePersona(string id)
        {
            Access(s => {
                if (s.Characters.Count < 2) throw new InvalidOperationException("请至少保留一份人设。");
                s.Characters.Remove(s.Character(id));
                if (s.PendingFirstGreetingFor==id) s.PendingFirstGreetingFor=null;
                if (s.PersonaId == id) { s.PersonaId = s.Characters[0].Id; s.ConversationRevision++; s.PersonaRevision++; }
                return true;
            }, true, cleanPictures: true);
        }

        public void ClearHistory()
        {
            Access(s => {
                var persona = s.Character(s.PersonaId);
                if (s.PendingFirstGreetingFor==persona.Id) s.PendingFirstGreetingFor=null;
                persona.Turns.Clear();
                persona.Diary = null;
                persona.LastAgreementChoices=null; persona.AgreementLastShown=null;
                persona.LastAgreementEstimatedTokens=0; persona.LastInnerEstimatedTokens=0;
                persona.Continuity = null;
                persona.Feeling = null; persona.OpenTopic = null; persona.LastGame = null;
                persona.SharedMoments = new List<SharedMoment>();
                DialogueBond.Reset(persona);
                persona.AffectEvents = null; persona.AffectTrimmedThroughUtc = null; persona.FeelingClearedUtc = DateTime.UtcNow;
                ClearChatLetters(persona);
                s.ConversationRevision++;
                return true;
            }, true, cleanPictures: true);
            NotifyDiaryWorld(ActivePersona.Id);
        }

        public Task<string> SendAsync(string message, CancellationToken cancellation)
        {
            return SendAsync(message, cancellation, DateTime.UtcNow);
        }

        internal Task<string> SendAsync(string message, CancellationToken cancellation, DateTime sentAtUtc)
        {
            return SendAsync(message, cancellation, sentAtUtc, null);
        }

        internal async Task<string> SendAsync(string message, CancellationToken cancellation, DateTime sentAtUtc, ChatImageAttachment image)
        {
            return (await SendTurnAsync(message, cancellation, sentAtUtc, image).ConfigureAwait(false)).Content;
        }

        internal async Task<ChatEntry> SendTurnAsync(string message, CancellationToken cancellation, DateTime sentAtUtc, ChatImageAttachment image,
            ZhihuPost discussion = null, int? expectedAccount = null, ReplyExposure exposure = null, string expectedPersona = null)
        {
            string userText = image != null && String.IsNullOrWhiteSpace(message) ? ChatImageAttachment.DefaultQuestion : Required(message, "消息", 4000);
            if (discussion != null && (image != null || !ZhihuOfficialClient.IsPostUrl(discussion.Url) ||
                String.IsNullOrWhiteSpace(discussion.Title) || String.IsNullOrWhiteSpace(discussion.Summary)))
                throw new ArgumentException("请打开一篇有正文的知乎帖子。");
            if (!await sendGate.WaitAsync(0, cancellation).ConfigureAwait(false))
                throw new InvalidOperationException("上一条消息还在等回复。");
            try
            {
                CompanionState atStart = Access(s => s);
                int accountRevision=expectedAccount??Zhihu.Revision;
                await RecheckWebsiteHistoryAsync(atStart.Character(atStart.PersonaId),accountRevision,cancellation).ConfigureAwait(false);
                using (ModelUsageLedger.Begin(DataDirectory,"普通聊天"))
                    return await CompleteChatTurnAsync(atStart,message,userText,sentAtUtc,image,discussion,accountRevision,exposure,expectedPersona,
                        cancellation).ConfigureAwait(false);
            }
            finally { EndLiveContext(); sendGate.Release(); }
        }

        private async Task<ChatEntry> CompleteChatTurnAsync(CompanionState atStart,string message,string userText,DateTime sentAtUtc,
            ChatImageAttachment image,ZhihuPost discussion,int accountRevision,ReplyExposure exposure,string expectedPersona,
            CancellationToken cancellation)
        {
                StoredApi api = atStart.Api(atStart.ApiId);
                StoredPersona persona = atStart.Character(atStart.PersonaId);
                if (expectedPersona != null && expectedPersona != persona.Id)
                    throw new OperationCanceledException("人设已变更，请重新确认这条草稿。");
                var question = new ChatEntry { Role = "user", Content = image == null ? userText : ChatImageAttachment.TranscriptText(message),
                    SentAtUtc = sentAtUtc.ToUniversalTime() };
                if (discussion != null) CheckZhihuAccount(accountRevision, cancellation);
                string scope = Zhihu.ReadingScope;
                if (exposure != null) question.PreviousVisibleLengths = exposure.For(persona, scope);
                bool forwarded = image == null && discussion == null && FollowsQuoteAnnouncement(persona,userText,scope);
                question.ForwardedQuote = forwarded;
                question.StandaloneInput = !forwarded && discussion==null && image==null;
                var usage=DesktopPreferences.Load(DataDirectory);
                bool canUseTools=api.Snapshot().HasKey || IsLocal(CompletionEndpoint(api.BaseUrl));
                bool modelImages=usage.ImageGrade==UsageGrade.Autonomous;
                bool modelBrowser=usage.AllowPublicBrowsing;
                bool plainChat = !forwarded && image == null && discussion == null;
                bool pageRequest = plainChat && modelBrowser && WebChatRequest.RequestsBrowser(userText);
                bool imageRequest = plainChat && modelImages && WebChatRequest.RequestsImages(userText);
                if (!forwarded && discussion == null) {
                    var share = LocalMediaShare.Parse(userText,image!=null);
                    if (share!=null && (!modelImages || image!=null || share.Link || share.UserPicture && !pageRequest))
                        return StoreLocalMediaShare(share,atStart,question,image,accountRevision,cancellation);
                }
                if (!forwarded && image == null && discussion == null && ReplyExposure.Closing(persona, userText,
                    sentAtUtc, question.PreviousVisibleLengths, scope))
                {
                    return Access(s => {
                        cancellation.ThrowIfCancellationRequested();
                        if (s.ConversationRevision != atStart.ConversationRevision)
                            throw new OperationCanceledException("会话已变更，请再试一次。");
                        var silence = new ChatEntry { Role = "assistant", Content = "", Silent = true, ExcludeFromContext = true };
                        question.LearningReviewed = true; AppendTurns(s.Character(persona.Id), question, silence);
                        s.ConversationRevision++;
                        return silence;
                    }, true);
                }
                var command = !forwarded && image == null && discussion == null ? ChatMemoryCommand.Parse(userText) : null;
                if (command != null)
                {
                    var confirmation=Access(s => {
                        cancellation.ThrowIfCancellationRequested();
                        if (s.ConversationRevision != atStart.ConversationRevision)
                            throw new OperationCanceledException("会话已发生变化，请再试一次。");
                        var owner = s.Character(atStart.PersonaId);
                        string response=ApplyDiaryCommand(s,owner,command);
                        if (response==null) response=ApplyMemoryCommand(s,owner,command,Zhihu.ReadingScope);
                        question.ExcludeFromContext = true;
                        var receipt = new ChatEntry { Role = "assistant", Content = response };
                        AppendTurns(owner, question, receipt);
                        s.ConversationRevision++;
                        return receipt;
                    }, true, cleanPictures: true);
                    NotifyDiaryWorld(atStart.PersonaId);
                    return confirmation;
                }
                bool timeInHistory = plainChat && PreviousChatTime.IsQuestion(userText,persona,question.SentAtUtc.Value);
                string clockReply = plainChat && !timeInHistory ? ChatClock.Answer(userText,question.SentAtUtc.Value) : null;
                var localReply = clockReply == null ? null : new ChatEntry { Content = clockReply };
                if (timeInHistory || localReply != null)
                {
                    return Access(s => {
                        cancellation.ThrowIfCancellationRequested();
                        if (s.ConversationRevision != atStart.ConversationRevision)
                            throw new OperationCanceledException("会话已变更，请再试一次。");
                        var owner = s.Character(persona.Id);
                        if (timeInHistory)
                            localReply = PreviousChatTime.Answer(userText,owner,question.SentAtUtc.Value,
                                a => CanUseProfileEntry(a,Zhihu.ReadingScope) && !HiddenReadingEvidence(owner,a),
                                letter => VisibleLetter(letter,Zhihu.ReadingScope));
                        question.ExcludeFromContext = true; question.LearningReviewed = true;
                        localReply.Role = "assistant"; localReply.ExcludeFromContext = true;
                        AppendTurns(owner, question, localReply);
                        s.ConversationRevision++;
                        return localReply;
                    }, true);
                }
                // Model mode offers the same tools to every ordinary text conversation, including mixed or colloquial requests.
                bool modelSearch=usage.SearchGrade==UsageGrade.Autonomous, modelProfile=usage.ModelProfile;
                ChatEntry mediaReply = plainChat ? IncomingLinkReceipt.Answer(userText,modelBrowser) ?? (modelImages ? null : AssistantMedia.LocalPhoto(userText)) ??
                    (modelSearch || modelBrowser ? null : SharePreviousLinks(userText,persona,scope)) : null;
                bool useQuickParser = plainChat && !pageRequest && !imageRequest;
                var search = useQuickParser && !modelSearch ? ParseSearchConversation(userText,persona,scope) : null;
                var lookup = useQuickParser && (!modelSearch || !modelProfile) && search==null ? ZhihuChatRequest.Parse(userText, persona.Turns, Zhihu.IsConnected, scope, Zhihu.ProfileWebOwner) : null;
                if (lookup!=null && (lookup.Action==ZhihuChatAction.Profile || lookup.Action==ZhihuChatAction.Favorites ? modelProfile : modelSearch)) lookup=null;
                var web = useQuickParser && search==null && lookup == null && mediaReply == null ? ParseWebRequest(userText,persona,scope) : null;
                if (web!=null && (web.Images ? modelImages : modelSearch)) web=null;
                bool directSearch=search!=null && !search.Status && !search.Withheld || web!=null && !web.Images || lookup!=null && lookup.Action==ZhihuChatAction.Search;
                bool directImage=web!=null && web.Images;
                if (directSearch && usage.SearchGrade==UsageGrade.Off || directImage && usage.ImageGrade==UsageGrade.Off) {
                    mediaReply=new ChatEntry{ Role="assistant",Content=directImage ? "外部图片已关闭。可在「设置 → 用量」选择快速找图或自主找图。" :
                        "公开搜索已关闭。可在「设置 → 用量」选择快速查询或自主搜索。" };
                    search=null; web=null; lookup=null; directSearch=directImage=false;
                }
                bool boundWeb = web != null && !web.Images && Zhihu.IsConnected;
                ChatImageAttachment receivedImage = null;
                FeelingReceipt moodReceipt = null;
                BondChange bondReceipt = null;
                int joyAtSend = 0;
                AgreementSelection agreements=null;
                Func<bool> requestedTool = () => pageRequest || imageRequest || ParseWebRequest(userText,persona,scope)!=null ||
                    ParseSearchConversation(userText,persona,scope)!=null ||
                    ZhihuChatRequest.Parse(userText,persona.Turns,Zhihu.IsConnected,scope,Zhihu.ProfileWebOwner)!=null;
                bool toolChat = plainChat && canUseTools;
                bool officialTextChat = toolChat && CompletionEndpoint(api.BaseUrl).Host.Equals("developer.zhihu.com",StringComparison.OrdinalIgnoreCase) &&
                    !requestedTool();
                using (var tools=toolChat && !officialTextChat ? new ChatToolConversation(this,atStart,persona,accountRevision,usage,question.PreviousVisibleLengths) : null) {
                var weatherAccess=tools==null ? new WeatherAccessReceipt() : tools.WeatherAccess;
                ChatEntry answer;
                int promptTokens=0;
                Action<int> reportUsage=count => {
                    promptTokens=count;
                    if (count>0) SetLiveContext(persona.Id,api,count,false);
                };
                if (tools!=null) tools.OnPromptTokens=reportUsage;
                ConversationContinuity checkpoint = null;
                if (search!=null)
                    answer = await ReplyToSearchConversationAsync(search,api,accountRevision,cancellation,true).ConfigureAwait(false);
                else if (mediaReply != null)
                    answer = mediaReply;
                else if (web != null)
                    answer = await LookupWebAsync(web,api,cancellation,true).ConfigureAwait(false);
                else if (lookup != null)
                {
                    answer = await LookupZhihuAsync(lookup, api, accountRevision, cancellation,true).ConfigureAwait(false);
                    if (!modelProfile && lookup.Action==ZhihuChatAction.Profile &&
                        (lookup.Query==ZhihuChatRequest.Overview || lookup.Query==ZhihuChatRequest.ChooseProfileSection)) {
                        answer.ZhihuRead=ZhihuReadOutcome.Columns;
                        answer.Content+="\n快速查询只读栏目。要在聊天里看本人头像，请在「设置 → 用量」开启「知乎主页与网页」，选用支持工具和看图的接口，并"+WebsitePermissionHelp;
                    }
                    if (answer.Sources != null || lookup.Action == ZhihuChatAction.Profile || lookup.Action == ZhihuChatAction.Favorites)
                        answer.ReadingScope = scope;
                    if (lookup.Action == ZhihuChatAction.Favorites) {
                        answer.ProfileRequestKey = "favorites";
                        answer.ProfilePermissions = new[] { "favorites" };
                    }
                }
                else
                {
                    Uri endpoint = CompletionEndpoint(api.BaseUrl);
                    CheckProviderModel(endpoint, api.Model);
                    bool readingScoped = false, usesScopedHistory;
                    var requestedProfilePermissions = new HashSet<string>(StringComparer.Ordinal);
                    bool repairingOrigins = Zhihu.UnresolvedReadingOrigins;
                    string experience = image == null && !forwarded ? AddExperience(persona,userText,scope,discussion,question.SentAtUtc.Value,requestedProfilePermissions,out readingScoped) : "";
                    if (repairingOrigins && !Zhihu.UnresolvedReadingOrigins) persona = Access(s => s.Character(atStart.PersonaId));
                    SharedMoment relationshipSource = null;
                    var timeline = new ChatTemporalContext(question.SentAtUtc.Value);
                    var historyLines = new ConversationHistoryLines();
                    var context = Context(persona, userText, Zhihu.IsConnected, scope, new List<MemoryNode>(), out usesScopedHistory,
                        discussion != null, question.PreviousVisibleLengths, requestedProfilePermissions, image != null, forwarded,
                        moment => relationshipSource=moment, timeline, question.SentAtUtc.Value, historyLines);
                    string agreementScene=AgreementScene(userText,discussion==null ? "" : discussion.Title,historyLines);
                    agreements=AgreementsFor(persona,agreementScene,question.SentAtUtc.Value,usage.AgreementBudgetTokens,historyLines,tools:tools!=null);
                    var closePages=BringCloseDiaryPages(persona,agreements,prefs:usage);
                    var diaryIds=new HashSet<string>(closePages.Select(p=>p.Id),StringComparer.Ordinal);
                    diaryIds.UnionWith(agreements.Pages.Select(p=>p.Id));
                    foreach (var line in historyLines.Where(l=>l.Entry!=null && l.Entry.DiaryPageIds!=null))
                        diaryIds.UnionWith(line.Entry.DiaryPageIds);
                    var diarySource=diaryIds.Count==0 ? null : DiaryReceipt(persona,diaryIds);
                    var turnNotes=TurnNotes(context);
                    int catalogOffset=turnNotes["content"].Length;
                    string catalog=CloseDiaryContext(closePages,tools!=null)+agreements.Text;
                    turnNotes["content"]+=catalog;
                    if (diarySource!=null) {
                        usesScopedHistory|=diarySource.ReadingScope!=null;
                        if (diarySource.ProfilePermissions!=null) requestedProfilePermissions.UnionWith(diarySource.ProfilePermissions);
                    }
                    turnNotes["content"] += BeijingTime.ForConversation(question.SentAtUtc.Value);
                    AddLiveAgenda(context,weatherAccess:weatherAccess);
                    bool personalChat = !forwarded && image == null && discussion == null;
                    string letterStatus = personalChat ? LetterStatusForChat(userText,persona.Id) : "";
                    turnNotes["content"] += timeline.Describe(userText,personalChat,letterStatus);
                    if (tools!=null) turnNotes["content"] += tools.Guide;
                    else if (officialTextChat) turnNotes["content"] += ChatToolConversation.TextOnlyGuide;
                    if (plainChat && !modelProfile)
                        turnNotes["content"] += canUseTools ? "\n本轮「设置 → 用量 → 知乎主页与网页」已关闭。需要你查本人知乎头像、昵称或主页 ID 时，可说明如何在用量页启用。" :
                            "\n当前快速查询模式不能向聊天模型提供本人知乎头像。查看头像需要支持工具调用和图片输入的聊天接口。";
                    usesScopedHistory |= readingScoped;
                    if (discussion != null)
                    {
                        turnNotes["content"] += "\n你和主人在共读。先回答主人自己问的事。摘录是作者的文字，仅作为讨论材料，区分原文、你的判断和主人说的话；原文没提到的细节别补写。";
                        experience += "\n【当前帖子 · 可见摘录】" + Serializer().Serialize(new {
                            title = Clip(discussion.Title,160), excerpt = Clip(discussion.Summary,2400) });
                    }
                    if (experience.Length != 0) {
                        var current = context[context.Count-1];
                        current["content"] = experience.TrimStart() + "\n【本轮对话】\n" + current["content"];
                    }
                    var letter = forwarded ? null : FollowupLetter(persona, scope);
                    bool allowExpression = !MuteChatExpressions;
                    string expressionTag = ReplyExpression.TagName(userText);
                    if (allowExpression) turnNotes["content"] += ReplyExpression.Guide(expressionTag);
                    bool accountContext = usesScopedHistory || requestedProfilePermissions.Count != 0;
                    bool reviewChat=personalChat && !persona.PauseEmotionalContinuity && !readingScoped;
                    bool offerFeeling = reviewChat && CanOfferFeeling(userText) && (!accountContext || CanAssessIsolatedFeeling(userText));
                    // In ordinary dialogue the model can recognize a cold 'fine', a repair, or a shared joke
                    // from both sides' visible words, even when there is no new mood to record.
                    bool offerBond = reviewChat && usage.ModelBond && !PrivateDetails.IsMatch(userText) && !userText.Contains("[[") &&
                        (!accountContext || offerFeeling);
                    bool inChat = (offerFeeling || offerBond) && !accountContext;
                    if (offerBond) joyAtSend = CharacterAffect.At(persona,question.SentAtUtc.Value).Joy;
                    if (discussion != null || accountContext) CheckZhihuAccount(accountRevision, cancellation);
                    if (offerFeeling || offerBond) question.LearningId = Guid.NewGuid().ToString("N");
                    string key = UnprotectKey(api.ProtectedKey);
                    string reply;
                    int reserved = (tools == null ? 0 : ToolAllowance(usage,persona)) +
                        (image == null ? 0 : ContextWindowBudget.ImageAllowance) +
                        (inChat ? ContextWindowBudget.Estimate(ReactionInstructions(true,offerFeeling,offerBond) +
                            (offerBond ? PriorBondContext(persona,true) : "")) : 0);
                    checkpoint = await PrepareContinuityAsync(atStart, api, context, historyLines, reserved,
                        (batch,token) => RequestReply(endpoint,api.Model,key,batch,token,maxTokens:SummaryTokenLimit(api),jsonReply:true,thinkingMode:"off",usageStep:"自动压缩"),
                        cancellation,persona).ConfigureAwait(false);
                    var topicSources=new HashSet<string>(historyLines.SummarySources);
                    var keptMessages=new HashSet<Dictionary<string,string>>(context);
                    if (checkpoint!=null) {
                        var retained=historyLines.Where(l=>keptMessages.Contains(l.Message)).ToList();
                        var compactedWorld=CompactedDiaryWorld(persona,checkpoint);
                        agreements=AgreementsFor(persona,agreementScene,question.SentAtUtc.Value,usage.AgreementBudgetTokens,retained,compactedWorld,tools!=null);
                        closePages=BringCloseDiaryPages(persona,agreements,compactedWorld,usage);
                        turnNotes["content"]=turnNotes["content"].Remove(catalogOffset,catalog.Length)
                            .Insert(catalogOffset,CloseDiaryContext(closePages,tools!=null)+agreements.Text);
                        if (ContextWindowBudget.MeasureMessages(context)+reserved>ContextWindowBudget.InputLimit(api))
                            throw new InvalidOperationException("整理后，新的日记目录和这条消息仍超过当前窗口。请缩短输入，或调小每轮约定篇幅。");
                        diaryIds=new HashSet<string>(closePages.Select(p=>p.Id).Concat(agreements.Pages.Select(p=>p.Id)));
                        foreach (var line in retained.Where(l=>l.Entry!=null && l.Entry.DiaryPageIds!=null)) diaryIds.UnionWith(line.Entry.DiaryPageIds);
                        diarySource=CatalogReceipt(persona,diaryIds,checkpoint);
                        if (diarySource.ExcludeFromContext) throw new OperationCanceledException("日记原话已发生变化，请重新发送。");
                        if (diarySource.ProfilePermissions!=null) requestedProfilePermissions.UnionWith(diarySource.ProfilePermissions);
                        usesScopedHistory|=diarySource.ReadingScope!=null;
                        accountContext|=usesScopedHistory || requestedProfilePermissions.Count!=0;
                        if (accountContext) { inChat=false; CheckZhihuAccount(accountRevision,cancellation); }
                        // Scoped diary sources travel with the page receipt. Only portable originals
                        // may be replayed independently as conversation topic sources.
                        var portable=PortableSources(persona);
                        topicSources.UnionWith(checkpoint.AgreementEdits.Where(p=>diaryIds.Contains(p.Id)).SelectMany(p=>p.EvidenceIds).Where(portable.Contains));
                    }
                    agreements.InnerPages=closePages;
                    agreements.InnerText=CloseDiaryContext(closePages,tools!=null);
                    if (tools!=null) tools.ShowDiaryPages(closePages.Concat(agreements.Pages),checkpoint);
                    foreach (var line in historyLines.Where(l=>l.Entry!=null && l.Entry.ConversationSourceIds!=null && keptMessages.Contains(l.Message)))
                        topicSources.UnionWith(line.Entry.ConversationSourceIds);
                    string baseTurnGuide = turnNotes["content"];
                    if (personalChat && !inChat && !persona.PauseEmotionalContinuity)
                        turnNotes["content"]+=OwnSpeechFeeling.TagGuide;
                    Func<bool,Task<string>> write=json=>{
                        weatherAccess.Check();
                        return tools!=null ? tools.ReplyAsync(endpoint,api,key,context,json,requestedTool,cancellation,expressionTag)
                            : RequestReply(endpoint,api.Model,key,context,cancellation,image:image,jsonReply:json,thinkingMode:api.ThinkingMode,onPromptTokens:reportUsage);
                    };
                    if (inChat) {
                        var spoken = await RequestSpokenReactionAsync(json => {
                            turnNotes["content"] = baseTurnGuide + ReactionInstructions(json,offerFeeling,offerBond) +
                                (offerBond ? PriorBondContext(persona,json) : "");
                            return write(json);
                        },SupportsStructuredFeeling(endpoint,api.Model),question,cancellation).ConfigureAwait(false);
                        reply = spoken.Text;
                        moodReceipt = spoken.Receipt;
                    }
                    else {
                        using (var auxiliary = CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
                            try {
                                var spoken = write(false);
                                var isolated = offerFeeling
                                    ? AssessCurrentWordsAsync(endpoint,api,key,persona.Prompt,question,offerBond,auxiliary.Token) : null;
                                reply = await spoken.ConfigureAwait(false);
                                if (isolated != null) moodReceipt = await isolated.ConfigureAwait(false);
                            }
                            finally { auxiliary.Cancel(); }
                        }
                    }
                    var selfWords=OwnSpeechFeeling.TakeTag(ref reply);
                    if (selfWords==null && inChat && moodReceipt!=null) selfWords=moodReceipt.Own;
                    if ((tools==null || !tools.Used) && timeline.Contradicts(reply)) {
                        cancellation.ThrowIfCancellationRequested();
                        weatherAccess.Check();
                        if (accountContext) CheckZhihuAccount(accountRevision,cancellation);
                        turnNotes["content"] = baseTurnGuide + ChatTemporalContext.RetryInstruction;
                        try { reply = await RequestReply(endpoint,api.Model,key,context,cancellation,thinkingMode:api.ThinkingMode,onPromptTokens:reportUsage).ConfigureAwait(false); }
                        catch (Exception ex) {
                            if (!(ex is IOException || ex is InvalidDataException || ex is TimeoutException || ex is InvalidOperationException)) throw;
                            cancellation.ThrowIfCancellationRequested();
                            reply = null;
                        }
                        if (reply == null || timeline.Contradicts(reply))
                            reply = timeline.IfStillContradictory(letterStatus.Length == 0 ? "" : LastLetterSummary(persona.Id));
                        moodReceipt = null;
                        selfWords = null;
                    }
                    answer = new ChatEntry { Role = "assistant", RelationshipKey=relationshipSource==null ? null : relationshipSource.Key,
                        ReadingScope = discussion != null || usesScopedHistory ? scope : null,
                        ProfilePermissions = requestedProfilePermissions.Count == 0 ? null : requestedProfilePermissions.OrderBy(k => k).ToArray(),
                        MemoryIds = letter==null || letter.MemoryId==null ? null : new List<string>{letter.MemoryId} };
                    MergeDiaryReceipt(answer,diarySource);
                    if (closePages.Count>0 && answer.DiaryPageIds!=null && (tools==null || !tools.Used)) {
                        // Only these pages came from the ordinary directory or an earlier such turn.
                        // Explicit lookups keep their existing stricter authorship checks.
                        var background=new HashSet<string>(closePages.Select(p=>p.Id).Concat(agreements.Pages.Select(p=>p.Id)));
                        foreach (var line in historyLines.Where(l=>keptMessages.Contains(l.Message) && l.Entry!=null &&
                            l.Entry.DiaryBackdropOnly && l.Entry.DiaryPageIds!=null)) background.UnionWith(line.Entry.DiaryPageIds);
                        answer.DiaryBackdropOnly=answer.DiaryPageIds.All(background.Contains);
                    }
                    if (topicSources.Count>0) answer.ConversationSourceIds=topicSources.ToList();
                    if (agreements.Decisions.Count>0) {
                        answer.AgreementPageIds=agreements.Pages.Select(p=>p.Id).ToList();
                    }
                    if (tools==null || !tools.UsedFactualFallback)
                    {
                        var expression = ReplyExpression.Extract(ref reply,expressionTag);
                        if (allowExpression && !MuteChatExpressions) answer.Expression = expression;
                    }
                    ChatReplyBubbles.Store(answer, ChatReplyBubbles.Parse(reply, userText));
                    if (discussion != null) answer.Sources = new List<ChatSource> {
                        new ChatSource { Title = Clip(discussion.Title,160), Url = discussion.Url } };
                    if (tools!=null && tools.Used) {
                        tools.Attach(answer);
                        tools.RecordDiaryUse(agreements);
                        receivedImage=tools.SentImage;
                        // Isolated judgments used only the user's words. A judgment made together
                        // with a tool result cannot become an unscoped record in the relationship journal.
                        if (inChat && (!tools.OnlyUsedDiary || answer.ReadingScope!=null || answer.ProfilePermissions!=null)) moodReceipt=null;
                    }
                    if (offerBond && moodReceipt!=null && moodReceipt.Bond!=null && (inChat || moodReceipt.Bond.Change!=0))
                        bondReceipt=moodReceipt.Bond;
                    if (personalChat && !persona.PauseEmotionalContinuity)
                        answer.OwnFeeling=selfWords;
                    if (!offerFeeling) moodReceipt=null;
                }
                if (web != null && web.Images && answer.Sources != null) {
                    CheckDirectUsage(directSearch,directImage,cancellation);
                    receivedImage = await AssistantMedia.FetchPictureAsync(answer.Sources,cancellation).ConfigureAwait(false);
                    if (receivedImage == null) answer.Content += "\n图片预览暂时没取到，可以点来源看原图。";
                }
                cancellation.ThrowIfCancellationRequested();
                if (ZhihuAccountService.UsesWebProfile(answer.ProfilePermissions))
                    answer.ProfileWebOwner = Zhihu.ProfileWebOwner;
                Access(s => {
                    cancellation.ThrowIfCancellationRequested();
                    if (tools!=null) tools.CheckUsage(cancellation);
                    weatherAccess.Check();
                    CheckDirectUsage(directSearch,directImage,cancellation);
                    if (boundWeb || search!=null || lookup != null || discussion != null || answer.ReadingScope != null) CheckZhihuAccount(accountRevision, cancellation);
                    if (!CanUseProfileEntry(answer, Zhihu.ReadingScope))
                        throw new OperationCanceledException("知乎连接已更换，这条回复已取消。");
                    if (s.ConversationRevision != atStart.ConversationRevision)
                        throw new OperationCanceledException("会话已发生变化，这条回复已取消。");
                    var owner = s.Character(atStart.PersonaId);
                    if (checkpoint==null && agreements!=null && !agreements.Current(owner,DateTime.UtcNow))
                        throw new OperationCanceledException("刚才参考的相处约定发生了变化，请再说一次。");
                    if (agreements!=null) {
                        foreach (var item in agreements.InnerPages) {
                            string prior;
                            agreements.Decisions[item.Id]=(agreements.Decisions.TryGetValue(item.Id,out prior) ? prior+"；" : "")+"列入内圈短目录";
                        }
                        owner.LastAgreementChoices=agreements.Decisions.Count==0 ? null : agreements.Decisions;
                        owner.LastAgreementEstimatedTokens=agreements.Cost;
                        owner.LastInnerEstimatedTokens=ContextWindowBudget.Estimate(agreements.InnerText);
                        RememberCatalogUse(owner,agreements);
                    }
                    if (answer.ConversationSourceIds!=null && !answer.ConversationSourceIds.All(PortableSources(owner).Contains))
                        throw new OperationCanceledException("这条回复使用的聊天原话已更改，请重新发送。");
                    if (checkpoint!=null) {
                        CheckZhihuAccount(accountRevision,cancellation);
                        InstallCompaction(s,owner,checkpoint);
                        if (agreements!=null && !agreements.Current(owner,DateTime.UtcNow))
                            throw new OperationCanceledException("刚才参考的相处约定发生了变化，请再说一次。");
                    }
                    RelationshipPages(owner);
                    bool ordinary = plainChat && search==null && lookup == null && web == null && mediaReply == null && (tools==null || !tools.Used || tools.OnlyUsedDiary);
                    if (mediaReply != null && mediaReply.ExcludeFromContext) question.ExcludeFromContext=true;
                    if (discussion != null)
                    {
                        question.LearningReviewed = true;
                        question.DiscussionExcerpt = Clip(discussion.Summary, 2400);
                        var note = RememberDiscussion(owner, discussion, userText, scope);
                        AssociateMemory(answer, note.Id);
                        AssociateMemory(question, note.Id);
                    }
                    else if (!ordinary) question.LearningReviewed = true;
                    bool recordBond=usage.ModelBond && DesktopPreferences.Load(DataDirectory).ModelBond;
                    if (ordinary)
                        OnUserExperience(owner,userText,question.SentAtUtc.Value,answer.ReadingScope != null || answer.ProfilePermissions != null);
                    if (!owner.PauseEmotionalContinuity) {
                        if (recordBond) DialogueBond.Record(owner,bondReceipt,joyAtSend);
                        if (moodReceipt != null) KeepFeeling(owner,moodReceipt.Feeling,DateTime.UtcNow);
                        answer.MoodReview = moodReceipt == null ? "skipped" : moodReceipt.StatusAfterCommit(owner);
                        if (ordinary)
                            AddChatMoment(owner,question,answer,moodReceipt != null && ReferenceEquals(moodReceipt.Feeling,owner.Feeling)
                                ? owner.Feeling : null);
                    }
                    if (promptTokens>0) answer.ContextReceipt=new ChatContextReceipt {
                        ProfileKey=MeterProfile(api),Tokens=promptTokens,Revision=s.ConversationRevision+1,ChatContextChoices=usage.ChatContextChoices };
                    AwardFeelingMilestones(s,owner,DateTime.UtcNow);
                    AppendTurns(owner, question, answer);
                    s.ConversationRevision++;
                    return receivedImage == null ? question : answer;
                }, true, cleanPictures: true, newPicture: image ?? receivedImage);
                ScheduleMemoryLearning();
                if (checkpoint!=null && checkpoint.AgreementEdits.Count>0) NotifyDiaryWorld(atStart.PersonaId);
                NotifyRelationship(atStart.PersonaId);
                return answer;
                }
        }

        private void CheckDirectUsage(bool search,bool image,CancellationToken token)
        {
            if (!search && !image) return;
            var prefs=DesktopPreferences.Read(DataDirectory);
            token.ThrowIfCancellationRequested();
            if (prefs==null || search && prefs.SearchGrade!=UsageGrade.Quick || image && prefs.ImageGrade!=UsageGrade.Quick)
                throw new OperationCanceledException("用量设置已变化，这次查询已停止。");
        }

        partial void ScheduleMemoryLearning();

        private static void AppendTurns(StoredPersona owner, ChatEntry user, ChatEntry assistant)
        {
            var history = owner.Turns;
            user.DiaryMessageId = NewDiaryId("u");
            assistant.DiaryMessageId = NewDiaryId("a");
            owner.CompletedRounds = Math.Max(owner.CompletedRounds, history.Count / 2) + 1;
            assistant.SentAtUtc = DateTime.UtcNow;
            history.Add(user); history.Add(assistant);
        }

        public Task<string> TestConnectionAsync(string id, string baseUrl, string model, string inputKey, CancellationToken cancellation)
        {
            Uri endpoint = CompletionEndpoint(baseUrl);
            model = Required(model, "模型名", 160);
            CheckProviderModel(endpoint, model);
            string key = inputKey == null ? null : NormalizeKey(inputKey);
            if (id != null && inputKey == null)
            {
                key = Access(s => {
                    StoredApi api = s.Api(id);
                    CheckKeyDestination(api, endpoint, null);
                    return UnprotectKey(api.ProtectedKey);
                });
            }
            using (ModelUsageLedger.Begin(DataDirectory,"测试接口"))
                return RequestReply(endpoint, model, key,
                    new List<Dictionary<string,string>> { Message("user", "请只回复一个字：好。") }, cancellation);
        }

        private bool FollowsQuoteAnnouncement(StoredPersona persona, string input, string scope)
        {
            var turns = persona.Turns;
            if (turns.Count < 2) return false;
            var previous = turns[turns.Count - 2];
            var answer = turns[turns.Count - 1];
            // Only the immediately preceding ordinary, replayable user message may
            // identify the sender. A private article or an assistant's guess cannot.
            if (previous.Role != "user" || answer.Role != "assistant" || previous.ForwardedQuote || previous.ExcludeFromContext || answer.ExcludeFromContext ||
                previous.PictureId != null || previous.DiscussionExcerpt != null || answer.Sources != null && answer.Sources.Count > 0 ||
                !CanUseProfileEntry(answer,scope) || HiddenReadingEvidence(persona,answer) ||
                ZhihuChatRequest.IsUnverifiedProfileAnswer(previous,answer)) return false;
            return ConversationVoice.QuotesPreviousSpeaker(previous.Content,input);
        }

        internal List<Dictionary<string, string>> Context(StoredPersona persona, string input, bool zhihuConnected,
            string scope, List<MemoryNode> recalled, out bool usesScopedHistory, bool sharedPost = false, int[] previousVisibleLengths = null,
            ISet<string> requestedProfilePermissions = null, bool imageAttached = false, bool? forwardedQuote = null,
            Action<SharedMoment> usingRelationship = null, ChatTemporalContext timeline = null, DateTime? sentAtUtc = null,
            ConversationHistoryLines historyLines = null,bool proactive=false)
        {
            usesScopedHistory = false;
            var messages = new List<Dictionary<string, string>>();
            List<ChatEntry> history = persona.Turns;
            var pairs = new Dictionary<int,KeyValuePair<string,string>>();
            var recentVisible = new List<string>(3);
            var inputTerms = Terms(input);
            if (historyLines!=null) historyLines.Query=input;
            bool forwarded = forwardedQuote ?? (!sharedPost && !imageAttached && FollowsQuoteAnnouncement(persona,input,scope));
            int start = ContinuityStart(persona);
            bool lastReplyWasQuestion = false;
            string lastOwnMessage = null;
            for (int i = history.Count - 2; i >= start; i -= 2)
            {
                if (!CanReplayArchiveEntry(persona,history[i],scope)) continue;
                if (!CanReplayArchiveEntry(persona,history[i+1],scope)) {
                    if (IndependentTopicQuestion(persona,history[i],history[i+1],scope) &&
                        !ZhihuChatRequest.IsUnverifiedProfileAnswer(history[i],history[i+1])) {
                        var words=history[i].Content;
                        if (history[i].ForwardedQuote) words="【用户转述的原话】\n"+words;
                        pairs.Add(i,new KeyValuePair<string,string>(timeline==null ? words : timeline.Label("用户发送",history[i].SentAtUtc,words),""));
                    }
                    continue;
                }
                // Earlier versions let the model guess at account access. Keep the journal as
                // written, but do not use an unverified access answer as evidence in later chat.
                if (ZhihuChatRequest.IsUnverifiedProfileAnswer(history[i], history[i+1])) continue;
                string reply = null;
                if (recentVisible.Count < 3 && !persona.PauseEmotionalContinuity)
                {
                    reply = ReplyExposure.BeforeNextInput(history, i, previousVisibleLengths);
                    if (!String.IsNullOrWhiteSpace(reply)) recentVisible.Add(reply);
                }
                bool unrelatedReading = (history[i+1].ReadingScope != null || history[i+1].ProfilePermissions != null) &&
                    !ContinuesProfileDiscussion(input, inputTerms, history[i+1], i >= history.Count - 4);
                if (unrelatedReading) {
                    // The previous answer may include a private feed beside a public topic the user named.
                    // Their own words still tell the model what a follow-up such as “发张她的图” refers to.
                    bool ordinaryQuestion = !history[i].ForwardedQuote && history[i].DiscussionExcerpt == null && history[i].PictureId == null;
                    if (history[i].ReadingScope != null || history[i].ProfilePermissions != null || history[i].MemoryIds != null &&
                        NotebookNotes(persona).Any(n => history[i].MemoryIds.Contains(n.Id) && (n.ReadAccess != null || n.Binding != null)))
                        continue;
                    if (!ordinaryQuestion && !(forwarded && i == history.Count-2)) continue;
                    reply = "";
                }
                string question = history[i].Content;
                if (history[i].ForwardedQuote) question = "【用户转述的原话】\n" + question;
                if (!String.IsNullOrEmpty(history[i].DiscussionExcerpt))
                    question += "\n【一起读过的帖子 · 作者原文摘录】" + Clip(history[i].DiscussionExcerpt, 1800);
                if (reply == null) reply = ReplyExposure.BeforeNextInput(history, i, previousVisibleLengths);
                if (ContainsMisplacedToolMarkup(reply)) reply = "【这条旧回复里出现了工具格式错误，已省去正文。】";
                if (i == history.Count - 2 && !history[i].ForwardedQuote && reply.Length > 0 && String.IsNullOrEmpty(history[i].DiscussionExcerpt) &&
                    history[i].PictureId == null && history[i+1].ReadingScope == null && history[i+1].ProfilePermissions == null &&
                    (history[i+1].Sources == null || history[i+1].Sources.Count == 0))
                    lastOwnMessage = history[i].Content;
                if (pairs.Count == 0) lastReplyWasQuestion = ConversationVoice.EndsWithQuestion(reply);
                if (timeline != null && history[i].PictureId != null)
                    question += "\n【用户当时附了一张图片，本段记录只提供文字。】";
                bool hadReplyImage=timeline!=null && reply==history[i+1].Content && !unrelatedReading &&
                    (history[i+1].PictureId!=null || history[i+1].Artwork!=null);
                if (timeline != null && reply.Length > 0 && reply == history[i+1].Content && history[i+1].Sources != null) {
                    var links = ChatSource.Displayed(history[i+1].Sources).Select(s => new { title=Clip(s.Title,160), url=s.Url,
                        excerpt=String.IsNullOrWhiteSpace(s.Excerpt) ? null : Clip(s.Excerpt,400) }).ToArray();
                    if (links.Length>0) reply += "\n【随这条回复附上的来源链接和摘录】" + Serializer().Serialize(links);
                }
                if (hadReplyImage) reply += "\n【知乎娘当时随这条回复发了一张图片。】";
                if (timeline != null) {
                    timeline.NoteHistory(history[i],history[i+1],i == history.Count - 2);
                    question = timeline.Label("用户发送",history[i].SentAtUtc,question);
                    if (reply.Length > 0) reply = timeline.Label("知乎娘回复",history[i+1].SentAtUtc,reply);
                }
                pairs.Add(i, new KeyValuePair<string,string>(question, reply));
                if (unrelatedReading && !(forwarded && i == history.Count-2)) continue;
                for (int at=i; at<=i+1; at++) {
                    var entry = history[at];
                    if (entry.ReadingScope != null) usesScopedHistory = true;
                    if (requestedProfilePermissions != null && entry.ProfilePermissions != null)
                        requestedProfilePermissions.UnionWith(entry.ProfilePermissions);
                    if (entry.MemoryIds == null) continue;
                    foreach (var note in NotebookNotes(persona).Where(n => entry.MemoryIds.Contains(n.Id))) {
                        if (note.Binding != null) usesScopedHistory = true;
                        if (requestedProfilePermissions != null && note.ReadAccess != null && note.ReadAccess.Sources != null)
                            requestedProfilePermissions.UnionWith(note.ReadAccess.Sources);
                    }
                }
            }
            bool useDefaultExamples = persona.Id == "default" && persona.Prompt == defaultPersona &&
                persona.CompletedRounds == 0 && history.Count == 0;
            messages.Add(Message("system", ConversationVoice.SystemPrompt(persona.Prompt)));
            var notes = Message("user", "【本轮手记】\n" + (proactive ? "" : ConversationVoice.TurnGuide(useDefaultExamples,
                lastReplyWasQuestion, zhihuConnected)) + (!proactive && ChatReplyBubbles.Requested(input)
                    ? "\n对方这次明确提到分条，直接用独占一行的 [[next]] 实际发几条给对方。"
                    : ""));
            SharedMoment relationshipSource = null;
            if (forwarded) notes["content"] += ConversationVoice.ForwardedQuoteHint;
            else {
                notes["content"] += ConversationColour(persona, input, recalled, sharedPost || imageAttached,
                    sentAtUtc ?? DateTime.UtcNow, recentVisible, out relationshipSource);
                notes["content"] += VoiceWorkshop.ForChat(persona, input, sharedPost, lastOwnMessage);
            }
            AddSessionHistory(persona,start,pairs,messages,historyLines,timeline,scope);
            if (start > 0) {
                var summary = ContinuityMessage(persona,persona.Continuity,input,historyLines);
                if (summary!=null) messages.Add(summary);
            }
            if (timeline != null) input = timeline.Current(input);
            var latestLetter = forwarded ? null : FollowupLetter(persona, scope);
            if (latestLetter != null)
            {
                usesScopedHistory |= latestLetter.Binding != null;
                if (latestLetter.ReadAccess != null && requestedProfilePermissions != null)
                    requestedProfilePermissions.UnionWith(latestLetter.ReadAccess.Sources);
                input = "【你刚发给主人的来信，可以接着这句话聊】" +
                    Serializer().Serialize(new { title = latestLetter.Title, source=latestLetter.Reference??LetterLink(latestLetter),
                        attached_link=LetterLink(latestLetter)!=null, sent = timeline == null ? null : timeline.Stamp(latestLetter.SentAtUtc),
                        letter = Clip(latestLetter.Body, MaxLetterBodyLength) }) +
                    "\n【主人回复】" + input;
            }
            if (recalled.Count > 0)
            {
                if (requestedProfilePermissions != null)
                    foreach (var note in recalled.Where(n => n.ReadAccess != null))
                        requestedProfilePermissions.UnionWith(note.ReadAccess.Sources);
                var excerpts = recalled.Select(n => new { source = Clip(n.Source, 44), text = Clip(n.Text, 140) }).ToArray();
                input = "【桌宠本地记忆】" + Serializer().Serialize(excerpts) + "\n【用户此刻的消息】" + input;
            }
            if (relationshipSource != null) {
                if (usingRelationship!=null) usingRelationship(relationshipSource);
                input = "【相处手记 · 当时的记录】" + Serializer().Serialize(new { 日期=BeijingTime.FromUtc(relationshipSource.AtUtc).ToString("yyyy-MM-dd"),
                    来源=relationshipSource.Title, 记录=relationshipSource.Detail }) + "\n【本轮对话】" + input;
            }
            messages.Add(notes);
            messages.Add(Message("user", input));
            return messages;
        }

        // A single leading system message works with text, vision and tool endpoints.
        // Keep each turn's working notes after the reusable history and before the actual input.
        internal static Dictionary<string,string> TurnNotes(List<Dictionary<string,string>> messages)
        {
            return messages[messages.Count-2];
        }

        private static List<Dictionary<string,string>> WithTurnNotes(List<Dictionary<string,string>> messages,string text)
        {
            var copy=new List<Dictionary<string,string>>(messages);
            copy[copy.Count-2]=Message("user",text);
            return copy;
        }

        private static Dictionary<string,string> Message(string role, string content)
        {
            return new Dictionary<string,string> { { "role", role }, { "content", content } };
        }

        private static string Clip(string text, int max)
        {
            if (max <= 0) return String.Empty;
            if (text.Length <= max) return text;
            if (max == 1) return "…";
            int length = max - 1;
            if (length > 0 && Char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length) + "…";
        }

        private static HttpClient CreateClient()
        {
            // Windows Framework apps built with the inbox compiler may otherwise negotiate TLS 1.0.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 2 * 1024 * 1024
            };
        }

        private static async Task<string> RequestReply(Uri endpoint, string model, string key,
            List<Dictionary<string,string>> messages, CancellationToken cancellation, int? maxTokens = null, ChatImageAttachment image = null,
            bool jsonReply = false, string thinkingMode="off", Action<int> onPromptTokens=null, Action<int,int,bool> onCompletionUsage=null,string usageStep=null)
        {
            if (!IsLocal(endpoint) && String.IsNullOrEmpty(key))
            {
                string hint = endpoint.Host.Equals("developer.zhihu.com", StringComparison.OrdinalIgnoreCase)
                    ? "知乎直答使用 Access Secret。" : "当前服务：" + endpoint.Host + "。";
                throw new InvalidOperationException("请填写当前接口的 API Key。" + hint);
            }
            var payload = new Dictionary<string,object> { { "model", model }, { "messages", messages }, { "stream", false } };
            if (jsonReply) payload.Add("response_format",new { type = "json_object" });
            if (image != null)
            {
                var multimodal = messages.Cast<object>().ToArray();
                multimodal[multimodal.Length - 1] = new {
                    role = "user", content = new object[] {
                        new { type = "text", text = messages.Last()["content"] },
                        new { type = "image_url", image_url = new { url = image.DataUrl() } }
                    }
                };
                payload["messages"] = multimodal;
            }
            if (maxTokens.HasValue) payload.Add("max_tokens", maxTokens.Value);
            DeepSeekThinking.Apply(payload,endpoint,model,thinkingMode,maxTokens);
            string response=await SendCompletionAsync(endpoint,model,key,payload,image!=null,cancellation,usageStep).ConfigureAwait(false);
            ReportPromptTokens(response,onPromptTokens);
            if (onCompletionUsage==null) return ReadAnswer(response,jsonReply);
            string answer=null;
            try {
                answer=ReadAnswer(response,jsonReply);
                return answer;
            } finally {
                // A successful HTTP request can be billed even when it has no usable completion.
                TokenEnvelope envelope=null;
                try { envelope=Serializer().Deserialize<TokenEnvelope>(response); }
                catch (ArgumentException) {} catch (InvalidOperationException) {}
                var counts=envelope==null ? null : envelope.usage;
                bool hasInput=counts!=null && counts.prompt_tokens>0;
                bool hasOutput=counts!=null && counts.completion_tokens>=0;
                onCompletionUsage(hasInput ? counts.prompt_tokens : ContextWindowBudget.MeasureMessages(messages),
                    hasOutput ? counts.completion_tokens.Value : ContextWindowBudget.Estimate(answer),!hasInput || !hasOutput);
            }
        }

        private static async Task<string> SendCompletionAsync(Uri endpoint,string model,string key,Dictionary<string,object> payload,
            bool image,CancellationToken cancellation,string usageStep=null)
        {
            string json = Serializer().Serialize(payload);
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                if (!String.IsNullOrEmpty(key)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                if (endpoint.Host.Equals("developer.zhihu.com", StringComparison.OrdinalIgnoreCase))
                    request.Headers.Add("X-Request-Timestamp", ((long)(DateTime.UtcNow -
                        new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds).ToString(CultureInfo.InvariantCulture));
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                var usage=ModelUsageLedger.Start(model,usageStep);
                int status=0;
                string responseText=null;
                try
                {
                    using (HttpResponseMessage response = await Client.SendAsync(request, cancellation).ConfigureAwait(false))
                    {
                        status = (int)response.StatusCode;
                        responseText=response.Content==null ? "" : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (status==400 || status==422 || status==501) {
                            string reason=responseText;
                            if (ModelWindowExceededException.Matches(reason)) throw new ModelWindowExceededException();
                            if (payload.ContainsKey("tools") && payload.ContainsKey("response_format") && UnsupportedChatToolsException.Matches(reason) &&
                                (reason.IndexOf("response_format",StringComparison.OrdinalIgnoreCase)>=0 ||
                                reason.IndexOf("json_object",StringComparison.OrdinalIgnoreCase)>=0)) throw new IncompatibleToolResponseFormatException();
                            if (payload.ContainsKey("tools") && UnsupportedChatToolsException.Matches(reason)) throw new UnsupportedChatToolsException();
                        }
                        if (image && (status == 400 || status == 415 || status == 422 || status == 413))
                            throw new UnsupportedChatImageException(status==413 ? "接口认为图片太大，请裁剪或缩小后再发。" :
                                model + " 的接口未接受这次带图请求（HTTP " + status + "）。请重选图片，或在「设置 → 接口」选择支持图片输入的模型。");
                        if (!response.IsSuccessStatusCode) throw StatusError(endpoint, status);
                        return responseText;
                    }
                }
                catch (TaskCanceledException)
                {
                    cancellation.ThrowIfCancellationRequested();
                    throw new TimeoutException("模型在 90 秒内没有返回，请稍后重试。");
                }
                catch (HttpRequestException)
                {
                    throw new InvalidOperationException("连接 " + endpoint.Host + " 失败或响应过大，请检查网络、代理及接口地址。");
                }
                finally { ModelUsageLedger.Finish(usage,status,responseText); }
            }
        }

        private sealed class Reply
        {
            public Choice[] choices { get; set; }
        }
        private sealed class Choice
        {
            public ReplyMessage message { get; set; }
        }
        private sealed class ReplyMessage
        {
            public string content { get; set; }
        }

        internal sealed class MissingChatTextException : IOException
        {
            internal MissingChatTextException() : base("模型收到了请求，这次没有返回可显示的正文。可以重新发送。") {}
        }

        internal static string ReadAnswer(string text, bool jsonReply = false)
        {
            Reply parsed;
            try { parsed = Serializer().Deserialize<Reply>(text); }
            catch (ArgumentException) { parsed = null; }
            catch (InvalidOperationException) { parsed = null; }
            string answer = parsed == null || parsed.choices == null || parsed.choices.Length == 0 ||
                parsed.choices[0] == null || parsed.choices[0].message == null ? null : parsed.choices[0].message.content;
            if (String.IsNullOrWhiteSpace(answer)) {
                if (jsonReply && parsed != null && parsed.choices != null && parsed.choices.Length > 0 &&
                    parsed.choices[0] != null && parsed.choices[0].message != null)
                    throw new MissingChatTextException();
                throw new InvalidDataException("服务没有返回有效的聊天文本，请确认接口兼容 Chat Completions。");
            }
            if (answer.Length > 64000) throw new InvalidDataException("回复过长，请把问题拆小后重试。");
            if (ContainsMisplacedToolMarkup(answer)) throw new MisplacedToolMarkupException();
            return answer.Trim();
        }

        private static Exception StatusError(Uri endpoint, int status)
        {
            string advice;
            switch (status)
            {
                case 401: advice = "密钥认证失败，请核对所选服务并重新填写对应的密钥。"; break;
                case 402: advice = "账户余额不足，请在该服务的账户页面查看余额。"; break;
                case 403: advice = "当前账户没有接口权限，请检查授权及系统时间。"; break;
                case 400: case 404: case 422: advice = "请检查接口地址与模型名称。"; break;
                case 429: advice = "请求频率或额度已达上限，请稍后重试或切换接口。"; break;
                default: advice = "请稍后重试，或到设置中检查接口。"; break;
            }
            return new InvalidOperationException(endpoint.Host + " 返回 HTTP " + status.ToString(CultureInfo.InvariantCulture) + "。" + advice);
        }

        private static bool IsDeepSeekModel(string model)
        {
            return model != null && model.StartsWith("deepseek-", StringComparison.OrdinalIgnoreCase);
        }

        private static void CheckProviderModel(Uri endpoint, string model)
        {
            if (endpoint.Host.Equals("developer.zhihu.com", StringComparison.OrdinalIgnoreCase) && IsDeepSeekModel(model))
                throw new ArgumentException("当前地址 developer.zhihu.com 属于知乎直答，所填的是 DeepSeek 模型。请在「接口配置」选择「DeepSeek 官方」，再填写 DeepSeek 的 API Key。");
            if (endpoint.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase)
                && model != null && model.StartsWith("zhida-", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("当前地址 api.deepseek.com 属于 DeepSeek，所填的是知乎直答模型。请填写 DeepSeek 模型名，或在「接口配置」选择「知乎直答」。");
        }

        private static Uri ParseEndpoint(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(Required(address, "接口地址", 2048), UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && IsLocal(uri)))
                || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new ArgumentException("接口地址请填写 HTTPS 的 API 基址，或本机 HTTP 地址。请勿包含账号、查询参数或片段。");
            return uri;
        }

        private static bool IsLocal(Uri endpoint)
        {
            if (String.Equals(endpoint.Host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress address;
            return IPAddress.TryParse(endpoint.DnsSafeHost, out address) && IPAddress.IsLoopback(address);
        }

        private static Uri CompletionEndpoint(string address)
        {
            Uri uri = ParseEndpoint(address);
            string url = uri.AbsoluteUri.TrimEnd('/');
            return new Uri(url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ?
                url : url + "/chat/completions");
        }

        private static string Required(string value, string label, int maximum)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException(label + "不能为空。");
            value = value.Trim();
            if (value.Length > maximum) throw new ArgumentException(label + "最多 " + maximum + " 个字符。");
            return value;
        }

        private static string NormalizeKey(string key)
        {
            key = key.Trim();
            if (key.Length == 0) return null;
            if (key.Length > 8192 || key.Any(c => c < 33 || c > 126))
                throw new ArgumentException("密钥格式无效，请检查是否包含空格、换行或非英文字符。");
            return key;
        }

        internal static string ProtectKey(string key)
        {
            key = NormalizeKey(key);
            if (key == null) return null;
            byte[] plain = Encoding.UTF8.GetBytes(key);
            try { return Convert.ToBase64String(ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        internal static string UnprotectKey(string encrypted)
        {
            if (String.IsNullOrEmpty(encrypted)) return null;
            try
            {
                byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser);
                try { return Encoding.UTF8.GetString(plain); }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            catch (FormatException) { throw new InvalidDataException("保存的密钥格式异常，请到设置中重新填写。"); }
            catch (CryptographicException) { throw new InvalidOperationException("本机账户无法解密此密钥，请到设置中重新填写。"); }
        }

        private static JavaScriptSerializer Serializer(int maxCharacters = 32 * 1024 * 1024)
        {
            return new JavaScriptSerializer { MaxJsonLength = maxCharacters, RecursionLimit = 32 };
        }

        private T Access<T>(Func<CompanionState, T> action, bool persist = false, Func<T,bool> persistIf = null,
            bool cleanPictures = false, ChatImageAttachment newPicture = null, ChatEntry sharePictureWith = null,Func<ChatLetter> letterForPicture=null)
        {
            // Keep short read/modify/write transactions atomic, also across two app processes.
            using (var mutex = new Mutex(false, mutexName))
            {
                bool locked;
                try { locked = mutex.WaitOne(TimeSpan.FromSeconds(4)); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) throw new IOException("桌宠数据正在被另一个窗口使用，请再试一次。");
                try
                {
                    // A complete recovery file is the switch. Recheck under the original mutex
                    // on every access, including in processes opened before the switch.
                    string statePath = recoveryPath;
                    CompanionState state = recoveryPath == null ? null : ReadState(recoveryPath);
                    if (state == null)
                    {
                        statePath = primaryPath;
                        state = ReadState(primaryPath);
                    }
                    bool exists = state != null;
                    if (!exists) state = InitialState();
                    bool upgraded = !state.DeepSeekDefaultsApplied;
                    if (upgraded) UpgradeProviderDefaults(state);
                    bool releasedPins = ReleaseNotebookPins(state);
                    bool migratedAddresses = false;
                    foreach (var owner in state.Characters) migratedAddresses |= EnsureDiaryAddresses(owner);
                    ChatDataDirectory = Path.GetDirectoryName(statePath);
                    var clock = emotionalClock;
                    if (clock == null && File.Exists(MoodClockPath)) clock = ReadMoodClock(false);
                    foreach (var owner in state.Characters) owner.EmotionalClock = clock;
                    int priorAwards=state.Achievements==null ? 0 : state.Achievements.Count;
                    T result = action(state);
                    if (!exists || upgraded || releasedPins || migratedAddresses || (persist && (persistIf == null || persistIf(result))))
                    {
                        // Only the user turn returned by this locked transaction can acquire media.
                        var pictureTurn = result as ChatEntry;
                        string savedPicture=null;
                        var pictureLetter=letterForPicture==null ? null : letterForPicture();
                        if (newPicture!=null && (pictureTurn!=null || pictureLetter!=null)) {
                            savedPicture=StoreChatPicture(newPicture);
                            if (pictureLetter!=null) pictureLetter.PictureId=savedPicture;
                            else pictureTurn.PictureId=savedPicture;
                        }
                        if (sharePictureWith != null) sharePictureWith.PictureId = pictureTurn.PictureId;
                        try { SaveState(statePath, state); }
                        catch { if (savedPicture != null) RemoveChatPicture(savedPicture); throw; }
                        if (cleanPictures) SweepChatPictures(state);
                        NotifyContextUsage();
                        var awardsChanged=AchievementsChanged;
                        if (awardsChanged!=null && state.Achievements!=null && state.Achievements.Count>priorAwards) awardsChanged();
                    }
                    return result;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private CompanionState InitialState()
        {
            return new CompanionState {
                Version = 1, ApiId = "deepseek", PersonaId = "default", DeepSeekDefaultsApplied = true, AwaitingFirstMeeting = true,
                Apis = new List<StoredApi> { NewDeepSeek("deepseek","max"), new StoredApi { Id = "zhihu", Name = "知乎直答",
                    BaseUrl = "https://developer.zhihu.com/v1", Model = "zhida-fast-1p5" } },
                Characters = new List<StoredPersona> { new StoredPersona { Id = "default", Name = "知乎娘",
                    Prompt = defaultPersona, Turns = new List<ChatEntry>() } }
            };
        }

        private static StoredApi NewDeepSeek(string id,string thinkingMode=null)
        {
            return new StoredApi { Id = id, Name = DeepSeekName, BaseUrl = DeepSeekBaseUrl, Model = DeepSeekModel, ThinkingMode = thinkingMode };
        }

        private static bool HasOfficialHost(StoredApi api, string host)
        {
            Uri uri;
            return Uri.TryCreate(api.BaseUrl, UriKind.Absolute, out uri) && uri.IsDefaultPort
                && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
                && uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase);
        }

        private static void UpgradeProviderDefaults(CompanionState state)
        {
            var active = state.Api(state.ApiId);
            bool legacyDefault = active.Id == "zhihu" && HasOfficialHost(active, "developer.zhihu.com")
                && (active.Name == "知乎直答" || IsDeepSeekModel(active.Model));
            // Reuse the user's real DeepSeek account including its encrypted key and chosen model.
            var deepSeek = state.Apis.Where(a => HasOfficialHost(a, "api.deepseek.com") && IsDeepSeekModel(a.Model))
                .OrderByDescending(a => !String.IsNullOrEmpty(a.ProtectedKey)).FirstOrDefault();
            if (deepSeek == null && state.Apis.Count < 24)
            {
                string id = state.Apis.Any(a => a.Id == "deepseek") ? Guid.NewGuid().ToString("N") : "deepseek";
                deepSeek = NewDeepSeek(id);
                state.Apis.Add(deepSeek);
            }
            if (legacyDefault && deepSeek != null)
            {
                state.ApiId = deepSeek.Id;
                state.ConversationRevision++;
            }
            if (active.Id == "zhihu" && active.Name == "知乎直答" && HasOfficialHost(active, "api.deepseek.com") && IsDeepSeekModel(active.Model))
                active.Name = DeepSeekName;
            state.DeepSeekDefaultsApplied = true;
        }

        internal static CompanionState ReadState(string statePath)
        {
            string json;
            try { json = File.ReadAllText(statePath, Encoding.UTF8); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException("无法读取桌宠配置，请在文件属性的「安全」页恢复当前用户的读取权限：" + statePath, ex);
            }
            CompanionState state;
            try { state = Serializer(Int32.MaxValue).Deserialize<CompanionState>(json); }
            catch (ArgumentException) { state = null; }
            catch (InvalidOperationException) { state = null; }
            if (state == null || state.Version != 1 || state.Apis == null || state.Characters == null
                || !state.Apis.Any(a => a != null && a.Id == state.ApiId)
                || !state.Characters.Any(p => p != null && p.Id == state.PersonaId)
                || state.Apis.Any(a => a == null || String.IsNullOrWhiteSpace(a.Id))
                || state.Characters.Any(p => p == null || p.Memories == null || p.Memories.Any(n => !ValidStoredMemory(n)) ||
                    (p.NotebookArchive != null && p.NotebookArchive.Any(n => !ValidStoredMemory(n))) ||
                    (p.SharedMoments != null && (p.SharedMoments.Count>48 || p.SharedMoments.Any(m => !SharedMoment.Valid(m)))) ||
                    !DialogueBond.Valid(p) ||
                    !ValidLetters(p) || p.Turns == null || p.Turns.Count % 2 != 0 ||
                    p.Turns.Where((turn, index) => turn == null || (String.IsNullOrEmpty(turn.Content) &&
                        !(index % 2 == 1 && turn.Silent && turn.Content == "" && turn.ExcludeFromContext))
                        || turn.Role != (index % 2 == 0 ? "user" : "assistant")).Any()))
                throw new InvalidDataException("桌宠本地数据格式异常，已保留原文件：" + statePath);
            return state;
        }

        private void SaveState(string statePath, CompanionState state)
        {
            byte[] json = Encoding.UTF8.GetBytes(Serializer(Int32.MaxValue).Serialize(state));
            try { Persist(statePath, json); return; }
            catch (IOException ex) { if (!WriteDenied(ex.HResult & 0xffff)) throw; }
            catch (UnauthorizedAccessException) { }
            if (statePath == primaryPath && recoveryPath != null)
            {
                try
                {
                    Persist(recoveryPath, json);
                    ChatDataDirectory = Path.GetDirectoryName(recoveryPath);
                    return;
                }
                catch (IOException ex) { throw DirectoryError(statePath, recoveryPath, ex); }
                catch (UnauthorizedAccessException ex) { throw DirectoryError(statePath, recoveryPath, ex); }
            }
            throw DirectoryError(statePath, null, null);
        }

        private static IOException DirectoryError(string path, string alternate, Exception cause)
        {
            string dirs = Path.GetDirectoryName(path);
            if (alternate != null) dirs += "、" + Path.GetDirectoryName(alternate);
            return new IOException("接口与聊天记录未能保存。请检查数据目录的剩余空间和写入权限：" + dirs, cause);
        }

        // File.Replace also merges metadata and ACLs, which some locations do not support.
        // The alternate same-volume rename still commits the complete flushed payload atomically.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string destination, int flags);

        private static bool WriteDenied(int error)
        {
            return error == 1 || error == 5 || error == 19 || error == 50 || error == 1314;
        }

        private static void ReplaceOnce(string temporary, string statePath)
        {
            try { File.Replace(temporary, statePath, null); return; }
            catch (UnauthorizedAccessException) { }
            catch (IOException ex) { if (!WriteDenied(ex.HResult & 0xffff)) throw; }
            if (!MoveFileEx(temporary, statePath, 1 | 8))
            {
                int code = Marshal.GetLastWin32Error();
                throw new IOException("无法替换聊天配置（Windows 错误 " + code + "）：" + statePath,
                    unchecked((int)0x80070000) | code);
            }
        }

        internal static void Persist(string statePath, byte[] json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(statePath));
            string temporary = statePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(json, 0, json.Length);
                    output.Flush(true);
                }
                AtomicFile.Publish(temporary, statePath, ReplaceOnce);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
