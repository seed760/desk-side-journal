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
            title.Text="相处手记 · "+journal.Stage+"　亲密度 "+(journal.Score/10m).ToString("0.#"); body.Children.Clear();
            if (!IsExpanded) return;
            body.Children.Add(Paper.Text("她结合前后文判断你们是近了一点、远了一点，还是照旧。她开心时，投缘的对话会多涨一点。",13,Paper.Ink));
            string next = journal.Level==0 ? "到 40 分会变得熟悉。" :
                journal.Level==1 ? "到 70 分会更有默契。" : "再提起共同熟悉的事，她可以顺着你们以前的聊法接话。";
            var caption=Paper.Text(next,12,Paper.Soft); caption.Margin=new Thickness(0,3,0,6); body.Children.Add(caption);
            foreach (var change in journal.Changes.Take(display)) {
                var entry = change;
                var date = BeijingTime.FromUtc(entry.AtUtc).ToString("MM.dd HH:mm");
                var amount = (entry.Change/10m).ToString("+0.#;-0.#");
                var row = new Expander {Header=date+"　"+(entry.WaitingEvidence ? "等待时觉得疏远了些　" : entry.Change>0 ? "聊得亲近了一点　" : "这句话伤到了她　")+amount,
                    Margin=new Thickness(0,4,0,2)};
                var inside = new StackPanel {Margin=new Thickness(16,3,0,6)};
                inside.Children.Add(Paper.Text((entry.WaitingEvidence ? "等待记录　" : "你的原话　")+entry.Quote,14,Paper.Ink));
                if (entry.Change>0) inside.Children.Add(Paper.Text("这句话发来时，她的愉快值是 "+entry.Joy+"。",12,Paper.Soft));
                var remove = Paper.Button("撤销这次判断",delegate {
                    if (confirm("撤销这次亲密度变化？")) Change(delegate { service.ForgetBondChange(persona,entry.TurnId); });
                });
                remove.HorizontalAlignment=HorizontalAlignment.Left; inside.Children.Add(remove);
                row.Content=inside; body.Children.Add(row);
            }
            if (journal.Pages.Count>0) body.Children.Add(Paper.Text("共同经历",13,Paper.Ink,true));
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
            if (journal.Pages.Count>display || journal.Changes.Count>display) body.Children.Add(more);
            if (journal.Pages.Count>0 || journal.Changes.Count>0 || journal.Score!=DialogueBond.Start) {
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
