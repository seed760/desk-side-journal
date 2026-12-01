using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class RelationshipJournalCard : Expander
    {
        private readonly CompanionService service;
        private readonly string persona;
        private readonly Func<string,bool> confirm;
        private readonly StackPanel body = new StackPanel();
        private readonly TextBlock title = Paper.Text("",16,Paper.Ink,true);
        private readonly Button more;
        private int display = 5;

        internal RelationshipJournalCard(CompanionService service,string persona,Func<string,bool> confirm)
        {
            this.service=service; this.persona=persona; this.confirm=confirm;
            Margin=new Thickness(0,0,0,12); Header=title;
            AutomationProperties.SetName(this,"相处手记");
            Content=Paper.Card(body,new Thickness(13,9,13,10),Paper.Cream,Paper.Line,9);
            more=Paper.Button("翻看更早的经历",delegate { display+=5; Refresh(); });
            more.HorizontalAlignment=HorizontalAlignment.Left;
            Expanded+=delegate(object sender,RoutedEventArgs args) {
                if (args.OriginalSource==this) Refresh();
            };
            Loaded+=delegate { service.RelationshipChanged+=OnChange; Refresh(); };
            Unloaded+=delegate { service.RelationshipChanged-=OnChange; };
            Refresh();
        }

        private void OnChange(string owner)
        {
            if (persona==owner && !Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(delegate { if (IsLoaded) Refresh(); }));
        }

        private void Refresh()
        {
            RelationshipJournal journal;
            try { journal=service.RelationshipFor(persona); }
            catch (IOException) { title.Text="相处手记 · 暂时读不到记录"; body.Children.Clear(); return; }
            catch (UnauthorizedAccessException) { title.Text="相处手记 · 暂时读不到记录"; body.Children.Clear(); return; }
            title.Text="相处手记 · "+journal.Stage; body.Children.Clear();
            if (!IsExpanded) return;
            string detail = journal.Pages.Count==0 ? "一起下完一盘三子棋，或告诉她以后怎么称呼你，就可以在这里翻到那次记录。" :
                "记下了 "+journal.Pages.Count+" 件事，发生在 "+journal.Days+" 个不同的日子。";
            body.Children.Add(Paper.Text(detail,13,Paper.Ink));
            string next = journal.Level==0 ? "两天里各留下一件经历，就会从初识走到熟悉。" :
                journal.Level==1 ? "至少四天、六件经历，包含两种不同的相处方式，就会走到默契。" : "熟悉的事再被提起时，她可以接得更自然。";
            var caption=Paper.Text(next,12,Paper.Soft); caption.Margin=new Thickness(0,3,0,6); body.Children.Add(caption);
            foreach (var moment in journal.Pages.Take(display)) {
                var entry=moment;
                var row=new Expander {Header=BeijingTime.FromUtc(entry.AtUtc).ToString("yyyy.MM.dd")+"  "+entry.Title, Margin=new Thickness(0,4,0,2)};
                var inside=new StackPanel {Margin=new Thickness(16,3,0,6)};
                inside.Children.Add(Paper.Text((entry.Kind=="chess" ? "棋盘记录  " : "你的原话  ")+entry.Detail,14,Paper.Ink));
                var forget=Paper.Button("移出相处手记",delegate {
                    if (confirm("从这份人设的相处手记移除这件事？原聊天和记忆星点可以在各自的页面管理。"))
                        Change(delegate { service.ForgetSharedMoment(persona,entry); });
                });
                forget.HorizontalAlignment=HorizontalAlignment.Left;
                inside.Children.Add(forget); row.Content=inside; body.Children.Add(row);
            }
            if (journal.Pages.Count>display) body.Children.Add(more);
            if (journal.Pages.Count>0) {
                var reset=Paper.Button("重置相处手记",delegate {
                    if (confirm("清空这份人设的相处手记，并从初识重新开始？")) Change(delegate { service.ClearRelationship(persona); });
                });
                reset.Foreground=Paper.Coral; reset.HorizontalAlignment=HorizontalAlignment.Left; reset.Margin=new Thickness(0,7,0,0);
                body.Children.Add(reset);
            }
        }

        private void Change(Action action)
        {
            try { action(); Refresh(); }
            catch (IOException) { body.Children.Add(Paper.Text("这次没能保存，请再试一次。",12,Paper.Coral)); }
            catch (UnauthorizedAccessException) { body.Children.Add(Paper.Text("相处手记暂时无法写入。",12,Paper.Coral)); }
        }
    }
}
