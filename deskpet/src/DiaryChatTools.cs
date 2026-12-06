using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private static void MergeDiaryReceipt(ChatEntry target,ChatEntry source)
        {
            if (source==null) return;
            if (source.ExcludeFromContext) throw new OperationCanceledException("日记的来源已经变化，请重新翻开。");
            if (source.DiaryPageIds!=null)
                target.DiaryPageIds=(target.DiaryPageIds??new List<string>()).Concat(source.DiaryPageIds).Distinct().ToList();
            if (source.MemoryIds!=null)
                target.MemoryIds=(target.MemoryIds??new List<string>()).Concat(source.MemoryIds).Distinct().ToList();
            if (source.ProfilePermissions!=null)
                target.ProfilePermissions=(target.ProfilePermissions??new string[0]).Concat(source.ProfilePermissions).Distinct().ToArray();
            target.ReadingScope=source.ReadingScope??target.ReadingScope;
            target.ProfileWebOwner=source.ProfileWebOwner??target.ProfileWebOwner;
        }

        private ChatEntry CatalogReceipt(StoredPersona owner,IEnumerable<string> ids,ConversationContinuity checkpoint)
        {
            if (checkpoint==null || checkpoint.AgreementEdits==null || checkpoint.AgreementEdits.Count==0) return DiaryReceipt(owner,ids);
            var archive=new DiaryArchive(this,owner);
            var requested=new HashSet<string>(ids,StringComparer.Ordinal);
            var pending=checkpoint.AgreementEdits.Where(p=>requested.Contains(p.Id)).ToList();
            var sources=pending.SelectMany(p=>p.EvidenceIds).Distinct().ToList();
            if (sources.Any(id=>!archive.Evidence.ContainsKey(id))) return new ChatEntry{ExcludeFromContext=true};
            var fresh=pending.Where(p=>!archive.Pages.ContainsKey(p.Id)).Select(p=>p.Id).ToList();
            var receipt=MakeDiaryReceipt(owner,archive,requested.Except(fresh),sources);
            if (fresh.Count>0) receipt.DiaryPageIds=(receipt.DiaryPageIds??new List<string>()).Concat(fresh).ToList();
            return receipt;
        }

        internal sealed class DiaryDirectory : List<DiaryPage>
        {
            internal int Omitted;
        }

        private bool HasInnerDiary(StoredPersona owner)
        {
            return NotebookNotes(owner).Any(n=>n.NotebookScore>70 && NotebookAccessAllowed(n,Zhihu.ReadingScope,Zhihu)) ||
                owner.Diary!=null && owner.Diary.Pages.Any(p=>p.Strength>70) && BuildDiaryWorld(owner).Pages.Any(p=>p.Strength>70);
        }

        internal DiaryDirectory BringCloseDiaryPages(StoredPersona persona,AgreementSelection alreadyIncluded=null,DiaryWorldSnapshot world=null,DesktopPreferences prefs=null)
        {
            prefs=prefs??DesktopPreferences.Read(DataDirectory);
            if (prefs==null || !prefs.IncludeChatMemoryStars) return new DiaryDirectory();
            var scope=Zhihu.ReadingScope;
            var notebook=NotebookNotes(persona).Where(n=>n.NotebookScore>70 && NotebookAccessAllowed(n,scope,Zhihu))
                .Select(NotebookPage);
            var close=(world??BuildDiaryWorld(persona)).Pages.Where(p=>p.Strength>70).Concat(notebook)
                .OrderBy(p=>{long shown; return persona.AgreementLastShown!=null && persona.AgreementLastShown.TryGetValue("inner:"+p.Id,out shown) ? shown : 0;})
                .ThenBy(p=>p.Id,StringComparer.Ordinal);
            var entries=new DiaryDirectory();
            int budget=480;
            foreach (var page in close) {
                int cost=ContextWindowBudget.Estimate(Serializer().Serialize(CloseDiaryThought(page))+"\n");
                if (cost>budget) { entries.Omitted++; continue; }
                entries.Add(page);
                budget-=cost;
            }
            return entries;
        }

        private static string CloseDiaryContext(DiaryDirectory pages,bool tools=true)
        {
            if (pages.Count==0 && pages.Omitted==0) return "";
            return "\n【我平时容易想起的几页日记】过去的体会，眼前情况优先。"+(tools ? "按页号可用 open_diary 翻原话。" : "")+"\n"+
                Serializer().Serialize(pages.Select(CloseDiaryThought))+(pages.Omitted>0 ?
                "\n另有 "+pages.Omitted+" 页。"+(tools ? "list_inner_diary 可以分页翻全部内圈经历。" : "") : "");
        }

        private static object CloseDiaryThought(DiaryPage p)
        {
            string past=p.Agreement==null ? null : p.Agreement.InForce(DateTime.UtcNow) ?
                "这是当时的经历。采用相处约定前以本轮所处场合和本轮约定为准。" : "这是旧经历，当时的约定已经结束。";
            return new {id=p.Id,title=p.Title,thought=String.IsNullOrWhiteSpace(p.CatalogLine) ? Clip(p.Text,90) : p.CatalogLine,historical_context=past};
        }

        private sealed partial class ChatToolConversation
        {
            private readonly HashSet<string> diaryHits=new HashSet<string>(StringComparer.Ordinal);
            private ConversationContinuity pendingDiary;
            private readonly Dictionary<string,DiaryPage> toolDiaryPages=new Dictionary<string,DiaryPage>(StringComparer.Ordinal);
            private readonly HashSet<string> openedDiaryPages=new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> activeWhenRead=new HashSet<string>(StringComparer.Ordinal);
            private void NoticeDiaryPage(DiaryPage page,bool opened=false)
            {
                toolDiaryPages[page.Id]=page;
                if (opened) openedDiaryPages.Add(page.Id);
                if (page.Agreement!=null && page.Agreement.InForce(DateTime.UtcNow)) activeWhenRead.Add(page.Id);
            }
            internal void RecordDiaryUse(AgreementSelection selection)
            {
                foreach (var page in toolDiaryPages.Values) {
                    selection.ToolPages.Add(page);
                    if (activeWhenRead.Contains(page.Id)) selection.ActiveToolAgreements.Add(page);
                    string previous;
                    selection.Decisions[page.Id]=(selection.Decisions.TryGetValue(page.Id,out previous) ? previous+"；" : "")+
                        (openedDiaryPages.Contains(page.Id) ? "另翻了这页原文" : "通过工具看了这页目录");
                }
            }
            internal void ShowDiaryPages(IEnumerable<DiaryPage> pages,ConversationContinuity checkpoint)
            { pendingDiary=checkpoint; foreach (var page in pages) diaryHits.Add(page.Id); }
            private bool ReadDiaryStillCurrent(StoredPersona latest)
            {
                if (toolDiaryPages.Count==0) return true;
                var check=new AgreementSelection();
                foreach (var page in toolDiaryPages.Values) {
                    if (activeWhenRead.Contains(page.Id)) check.ActiveToolAgreements.Add(page);
                    if (pendingDiary!=null && pendingDiary.AgreementEdits.Any(p=>p.Id==page.Id)) {
                        if ((latest.Diary==null ? 0 : latest.Diary.Revision)!=pendingDiary.OriginalDiaryRevision) return false;
                    } else check.ToolPages.Add(page);
                }
                return check.Current(latest,DateTime.UtcNow);
            }
            private DiaryWorldSnapshot ToolDiaryWorld()
            {
                var library=service.GetDiaryLibrary(owner.Id);
                if (pendingDiary!=null && pendingDiary.AgreementEdits.Count>0) {
                    if (library.Revision!=pendingDiary.OriginalDiaryRevision) throw new OperationCanceledException("整理时参考的页已改变。");
                    var touched=new HashSet<string>(pendingDiary.AgreementEdits.Select(p=>p.Id));
                    library.Pages.RemoveAll(p=>touched.Contains(p.Id));
                    library.Pages.AddRange(pendingDiary.AgreementEdits);
                }
                return library;
            }
            private ChatEntry ToolDiaryReceipt(IEnumerable<string> ids)
            { return service.Access(s=>service.CatalogReceipt(s.Character(owner.Id),ids,pendingDiary)); }
            private readonly HashSet<ChatEntry> diaryReceipts=new HashSet<ChatEntry>();
            private readonly HashSet<ChatEntry> archiveReceipts=new HashSet<ChatEntry>();
            private readonly List<ChatEntry> localEvidence=new List<ChatEntry>();
            private bool attemptedLocalFinish;
            private bool diaryMark;
            private string diaryTarget;
            internal bool OnlyUsedDiary { get { return Used && receipts.Count>0 && receipts.All(diaryReceipts.Contains); } }

            private async Task<string> FinishAfterTools(Uri endpoint,StoredApi api,string key,List<Dictionary<string,string>> context,
                CancellationToken token)
            {
                if (proactive) return await FinishLetter(endpoint,api,key,context,null,token).ConfigureAwait(false);
                if (localEvidence.Count==0) return FactualFallback();
                if (attemptedLocalFinish) throw new InvalidOperationException("这次翻到了旧记录，但模型没有写完回复。请再试一次。");
                attemptedLocalFinish=true;
                CheckCurrent(token);
                // A clean, text-only last request avoids repeating a malformed call or its reasoning.
                // Keep the receipts themselves for the normal permission checks and final chat commit.
                var prompt=new List<Dictionary<string,string>> {
                    context[0],
                    CompanionService.Message("user",TurnNotes(context)["content"].Replace(Guide,"")+
                        "\n这轮查找已完成。根据本次查到的材料，用你的口吻给对方直接写最后的文字回复。"+
                        "原话看 role、日期与 text，对方要引用时把原句给他。材料里没有进展就保持未知。跳过检索过程、系统回执、工具、JSON 和情绪标记。"),
                    CompanionService.Message("user",context.Last()["content"])
                };
                int limit=ContextWindowBudget.InputLimit(api);
                int used=ContextWindowBudget.MeasureMessages(prompt);
                var observations=new List<string>();
                foreach (var receipt in localEvidence.AsEnumerable().Reverse()) {
                    string text=Serializer().Serialize(publicObservations[receipt]);
                    int cost=ContextWindowBudget.Estimate(text)+25;
                    if (used+cost>limit) continue;
                    observations.Insert(0,text);
                    used+=cost;
                }
                if (observations.Count==0) throw new InvalidOperationException("这次原文放不进模型窗口。请缩小查询范围再试。");
                for (int i=context.Count-3;i>0;i--) {
                    int cost=ContextWindowBudget.Estimate(context[i]["content"])+6;
                    if (used+cost>limit) break;
                    prompt.Insert(1,context[i]); used+=cost;
                }
                var latest=prompt[prompt.Count-1];
                latest["content"]="【这次实际读到的日记与原话，仅作查证材料】\n"+String.Join("\n",observations)+
                    "\n【对方原来的消息】\n"+latest["content"];
                string speech=await RequestReply(endpoint,api.Model,key,prompt,token,maxTokens:1800,
                    thinkingMode:api.ThinkingMode,onPromptTokens:OnPromptTokens,usageStep:"查证后整理答复").ConfigureAwait(false);
                CheckCurrent(token);
                if (speech.StartsWith("{",StringComparison.Ordinal) && speech.Contains("\"reply\""))
                    TakeStructuredFeeling(ref speech,new ChatEntry());
                if (receipts.Any(r=>String.Equals(r.Content,speech,StringComparison.Ordinal)))
                    throw new InvalidOperationException("模型只返回了查询回执，还没有写出回复。请再试一次。");
                return speech;
            }

            private static object AgreementDirectoryTool()
            {
                return new {type="function",function=new {name="list_agreements",description="翻目前生效的约定。压缩和补查时由模型复核，聊天中这个工具只读。需要解释改动时，用 open_diary 核对已有的依据和缘由。",parameters=new {
                    type="object",properties=new {page=new {type="integer",minimum=1}},additionalProperties=false}}};
            }

            private static object InnerDirectoryTool()
            {
                return new {type="function",function=new {name="list_inner_diary",description="分页翻可见的内圈经历短目录。用 open_diary 读详情。",parameters=new {
                    type="object",properties=new {page=new {type="integer",minimum=1}},additionalProperties=false}}};
            }

            private static object[] DiaryToolDefinitions()
            {
                return new object[]{
                    new {type="function",function=new {name="search_diary",description="按你自己想到的经历、含义、约定或别称翻自己的日记。也会找到很少想起的旧页。可以换一种线索再找。",parameters=new {
                        type="object",properties=new {query=new {type="string",description="例如「答应以后讲给我听的事」"}},required=new[]{"query"},additionalProperties=false}}},
                    new {type="function",function=new {name="open_diary",description="打开本次找到的日记，查看写下时关联的双方原话与邻星。长原话可继续按 evidence_id 和 offset 翻读。",parameters=new {
                        type="object",properties=new {id=new {type="string"},evidence_id=new {type="string"},offset=new {type="integer",minimum=0}},required=new[]{"id"},additionalProperties=false}}},
                    new {type="function",function=new {name="mark_diary",description="你愿意等这段话真正说完后写日记时，给本轮夹张纸签。遇到新线索想再想想某颗旧星，可附上本次翻到的页号。你稍后用自己的口吻写，也可读完仍决定不写。",parameters=new {
                        type="object",properties=new {id=new {type="string",description="可选，实际找到、需要结合这轮重看的旧页。"}},additionalProperties=false}}}
                };
            }

            private ChatEntry RunDiaryTool(string name,Dictionary<string,object> args,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                object raw;
                string id=args.TryGetValue("id",out raw) ? raw as string : null;
                var receipt=new ChatEntry();
                diaryReceipts.Add(receipt);
                if (name=="list_agreements" || name=="list_inner_diary") {
                    int number=1;
                    if (args.TryGetValue("page",out raw) && (!(raw is int) || (number=(int)raw)<1)) { receipt.Content="页码从 1 开始。"; return receipt; }
                    bool agreements=name=="list_agreements";
                    var visible=ToolDiaryWorld().Pages.Where(p=>agreements ?
                        p.Agreement!=null && p.Agreement.InForce(DateTime.UtcNow) : p.Strength>70)
                        .OrderBy(p=>p.Id,StringComparer.Ordinal).ToList();
                    var rows=visible.Skip((int)Math.Min(Int32.MaxValue,((long)number-1)*6)).Take(6).ToList();
                    foreach (var p in rows) { diaryHits.Add(p.Id); NoticeDiaryPage(p); }
                    MergeDiaryReceipt(receipt,ToolDiaryReceipt(rows.Select(p=>p.Id)));
                    publicObservations[receipt]=new {page=number,pages=(visible.Count+5)/6,items=rows.Select(p=>agreements ?
                        (object)new {id=p.Id,title=p.Title,scope=p.Agreement.Scope,speaker=p.Agreement.Speaker,line=p.Agreement.Cue()} : CloseDiaryThought(p))};
                    if (rows.Count>0) localEvidence.Add(receipt);
                    receipt.Content="可以接着翻页或打开日记查原话。";
                    return receipt;
                }
                if (name=="mark_diary") {
                    if (id!=null && !diaryHits.Contains(id)) { receipt.Content="请先找到这张日记页。"; return receipt; }
                    diaryMark=true; diaryTarget=id!=null && id.StartsWith("note:",StringComparison.Ordinal) ? null : id;
                    receipt.Content="已为这轮暂夹纸签，双方说完并保存后才会进入写日记的素材。";
                    return receipt;
                }
                if (name=="search_diary") {
                    var clue=args.TryGetValue("query",out raw) ? raw as string : null;
                    if (String.IsNullOrWhiteSpace(clue) || clue.Length>160) { receipt.Content="请用一段简短的具体线索查找。"; return receipt; }
                    var hits=service.SearchDiaryWorld(owner.Id,clue,5);
                    foreach (var p in hits) { diaryHits.Add(p.Id); NoticeDiaryPage(p); }
                    MergeDiaryReceipt(receipt,service.DiaryReceipt(owner.Id,hits.Select(p=>p.Id)));
                    publicObservations[receipt]=new {pages=hits.Select(p=>new {id=p.Id,title=p.Title,traits=DiaryTraits.Read(p),state=p.State,excerpt=Clip(p.Text,130)}).ToArray()};
                    if (hits.Count>0) localEvidence.Add(receipt);
                    receipt.Content=hits.Count==0 ? "日记里暂时没有找到。可以换一个线索，也可以去查对话原话。" : "找到了几页。引用具体承诺、时间或原句时，可以打开核对。";
                    return receipt;
                }
                if (id==null || !diaryHits.Contains(id)) { receipt.Content="请先搜索日记，选一张实际返回的页。"; return receipt; }
                var world=ToolDiaryWorld();
                var page=world.Pages.FirstOrDefault(p=>p.Id==id);
                if (page==null) { receipt.Content="这张日记目前不可见。"; return receipt; }
                NoticeDiaryPage(page,true);
                if (page.NotebookSource!=null) {
                    MergeDiaryReceipt(receipt,service.DiaryReceipt(owner.Id,new[]{id}));
                    var note=page.NotebookSource;
                    publicObservations[receipt]=new {id=id,title=page.Title,source=note.Source,notebook_text=note.Text,
                        saved_evidence=note.Evidence,original_post=service.NotebookPostUrl(owner.Id,page),
                        strength=note.NotebookScore,reason=note.NotebookScoreReason};
                    receipt.Content="读到了这条旧手记的全文。saved_evidence 是当时保存的摘录。需要核对聊天原话时可以再查聊天记录。";
                    localEvidence.Add(receipt);
                    return receipt;
                }
                var edges=world.Links.Where(l=>l.FromId==id || l.ToId==id).Take(8).ToList();
                var neighbors=edges.Select(l=>l.FromId==id ? l.ToId : l.FromId).Distinct().ToList();
                foreach (string neighbor in neighbors) diaryHits.Add(neighbor);
                MergeDiaryReceipt(receipt,ToolDiaryReceipt(neighbors.Concat(new[]{id})));
                var evidence=pendingDiary!=null && pendingDiary.AgreementEdits!=null && pendingDiary.AgreementEdits.Any(p=>p.Id==id) ?
                    service.Access(s=>{var archive=new DiaryArchive(service,s.Character(owner.Id)); return page.EvidenceIds.Where(archive.Evidence.ContainsKey)
                        .Select(k=>archive.Evidence[k]).OrderBy(e=>e.Order).ToList();}) : service.GetDiaryEvidence(owner.Id,id);
                string evidenceId=args.TryGetValue("evidence_id",out raw) ? raw as string : null;
                int offset=0;
                if (args.TryGetValue("offset",out raw) && (!(raw is int) || (offset=(int)raw)<0 || evidenceId==null)) {
                    receipt.Content="选定一条原话后，再从有效字符位置继续。"; return receipt;
                }
                if (evidenceId!=null) {
                    evidence=evidence.Where(e=>e.Id==evidenceId && offset<e.Text.Length).ToList();
                    if (evidence.Count==0) { receipt.Content="这条来源或位置已经不可读。"; return receipt; }
                }
                int span=evidenceId==null ? 360 : 1500;
                publicObservations[receipt]=new {page=DiaryCard(page),links=edges.Select(l=>new {from=l.FromId,to=l.ToId,reason=l.Reason}),
                    evidence=evidence.Select(e=>{
                        int kept=Math.Min(span,e.Text.Length-offset);
                        if (offset+kept<e.Text.Length && Char.IsHighSurrogate(e.Text[offset+kept-1])) kept--;
                        return new {id=e.Id,role=e.Role,beijing_time=DiaryBeijingTime(e.AtUtc),forwarded_quote=e.Forwarded,
                            had_image=e.HasImage,proactive_letter=e.Letter,length=e.Text.Length,offset=offset,
                            next_offset=offset+kept<e.Text.Length ? (int?)(offset+kept) : null,text=e.Text.Substring(offset,kept)};
                    }).ToArray()};
                receipt.Content="已打开。page 是你后来怎样记述这段往事；evidence 的 role、日期和 text 才是当时具体谁说了什么。对方索要原话，就直接给对应人的完整原句，没读全可指定 id 继续。引文到这里即可。若确需说明进展，只说此后实际收到的消息；日记中的推测或没听到后续，都不能证明今天仍未发生。";
                localEvidence.Add(receipt);
                return receipt;
            }
        }
    }
}
