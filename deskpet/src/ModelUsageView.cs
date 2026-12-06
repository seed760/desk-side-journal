using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private static string UsageNumber(long? value)
        { return value.HasValue ? value.Value.ToString("N0",CultureInfo.InvariantCulture) : "—"; }

        private static string UsageSum(IEnumerable<ModelUsageRow> rows,Func<ModelUsageRow,long?> field)
        {
            var values=rows.Select(field).ToList();
            if (values.Count==0 || values.All(v=>!v.HasValue)) return "—";
            return (values.Any(v=>!v.HasValue) ? "≥" : "")+UsageNumber(values.Sum());
        }

        private static Expander UsageActivityView(List<ModelUsageRow> rows)
        {
            var first=rows[0];
            string heading=BeijingTime.FromUtc(first.StartedUtc).ToString("HH:mm:ss")+"  "+first.Activity+"  ·  "+rows.Count+" 次";
            var body=new StackPanel {Margin=new Thickness(16,4,0,5)};
            var fold=new Expander {Header=heading+"  ·  输出 "+UsageSum(rows,r=>r.Output),Content=body,Margin=new Thickness(0,4,0,4)};
            fold.Expanded+=(sender,e)=>{
                if (!ReferenceEquals(e.OriginalSource,fold) || body.Children.Count!=0) return;
                foreach (var row in rows) {
                    string status=row.Status==0 ? " · 未收到响应" : row.Status/100!=2 ? " · HTTP "+row.Status : "";
                    body.Children.Add(Paper.Text("#"+row.Sequence+"  "+BeijingTime.FromUtc(row.StartedUtc).ToString("HH:mm:ss")+"  "+
                        row.Step+"  ·  "+row.Model+status,13,Paper.Ink,true));
                    var numbers=Paper.Text("输入 "+UsageNumber(row.Input)+"（命中 "+UsageNumber(row.Hit)+" / 未命中 "+UsageNumber(row.Miss)+
                        "）　输出 "+UsageNumber(row.Output)+"（其中思考 "+UsageNumber(row.Reasoning)+"）",12,Paper.Soft);
                    numbers.Margin=new Thickness(0,2,0,7);
                    body.Children.Add(numbers);
                }
            };
            return fold;
        }

        private void BuildModelUsageLedger(StackPanel form)
        {
            var body=new StackPanel { Margin=new Thickness(8,6,4,4) };
            var fold=new Expander {Header=Paper.Text("模型用量明细",16,Paper.Blue,true),Content=body};
            var card=Paper.Card(fold,new Thickness(12,8,10,8),Paper.White,Paper.Line,6);
            card.Margin=new Thickness(0,0,0,10);
            form.Children.Add(card);
            var controls=new WrapPanel();
            var date=new DatePicker { SelectedDate=BeijingTime.Today,Width=143,Margin=new Thickness(0,2,8,2) };
            var hour=new ComboBox {MinWidth=96,Margin=new Thickness(0,2,8,2)};
            hour.Items.Add("全天");
            for (int h=0;h<24;h++) hour.Items.Add(h.ToString("00")+":00–"+(h+1).ToString("00")+":00");
            hour.SelectedIndex=0;
            AutomationProperties.SetName(date,"用量日期（北京时间）");
            AutomationProperties.SetName(hour,"用量时段（北京时间）");
            controls.Children.Add(date); controls.Children.Add(hour);
            var refresh=Paper.Button("刷新",null); controls.Children.Add(refresh); body.Children.Add(controls);
            body.Children.Add(Paper.Text("按请求发起时的北京时间记录。思考计入输出。— 表示未取得数字，≥ 表示仅合计已知部分。",12,Paper.Soft));
            var summary=Paper.Text("",13,Paper.Ink,true); summary.Margin=new Thickness(0,7,0,4); body.Children.Add(summary);
            var items=new StackPanel(); body.Children.Add(items);
            var more=Paper.Button("显示更早的活动",null); more.HorizontalAlignment=HorizontalAlignment.Left; body.Children.Add(more);
            var groups=new List<List<ModelUsageRow>>();
            int shown=0;
            Action append=delegate {
                foreach (var group in groups.Skip(shown).Take(12)) { items.Children.Add(UsageActivityView(group)); shown++; }
                more.Visibility=shown<groups.Count ? Visibility.Visible : Visibility.Collapsed;
            };
            Action load=delegate {
                if (!fold.IsExpanded) return;
                shown=0; groups.Clear(); items.Children.Clear(); more.Visibility=Visibility.Collapsed;
                try {
                    var rows=ModelUsageLedger.Read(service.DataDirectory,date.SelectedDate??BeijingTime.Today,
                        hour.SelectedIndex>0 ? (int?)(hour.SelectedIndex-1) : null);
                    if (rows.Count==0) { summary.Text="这个时段还没有请求记录。明细从使用此版本起保存。"; return; }
                    summary.Text=rows.Count+" 次请求   输入 "+UsageSum(rows,r=>r.Input)+"（命中 "+UsageSum(rows,r=>r.Hit)+
                        " / 未命中 "+UsageSum(rows,r=>r.Miss)+"）   输出 "+UsageSum(rows,r=>r.Output)+"（其中思考 "+UsageSum(rows,r=>r.Reasoning)+"）";
                    groups=rows.GroupBy(r=>r.ActivityId).Select(g=>g.OrderBy(r=>r.Sequence).ToList()).ToList();
                    append();
                } catch (Exception ex) {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is DllNotFoundException || ex is EntryPointNotFoundException)) throw;
                    summary.Text="暂时无法读取用量明细。可以稍后刷新。";
                }
            };
            fold.Expanded+=(sender,e)=>{ if (ReferenceEquals(e.OriginalSource,fold)) load(); };
            date.SelectedDateChanged+=delegate { load(); }; hour.SelectionChanged+=delegate { load(); };
            refresh.Click+=delegate { load(); }; more.Click+=delegate { append(); };
        }
    }
}
