using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class LocalMediaShareTests
    {
        private const string Page = "file:///D:/heikesong/.worktrees/kanshan-fight/deskpet/minigames/kanshan-fight/index.html";
        private const string Both = Page+" 把这个链接和这张图片都发给我";
        private const string Follow = "我这边也看不到你发过来的图片诶 你随便发一张图片给我 就发那张我给你的图片也行 发不了的话再跟我说说";
        private static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }

        private static ChatImageAttachment BlueDot()
        {
            byte[] pixels = new byte[16*16*4];
            for (int i=0; i<16*16; i++) {
                int x=i%16-8, y=i/16-8;
                if(x*x+y*y<36) { pixels[i*4]=245; pixels[i*4+1]=110; pixels[i*4+3]=255; }
            }
            var bitmap = BitmapSource.Create(16,16,96,96,PixelFormats.Bgra32,null,pixels,64);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var data=new MemoryStream()) {
                png.Save(data); data.Position=0;
                return ChatImageAttachment.Load(data,"蓝圆.png",256);
            }
        }

        private static ChatEntry Send(CompanionService pet, string message, ChatImageAttachment picture=null)
        { return pet.SendTurnAsync(message,CancellationToken.None,DateTime.UtcNow,picture).GetAwaiter().GetResult(); }

        [STAThread]
        internal static int Main()
        {
            string directory=Path.Combine(Path.GetTempPath(),"Pet-forward-media-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try {
                foreach (var text in new[]{"不要把这张图片发给我","她说：把这个链接发我","科普说说这张图，再发一张望远镜的照片","给我发一张土星的照片","随便发一张土星的图片","我随便发一张图片给你，你看得到吗","帮我看看这张图。"})
                    Check(LocalMediaShare.Parse(text,false)==null,"Unrelated request: "+text);
                Check(LocalMediaShare.Parse("请看看这张图里有什么",true)==null,"A request to understand an attachment still goes to vision.");
                foreach(var value in new[]{"file://server/share/x.html","file:////server/share/x.html","file:///D:/start.exe","file:///D:/x.html?q=test",
                    "file:///D:/x.html#anchor","file:///D:/x.html%3Adata.html","file:///D:/x%5cy.html","file:///D:/a/%2e%2e/b.html","file:///D:/x.hta"})
                    Check(!ChatSource.IsLocalHtmlAddress(value),"Rejected local address: "+value);
                var service=new CompanionService("测试",directory);
                var picture=BlueDot();
                var together=Send(service,Both,picture);
                var first=service.History.First();
                Check(first.PictureId!=null && first.PictureId==together.PictureId && first.ExcludeFromContext && together.ExcludeFromContext,
                    "A single transaction links user and assistant to the original stored picture.");
                Check(Directory.GetFiles(Path.Combine(directory,"chat-pictures")).Length==1 &&
                    File.ReadAllBytes(service.ChatPicturePath(first.PictureId)).SequenceEqual(picture.Bytes),"One copy of the actual blue circle is stored.");
                Check(together.Sources.Single().Kind=="local-html" && together.Sources.Single().Url==Page,
                    "The local page is a copyable address even if it doesn't exist.");
                Check(Send(service,"https://www.google.com/ 把这个链接发我").Sources.Single().Url=="https://www.google.com/","A pasted HTTPS link is returned exactly.");
                const string article="http://example.org/wiki/Blue_(color)";
                Check(Send(service,"("+article+") 把这个链接发我").Sources.Single().Url==article,
                    "A forwarded HTTP link keeps its own closing parenthesis and discards the sentence wrapper.");
                var rejected=Send(service,"file://server/share/remote.html 把这个链接发给我");
                Check(rejected.Sources==null && rejected.Content.Contains("没法"),"No unsafe source is clickable.");
                var old=service.ActivePersona.Id;
                var resumed=new CompanionService("测试",directory);
                Check(Send(resumed,Follow).PictureId==first.PictureId,"After unrelated text and restart find the latest available user image.");
                var owner=CompanionService.ReadState(Path.Combine(directory,"companion.json")).Character(old);
                bool scoped;
                var context=resumed.Context(owner,"今天天气如何",false,null,new List<MemoryNode>(),out scoped);
                Check(context.All(m=>!m["content"].Contains(Page) && !m["content"].Contains("google.com") && !m["content"].Contains("data:image")),
                    "No local path, pasted link, or image is replayed to the chat provider.");
                string second=resumed.SavePersona(null,"另一个角色","另一份手记。");
                resumed.SelectPersona(second);
                var other=Send(resumed,"把我发给你的图片发给我");
                Check(other.PictureId==null && other.Artwork==null && other.Content.Contains("没找到"),"Don't substitute a different persona's picture.");
                Check(Send(resumed,Follow).Artwork=="figure","Random-picture fallback truthfully shares the built-in artwork.");
                resumed.SelectPersona(old);
                var account=new ZhihuAccountService(directory,new ZhihuOfficialClient((u,k,t)=>Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}")));
                account.ConnectAsync("local-test-only",CancellationToken.None).GetAwaiter().GetResult();
                account.SetProfileAccess("answer",true);
                string file=Path.Combine(directory,"companion.json");
                var state=CompanionService.ReadState(file);
                var original=state.Character(old).Turns[1];
                original.ReadingScope=account.ReadingScope;
                original.ProfilePermissions=new[]{"answer"};
                File.WriteAllText(file,new JavaScriptSerializer().Serialize(state));
                var bound=new CompanionService("测试",directory,account);
                var repeat=Send(bound,"把我发给你的图片发给我");
                Check(repeat.ProfilePermissions.SequenceEqual(original.ProfilePermissions) && repeat.PictureId==first.PictureId,
                    "A forwarded private picture inherits its account and source permissions.");
                account.SetProfileAccess("answer",false);
                var denied=Send(bound,"把我发给你的图片发给我");
                Check(denied.PictureId==null && denied.Content.Contains("没找到"),"Revoked pictures are skipped.");
                account.SetProfileAccess("answer",true);
                File.Delete(bound.ChatPicturePath(first.PictureId));
                Check(Send(bound,"把我发给你的图片发给我").PictureId==null,"Never claim a missing file is attached.");
                Console.WriteLine("Local media share passed: dual attachments, one stored image, source permissions, safe local copy, follow-ups, offline replay and cleanup.");
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
        }
    }
}
