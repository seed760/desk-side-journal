using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace ZhihuPet
{
    internal sealed class TopicDirectoryView
    {
        internal int Total;
        internal List<ConversationTopic> Topics=new List<ConversationTopic>();
    }
    internal sealed class TopicOriginal
    {
        internal string Role,Text;
        internal DateTime? AtUtc;
    }
    internal sealed class TopicDetailView
    {
        internal ConversationTopic Topic;
        internal int Total;
        internal List<TopicOriginal> Originals;
    }

    public sealed partial class CompanionService
    {
        private static bool HasConversationTopics(StoredPersona owner)
        { return owner.Continuity!=null && owner.Continuity.Topics!=null && owner.Continuity.Topics.Count>0; }

        internal TopicDirectoryView GetConversationTopicDirectory(string personaId,int offset,int limit)
        {
            return Access(s=>{
                if (personaId!=s.PersonaId) return new TopicDirectoryView();
                var pages=VisibleConversationTopics(s.Character(personaId));
                return new TopicDirectoryView {Total=pages.Count,Topics=pages.OrderByDescending(p=>p.UpdatedThrough)
                    .ThenBy(p=>p.Id,StringComparer.Ordinal).Skip(Math.Max(0,offset)).Take(Math.Min(30,Math.Max(1,limit))).ToList()};
            });
        }

        internal TopicDetailView GetConversationTopicDetail(string personaId,string topicId,int offset,int limit)
        {
            return Access(s=>{
                if (personaId!=s.PersonaId) return null;
                var owner=s.Character(personaId);
                var page=VisibleConversationTopics(owner).FirstOrDefault(p=>p.Id==topicId);
                return page==null ? null : ChatToolConversation.OriginalWords(this,owner,page,offset,limit);
            });
        }

        private sealed partial class ChatToolConversation
        {
            private static List<int> TopicIndices(List<ArchiveLine> archive,ConversationTopic topic)
            {
                var wanted=new HashSet<string>(topic.EvidenceIds,StringComparer.Ordinal);
                var indices=new List<int>();
                for (int i=0;i<archive.Count;i++)
                    if (wanted.Contains(archive[i].SourceId)) indices.Add(i);
                return indices;
            }

            internal static TopicDetailView OriginalWords(CompanionService service,StoredPersona owner,
                ConversationTopic topic,int offset,int limit)
            {
                var archive=BuildVisibleArchive(service,owner,null,CancellationToken.None);
                var indices=TopicIndices(archive,topic);
                return new TopicDetailView {Topic=topic,Total=indices.Count,Originals=indices.Skip(Math.Max(0,offset))
                    .Take(Math.Min(20,Math.Max(1,limit))).Select(i=>new TopicOriginal {
                        Role=archive[i].Role,Text=archive[i].Text,AtUtc=archive[i].Utc}).ToList()};
            }

            private static object ConversationTopicTool()
            {
                return new {type="function",function=new {name="read_conversation_topics",
                    description="翻早期对话的话题短记。不填参数按最近更新列目录，query 按题名和正文查。传 id 打开一页，读当时双方说的话，原话返回的编号能用 read_chat_context 展开。offset 可继续翻页。",
                    parameters=new {type="object",properties=new {
                        query=new {type="string"},id=new {type="string"},offset=new {type="integer",minimum=0}
                    },additionalProperties=false}}};
            }

            private ChatEntry ReadConversationTopics(Dictionary<string,object> args,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var receipt=new ChatEntry();
                object raw;
                string id=args.TryGetValue("id",out raw) ? raw as string : null;
                string query=args.TryGetValue("query",out raw) ? raw as string : null;
                int offset=0;
                if (args.TryGetValue("offset",out raw) && (!(raw is int) || (offset=(int)raw)<0) ||
                    query!=null && (query.Length>160 || id!=null))
                    return new ChatEntry {Content="目录可给 160 字以内的线索，打开话题只需页号。offset 从 0 起。"};
                var pages=service.VisibleConversationTopics(owner);
                if (id==null) {
                    var terms=Terms(query ?? "");
                    var hits=pages.Select(p=>{
                        int score=0;
                        if (!String.IsNullOrWhiteSpace(query)) {
                            if (p.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0) score+=200;
                            if (p.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0) score+=100;
                            score+=terms.Count(t=>p.Title.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0)*3+
                                terms.Count(t=>p.Text.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0);
                        }
                        return new {page=p,score=score};
                    }).Where(h=>String.IsNullOrWhiteSpace(query) || h.score>0).OrderByDescending(h=>h.score)
                        .ThenByDescending(h=>h.page.UpdatedThrough).ThenBy(h=>h.page.Id,StringComparer.Ordinal).Select(h=>h.page).ToList();
                    var shown=hits.Skip(offset).Take(6).ToList();
                    receipt.Content=shown.Count>0 ? "已读到这些话题。可打开页号核对谁说过什么。" : "此处没有可读的话题。可换个线索或直接查原话。";
                    receipt.ConversationSourceIds=shown.SelectMany(p=>p.EvidenceIds).Distinct().ToList();
                    publicObservations[receipt]=new {total=hits.Count,next_offset=offset<hits.Count-shown.Count ? (int?)(offset+shown.Count) : null,
                        topics=shown.Select(p=>new {id=p.Id,title=p.Title,state=p.State,summary=Clip(p.Text,130)}).ToArray()};
                    if (shown.Count>0) localEvidence.Add(receipt);
                    return receipt;
                }
                var topic=pages.FirstOrDefault(p=>p.Id==id);
                if (topic==null) return new ChatEntry {Content="这页话题目前读不到，可以再翻一次目录。"};
                if (archive==null) archive=VisibleArchive(token);
                var indices=TopicIndices(archive,topic);
                var originals=indices.Skip(offset).Take(6).Select(i=>ArchiveRecord(i,0,450,receipt)).ToArray();
                publicObservations[receipt]=new {id=topic.Id,title=topic.Title,summary=topic.Text,state=topic.State,
                    originals=originals,total=indices.Count,next_offset=offset<indices.Count-originals.Length ? (int?)(offset+originals.Length) : null};
                receipt.ConversationSourceIds=topic.EvidenceIds.Concat(receipt.ConversationSourceIds ?? new List<string>()).Distinct().ToList();
                receipt.Content="summary 是后来整理的短记，originals 才是说话人的原话。可按原话编号展开前后文。";
                localEvidence.Add(receipt);
                return receipt;
            }
        }
    }
}
