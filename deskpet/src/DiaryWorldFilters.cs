using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ZhihuPet
{
    // The controls only select pages from the current, permission-checked library.
    internal sealed class DiaryWorldFilters : Border
    {
        private readonly int[] choices=new int[4];
        private readonly Button[][] chips=new Button[4][];
        private readonly DatePicker date=new DatePicker();
        private readonly TextBlock count=DiaryWorldWindow.Words("",12,"#AEC4DA");
        private bool syncing;
        private static readonly string[] traits={"","promise","experience","interest","preference","reflection","plan","notebook"};
        internal event Action Changed;
        internal int Revision { get; private set; }
        internal bool Active { get { return choices.Any(i=>i!=0); } }

        internal DiaryWorldFilters(Action finish)
        {
            var body=new StackPanel();
            body.Children.Add(DiaryWorldWindow.Words("筛选星图",18,"#EFF4FF"));
            Group(body,0,"时间 · 北京时间",new[]{"不限","今天","近 7 天","近 30 天","指定日期"});
            date.Visibility=Visibility.Collapsed; date.Margin=new Thickness(0,4,0,0);
            AutomationProperties.SetName(date,"按北京日期翻日记"); body.Children.Add(date);
            date.SelectedDateChanged+=delegate {
                if(syncing) return;
                choices[0]=date.SelectedDate.HasValue ? 4 : 0; Refresh();
            };
            Group(body,1,"记忆度",new[]{"不限","低于 50%","50–70%","高于 70%","待评"});
            Group(body,2,"笔记特征",traits.Select(t=>t=="" ? "全部" : DiaryTraits.Label(t)).ToArray());
            Group(body,3,"相处约定",new[]{"不限","生效中","已结束或到期"});
            body.Children.Add(DiaryWorldWindow.Words("十字星芒表示生效中的约定。",11,"#A1B5D0"));
            var foot=new DockPanel {Margin=new Thickness(0,11,0,1)};
            var apply=DiaryWorldWindow.ActionButton("完成",finish);
            var reset=DiaryWorldWindow.ActionButton("清除筛选",Clear);
            DockPanel.SetDock(apply,Dock.Right); DockPanel.SetDock(reset,Dock.Right);
            foot.Children.Add(apply); foot.Children.Add(reset); count.VerticalAlignment=VerticalAlignment.Center;
            foot.Children.Add(count); body.Children.Add(foot);
            var scroll=new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            scroll.Resources[typeof(ScrollBar)]=DiaryWorldWindow.NightScrollBar();
            Child=scroll; Refresh();
        }
        private void Group(StackPanel body,int group,string label,string[] names)
        {
            var title=DiaryWorldWindow.Words(label,12,"#B5C6DF"); title.Margin=new Thickness(0,10,0,4); body.Children.Add(title);
            var row=new WrapPanel(); body.Children.Add(row); chips[group]=new Button[names.Length];
            for(int i=0;i<names.Length;i++) {
                int value=i; string name=names[i];
                var chip=DiaryWorldWindow.ActionButton(name,delegate {
                    choices[group]=value;
                    if(group==0) {
                        syncing=true;
                        date.SelectedDate=value==4 ? date.SelectedDate ?? BeijingTime.Today : (DateTime?)null;
                        syncing=false;
                    }
                    Refresh();
                    if(group==0 && value==4) date.IsDropDownOpen=true;
                });
                AutomationProperties.SetName(chip,label+" · "+name);
                chip.Margin=new Thickness(0,1,5,3); chip.BorderThickness=new Thickness(1);
                chips[group][i]=chip; row.Children.Add(chip);
            }
        }
        private void Clear()
        {
            Array.Clear(choices,0,choices.Length);
            syncing=true; date.SelectedDate=null; syncing=false;
            Refresh();
        }
        private void Refresh()
        {
            Revision++;
            for(int g=0;g<chips.Length;g++) for(int i=0;i<chips[g].Length;i++) {
                bool chosen=choices[g]==i;
                chips[g][i].Background=DiaryWorldWindow.Ink(chosen ? "#324D6F":"#18263D");
                chips[g][i].BorderBrush=DiaryWorldWindow.Ink(chosen ? "#799EBC":"#33455F");
                AutomationProperties.SetItemStatus(chips[g][i],chosen ? "已选择" : "");
            }
            date.Visibility=choices[0]==4 ? Visibility.Visible : Visibility.Collapsed;
            var changed=Changed; if(changed!=null) changed();
        }
        internal void SetCount(int visible,int total)
        { count.Text=visible+" / "+total+" 篇"; }
        internal bool Includes(DiaryPage p,DateTime today,DateTime asOfUtc)
        {
            if(choices[3]!=0 && (p.Agreement==null || p.Agreement.InForce(asOfUtc)!=(choices[3]==1))) return false;
            if(choices[2]!=0 && !DiaryTraits.Read(p).Contains(traits[choices[2]])) return false;
            int band=p.NotebookSource!=null && !p.NotebookSource.NotebookScore.HasValue ? 4 :
                p.Strength<50 ? 1 : p.Strength<=70 ? 2 : 3;
            if(choices[1]!=0 && choices[1]!=band) return false;
            if(choices[0]==0) return true;
            DateTime end=choices[0]==4 ? date.SelectedDate.Value.Date : today;
            DateTime start=choices[0]==2 ? end.AddDays(-6) : choices[0]==3 ? end.AddDays(-29) : end;
            return InRange(p.UpdatedAtUtc,start,end) || p.Revisions!=null && p.Revisions.Any(r=>InRange(r.AtUtc,start,end));
        }
        private static bool InRange(string value,DateTime start,DateTime end)
        {
            DateTimeOffset at;
            if(!DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out at)) return false;
            DateTime day=BeijingTime.At(at).Date;
            return day>=start && day<=end;
        }
    }
}
