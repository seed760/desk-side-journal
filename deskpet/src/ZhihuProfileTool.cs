using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class ChatProfilePage
    {
        internal List<ZhihuPost> Items;
        internal bool HasNext;
        internal string Coverage;
    }

    internal sealed partial class ZhihuAccountService
    {
        // Chat pages have a stable order. The background reader rotates samples independently.
        internal Task<ChatProfilePage> ReadChatPageAsync(ZhihuProfileSource section, int number, string filter,
            int revision, CancellationToken token)
        {
            int size = section.Key == "votes" ? 2 : 3;
            int start = (number - 1) * size;
            return Read(async (current,secret,cancel) => {
                RequireProfileAccess(section.Key);
                var rows = new List<ZhihuPost>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string coverage;
                bool more = false;
                if (section.Key == "favorites") {
                    // Reuse the official recent/folder snapshot; an explicit first-page read refreshes it.
                    var saved = await GetSyncedFavorites(current,number == 1,cancel).ConfigureAwait(false);
                    var terms = filter.Split(new[]{' ','，',',','、'},StringSplitOptions.RemoveEmptyEntries);
                    rows.AddRange(saved.Where(p => p != null && !String.IsNullOrWhiteSpace(p.Title) &&
                        ZhihuOfficialClient.IsChatSourceUrl(p.Url) && terms.All(term =>
                        (p.Title+" "+p.Summary+" "+p.Author).IndexOf(term,StringComparison.OrdinalIgnoreCase) >= 0)));
                    coverage = String.IsNullOrEmpty(current.FolderId) ? "官方最近收藏窗口（最多20条）" :
                        "所选收藏夹「"+current.FolderTitle+"」的同步范围（最多150条）";
                    if (filter.Length != 0) coverage += "，在该范围内按「"+filter+"」筛选";
                } else {
                    string cursor = null;
                    var cursors = new HashSet<string>(StringComparer.Ordinal);
                    coverage = section.Web ? "已登录本人主页中可见的条目" : "知乎官方账号接口返回的条目";
                    for (int fetch=0; fetch<12; fetch++) {
                        // A negative sample requests the page in website order instead of rotating the two likes.
                        var page = await FetchProfilePage(current,secret,section,cursor,-1,cancel).ConfigureAwait(false);
                        foreach (var p in page.Items)
                            if (p != null && !String.IsNullOrWhiteSpace(p.Title) && ZhihuOfficialClient.IsChatSourceUrl(p.Url) &&
                                seen.Add(p.Url)) rows.Add(p);
                        more = !String.IsNullOrEmpty(page.NextOffset) && cursors.Add(page.NextOffset);
                        if (!more || rows.Count > start + size) break;
                        cursor = page.NextOffset;
                    }
                    if (more && rows.Count <= start+size) coverage += "（本次读取已达分页上限，后续内容尚未核实）";
                }
                return new ChatProfilePage { Items=rows.Skip(start).Take(size).ToList(),
                    HasNext=rows.Count > start + size, Coverage=coverage };
            },token,revision,false);
        }
    }

    public sealed partial class CompanionService
    {
        internal static object[] ProfileToolDefinitions()
        {
            return new object[] { new { type="function", function=new {
                name="read_zhihu_profile",
                description="读取授权的本人知乎主页。问主人的头像、能否看到、或同时问头像和ID，选 avatar；只问主人的昵称或公开主页 ID，选 identity。overview 列栏目权限并抽查回答、关注等条目；permissions 仅列授权。关注列表中的用户属于关注对象。用户点名其他栏目就读该栏目，可翻页。",
                parameters=new { type="object", properties=new {
                    section=new { type="string", @enum=new[]{"avatar","identity","overview","permissions"}.Concat(ZhihuAccountService.ProfileSources.Select(s=>s.Key)).ToArray(),
                        description="avatar=本人头像、昵称及公开主页ID，identity=本人昵称及公开主页ID。两者都需单独的网站授权。其余栏目："+String.Join("、",ZhihuAccountService.ProfileSources.Select(s=>s.Key+"="+s.Label)) },
                    page=new { type="integer",minimum=1,maximum=50,description="具体栏目的页码，从1起；根据工具返回的下一页提示继续。" },
                    keyword=new { type="string",description="可选，仅用于收藏；在可同步范围内匹配标题、摘要和作者。" }
                }, required=new[]{"section"}, additionalProperties=false }
            } } };
        }

        internal async Task<ChatEntry> RunProfileToolAsync(Dictionary<string,object> args, int revision, CancellationToken token)
        {
            CheckZhihuAccount(revision,token);
            object raw;
            string key = args.TryGetValue("section",out raw) ? (raw as string ?? "").Trim() : "";
            int page=1;
            if (args.TryGetValue("page",out raw) && (!Int32.TryParse(Convert.ToString(raw,CultureInfo.InvariantCulture),
                NumberStyles.None,CultureInfo.InvariantCulture,out page) || page<1 || page>50))
                return ZhihuAnswer("页码无效，请使用 1 至 50 的整数。");
            string keyword = args.TryGetValue("keyword",out raw) ? (raw as string ?? "").Trim() : "";
            if (keyword.Length > 120) return ZhihuAnswer("收藏筛选词过长，请缩短后重试。");
            var section=ZhihuAccountService.ProfileSources.FirstOrDefault(s => s.Key==key || s.Label==key);
            bool overview = key=="overview" || key==ZhihuChatRequest.Overview;
            if (section==null && !overview && key!="permissions") return ZhihuAnswer("未知的主页栏目，请使用工具列出的 section。");
            if (keyword.Length!=0 && (section==null || section.Key!="favorites")) return ZhihuAnswer("keyword 只能用于收藏栏目。");
            if (section==null && page!=1) return ZhihuAnswer("翻页请指定具体栏目。");

            string scope = Zhihu.ReadingScope;
            ChatEntry answer;
            if (!Zhihu.IsConnected) answer = ZhihuAnswer("还没有连接主人的知乎账号。可在「设置 → 知乎」连接后选择允许查看的栏目。");
            else if (scope==null) answer = ZhihuAnswer("知乎账号授权已失效，请在「设置 → 知乎」重新连接。");
            else if (section!=null) {
                answer = Zhihu.ProfileAccess(section.Key) ? await ReadToolSection(section,page,keyword,revision,token).ConfigureAwait(false) :
                    ZhihuAnswer("「"+section.Label+"」的查看权限已关闭，这次没有读取该栏目。");
            } else {
                var enabled = ZhihuAccountService.ProfileSources.Where(s=>Zhihu.ProfileAccess(s.Key)).ToArray();
                string access = enabled.Length==0 ? "当前没有开放任何主页栏目。" :
                    "已授权栏目："+String.Join("、",enabled.Select(s=>s.Label+"("+s.Key+")"))+"。";
                answer = ZhihuAnswer(access+" 本次仅检查授权，未读取栏目内容。");
                if (overview && enabled.Length>0) {
                    var checkedResults = new List<ChatEntry>();
                    foreach (var candidate in enabled.OrderBy(s => s.Key=="answer" ? 0 : s.Key=="followees" ? 1 : s.Key=="favorites" ? 4 : s.Web ? 3 : 2).Take(2)) {
                        var result=await ReadToolSection(candidate,1,"",revision,token).ConfigureAwait(false);
                        checkedResults.Add(result);
                        if (result.Sources!=null && result.Sources.Count>0) break;
                    }
                    answer.Content = access+" 本次抽查结果如下，其余已授权栏目需要分别读取。\n"+
                        String.Join("\n",checkedResults.Select(r=>r.Content));
                    answer.Sources=checkedResults.Last().Sources;
                    var permissions=checkedResults.Where(r=>r.ProfilePermissions!=null).SelectMany(r=>r.ProfilePermissions).Distinct().ToArray();
                    if (permissions.Length!=0) answer.ProfilePermissions=permissions;
                }
            }
            CheckZhihuAccount(revision,token);
            if (overview || key=="permissions")
                answer.Content+="\n栏目概览没有读取主人本人的头像、昵称或主页 ID。"+
                    (Zhihu.WebsiteBrowsingEnabled ? "本人网页已获授权。查看本人头像请继续调用本工具的 avatar，或 browse_zhihu_site 的 avatar。只查本人昵称或公开主页 ID 用 identity。" :
                    "要让她看到本人网页和头像，请"+WebsitePermissionHelp);
            answer.ReadingScope=scope;
            answer.ProfileRequestKey=section!=null ? section.Key : overview ? ZhihuChatRequest.Overview : ZhihuChatRequest.ChooseProfileSection;
            if (ZhihuAccountService.UsesWebProfile(answer.ProfilePermissions)) answer.ProfileWebOwner=Zhihu.ProfileWebOwner;
            return answer;
        }

        private async Task<ChatEntry> ReadToolSection(ZhihuProfileSource section, int page, string keyword, int revision, CancellationToken token)
        {
            ChatProfilePage data;
            try { data=await Zhihu.ReadChatPageAsync(section,page,keyword,revision,token).ConfigureAwait(false); }
            catch (Exception ex) {
                if (!(ex is IOException || ex is InvalidDataException || ex is TimeoutException || ex is InvalidOperationException)) throw;
                CheckZhihuAccount(revision,token);
                return ZhihuAnswer("「"+section.Label+"」这次读取失败。"+ex.Message);
            }
            CheckZhihuAccount(revision,token);
            string heading="「"+section.Label+"」第"+page+"页。范围："+data.Coverage+"。";
            var answer=ZhihuAnswer(heading + (data.Items.Count==0 ? "这次没有读到可显示的条目。" :
                "实际读到 "+data.Items.Count+" 条。"+(data.HasNext ? "下一页为 "+(page+1)+"。" : "在本次读取范围内没有更多可显示条目。")));
            if (data.Items.Count>0) {
                answer.Sources=data.Items.Select(p => new ChatSource { Title=Clip(p.Title,140), Url=p.Url,
                    Excerpt=Clip((String.IsNullOrWhiteSpace(p.Author) ? "" : "作者："+p.Author+"。")+(p.Summary ?? ""),600) }).ToList();
                answer.Content += "\n"+String.Join("\n",answer.Sources.Select((s,i)=>(i+1)+". "+s.Title+" "+s.Url+
                    (s.Excerpt.Length==0 ? "" : "\n"+s.Excerpt)));
            }
            answer.ProfilePermissions = new[]{section.Key}.Concat(section.Key=="activities" ?
                data.Items.Select(p=>p.ActivitySource) : Enumerable.Empty<string>()).Distinct().ToArray();
            return answer;
        }
    }
}
