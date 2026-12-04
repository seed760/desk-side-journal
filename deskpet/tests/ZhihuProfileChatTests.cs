using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal static class ZhihuProfileChatTests
    {
        private static void Check(bool passes, string name)
        { if (!passes) throw new Exception(name); }

        private static void AddOldTurn(List<ChatEntry> history, string question, string reply)
        {
            history.Add(new ChatEntry { Role="user", Content=question });
            history.Add(new ChatEntry { Role="assistant", Content=reply });
        }

        private static void OldConversation(string question)
        {
            const string askOverview = "现在还是看不到吗 那我主业的其他内容呢 你看的到吗";
            const string retry = "现在呢现在呢";
            var history = new List<ChatEntry>();
            AddOldTurn(history,question,"之前的回答说还没有入口。");
            AddOldTurn(history,"现在呢 能看到吗","上次只谈了收藏。");
            AddOldTurn(history,askOverview,"主页上的赞同、动态、关注这些，我都没有接口去翻。");
            AddOldTurn(history,retry,"还是一样。主页那边的赞同、动态，一条都没有。");
            foreach (var phrase in new[] {retry,"那现在呢，现在呢？","权限已经打开了，现在呢？","我重新登录了，再帮我看看","这次能看得到了吗？","再试试"})
                Check(ZhihuChatRequest.Parse(phrase,history).Query == ZhihuChatRequest.Overview,"Actual legacy thread can retry its latest subject: " + phrase);
            AddOldTurn(history,"那动态呢","我没有那个接口。");
            AddOldTurn(history,"你再看看吧","还是一样。");
            Check(ZhihuChatRequest.Parse(retry,history).Query == "activities", "A section named during a sequence of unmarked legacy replies wins over the older overview");
            Check(ZhihuChatRequest.Parse("再看看这个项目的接口",history) == null,"A new object ends the Zhihu retry");
            Check(ZhihuChatRequest.Parse("暂时别再看我的知乎主页",history) == null,"Withholding consent cannot become a retry");
            AddOldTurn(history,"我想看看这张照片","我也想看看。");
            Check(ZhihuChatRequest.Parse(retry,history) == null,"An unrelated conversation does not revive an old lookup");
            history.Clear();
            AddOldTurn(history,"天气呢","我看不到你主页上的赞同。");
            Check(ZhihuChatRequest.Parse(retry,history)==null, "Unsupported assistant claims alone never trigger a private read");
            history.Clear();
            AddOldTurn(history,question,"那个账号的赞同");
            history[history.Count-1].ReadingScope = "other";
            AddOldTurn(history,"现在呢","旧回复");
            Check(ZhihuChatRequest.Parse(retry,history,true,"current")==null, "The backtrack never crosses a scoped turn for a different connection");
            Check(ZhihuChatRequest.Parse("为什么你还是看不到我的知乎主页？").Query == ZhihuChatRequest.Overview, "Capability questions actually check the user's profile");
            foreach (var example in new Dictionary<string,string> {
                {"我在知乎点过的赞，你这边能看见了没","votes"}, {"那能帮我看看自己知乎主页都有什么吗",ZhihuChatRequest.Overview},
                {"还是看不到我赞过的那些回答吗","votes"}, {"我的知乎动态，这次可以读到了吗","activities"},
                {"你那边能看到我知乎的关注列表了没","followees"},
                {"怎么样 现在能看到我的主页了吗",ZhihuChatRequest.Overview}, {"现在能看到我的主页了吗",ZhihuChatRequest.Overview},
                {"我的个人主页，你那边已经能打开了没有？",ZhihuChatRequest.Overview},
                {"目前我在知乎的提问有哪些？","question"},
                {"嗯，那么这回你能不能读取我的知乎主页里的赞同了呀？","votes"},
                {"怎么样，你这边现在可以看到我知乎主页的关注的话题了吗？","followedTopics"} })
            {
                var route = ZhihuChatRequest.Parse(example.Key);
                Check(route != null && route.Action == ZhihuChatAction.Profile && route.Query == example.Value,
                    "Natural prefix and suffix with the same owner and source: " + example.Key);
            }
            foreach (var example in new[] {"我在知乎点过的赞其实很少","我现在不想让你读我的知乎主页","她那边能看到我赞过的回答吗",
                "帮朋友看看自己知乎主页都有什么吗","帮我看看他在知乎赞过什么","我不赞同你的这个判断",
                "我的主页怎么样？","你觉得我的主页好看吗","朋友现在能看到我的主页了吗","解释“我的主页能打开吗”是什么意思",
                "先别看我的主页","我想把我的主页改个名字","打开她的主页看看我的评论"})
                Check(ZhihuChatRequest.Parse(example,history) == null, "A statement, a refusal or a third party cannot initiate a lookup: " + example);
        }

        private static async Task Run(string dir)
        {
            var ct = CancellationToken.None;
            const string question = "你现在能看到我知乎里赞同的帖子吗";
            const string again = "现在呢 能看到吗";
            const string overview = "现在还是看不到吗 那我主业的其他内容呢 你看得到吗";
            OldConversation(question);
            foreach (var section in ZhihuAccountService.ProfileSources) {
                var route = ZhihuChatRequest.Parse("看看我知乎主页的" + section.Label);
                Check(route != null && route.Action == ZhihuChatAction.Profile && route.Query == section.Key, section.Label);
            }
            var legacy = new List<ChatEntry> { new ChatEntry { Role="user", Content=question },
                new ChatEntry { Role="assistant", Content="只能看看公开收藏。" } };
            Check(ZhihuChatRequest.Parse(again,legacy).Query == "votes", "Follow up from previous versions");
            Check(ZhihuChatRequest.Parse("看看我赞同过的帖子").Query=="votes","Natural owner-specific approval request");
            Check(ZhihuChatRequest.Parse("我关注了谁").Query=="followees" && ZhihuChatRequest.Parse("我在知乎点过哪些赞").Query=="votes" &&
                ZhihuChatRequest.Parse("我知乎里赞同过什么").Query=="votes" && ZhihuChatRequest.Parse("我主页上的回答有哪些").Query=="answer",
                "Spoken requests for actual follows, approvals and published answers");
            Check(ZhihuChatRequest.Parse(overview).Query == ZhihuChatRequest.Overview, "Reported typo and sentence order");
            foreach (var phrase in new[] { "别去看我知乎的赞同", "同事能看到我知乎的赞同吗", "我的主业是程序员",
                    "我在知乎里赞同的帖子讲了量子力学", "我关注了谁的比赛？", "我的朋友说：看看我的知乎主页", "现在呢 能看到吗" })
                Check(ZhihuChatRequest.Parse(phrase) == null, "Unrelated or refused: " + phrase);
            const string empty = "{\"Code\":0,\"Data\":{\"Items\":[]}}";
            int votes = 0, apiReads = 0;
            var api = new ZhihuOfficialClient((u,k,t) => {
                if (u.AbsolutePath.EndsWith("/contents")) {
                    apiReads++;
                    if (u.Query.Contains("ContentType=answer"))
                        return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[{\"ContentType\":\"answer\",\"Title\":\"本人回答样本\",\"Summary\":\"公开回答的摘要\",\"Url\":\"https://www.zhihu.com/question/88/answer/99\"}]}}");
                }
                return Task.FromResult(empty);
            });
            var acc = new ZhihuAccountService(dir,api);
            var pet = new CompanionService("伙伴",dir,acc);
            new DesktopPreferences { ModelProfile=false }.Save(dir);
            Func<string,Task<ChatEntry>> send = input => pet.SendTurnAsync(input,ct,DateTime.UtcNow,null);
            Check((await send(question)).Content.Contains("还没有连接"),"Offline is distinguished from a closed section");
            await acc.ConnectAsync("profile-chat-fixture",ct);
            bool available = false;
            string owner = "https://www.zhihu.com/people/fixture";
            acc.ProfileWebRead = (directory,key,cursor,allowed,who,sample,token) => {
                if (key == "votes") votes++;
                if (!available) throw new InvalidOperationException("请在「一起看知乎」登录本人账号。");
                var rows = new List<ZhihuPost>();
                if (key == "votes") rows.Add(new ZhihuPost { Title="样本"+votes, Summary="本人网页赞同的内容", Url="https://www.zhihu.com/question/18/answer/19" });
                if (key == "activities") rows.Add(new ZhihuPost { Title="动态只见的内容", Summary="今天发布的想法", ActivitySource="pin", Url="https://www.zhihu.com/pin/81" });
                return Task.FromResult(new ProfileWebPage { Owner=owner, Items=rows });
            };
            Check((await send(question)).Content.Contains("权限关着") && votes==0, "Disabled source produces no request");
            acc.SetProfileAccess("votes",true);
            Check((await send(again)).Content.Contains("登录本人") && votes==1,"Retry reaches website and reports actual sign-in state");
            available = true;
            var vote = await send(again);
            Check(vote.Content.Contains("样本2") && vote.Sources.Single().Url.EndsWith("/19") &&
                vote.ProfilePermissions.Single()=="votes","Actual source/title/excerpt without an API model key");
            acc.SetAllProfileAccess(true);
            const string reportedQuestion = "怎么样 现在能看到我的主页了吗";
            var reported = await send(reportedQuestion);
            var saved = pet.Transcript.Last();
            Check(apiReads == 1 && reported.ProfileRequestKey == ZhihuChatRequest.Overview &&
                saved.ProfileRequestKey == ZhihuChatRequest.Overview && saved.Sources.Single().Url.EndsWith("/99") &&
                saved.Content.Contains("本人回答样本"), "The reported wording reaches the authorized endpoint on a cold cache and keeps the source in the chat");
            var list = await send(overview);
            Check(list.Content.Contains("本人回答样本") && ZhihuAccountService.ProfileSources.All(s=>list.Content.Contains(s.Label)) &&
                apiReads==1 && votes==2, "Overview distinguishes the full grant list from a short, real read");
            var retried = await send("现在呢现在呢");
            Check(retried.ProfileRequestKey == ZhihuChatRequest.Overview && retried.Sources != null && retried.Content.Contains("本人回答样本"),
                "Exact screenshot nudge goes through the real authorized service without a model key");
            var activity = await send("看看我知乎主页的动态");
            Check(activity.ProfilePermissions.OrderBy(k=>k).SequenceEqual(new[]{"activities","pin"}),"Mixed activity binds the underlying content permission");
            var sampleOwner = new StoredPersona { Id="p", Prompt="p", Memories=new List<MemoryNode>(),
                Turns=new List<ChatEntry> {new ChatEntry { Role="user", Content=question }, activity} };
            var seen = new HashSet<string>();
            bool scoped;
            var messages = pet.Context(sampleOwner,"这条讲了什么",true,acc.ReadingScope,new List<MemoryNode>(),out scoped,false,null,seen);
            Check(scoped && seen.SetEquals(new[]{"activities","pin"}) && messages.Any(m=>m["content"].Contains("动态只见的内容")), "Follow-up inherits all sources");
            seen.Clear();
            messages = pet.Context(sampleOwner,"我明天要参加合唱团",true,acc.ReadingScope,new List<MemoryNode>(),out scoped,false,null,seen);
            Check(!scoped && seen.Count==0 && !messages.Any(m=>m["content"].Contains("动态只见的内容")),"Unrelated conversations release old permissions");
            sampleOwner.Turns[0].Content="那你去看看古河渚，在知乎上找找。";
            messages=pet.Context(sampleOwner,"发张她的图",true,acc.ReadingScope,new List<MemoryNode>(),out scoped,false,null,seen);
            Check(messages.Any(m=>m["role"]=="user" && m["content"].Contains("古河渚")) &&
                !messages.Any(m=>m["content"].Contains("动态只见的内容")) && !scoped && seen.Count==0,
                "A pronoun can refer to the user's own character name even when the previous answer used an account source");
            acc.SetProfileAccess("pin",false);
            Check(!pet.Transcript.Any(m=>m.Content.Contains("动态只见的内容")) &&
                !pet.Context(sampleOwner,"这条讲了什么",true,acc.ReadingScope,new List<MemoryNode>(),out scoped).Any(m=>m["content"].Contains("动态只见的内容")),
                "Removing one underlying grant hides private output from the notebook and the model");
            var noRows = await send("我知乎主页的关注的话题有哪些");
            Check(noRows.Content.Contains("这次") && noRows.Content.Contains("没有读到") && noRows.Sources==null,"An empty page reports its actual coverage");
            var previous = new List<ChatEntry> {new ChatEntry { Role="user", Content=question },vote};
            acc.SetAllProfileAccess(false);
            owner="https://www.zhihu.com/people/a-different-browser-account";
            acc.SetProfileAccess("votes",true);
            await send(question);
            Check(!pet.CanUseProfileEntry(vote,acc.ReadingScope) && !pet.Transcript.Any(m=>m.Content.Contains("样本2")) &&
                ZhihuChatRequest.Parse(again,previous,true,acc.ReadingScope,acc.ProfileWebOwner)==null,
                "Regranting a website section to another browser account cannot resurface the old account's samples");
            await acc.ConnectAsync("second-profile-fixture",ct);
            Check(!pet.Transcript.Any(m=>m.Content.Contains("本人回答样本")) && ZhihuChatRequest.Parse(again,previous,true,acc.ReadingScope)==null,
                "Profile results and abbreviated follow-ups do not transfer across accounts");
            Check(ZhihuOfficialClient.IsChatSourceUrl("https://www.zhihu.com/people/writer") &&
                ZhihuOfficialClient.IsChatSourceUrl("https://www.zhihu.com/topic/123") &&
                !ZhihuOfficialClient.IsChatSourceUrl("https://www.zhihu.com/settings/profile") &&
                !ZhihuOfficialClient.IsChatSourceUrl("https://www.zhihu.com.evil.invalid/people/writer"),"Only verified Zhihu profile links become clickable");
            acc.SetProfileAccess("votes",true);
            var started = new TaskCompletionSource<bool>();
            var completed = new TaskCompletionSource<ProfileWebPage>();
            acc.ProfileWebRead = (d,k,c,a,w,s,t) => {started.SetResult(true); return completed.Task;};
            var pending = send(question);
            await started.Task;
            int before = pet.History.Count;
            acc.SetProfileAccess("votes",false);
            completed.SetResult(new ProfileWebPage {Owner=owner,Items=new List<ZhihuPost>()});
            try { await pending; throw new Exception("A revoked in-flight answer was accepted."); }
            catch (OperationCanceledException) { }
            Check(pet.History.Count==before,"No stale or partial pair persisted");
            acc.StopFavoritesSync();
        }

        internal static int Main()
        {
            string directory=Path.Combine(Path.GetTempPath(),"ZhihuPet-profilechat-"+Guid.NewGuid().ToString("N"));
            try {
                Directory.CreateDirectory(directory);
                Run(directory).GetAwaiter().GetResult();
                Console.WriteLine("Profile chat passed: direct questions, follow-ups, web sign-in, real samples and scoped privacy.");
                return 0;
            } catch(Exception e) {Console.Error.WriteLine(e);return 1;}
            finally {if(Directory.Exists(directory))Directory.Delete(directory,true);}
        }
    }
}
