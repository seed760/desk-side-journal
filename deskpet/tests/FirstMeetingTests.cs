using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZhihuPet
{
    internal static class FirstMeetingTests
    {
        private static void Check(bool passed,string reason) { if (!passed) throw new Exception(reason); }

        private static IEnumerable<T> Controls<T>(DependencyObject root) where T:DependencyObject
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
                var child=VisualTreeHelper.GetChild(root,i);
                if (child is T) yield return (T)child;
                foreach (var item in Controls<T>(child)) yield return item;
            }
        }

        private static void Press(Window window,string label)
        {
            window.UpdateLayout();
            Controls<Button>(window).Single(b=>Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void WaitFor(Func<bool> done,string reason)
        {
            var clock=Stopwatch.StartNew();
            while (!done() && clock.Elapsed.TotalSeconds<30) {
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                System.Threading.Thread.Sleep(15);
            }
            Check(done(),reason);
        }

        private static void CloseTestBrowser(ExternalWebWindow window)
        {
            // Edge can still be creating its profile when the window first appears.
            // BrowserProcessExited is raised after the runtime releases the profile files.
            var browser=Controls<WebView2>(window).Single();
            CoreWebView2Environment environment=null;
            bool exited=false;
            Action<CoreWebView2> ready=core=>{
                if (environment!=null) return;
                environment=core.Environment;
                environment.BrowserProcessExited+=delegate { exited=true; };
                core.NavigationStarting+=delegate(object sender,CoreWebView2NavigationStartingEventArgs e) { e.Cancel=true; };
            };
            window.BrowserReady+=ready;
            if (browser.CoreWebView2!=null) ready(browser.CoreWebView2);
            WaitFor(()=>environment!=null,"The owned fallback browser should initialize.");
            window.Close();
            WaitFor(()=>exited,"The closed fallback browser should release its test profile.");
        }

        private static void Visit(CompanionService service,Action<FirstMeetingWindow> actions,bool expected,Action<string> launchPublicPage=null)
        {
            var window=new FirstMeetingWindow(service,null,launchPublicPage);
            Exception failure=null;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                try { actions(window); }
                catch (Exception ex) { failure=ex; }
                finally { if (window.IsVisible) window.Close(); }
            }));
            window.ShowDialog();
            if (failure!=null) throw failure;
            Check(window.Greeted==expected,"Only first completion produces the greeting.");
        }

        private static void Watch(FirstMeetingWindow meeting,Action<FirstMeetingFilmWindow> inspect)
        {
            Exception failure=null;
            meeting.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                var film=meeting.OwnedWindows.OfType<FirstMeetingFilmWindow>().SingleOrDefault();
                try {
                    Check(film!=null && film.IsVisible,"Watching opens the local film over the wizard.");
                    inspect(film);
                } catch (Exception ex) { failure=ex; }
                finally { if (film!=null && film.IsVisible) film.Close(); }
            }));
            Press(meeting,"观看宣传片");
            if (failure!=null) throw failure;
        }

        [STAThread] public static int Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"first-meeting-"+Guid.NewGuid().ToString("N"));
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            const string modelKey="unit-test-model-key",zhihuKey="unit-test-zhihu-secret";
            try {
                var account=new ZhihuAccountService(dir,new ZhihuOfficialClient((url,key,ct)=>{
                    Check(key==zhihuKey && url.Host=="developer.zhihu.com","Only the Zhihu secret is used at the Zhihu endpoint.");
                    return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                }));
                var service=new CompanionService("虚构的人设",dir,account);
                Check(service.NeedsFirstMeeting && service.Transcript.Count==0,"A fresh save needs setup.");
                Visit(service,w=>{
                    Check(Controls<TextBlock>(w).Any(t=>t.Text.Contains("尚未填写密钥") && t.Text.Contains("api.deepseek.com")),
                        "An empty remote profile explains that chatting still requires a key.");
                    Controls<PasswordBox>(w).Single().Password=modelKey;
                    Press(w,"获取密钥 ↗");
                    var browser=w.OwnedWindows.OfType<ExternalWebWindow>().Single();
                    Check(browser.IsVisible && browser.Owner==w && browser.InitialAddress=="https://platform.deepseek.com/api_keys",
                        "When Windows has no HTTPS handler the key page opens above the actual modal wizard.");
                    CloseTestBrowser(browser);
                    Check(Controls<PasswordBox>(w).Single().Password==modelKey && !service.ActiveProfile.HasKey && service.NeedsFirstMeeting,
                        "Closing the fallback browser returns to the same unsubmitted step.");
                    Press(w,"稍后设置"); w.Close();
                },false,url=>{throw new System.ComponentModel.Win32Exception(1155);});
                Check(new CompanionService("虚构的人设",dir).NeedsFirstMeeting,"Closing early preserves the gate.");
                var opened=new List<string>();
                Visit(service,w=>{
                    Controls<PasswordBox>(w).Single().Password=modelKey;
                    Press(w,"获取密钥 ↗");
                    Check(opened.SequenceEqual(new[]{"https://platform.deepseek.com/api_keys"}) &&
                        Controls<PasswordBox>(w).Single().Password==modelKey && !service.ActiveProfile.HasKey,
                        "The modal wizard opens only the official DeepSeek URL and keeps its unsubmitted field.");
                    Check(Controls<TextBlock>(w).Any(t=>t.Text.Contains("30 秒内再点一次")),
                        "The wizard explains how to recover when the shell accepts a link silently.");
                    Press(w,"获取密钥 ↗");
                    var browser=w.OwnedWindows.OfType<ExternalWebWindow>().Single();
                    Check(browser.IsVisible && browser.InitialAddress==opened.Single(),"Repeating the same link opens it in the notebook.");
                    CloseTestBrowser(browser);
                    Press(w,"下一步");
                    w.UpdateLayout(); Controls<PasswordBox>(w).Single().Password=zhihuKey;
                    Press(w,"获取密钥 ↗");
                    Check(opened.SequenceEqual(new[]{"https://platform.deepseek.com/api_keys","https://developer.zhihu.com/profile"}) &&
                        Controls<PasswordBox>(w).Single().Password==zhihuKey && !service.Zhihu.IsConnected,
                        "The second page opens the Zhihu credential portal without submitting its draft.");
                    Press(w,"下一步");
                    Watch(w,film=>{
                        var player=Controls<MediaElement>(film).Single(); player.IsMuted=true;
                        Check(Path.GetFileName(player.Source.LocalPath)==FirstMeetingFilmWindow.FileName &&
                            File.Exists(player.Source.LocalPath),"The player loads the packaged film beside the executable.");
                        film.Close();
                    });
                    Check(service.NeedsFirstMeeting && service.Transcript.Count==0,"Closing the film returns to the wizard without completing setup.");
                    Watch(w,film=>Press(film,"跳过并继续"));
                },true,opened.Add);
                var restarted=new CompanionService("虚构的人设",dir);
                var entry=restarted.Transcript.Single();
                Check(!restarted.NeedsFirstMeeting && restarted.ActiveProfile.HasKey && restarted.Zhihu.IsConnected,"Settings and completion survive restart.");
                Check(entry.Role=="letter" && entry.Content==CompanionService.FirstGreeting &&
                    restarted.GetDiaryWork(restarted.ActivePersona.Id,12).Sources.Any(e=>e.Id==entry.DiaryMessageId && e.Text==entry.Content),
                    "The greeting is her own message and a source for her diary.");
                Check(restarted.IsAchievementUnlocked("first_meeting"),"Completing the first meeting grants the achievement.");
                Check(!File.ReadAllText(Path.Combine(dir,"companion.json")).Contains(modelKey) &&
                    !File.ReadAllText(Path.Combine(dir,"zhihu-account.json")).Contains(zhihuKey),"Keys are encrypted in their proper stores.");
                Visit(restarted,w=>{ Press(w,"下一步"); Press(w,"下一步"); Press(w,"上一步"); Press(w,"稍后设置"); Press(w,"先和她见面"); },false);
                Visit(restarted,w=>{
                    Press(w,"稍后设置"); Press(w,"稍后设置");
                    Watch(w,film=>{
                        var player=Controls<MediaElement>(film).Single(); player.IsMuted=true;
                        WaitFor(()=>film.PlaybackFailed || (player.NaturalVideoWidth>0 && player.NaturalDuration.HasTimeSpan),
                            "The actual bundled film should open with a video track and duration.");
                        Check(!film.PlaybackFailed && player.NaturalDuration.TimeSpan>TimeSpan.FromSeconds(2),
                            "Windows decodes the packaged MP4.");
                        Press(film,"暂停"); Press(film,"继续播放");
                        player.Position=player.NaturalDuration.TimeSpan-TimeSpan.FromMilliseconds(500);
                        WaitFor(()=>!film.IsVisible,"Reaching the end proceeds from the film without another click.");
                    });
                },false);
                Visit(restarted,w=>{
                    string badPath=Path.Combine(dir,"broken-film.mp4");
                    File.WriteAllText(badPath,"invalid media");
                    var film=new FirstMeetingFilmWindow(w,badPath);
                    Exception playbackError=null;
                    film.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                        try {
                            WaitFor(()=>film.PlaybackFailed,"An undecodable clip should report a failure.");
                            Press(film,"跳过并继续");
                        } catch (Exception ex) { playbackError=ex; }
                        finally { if (film.IsVisible) film.Close(); }
                    }));
                    bool? result=film.ShowDialog();
                    if (playbackError!=null) throw playbackError;
                    Check(result==true && film.PlaybackFailed,"Playback failure leaves a working way forward.");
                },false);
                Check(restarted.Transcript.Count==1 && restarted.Zhihu.IsConnected,"Replay keeps both keys and the single greeting.");
                string official=restarted.ActiveProfile.Id;
                string custom=restarted.SaveProfile(null,"另一个接口","https://example.test/v1","test-model","custom-test-key",true);
                Visit(restarted,w=>{
                    Check(Controls<TextBlock>(w).Any(t=>t.Text.Contains("另一个接口") && t.Text.Contains("test-model") &&
                        t.Text.Contains("example.test") && t.Text.Contains("已保存密钥")), "The wizard identifies the actual active provider.");
                    Press(w,"下一步"); Press(w,"下一步"); Press(w,"先和她见面");
                },false);
                Check(restarted.ActiveProfile.Id==custom,"A blank field on replay leaves the custom profile active.");
                Visit(restarted,w=>{
                    Controls<PasswordBox>(w).Single().Password="new-official-test-key"; Press(w,"下一步");
                    Press(w,"下一步"); Press(w,"先和她见面");
                },false);
                Check(restarted.ActiveProfile.Id==official && restarted.Profiles.Single(p=>p.Id==custom).HasKey,
                    "Saving a new official key activates the official account while preserving the other profile.");
                restarted.SaveProfile(null,"本机模型","http://127.0.0.1:30001","local-test","",true);
                Visit(restarted,w=>{
                    Check(Controls<TextBlock>(w).Any(t=>t.Text.Contains("local-test") && t.Text.Contains("免密")), "An unkeyed local server remains usable.");
                },false);
                restarted.ClearHistory();
                Check(!restarted.CompleteFirstMeeting() && restarted.Transcript.Count==0,"Replay cannot restore a manually cleared greeting.");
                var file=Path.Combine(dir,"companion.json");
                var json=new JavaScriptSerializer();
                var legacy=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
                legacy.Remove("AwaitingFirstMeeting"); legacy.Remove("FirstMeetingUtc");
                File.WriteAllText(file,json.Serialize(legacy));
                Check(!new CompanionService("旧版",dir).NeedsFirstMeeting,"An existing save starts directly.");
                Console.WriteLine("First meeting passed: credentials, packaged film playback, close, skip, pause, natural end, restart, diary and replay.");
                return 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally {
                app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }
    }
}
