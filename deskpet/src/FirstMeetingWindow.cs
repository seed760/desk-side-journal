using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    internal sealed class FirstMeetingWindow : Window
    {
        private readonly CompanionService service;
        private readonly Action<string> launchPublicPage;
        private readonly StackPanel page=new StackPanel();
        private readonly TextBlock progress=Paper.Text("",13,Paper.Blue,true);
        private readonly TextBlock feedback=Paper.Text("",13,Paper.Coral);
        private readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        private PasswordBox secret;
        private int step;
        internal bool Greeted { get; private set; }

        internal FirstMeetingWindow(CompanionService companion,Window owner=null,Action<string> launchPublicPage=null)
        {
            service=companion;
            this.launchPublicPage=launchPublicPage;
            Title="与知乎娘的初识";
            var area=SystemParameters.WorkArea;
            Width=Math.Min(535,area.Width); Height=Math.Min(440,area.Height);
            MinWidth=Math.Min(340,area.Width); MinHeight=Math.Min(310,area.Height);
            if (owner!=null) Owner=owner;
            WindowStartupLocation=owner==null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            Background=Paper.GridPaper;
            Paper.FontRole(this,"Body");
            var frame=new DockPanel {Margin=new Thickness(20)};
            var header=Paper.Text("与知乎娘的初识",26,Paper.Ink,true);
            DockPanel.SetDock(header,Dock.Top); frame.Children.Add(header);
            progress.Margin=new Thickness(1,5,0,12);
            DockPanel.SetDock(progress,Dock.Top); frame.Children.Add(progress);
            var leaf=Paper.Card(Paper.Scroll(page),new Thickness(20,17,20,16),Paper.White,Paper.Line,8);
            leaf.BorderThickness=new Thickness(4,1,1,1);
            frame.Children.Add(leaf); Content=frame;
            Closed+=delegate { lifetime.Cancel(); lifetime.Dispose(); if (secret!=null) secret.Clear(); };
            Draw(0);
        }

        private void Draw(int index)
        {
            if (secret!=null) secret.Clear();
            secret=null; step=index;
            page.Children.Clear(); feedback.Text="";
            progress.Text="手记扉页   ·   "+(step+1)+" / 3";
            if (index==2) {
                page.Children.Add(Paper.Text("要看看使用教程吗？",23,Paper.Ink,true));
                Paragraph("宣传片将带你认识桌边手记。你也可以先和她见面，以后从「设置 → 接口 → 回顾与她的初识」回来。");
                var choices=Paper.Buttons(Paper.Button("观看宣传片",WatchFilm),Paper.Button("先和她见面",Finish,true));
                page.Children.Add(choices);
            } else {
                bool model=index==0;
                page.Children.Add(Paper.Text(model ? "接通她的声音" : "一起看看知乎",23,Paper.Ink,true));
                Paragraph(model ? "在这里填写新的 DeepSeek API Key 并点「下一步」，会启用 DeepSeek 官方接口。聊天、写日记等模型功能会使用这个账户的额度。"
                    : "知乎 Access Secret 用来连接知乎开放平台。填写新密钥并点「下一步」会向知乎核验密钥、读取公开收藏夹。主页栏目和自主阅读可在设置里调整。");
                Paragraph(model ? "这里填入的密钥由当前 Windows 账户在本机加密保存，请求模型时交给 DeepSeek 官方接口认证。"
                    : "密钥由当前 Windows 账户在本机加密保存，只用于知乎接口认证。开放给她看的内容可随请求发送给聊天模型，密钥本身不放进聊天。");
                secret=Paper.Secret();
                string label=model ? "DeepSeek API Key" : "知乎 Access Secret";
                AutomationProperties.SetName(secret,label);
                Paper.Labelled(page,label,secret);
                if (model) Paragraph(service.FirstMeetingConnectionHint());
                else if (service.Zhihu.IsConnected) Paragraph("留空或重填同一把密钥可沿用已选的收藏夹和权限。换用其他密钥后，需要重新选择和授权。");
                var next=Paper.Button("下一步",Next,true);
                var skip=Paper.Button("稍后设置",delegate { Draw(step+1); });
                var link=Paper.Button("获取密钥 ↗",null);
                string url=model ? "https://platform.deepseek.com/api_keys" : ZhihuOfficialClient.CredentialsPage;
                ExternalWebLink.Bind(link,url,service.DataDirectory,launchPublicPage);
                link.Click+=delegate {
                    feedback.Foreground=Paper.Soft;
                    feedback.Text="若没看到浏览器，30 秒内再点一次可在手记内打开。也可右键复制网址。";
                };
                var buttons=new WrapPanel {Margin=new Thickness(0,6,0,0)};
                buttons.Children.Add(next); buttons.Children.Add(skip); buttons.Children.Add(link); page.Children.Add(buttons);
            }
            feedback.Margin=new Thickness(0,7,0,4); feedback.Foreground=Paper.Coral;
            page.Children.Add(feedback);
            if (index>0) {
                var previous=Paper.Button("上一步",delegate { Draw(step-1); });
                previous.HorizontalAlignment=HorizontalAlignment.Left; page.Children.Add(previous);
            }
        }

        private void Paragraph(string text)
        {
            var line=Paper.Text(text,13,Paper.Soft);
            line.Margin=new Thickness(0,6,0,6); page.Children.Add(line);
        }

        private void WatchFilm()
        {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,FirstMeetingFilmWindow.FileName);
            if (!File.Exists(path)) {
                feedback.Text="找不到随程序提供的 intro.mp4。可以先和她见面。";
                return;
            }
            var journal=Owner as DeskPanel;
            var film=new FirstMeetingFilmWindow(this,path);
            if (journal!=null) journal.Music.SetFilmPlaying(true);
            bool enter=false;
            try { enter=film.ShowDialog()==true; }
            finally { if (journal!=null) journal.Music.SetFilmPlaying(false); }
            if (enter) Finish();
            else if (film.PlaybackFailed) feedback.Text="宣传片播放失败。可以先和她见面，稍后再试。";
        }

        private async void Next()
        {
            if (!page.IsEnabled) return;
            string value=secret.Password.Trim();
            if (value.Length==0) { Draw(step+1); return; }
            page.IsEnabled=false;
            var token=lifetime.Token;
            try {
                if (step==0) {
                    var existing=service.FirstMeetingModel();
                    service.SaveProfile(existing==null ? null : existing.Id,existing==null ? CompanionService.DeepSeekName : existing.Name,
                        existing==null ? CompanionService.DeepSeekBaseUrl : existing.BaseUrl,existing==null ? CompanionService.DeepSeekModel : existing.Model,value,true);
                } else {
                    feedback.Foreground=Paper.Soft; feedback.Text="正在连接知乎…";
                    await service.Zhihu.ConnectAsync(value,token);
                }
                if (!token.IsCancellationRequested) Draw(step+1);
            } catch (OperationCanceledException) {
                if (!token.IsCancellationRequested) feedback.Text="知乎连接超时，请重试或稍后设置。";
            } catch (Exception error) {
                if (!token.IsCancellationRequested) { feedback.Foreground=Paper.Coral; feedback.Text=error.Message; }
            } finally { if (!token.IsCancellationRequested) page.IsEnabled=true; }
        }

        private void Finish()
        {
            try { Greeted=service.CompleteFirstMeeting(); DialogResult=true; }
            catch (Exception error) {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                feedback.Foreground=Paper.Coral; feedback.Text="初识还没有保存。"+error.Message;
            }
        }
    }
}
