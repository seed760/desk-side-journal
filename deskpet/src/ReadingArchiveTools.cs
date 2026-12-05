using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed partial class ZhihuReadingService
    {
        internal static object ArchiveDirectory(ReadingArchivePage page,int size)
        {
            return new {total=page.Total,page=page.Page,next_page=(long)page.Page*size<page.Total ? (int?)(page.Page+1) : null,
                last_page=Math.Max(1,(int)Math.Ceiling((double)page.Total/size)),items=page.Entries.Select(e=>new {
                    id=EntryId(e),question=e.QuestionKey,title=e.Title,author=e.Author,source=e.ArchiveSource,
                    read_beijing=DateLabel(e.ReadUtc),has_thought=!String.IsNullOrEmpty(e.Reflection),shared=e.LetterShown}).ToArray()};
        }
        internal static object ArchiveDetail(ReadingEntry e)
        {
            return new {id=EntryId(e),question=e.QuestionKey,title=e.Title,url=e.Url,author=e.Author,topic=e.Topic,source=e.ArchiveSource,
                read_beijing=DateLabel(e.ReadUtc),coverage=e.OnlyTitle ? "仅标题" : "摘录",excerpt=e.OnlyTitle ? null : e.Summary,thought=e.Reflection,
                wanted_to_share=e.WantsToShare,shared=e.LetterShown,last_shared_beijing=e.SharedUtc.HasValue ? DateLabel(e.SharedUtc.Value) : null};
        }
        private static string DateLabel(DateTime utc)
        { return utc==default(DateTime) ? null : BeijingTime.FromUtc(utc).ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture); }
        internal static ReadingArchivePage QueryDirectory(ZhihuReadingService reader,Dictionary<string,object> args,ReadingEntry carryInto=null)
        {
            Func<string,string> field=k=>{
                object v; if(!args.TryGetValue(k,out v) || v==null) return null;
                string s=v as string; if(s==null || s.Length>200) throw new ArgumentException("检索条件需要一段短文字。");
                return s.Trim();
            };
            Func<string,DateTime?> date=k=>{
                string s=field(k); if(String.IsNullOrEmpty(s)) return null;
                DateTime parsed;
                if(!DateTime.TryParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed) || parsed.Year<1000)
                    throw new ArgumentException("请用有效的北京日期，例如 2026-12-05。");
                return parsed;
            };
            object value; int number=1;
            if(args.TryGetValue("page",out value) && (!(value is int) || (number=(int)value)<1))
                throw new ArgumentException("页码从 1 开始。");
            var from=date("from"); var through=date("through");
            if(from>through) throw new ArgumentException("结束日期早于起始日期。");
            return reader.ArchivePage(field("query"),from,through,number,6,field("question"),field("source"),carryInto);
        }
    }

    public sealed partial class CompanionService
    {
        internal ZhihuReadingService ReadingArchive;
        internal bool HasReadingArchive { get { return ReadingArchive!=null && Zhihu.ReadingScope!=null; } }
        internal Dictionary<string,DateTime> ArchivedLetterTimes()
        {
            return Access(state=>{
                var times=new Dictionary<string,DateTime>(StringComparer.Ordinal);
                foreach(var owner in state.Characters)
                    foreach(var letter in owner.Letters??new List<ChatLetter>()) {
                        string original=letter.Reference==null ? letter.Url : letter.Reference.Url;
                        if(!letter.SentAtUtc.HasValue || letter.Binding==null || !ZhihuOfficialClient.IsPostUrl(original)) continue;
                        string key=letter.Binding+"."+owner.Id+"|"+ZhihuOfficialClient.PostKey(original);
                        DateTime previous;
                        if(!times.TryGetValue(key,out previous) || previous<letter.SentAtUtc.Value) times[key]=letter.SentAtUtc.Value;
                    }
                return times;
            });
        }
        private sealed partial class ChatToolConversation
        {
            private bool readingArchiveUsed;
            private bool? verifiedArchiveWebsite;
            private static object[] ReadingArchiveDefinitions()
            {
                return new object[]{
                    new {type="function",function=new {name="list_read_posts",description="翻自己的完整知乎阅读手帐。空条件给总篇数和第一页，用 last_page 直达最早的一页。可查话题、作者、原摘录、心得、阅读日期、来源和同题的其他回答。关闭新阅读仍能翻现有授权的旧篇。",parameters=new {
                        type="object",properties=new {query=new {type="string"},page=new {type="integer",minimum=1},
                            from=new {type="string",description="含当天的北京日期 yyyy-MM-dd"},through=new {type="string",description="含当天的北京日期 yyyy-MM-dd"},
                            question=new {type="string",description="目录的 question 标识"},source=new {type="string",description="目录的 source 栏"}},additionalProperties=false}}},
                    new {type="function",function=new {name="open_read_post",description="按目录给的 id 取一篇旧帖的原链接、当时确实读到的摘录、自己当时的心得和已知分享情况。",parameters=new {
                        type="object",properties=new {id=new {type="string"}},required=new[]{"id"},additionalProperties=false}}}
                };
            }
            private async Task<ChatEntry> ReadPostToolAsync(string name,Dictionary<string,object> args,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var reader=service.ReadingArchive;
                var receipt=new ChatEntry();
                archiveReceipts.Add(receipt);
                if(reader==null || !service.HasReadingArchive || owner.Id!=service.ActivePersona.Id) {
                    receipt.Content="当前没有可读的已连接账号阅读档案。"; return receipt;
                }
                readingArchiveUsed=true;
                try {
                    if (!verifiedArchiveWebsite.HasValue)
                        verifiedArchiveWebsite=await reader.VerifyArchiveWebsiteAsync(owner.Id,revision,token).ConfigureAwait(false);
                    CheckCurrent(token);
                    string unavailable=verifiedArchiveWebsite==false ? "部分登录页记录需要核对「一起看知乎」中的账号，这次没有读到。" : "";
                    if(name=="list_read_posts") {
                        var page=ZhihuReadingService.QueryDirectory(reader,args);
                        publicObservations[receipt]=ZhihuReadingService.ArchiveDirectory(page,6);
                        receipt.ProfilePermissions=page.Permissions.Count==0 ? null : page.Permissions.ToArray();
                        receipt.ProfileWebOwner=page.WebOwner;
                        receipt.Content="这是当时实际读过的目录。可翻页或展开其中一篇核对摘录和心得。"+unavailable;
                    } else {
                        object id;
                        var entry=args.TryGetValue("id",out id) ? reader.ArchiveEntry(id as string) : null;
                        if(entry==null) { receipt.Content="目前没有可读的这篇记录。"+unavailable; return receipt; }
                        var access=ReadingAccess.From(entry);
                        receipt.ProfilePermissions=access.PublicReading ? null : access.Sources;
                        receipt.ProfileWebOwner=access.WebOwner;
                        receipt.Sources=new List<ChatSource>{new ChatSource {Title=entry.Title,Url=entry.Url,Excerpt=Clip(entry.Summary??"",240)}};
                        publicObservations[receipt]=ZhihuReadingService.ArchiveDetail(entry);
                        receipt.Content="已打开当时的摘录与心得。空的心得或日期表示没有记录。";
                    }
                    receipt.ReadingScope=service.Zhihu.ReadingScope;
                    localEvidence.Add(receipt);
                } catch(ArgumentException ex) { receipt.Content=ex.Message; }
                  catch(IOException) { receipt.Content="这次未能读出本地阅读档案。"; }
                return receipt;
            }
        }
    }
}
