using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private sealed class UnsupportedChatImageException : InvalidOperationException
        { internal UnsupportedChatImageException(string reason) : base(reason) {} }

        // The downloader accepts only a resolved library thumbnail. Models never choose a download URL.
        internal Func<List<ChatSource>,CancellationToken,Task<ChatImageAttachment>> ReadImage = AssistantMedia.FetchPictureAsync;

        private sealed partial class ChatToolConversation
        {
            private readonly Dictionary<string,ChatSource> candidates=new Dictionary<string,ChatSource>();
            private readonly Dictionary<string,ChatImageAttachment> fetched=new Dictionary<string,ChatImageAttachment>();
            private readonly List<object> pendingVisuals=new List<object>(), visualMessages=new List<object>();
            private ChatSource sentSource;
            private string sentArtwork;
            private bool imageSearchStarted, visionUnavailable;
            internal ChatImageAttachment SentImage { get; private set; }

            private static object[] ImageDefinitions()
            {
                return new object[] {
                    new {type="function",function=new{name="search_images",description="搜索真实的公开图片，返回候选编号、作品名称和作者。对方让你自由挑图时按自己的兴趣选题，可用简短英文主题查国际图库；也可换关键词或图库。",
                        parameters=new {type="object",properties=new {query=new{type="string",description="公开图片主题，例如 soap bubble macro，切勿使用私人账号、地址、姓名或整句对话。"},
                            library=new{type="string",@enum=new[]{"commons","openverse"},description="commons 为 Wikimedia Commons，openverse 为多来源的开放授权图库。"}},
                            required=new[]{"query"},additionalProperties=false}}},
                    new {type="function",function=new{name="fetch_image",description="取图库或公开网页实际返回的图片编号（img1 或 pageimg1 等），查看后决定是否分享。可换另一张。",
                        parameters=new {type="object",properties=new {id=new{type="string",description="本轮候选编号，如 img1。"}},required=new[]{"id"},additionalProperties=false}}},
                    new {type="function",function=new{name="send_image",description="把已取到的图作为真实可点开附件发送。只选本轮成功 fetch_image 的编号。另有随软件附带的 portrait（自己的头像）和 figure（自己和看山的合照），可直接发。一次回复最多附一张。",
                        parameters=new {type="object",properties=new {id=new{type="string",description="已取到的候选编号，或 portrait / figure。"}},required=new[]{"id"},additionalProperties=false}}}
                };
            }

            private static ChatEntry Note(string content) { return new ChatEntry{Role="assistant",Content=content}; }

            private async Task<ChatEntry> ImageToolAsync(string name,Dictionary<string,object> args,CancellationToken token)
            {
                object arg;
                if (name=="search_images") {
                    imageSearchStarted=true;
                    string query=args.TryGetValue("query",out arg) ? (arg as string??"").Trim() : "";
                    string library=args.TryGetValue("library",out arg) ? arg as string : "commons";
                    if (library!="commons" && library!="openverse") return Note("没有搜索。图库名称须为 commons 或 openverse。");
                    if (query.Length==0 || query.Length>90 || !Regex.IsMatch(query,@"\A[\p{L}\p{M}\p{N} ·&'’\-]+\z") ||
                        SearchConversationRequest.CleanPublicTopic(query).Length==0 || PrivateDetails.IsMatch(query))
                        return Note("没有搜索。请另选一个简短的公开图片主题。");
                    if (!service.IsPublicSearchTopic(query,userText,owner) && FromPersonalMaterial(query))
                        return Note("请另选一个公开的图片主题。手记、待办和主页里的私人资料不能直接当图库的搜索词。");
                    var provider=library=="openverse" ? "Openverse 图库" : service.WebSearch.ProviderName(true);
                    var reply=Note(""); reply.WebQuery=query;
                    try {
                        var hits=library=="openverse" ? await service.WebSearch.SearchOpenverseAsync(query,token).ConfigureAwait(false) :
                            await service.WebSearch.SearchAsync(query,true,token).ConfigureAwait(false);
                        var options=new List<string>();
                        foreach (var hit in hits.Where(h=>ChatSource.IsThumbnail(h.ImageUrl)).Take(3)) {
                            var source=new ChatSource{Kind="web",Title=hit.Title,Url=hit.Url,ThumbnailUrl=hit.ImageUrl,ImageCredit=hit.ImageCredit,Excerpt=hit.Snippet};
                            var id="img"+(candidates.Count+1);
                            candidates.Add(id,source);
                            options.Add(id+"　"+source.Title+"　"+source.ImageCredit);
                        }
                        SearchAttempt.Save(reply,provider,query,options.Count==0?"empty":"found",options.Count,null);
                        reply.Content=options.Count==0 ? "这个图库的该词没有可用图片。可试英文、缩短关键词或换另一个图库。" :
                            "候选图片如下，尚未取图或发送。选择编号调用 fetch_image。\n"+String.Join("\n",options);
                    } catch(Exception e) {
                        if (!(e is IOException || e is InvalidDataException || e is TimeoutException)) throw;
                        token.ThrowIfCancellationRequested();
                        SearchAttempt.Save(reply,provider,query,"failed",0,e.Message);
                        reply.Content=provider+"此次没有返回图片。"+e.Message+" 可换另一个图库。";
                    }
                    return reply;
                }
                string choice=args.TryGetValue("id",out arg) ? arg as string : null;
                if (String.IsNullOrEmpty(choice)) return Note("操作未执行，请填写有效图片编号。");
                if (name=="send_image" && (choice=="portrait" || choice=="figure")) {
                    sentArtwork=choice; SentImage=null; sentSource=null;
                    return Note("已将本地"+(choice=="portrait"?"知乎娘头像":"知乎娘和看山的合照")+"附到这次回复。");
                }
                ChatSource selected;
                if (!candidates.TryGetValue(choice,out selected)) return Note("这个编号不在本轮图片候选里。请用真实编号。");
                ChatImageAttachment picture;
                if (name=="fetch_image") {
                    if (choice.StartsWith("pageimg",StringComparison.Ordinal)) {
                        try { picture=await publicBrowser.FetchImageAsync(selected,token).ConfigureAwait(false); }
                        catch(Exception e) {
                            token.ThrowIfCancellationRequested();
                            if (!(e is IOException || e is TimeoutException || e is InvalidOperationException)) throw;
                            return Note("这次网页取图失败。"+Clip(e.Message,240));
                        }
                    } else picture=await service.ReadImage(new List<ChatSource>{selected},token).ConfigureAwait(false);
                    if (picture==null) return Note("没有取到 "+choice+" 的可用图片。可以挑另一个编号或换图库。");
                    fetched[choice]=picture;
                    QueueToolImage(picture,"图片编号 "+choice+" 的实际画面。需要分享时请调用 send_image。");
                    return Note("已下载并解码 "+choice+"（"+selected.Title+"），尚未发送。");
                }
                if (!fetched.TryGetValue(choice,out picture)) return Note("尚未取到这张图片，请先调用 fetch_image。");
                sentArtwork=null; SentImage=picture;
                sentSource=choice.StartsWith("pageimg",StringComparison.Ordinal) ?
                    new ChatSource{Kind="browser",Title=selected.Title,Url=selected.Url,ImageCredit=selected.ImageCredit} : selected;
                return Note("已将 "+choice+" 作为可点开的图片附到本次回复，并附来源。");
            }

            private bool FromPersonalMaterial(string query)
            {
                if (receipts.Any(r=>r.ProfileRequestKey!=null || r.ProfilePermissions!=null)) return true;
                var privateText=PersonalMaterials();
                return query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Where(s=>s.Length>1)
                    .Any(part=>privateText.Any(t=>t!=null && t.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0));
            }

            private List<string> PersonalMaterials()
            {
                var privateText=new List<string>{attachedAgenda};
                privateText.AddRange(owner.Memories.Where(n=>n!=null).Select(n=>n.Text));
                foreach (var entry in owner.Turns) {
                    if (entry.ReadingScope==null && entry.ProfilePermissions==null && !entry.ForwardedQuote && entry.DiscussionExcerpt==null) continue;
                    privateText.Add(entry.Content);
                    privateText.Add(entry.DiscussionExcerpt);
                    privateText.AddRange(ChatSource.Displayed(entry.Sources).Select(s=>s.Title+" "+s.Excerpt));
                }
                foreach (var receipt in receipts.Where(r=>r.ProfileRequestKey!=null || r.ProfilePermissions!=null)) {
                    privateText.Add(receipt.Content);
                    privateText.AddRange(ChatSource.Displayed(receipt.Sources).Select(s=>s.Title+" "+s.Excerpt));
                }
                return privateText;
            }

            private void QueueToolImage(ChatImageAttachment image,string caption)
            {
                if (!visionUnavailable) pendingVisuals.Add(new { role="user", content=new object[]{
                    new {type="text",text="（应用提供的工具观察）"+caption},
                    new {type="image_url",image_url=new {url=image.ToolPreviewUrl()}}
                }});
            }

            private void AppendVisualMessages()
            {
                // All responses for parallel calls must immediately follow the assistant tool_calls message.
                transcript.AddRange(pendingVisuals);
                visualMessages.AddRange(pendingVisuals);
                pendingVisuals.Clear();
            }

            private void StripVisualMessages()
            {
                visionUnavailable=true;
                if (profileOutcome==ZhihuReadOutcome.AvatarCaptured) NoteProfileOutcome(ZhihuReadOutcome.AvatarRefused);
                transcript.RemoveAll(visualMessages.Contains);
                visualMessages.Clear();
                transcript.Add(new {role="user",content="（应用提示）当前接口未接受这次带图请求。本人头像已取到时，可以回答已核实的昵称和公开主页 ID，明确告诉对方本次无法看图。图库照片可按标题和署名决定是否发送。不要猜画面。"});
            }
        }
    }
}
