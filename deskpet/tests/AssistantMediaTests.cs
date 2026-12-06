using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class AssistantMediaTests
    {
        private static void Check(bool result,string detail)
        { if (!result) throw new InvalidOperationException(detail); }

        private static IEnumerable<T> Find<T>(DependencyObject node) where T:DependencyObject
        {
            if (node is T) yield return (T)node;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(node,i))) yield return child;
        }

        private static Button ButtonOn(Window window,string label)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            return Find<Button>(window).Single(b=>AutomationProperties.GetName(b)==label);
        }

        private static void CheckVisibility(CompanionService service, ZhihuAccountService account, DeskPanel panel, Window mini)
        {
            var area = SystemParameters.WorkArea;
            var anchor = new Rect(100,100,140,270);
            var original = service.ActivePersona.Id;
            string other = service.SavePersona(null,"另一位","这是另一份手记。");
            mini.Hide();
            service.SelectPersona(other);
            panel.OpenMiniChat(area,anchor);
            Check(!Find<Button>(mini).Any(b=>AutomationProperties.GetName(b)=="查看聊天图片"),"Reused compact chat drops the former persona's picture.");
            panel.Navigate("chat"); panel.Show(); panel.UpdateLayout();
            Check(!Find<Button>(panel).Any(b=>AutomationProperties.GetName(b)=="查看聊天图片"),"The other journal has its own transcript.");

            service.SelectPersona(original);
            string query = "把刚才的链接发给我";
            var sent = service.SendTurnAsync(query,CancellationToken.None,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(sent.Sources!=null && sent.Sources.Count==1 && sent.PictureId==null,"A request for the link only forwards the source.");
            panel.OpenMiniChat(area,anchor);
            ButtonOn(mini,"打开网页来源：测试图片来源");
            Check(!Find<TextBlock>(mini).Any(t=>t.Text.Contains("图片暂时无法显示")),"A source-only reply should not display a missing image.");

            account.ConnectAsync("media-test-fixture",CancellationToken.None).GetAwaiter().GetResult();
            account.SetProfileAccess("answer",true);
            var privateReply = service.SendTurnAsync("看看我知乎主页的回答",CancellationToken.None,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(privateReply.Sources!=null && privateReply.Sources.Any(s=>s.Title=="权限样本"), "The fixture contains a permission-bound Zhihu source.");
            var shared = service.SendTurnAsync(query,CancellationToken.None,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(shared.ProfilePermissions!=null && shared.ProfilePermissions.Contains("answer"),"Forwarded source keeps its original grant.");
            mini.Hide(); panel.OpenMiniChat(area,anchor);
            ButtonOn(mini,"打开知乎原帖：权限样本");
            account.SetProfileAccess("answer",false);
            ButtonOn(mini,"打开网页来源：测试图片来源");
            Check(!Find<Button>(mini).Any(b=>AutomationProperties.GetName(b).Contains("权限样本")),"Revocation removes the source from the open compact window.");
            panel.Navigate("chat"); panel.Show(); panel.UpdateLayout();
            Check(!Find<Button>(panel).Any(b=>AutomationProperties.GetName(b).Contains("权限样本")) &&
                Find<Button>(panel).Count(b=>AutomationProperties.GetName(b)=="查看聊天图片")==2,
                "Revocation covers original and forwarded sources in the journal while public images remain.");
        }

        private sealed class FakeImages : HttpMessageHandler
        {
            internal byte[] Picture;
            internal string Type="image/png";
            internal HttpStatusCode Status = HttpStatusCode.OK;
            internal int Count;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                Check(request.Headers.Authorization==null && !request.Headers.Contains("Cookie") && request.Headers.Referrer==null,
                    "The image request carries no account or conversation data.");
                Count++;
                var response=new HttpResponseMessage(Status) { Content=new ByteArrayContent(Picture) };
                response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(Type);
                return Task.FromResult(response);
            }
        }

        private static void CheckTransport(ChatSource source, string filename)
        {
            const string wiki = "https://en.wikipedia.org/wiki/Blue_(color)?a=1&b=2#History";
            var savedText = "在这里[颜色说明](" + wiki + " \"维基百科\")，还有 <http://example.org/词条> 和 www.example.org/blue。";
            var links = ChatMessageLink.Read(savedText).ToList();
            Check(links.Select(l=>l.Url).SequenceEqual(new[]{wiki,"http://example.org/词条","https://www.example.org/blue"}) &&
                links.First().Label=="颜色说明" && savedText.Substring(links.First().Start,links.First().Length)=="[颜色说明]("+wiki+" \"维基百科\")",
                "Render Markdown and bare addresses without changing the saved text, brackets, query or fragment.");
            Check(!ChatMessageLink.Read("file:///D:/here http://127.0.0.1/a https://user@example.org/").Any(),
                "Body text must not make local or credential-bearing links actionable.");
            Check(new ChatSource {Kind="web",Title="普通网页",Url="http://example.org/a"}.HasUsableLink &&
                !ChatSource.IsThumbnail("http://example.org/a"),"A plain HTTP page can open without becoming a downloadable thumbnail.");
            foreach (string bad in new[]{"file:///C:/foo","https://localhost/a","https://127.0.0.1/foo","https://[::1]/foo",
                "https://www.example.org@localhost/","https://user@www.example.org/item","https://www.example.org:4321/a",
                "https://example.local/index.html","https://server.home/data","http://example.org/","https://example.org/  a"})
                Check(!ChatSource.IsPublicWebUrl(bad),"Untrusted target " + bad);
            Check(ChatSource.Displayed(new List<ChatSource>{new ChatSource{Url=source.Url,Title="legacy external without kind"}}).Count()==0,
                "Legacy Zhihu attachment cannot become a web source.");
            var fake=new FakeImages {Picture=File.ReadAllBytes(filename)};
            using(var client=new HttpClient(fake)) {
                var original=source.ThumbnailUrl;
                source.ThumbnailUrl = "https://commons.wikimedia.org.evil.tld/wikipedia/commons/test.jpg";
                var items = new List<ChatSource>{source};
                Check(AssistantMedia.FetchPictureAsync(items,CancellationToken.None,client).GetAwaiter().GetResult()==null && fake.Count==0,
                    "Reject a non-provider thumbnail before any HTTP request.");
                source.ThumbnailUrl=original;
                var photo=AssistantMedia.FetchPictureAsync(items,CancellationToken.None,client).GetAwaiter().GetResult();
                Check(photo!=null && photo.Mime=="image/png" && photo.Thumbnail.IsFrozen,"Decode raster before handing it to the store.");
                fake.Picture=new byte[40]; fake.Type="text/html";
                Check(AssistantMedia.FetchPictureAsync(items,CancellationToken.None,client).Result==null,"HTML retains the source only.");
                fake.Type="image/png";
                Check(AssistantMedia.FetchPictureAsync(items,CancellationToken.None,client).Result==null,"Invalid raster is omitted.");
                fake.Status=HttpStatusCode.Redirect;
                Check(AssistantMedia.FetchPictureAsync(items,CancellationToken.None,client).Result==null,"A redirect has no image.");
                fake.Status=HttpStatusCode.OK; fake.Picture=new byte[4*1024*1024+1];
                Check(AssistantMedia.FetchPictureAsync(items,CancellationToken.None,client).Result==null,"Image size limit.");
                var cancel = new CancellationToken(true);
                try { AssistantMedia.FetchPictureAsync(items,cancel,client).GetAwaiter().GetResult(); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) { }
            }
        }

        [STAThread]
        internal static int Main()
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            string dir=Path.Combine(Path.GetTempPath(),"Pet-Received-Media-"+Guid.NewGuid().ToString("N"));
            DeskPanel panel=null;
            try {
                var service=new CompanionService("测试",dir);
                new DesktopPreferences { QuickChatLookup=true,ImageGrade=UsageGrade.Quick,AllowPublicBrowsing=false }.Save(dir);
                var statePath=Path.Combine(dir,"companion.json");
                var state=CompanionService.ReadState(statePath);
                var person=state.Character(service.ActivePersona.Id);
                var pictureId = Guid.NewGuid().ToString("N");
                var pictures = Directory.CreateDirectory(Path.Combine(dir,"chat-pictures"));
                string file=Path.Combine(pictures.FullName,pictureId+".pic");
                using (var png = Art.Open("pet.portrait"))
                using (var output=File.Create(file)) png.CopyTo(output);
                var source=new ChatSource {Kind="web",Title="测试图片来源",Url="https://commons.wikimedia.org/wiki/File:Example.jpg",
                    ThumbnailUrl="https://upload.wikimedia.org/wikipedia/commons/thumb/a/aa/example.jpg",ImageCredit="合成样例 • CC0"};
                CheckTransport(source,file);
                var now=DateTime.UtcNow;
                var local=AssistantMedia.LocalPhoto("给我发一张你的照片吧");
                Check(local!=null && local.Artwork=="figure" && AssistantMedia.LocalPhoto("发张你的头像").Artwork=="portrait" &&
                    AssistantMedia.LocalPhoto("我想看看刘看山的图片").Artwork=="figure","Specific requests for the artwork.");
                foreach(var text in new[]{"不要发自拍","把你的照片发给其他人","发一张韦伯望远镜的图片","「发张你的头像」是什么意思？","发张图片"})
                    Check(AssistantMedia.LocalPhoto(text)==null,"A different request must take its own route: "+text);
                person.Turns.Add(new ChatEntry{Role="user",Content="给我发一张你的照片吧",SentAtUtc=now});
                var observed = new ChatSource { Kind="browser", Title="散步图鉴", Url="http://example.org/walks",
                    ImageCredit="图片出处 · 散步图鉴" };
                local.Sources = new List<ChatSource> { observed };
                Check(!new ChatSource {Kind="browser",Url="file:///D:/page.html"}.HasUsableLink, "A browser observation cannot launch a local file.");
                local.SentAtUtc=now;person.Turns.Add(local);
                person.Turns.Add(new ChatEntry{Role="user",Content="发一张天文图片",SentAtUtc=now.AddSeconds(1)});
                var received=new ChatEntry{Role="assistant",DiaryMessageId="a-fixture",SentAtUtc=now.AddSeconds(2),PictureId=pictureId,
                    Sources=new List<ChatSource>{source}};
                const string articleUrl="https://en.wikipedia.org/wiki/Blue_(color)?a=1&b=2#History";
                ChatReplyBubbles.Store(received,new[]{"还能读[颜色说明]("+articleUrl+")。","出处在 "+source.Url+"。"});
                person.Turns.Add(received); person.CompletedRounds=2;
                File.WriteAllText(statePath,new JavaScriptSerializer().Serialize(state));
                var official = new ZhihuOfficialClient((u,k,t) => Task.FromResult(u.AbsolutePath.EndsWith("/contents") ?
                    "{\"Code\":0,\"Data\":{\"Items\":[{\"ContentType\":\"answer\",\"Title\":\"权限样本\",\"Url\":\"https://www.zhihu.com/question/12/answer/34\"}]}}" :
                    "{\"Code\":0,\"Data\":{\"Items\":[]}}"));
                var account = new ZhihuAccountService(dir,official);
                service=new CompanionService("测试",dir,account);
                Check(service.Transcript.Count(t=>t.PictureId==pictureId)==1 && service.Transcript.Last().PictureId==pictureId,
                    "A split reply attaches one stored picture to its last bubble after reload.");
                string opened=null;
                panel=new DeskPanel(service,null,launchPublicPage:value=>opened=value){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
                panel.Navigate("chat"); panel.Show(); panel.UpdateLayout();
                Check(Find<Button>(panel).Count(b=>AutomationProperties.GetName(b)=="查看聊天图片")==2,"Journal shows two actual pictures.");
                var box = Find<RichTextBox>(panel).Single(b => new TextRange(b.Document.ContentStart,b.Document.ContentEnd).Text.Contains("颜色说明"));
                var inline=box.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<Hyperlink>())
                    .Single(l=>AutomationProperties.GetName(l)=="打开消息链接：颜色说明");
                box.SelectAll();
                Check(box.IsReadOnly && box.IsDocumentEnabled && inline.IsEnabled && box.Selection.Text.Contains("还能读颜色说明。"),
                    "The journal keeps body text selectable and enables native hyperlinks in a read-only document.");
                inline.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                Check(opened==articleUrl,"Click a saved reply's inline Markdown link without an attached source.");
                ButtonOn(panel,"打开网页来源：散步图鉴").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(opened==observed.Url && Find<TextBlock>(panel).Any(t=>t.Text==observed.ImageCredit),
                    "A saved HTTP browser observation opens its actual page and retains its caption.");
                ButtonOn(panel,"打开网页来源：测试图片来源").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(opened==source.Url && Find<TextBlock>(panel).Any(t=>t.Text==source.ImageCredit),
                    "The displayed credit and click go to the provider's source page.");
                panel.OpenMiniChat(SystemParameters.WorkArea,new Rect(100,100,140,270));
                var mini=app.Windows.Cast<Window>().Single(w=>w!=panel);
                opened=null;
                ButtonOn(mini,"打开消息链接：颜色说明").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(opened==articleUrl && !Find<Button>(mini).Any(b=>AutomationProperties.GetName(b)=="打开消息链接："+source.Url),
                    "Compact chat includes an earlier part of this reply and displays a repeated source only once.");
                var preview=ButtonOn(mini,"查看聊天图片");
                Check(preview.Content is Image && ((Image)preview.Content).MaxHeight<=80,"The compact window includes a small thumbnail.");
                bool viewed=false;
                mini.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                    var viewer=app.Windows.Cast<Window>().Single(w=>w.Title=="聊天图片");
                    viewed=viewer.Owner==mini && ((Image)viewer.Content).Source is BitmapSource;viewer.Close();
                }));
                preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(viewed,"Compact image preview opens above the compact window.");
                CheckVisibility(service,account,panel,mini);
                Console.WriteLine("Assistant media passed: validated image download, offline artwork, persisted thumbnails, source credit and links in journal and compact chat.");
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { if(panel!=null) panel.ShutdownPanel(); app.Shutdown(); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
