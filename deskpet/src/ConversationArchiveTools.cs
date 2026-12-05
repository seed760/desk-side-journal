using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private bool CanReplayArchiveEntry(StoredPersona owner,ChatEntry entry,string scope)
        {
            if (entry.DiarySuperseded || !CanReplayOriginalEntry(owner,entry,scope)) return false;
            if (entry.DiaryPageIds==null || entry.DiaryPageIds.Count==0) return true;
            if (owner.VisibleDiaryIds==null || owner.DiaryPermissionRevision!=Zhihu.Revision) {
                owner.DiaryPermissionRevision=Zhihu.Revision;
                owner.VisibleDiaryIds=new HashSet<string>(BuildDiaryWorld(owner).Pages.Select(p=>p.Id));
            }
            return entry.DiaryPageIds.All(owner.VisibleDiaryIds.Contains);
        }

        private bool CanReplayOriginalEntry(StoredPersona owner,ChatEntry entry,string scope)
        {
            if (entry.ExcludeFromContext || !CanUseProfileEntry(entry,scope)) return false;
            if (entry.ConversationSourceIds!=null && entry.ConversationSourceIds.Count>0 &&
                !entry.ConversationSourceIds.All(PortableSources(owner).Contains)) return false;
            if (entry.MemoryIds==null || entry.MemoryIds.Count==0) return true;
            foreach (var note in NotebookNotes(owner).Where(n => entry.MemoryIds.Contains(n.Id))) {
                if (note.DiarySuperseded || note.Binding!=null && note.Binding!=scope || !ReadingAccess.Allowed(note.ReadAccess,Zhihu,
                    note.Binding!=null && IsPostMemory(note.Kind) && note.LearningKind!="discussion")) return false;
            }
            return true;
        }

        // A later, independently written user message may outlive a response that used
        // a retired diary. Account-derived exchanges keep their original paired visibility.
        private bool IndependentDiaryQuestion(StoredPersona owner,ChatEntry q,ChatEntry a,string scope)
        {
            if (q.ExcludeFromContext || q.DiarySuperseded || q.DiscussionExcerpt!=null ||
                !(a.DiarySuperseded || a.DiaryPageIds!=null && a.DiaryPageIds.Count>0) ||
                q.DiaryPageIds!=null && q.DiaryPageIds.Count>0 || !CanReplayOriginalEntry(owner,q,scope)) return false;
            return new[]{q,a}.All(e=>e.ReadingScope==null && e.ProfilePermissions==null && e.ProfileWebOwner==null &&
                e.ProfileRequestKey==null && e.ZhihuRead==null && (!NotebookNotes(owner).Any(n=>
                    (n.Binding!=null || n.ReadAccess!=null) && e.MemoryIds!=null && e.MemoryIds.Contains(n.Id))));
        }

        private sealed partial class ChatToolConversation
        {
            private readonly int[] previousVisibleLengths;
            private List<ArchiveLine> archive;
            private readonly Dictionary<string,int> archiveHits = new Dictionary<string,int>(StringComparer.Ordinal);

            private sealed class ArchiveLine
            {
                internal string Role, Text;
                internal DateTime? Utc;
                internal bool Quoted, HasPicture;
                internal ChatEntry Question, Answer;
                internal ChatLetter Letter;
                internal string SourceId { get { return Letter!=null ? Letter.DiaryMessageId :
                    Role=="user" ? Question.DiaryMessageId : Answer.DiaryMessageId; } }
            }

            private static object[] ArchiveToolDefinitions()
            {
                return new object[] {
                    new {type="function",function=new {name="search_chat_history",
                        description="在当前人设的这一本聊天手记里查已保存的原话，也能找已经压缩过的早期对话。可以用原词、短语或北京时间日期。最多返回五条摘录。日期相同的结果按相关性、由近到远排序。",
                        parameters=new {type="object",properties=new {
                            query=new {type="string",description="原话里的词或短语。知道日期时可以留空。"},
                            date=new {type="string",description="可选，北京日期 yyyy-MM-dd。"},
                            oldest_first=new {type="boolean",description="从现存最早的可见消息开始。找第一句可只传 true 和 role，无需猜日期。"},
                            role=new {type="string",@enum=new[]{"user","assistant","letter"},description="可选，只看用户、知乎娘的回复或知乎娘的来信。"}
                        },additionalProperties=false}}},
                    new {type="function",function=new {name="read_chat_context",
                        description="按这次查到的消息编号，顺着时间读它与前后各两条可见原话。长消息可传 offset 分段继续读。时间未知的旧消息保留原顺序。",
                        parameters=new {type="object",properties=new {
                            id=new {type="string",description="本轮聊天记录查询实际返回的消息编号。"},
                            offset=new {type="integer",minimum=0,description="可选。要从目标原话的第几个字符开始读，从 0 起计。"}
                        },required=new[]{"id"},additionalProperties=false}}}
                };
            }

            private List<ArchiveLine> VisibleArchive(CancellationToken token)
            { return BuildVisibleArchive(service,owner,previousVisibleLengths,token); }

            private static List<ArchiveLine> BuildVisibleArchive(CompanionService service,StoredPersona owner,int[] previousVisibleLengths,CancellationToken token)
            {
                var lines = new List<ArchiveLine>();
                string scope = service.Zhihu.ReadingScope;
                var letters = (owner.Letters ?? new List<ChatLetter>()).Where(l => !l.DiaryForgotten && service.VisibleLetter(l,scope))
                    .OrderBy(l => l.AfterRound).ToArray();
                long completed = Math.Max(owner.CompletedRounds,owner.Turns.Count/2);
                int nextLetter = 0;
                for (int i=0; i<=owner.Turns.Count; i+=2) {
                    token.ThrowIfCancellationRequested();
                    long round = completed-(owner.Turns.Count-i)/2;
                    while (nextLetter<letters.Length && letters[nextLetter].AfterRound<=round) {
                        var l = letters[nextLetter++];
                        // Desktop occasion text can contain a locally rendered location or task.
                        if (l.Binding==null && DesktopOccasion.Receipt.IsMatch(l.Receipt ?? "")) continue;
                        if (l.MemoryId!=null && !NotebookNotes(owner).Any(n => n.Id==l.MemoryId &&
                            NotebookAccessAllowed(n,scope,service.Zhihu) && n.Text==Clip(l.Body,MaxMemoryText))) continue;
                        lines.Add(new ArchiveLine {Role="letter",Text=l.Body,Utc=l.SentAtUtc,Letter=l});
                    }
                    if (i+1>=owner.Turns.Count) continue;
                    var q=owner.Turns[i];
                    var a=owner.Turns[i+1];
                    bool pair=service.CanReplayArchiveEntry(owner,q,scope) && service.CanReplayArchiveEntry(owner,a,scope);
                    if ((!pair && !service.IndependentTopicQuestion(owner,q,a,scope)) || ZhihuChatRequest.IsUnverifiedProfileAnswer(q,a)) continue;
                    // Letters delivered while a reply was in flight share this question's round.
                    int at=lines.Count;
                    while (at>0 && lines[at-1].Role=="letter" && lines[at-1].Utc>q.SentAtUtc) at--;
                    lines.Insert(at,new ArchiveLine {Role="user",Text=q.Content,Utc=q.SentAtUtc,Quoted=q.ForwardedQuote,
                        HasPicture=q.PictureId!=null,Question=q,Answer=pair ? a : q});
                    if (!pair) continue;
                    int[] exposed=i+2<owner.Turns.Count ? owner.Turns[i+2].PreviousVisibleLengths ?? a.DiaryShown : previousVisibleLengths ?? a.DiaryShown;
                    string seen=ReplyExposure.Visible(a,exposed);
                    if (!a.Silent && !String.IsNullOrWhiteSpace(seen) && !ContainsMisplacedToolMarkup(seen))
                        lines.Add(new ArchiveLine {Role="assistant",Text=seen,Utc=a.SentAtUtc,Question=q,Answer=a,
                            HasPicture=seen==a.Content && (a.PictureId!=null || a.Artwork!=null)});
                }
                return lines;
            }

            private ChatEntry RunArchiveTool(string name,Dictionary<string,object> args,CancellationToken token)
            {
                if (archive==null) archive=VisibleArchive(token);
                var receipt=new ChatEntry();
                var records=new List<object>();
                if (name=="search_chat_history") {
                    object value;
                    string query=args.TryGetValue("query",out value) ? (value as string ?? "").Trim() : "";
                    string role=args.TryGetValue("role",out value) ? value as string : null;
                    string date=args.TryGetValue("date",out value) ? value as string : null;
                    bool oldest=args.TryGetValue("oldest_first",out value) && value is bool && (bool)value;
                    DateTime day=DateTime.MinValue;
                    if ((date!=null && !DateTime.TryParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day)) ||
                        query.Length>120 || (query.Length==0 && date==null && !oldest) || (role!=null && role!="user" && role!="assistant" && role!="letter"))
                        return new ChatEntry {Content="请给出不超过120字的查词或一个北京日期（yyyy-MM-dd），role 可用 user、assistant、letter。"};
                    var terms=Terms(query);
                    var matches=new List<Tuple<int,int,int>>();
                    for (int i=0;i<archive.Count;i++) {
                        token.ThrowIfCancellationRequested();
                        var line=archive[i];
                        if (role!=null && role!=line.Role || date!=null && (!line.Utc.HasValue || BeijingTime.FromUtc(line.Utc.Value).Date!=day)) continue;
                        int exact=line.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase);
                        int score=exact<0 ? 0 : 1000;
                        int anchor=Math.Max(0,exact);
                        if (exact<0) foreach (var term in terms) {
                            int match=line.Text.IndexOf(term,StringComparison.OrdinalIgnoreCase);
                            if (match>=0) { if (score==0 || match<anchor) anchor=match; score++; }
                        }
                        if (score>0) matches.Add(Tuple.Create(i,score,anchor));
                    }
                    var ordered=oldest ? matches.OrderBy(m=>m.Item1) : matches.OrderByDescending(m=>m.Item2).ThenByDescending(m=>m.Item1);
                    foreach (var match in ordered.Take(5))
                        records.Add(ArchiveRecord(match.Item1,Math.Max(0,match.Item3-45),160,receipt));
                    receipt.Content=records.Count==0 ? "在这份手记可读取的原话里没有找到匹配。" : "找到相关聊天原话，已返回摘录。";
                } else {
                    object value;
                    int index,offset=0;
                    if (!args.TryGetValue("id",out value) || !archiveHits.TryGetValue(value as string ?? "",out index))
                        return new ChatEntry {Content="这个编号不在本轮已找到的聊天记录里，请先搜索原话。"};
                    if (args.TryGetValue("offset",out value) && (!(value is int) || (offset=(int)value)<0 || offset>=archive[index].Text.Length))
                        return new ChatEntry {Content="offset 须在这条原话的字符范围内。"};
                    for (int i=Math.Max(0,index-2);i<Math.Min(archive.Count,index+3);i++)
                        records.Add(ArchiveRecord(i,i==index ? offset : 0,i==index ? 1600 : 320,receipt));
                    receipt.Content="已返回目标消息和前后可见原话。";
                }
                publicObservations[receipt]=new {messages=records.ToArray()};
                if (records.Count!=0) localEvidence.Add(receipt);
                return receipt;
            }

            private object ArchiveRecord(int index,int offset,int length,ChatEntry receipt)
            {
                var line=archive[index];
                string id="m"+(index+1).ToString(CultureInfo.InvariantCulture);
                archiveHits[id]=index;
                var ids=new HashSet<string>(receipt.MemoryIds ?? new List<string>(),StringComparer.Ordinal);
                var permissions=new HashSet<string>(receipt.ProfilePermissions ?? new string[0],StringComparer.Ordinal);
                if (line.Answer!=null) {
                    var a=line.Answer;
                    var topics=(a.ConversationSourceIds ?? new List<string>()).Concat(line.Question.ConversationSourceIds ?? new List<string>());
                    if (topics.Any()) receipt.ConversationSourceIds=(receipt.ConversationSourceIds ?? new List<string>()).Concat(topics).Distinct().ToList();
                    var diary=(a.DiaryPageIds ?? new List<string>()).Concat(line.Question.DiaryPageIds ?? new List<string>());
                    receipt.DiaryPageIds=(receipt.DiaryPageIds ?? new List<string>()).Concat(diary).Distinct().ToList();
                    if (a.DiaryPageIds!=null || line.Question.DiaryPageIds!=null) {
                        var pages=(a.DiaryPageIds??new List<string>()).Concat(line.Question.DiaryPageIds??new List<string>());
                        MergeDiaryReceipt(receipt,service.DiaryReceipt(owner,pages));
                    }
                    receipt.ReadingScope=a.ReadingScope ?? line.Question.ReadingScope ?? receipt.ReadingScope;
                    receipt.ProfileWebOwner=a.ProfileWebOwner ?? line.Question.ProfileWebOwner ?? receipt.ProfileWebOwner;
                    if (a.ProfilePermissions!=null) permissions.UnionWith(a.ProfilePermissions);
                    if (line.Question.ProfilePermissions!=null) permissions.UnionWith(line.Question.ProfilePermissions);
                    if (a.MemoryIds!=null) ids.UnionWith(a.MemoryIds);
                    if (line.Question.MemoryIds!=null) ids.UnionWith(line.Question.MemoryIds);
                } else {
                    var l=line.Letter;
                    receipt.ReadingScope=l.Binding ?? receipt.ReadingScope;
                    if (l.MemoryId!=null) ids.Add(l.MemoryId);
                    if (l.ReadAccess!=null) {
                        if (l.ReadAccess.Sources!=null) permissions.UnionWith(l.ReadAccess.Sources);
                        receipt.ProfileWebOwner=l.ReadAccess.WebOwner ?? receipt.ProfileWebOwner;
                    }
                }
                foreach (var note in NotebookNotes(owner).Where(n => ids.Contains(n.Id))) {
                    receipt.ReadingScope=note.Binding ?? receipt.ReadingScope;
                    if (note.ReadAccess==null) continue;
                    if (note.ReadAccess.Sources!=null) permissions.UnionWith(note.ReadAccess.Sources);
                    receipt.ProfileWebOwner=note.ReadAccess.WebOwner ?? receipt.ProfileWebOwner;
                }
                if (ids.Count>0) receipt.MemoryIds=ids.ToList();
                if (permissions.Count>0) receipt.ProfilePermissions=permissions.ToArray();
                return new {id=id,role=line.Role,beijing_time=line.Utc.HasValue ?
                    BeijingTime.FromUtc(line.Utc.Value).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture) : null,
                    text=line.Text.Substring(offset,Math.Min(length,line.Text.Length-offset)),offset=offset,characters=line.Text.Length,
                    forwarded_quote=line.Quoted,had_image=line.HasPicture || line.Letter!=null && (line.Letter.PictureId!=null || line.Letter.Artwork!=null),
                    letter_source=line.Letter==null ? null : line.Letter.Reference??LetterLink(line.Letter),
                    link_was_sent=line.Letter!=null && LetterLink(line.Letter)!=null};
            }
        }
    }
}
