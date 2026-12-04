using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class DiaryWorldWindow : Window
    {
        private readonly CompanionService service;
        private readonly PersonaProfile persona;
        private readonly Func<string,bool> locate;
        private readonly Grid spread = new Grid();
        private readonly Grid skyPane = new Grid();
        private readonly Border paper = new Border();
        private readonly Grid pageLayout = new Grid();
        private readonly StackPanel contents = new StackPanel();
        private readonly ScrollViewer reading = new ScrollViewer();
        private readonly TextBlock skyCaption = Words("",12,"#99ACC8");
        private readonly TextBox search = new TextBox();
        private readonly DatePicker datePicker=new DatePicker();
        private readonly DiarySky sky;
        private DiaryWorldSnapshot world;
        private Dictionary<string,int> colors;
        private string selected, visiting;
        private DiaryLink relation;
        private int page;
        private bool narrow, atBook, editing, closed;
        private long editRevision;
        private Button earlier, later, mobileSwitch;
        internal string PersonaId { get { return persona.Id; } }

        internal DiaryWorldWindow(CompanionService service, PersonaProfile owner, Func<string,bool> locate)
        {
            this.service=service; this.persona=owner; this.locate=locate;
            Title=owner.Name+"的星图"; Icon=Art.Portrait; Background=Ink("#0D172E");
            var area=SystemParameters.WorkArea;
            Width=Math.Min(940,area.Width); Height=Math.Min(620,area.Height);
            MinWidth=Math.Min(350,area.Width); MinHeight=Math.Min(360,area.Height);
            WindowStartupLocation=WindowStartupLocation.CenterOwner; ShowInTaskbar=false; UseLayoutRounding=true;
            FontFamily=new FontFamily("Microsoft YaHei UI"); Foreground=Ink("#E8EEFA");
            Language=System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
            var shell=new DockPanel { Background=Ink("#0C1529") };
            var heading=new DockPanel { Margin=new Thickness(20,13,19,13) };
            var titleBand=new Border { Background=new LinearGradientBrush(Color.FromRgb(19,34,57),Color.FromRgb(14,24,44),12),
                BorderBrush=Ink("#33425B"), BorderThickness=new Thickness(0,0,0,1), Child=heading };
            DockPanel.SetDock(titleBand,Dock.Top); shell.Children.Add(titleBand);
            mobileSwitch = ActionButton("翻日记",delegate { atBook=!atBook; LayoutPanes(); });
            DockPanel.SetDock(mobileSwitch,Dock.Right); heading.Children.Add(mobileSwitch);
            var compass=new System.Windows.Shapes.Path {
                Data=Geometry.Parse("M13,3 A10,10 0 1 1 12.99,3 M13,0 L13,5 M13,21 L13,26 M0,13 L5,13 M21,13 L26,13 M16,7 L14,15 9,19 11,11 Z"),
                Stroke=Ink("#D7BD91"), StrokeThickness=1, Stretch=Stretch.Uniform, Width=27, Height=27, Margin=new Thickness(0,0,11,0) };
            DockPanel.SetDock(compass,Dock.Left); heading.Children.Add(compass);
            var title=Words(owner.Name+"的星图",23,"#F2EFEC");
            heading.Children.Add(title);
            spread.ColumnDefinitions.Add(new ColumnDefinition()); spread.ColumnDefinitions.Add(new ColumnDefinition());
            shell.Children.Add(spread); Content=shell;
            sky = new DiarySky(Select,OpenLink);
            skyPane.RowDefinitions.Add(new RowDefinition());
            skyPane.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            skyPane.Children.Add(sky); var rail=new DockPanel { Margin=new Thickness(18,8,13,13) };
            var turns=new StackPanel { Orientation=Orientation.Horizontal };
            earlier=ActionButton("‹",delegate { Move(-1); }); NameFor(earlier,"上一片星空");
            later=ActionButton("›",delegate { Move(1); }); NameFor(later,"下一片星空");
            turns.Children.Add(earlier); turns.Children.Add(later); DockPanel.SetDock(turns,Dock.Right); rail.Children.Add(turns);
            var legend=new StackPanel();
            var key=Words("内圈 · 常想起　　 中圈 · 循线索　　 外圈 · 淡星",11,"#AEBDD3");
            legend.Children.Add(key); legend.Children.Add(skyCaption); skyCaption.Margin=new Thickness(0,3,0,0);
            rail.Children.Add(legend);
            Grid.SetRow(rail,1); skyPane.Children.Add(rail); spread.Children.Add(skyPane);
            paper.Background=Ink("#131F37"); paper.BorderBrush=Ink("#2D3F5B"); paper.BorderThickness=new Thickness(1,1,0,0);
            paper.Padding = new Thickness(18,15,18,12);
            pageLayout.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto }); pageLayout.RowDefinitions.Add(new RowDefinition());
            reading.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; reading.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            reading.Resources[typeof(ScrollBar)]=NightScrollBar();
            reading.Content=contents; Grid.SetRow(reading,1); pageLayout.Children.Add(reading); paper.Child=pageLayout;
            Grid.SetColumn(paper,1); spread.Children.Add(paper);
            var filterArea=new StackPanel { Margin=new Thickness(0,0,0,10) };
            var searchArea=new DockPanel();
            var calendar=ActionButton("按日期",delegate {
                if(datePicker.Visibility==Visibility.Visible) { datePicker.SelectedDate=null; datePicker.Visibility=Visibility.Collapsed; }
                else { datePicker.Visibility=Visibility.Visible; datePicker.IsDropDownOpen=true; }
            });
            DockPanel.SetDock(calendar,Dock.Right); searchArea.Children.Add(calendar);
            var glass=new System.Windows.Shapes.Path { Data=Geometry.Parse("M11,6 A5,5 0 1 1 1,6 A5,5 0 1 1 11,6 M10,10 L15,15"),
                Stroke=Ink("#ADC2DD"), StrokeThickness=1.2, Width=19, Height=17, VerticalAlignment=VerticalAlignment.Center };
            DockPanel.SetDock(glass,Dock.Left); searchArea.Children.Add(glass);
            var searchBox=new Grid();
            search.Background=Brushes.Transparent; search.BorderThickness=new Thickness(0,0,0,1);
            search.BorderBrush=Ink("#4B6080"); search.Foreground=Ink("#E3EEFA"); search.CaretBrush=Ink("#D5ECFF");
            search.Padding=new Thickness(2,4,0,5); search.FontSize=13; NameFor(search,"查找日记");
            var hint=Words("查找日记",13,"#9CADC5"); hint.Margin=new Thickness(2,4,0,4); hint.IsHitTestVisible=false;
            searchBox.Children.Add(search); searchBox.Children.Add(hint); searchArea.Children.Add(searchBox);
            filterArea.Children.Add(searchArea); filterArea.Children.Add(datePicker); datePicker.Visibility=Visibility.Collapsed;
            datePicker.Margin=new Thickness(0,5,0,0); NameFor(datePicker,"按北京日期翻日记");
            datePicker.SelectedDateChanged+=delegate { editing=false; relation=null; selected=null; page=0; Render(); };
            pageLayout.Children.Add(filterArea);
            search.TextChanged+=delegate {
                hint.Visibility=search.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
                selected=null; relation=null; editing=false; page=0; Render();
            };
            SizeChanged+=delegate { LayoutPanes(); };
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key==Key.Escape) { e.Handled=true; if(editing) Select(selected); else Close(); }
            };
            service.DiaryWorldChanged+=OnDiaryChanged; service.Zhihu.Changed+=OnPermissionChanged;
            Activated+=delegate { if (service.ActivePersona.Id!=persona.Id) Close(); };
            Closed+=delegate { closed=true; service.DiaryWorldChanged-=OnDiaryChanged; service.Zhihu.Changed-=OnPermissionChanged; };
            LayoutPanes(); Reload(true);
        }
        private static readonly Dictionary<string,SolidColorBrush> inks=new Dictionary<string,SolidColorBrush>();
        internal static SolidColorBrush Ink(string hex)
        {
            SolidColorBrush brush;
            if(!inks.TryGetValue(hex,out brush)) {
                brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex); brush.Freeze(); inks.Add(hex,brush);
            }
            return brush;
        }
        internal static TextBlock Words(string text,double size,string color)
        {
            return new TextBlock { Text=text ?? "", FontSize=size, Foreground=Ink(color),
                TextWrapping=TextWrapping.Wrap, FontFamily=new FontFamily("Microsoft YaHei UI") };
        }
        private static void NameFor(DependencyObject element,string name) { AutomationProperties.SetName(element,name); }
        private static ControlTemplate plainTemplate;
        private static Style NightScrollBar()
        {
            const string markup=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
                <Track x:Name='PART_Track' IsDirectionReversed='True'>
                  <Track.DecreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
                  <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
                    <Border Margin='1,0' MinHeight='20' CornerRadius='3' Background='#526782'/>
                  </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                  <Track.IncreaseRepeatButton><RepeatButton Opacity='0' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
                </Track></ControlTemplate>";
            var style=new Style(typeof(ScrollBar)); style.Setters.Add(new Setter(FrameworkElement.WidthProperty,8d));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(5,0,0,0)));
            style.Setters.Add(new Setter(Control.TemplateProperty,System.Windows.Markup.XamlReader.Parse(markup)));
            return style;
        }
        internal static Button PlainButton(object content,string name,Action action)
        {
            var button=new Button { Content=content, Background=Brushes.Transparent, BorderThickness=new Thickness(0),
                Padding=new Thickness(0), Cursor=Cursors.Hand, Foreground=Ink("#E2ECFC"),
                HorizontalContentAlignment=HorizontalAlignment.Stretch, VerticalContentAlignment=VerticalAlignment.Center };
            if(plainTemplate==null) plainTemplate=MakeButtonTemplate();
            button.Template=plainTemplate;
            NameFor(button,name); button.Click+=delegate { action(); }; return button;
        }
        private static ControlTemplate MakeButtonTemplate()
        {
            // A plain transparent template keeps the native button's keyboard semantics without a grey hover box.
            var shell=new FrameworkElementFactory(typeof(Border));
            shell.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            shell.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
            shell.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
            shell.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
            shell.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter)); shell.AppendChild(presenter);
            var template=new ControlTemplate(typeof(Button)) { VisualTree=shell };
            var hover=new Trigger { Property=UIElement.IsMouseOverProperty, Value=true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty,Ink("#253752"))); template.Triggers.Add(hover);
            var focus=new Trigger { Property=UIElement.IsKeyboardFocusedProperty, Value=true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty,Ink("#A0C7EE"))); focus.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
            template.Triggers.Add(focus); return template;
        }
        private static Button ActionButton(string label,Action run)
        {
            var b=PlainButton(Words(label,12,"#BAD4EE"),label,run); b.Padding=new Thickness(7,4,7,4);
            b.HorizontalAlignment=HorizontalAlignment.Left; b.VerticalAlignment=VerticalAlignment.Center; return b;
        }
        private static string Stamp(string date, string format)
        {
            DateTimeOffset dt;
            return DateTimeOffset.TryParse(date,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out dt) ?
                dt.ToOffset(TimeSpan.FromHours(8)).ToString(format,CultureInfo.InvariantCulture) : "日期未记";
        }
        private void LayoutPanes()
        {
            narrow=(ActualWidth>1 ? ActualWidth : Width)<660;
            spread.ColumnDefinitions[0].Width=new GridLength(1,GridUnitType.Star);
            spread.ColumnDefinitions[1].Width=narrow ? new GridLength(0) : new GridLength(300);
            Grid.SetColumn(paper,narrow ? 0 : 1);
            mobileSwitch.Visibility=narrow ? Visibility.Visible : Visibility.Collapsed;
            string label=atBook ? "看星空" : "翻日记"; ((TextBlock)mobileSwitch.Content).Text=label; NameFor(mobileSwitch,label);
            paper.Visibility=!narrow || atBook ? Visibility.Visible : Visibility.Collapsed;
            skyPane.Visibility=!narrow || !atBook ? Visibility.Visible : Visibility.Collapsed;
        }
        private void OnDiaryChanged(string owner)
        {
            if (owner==persona.Id && !Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(delegate { if(!closed) Reload(false); }));
        }
        private void OnPermissionChanged()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Action refresh=delegate { if (!closed) { editing=false; Reload(true); } };
            if(Dispatcher.CheckAccess()) refresh(); else Dispatcher.BeginInvoke(DispatcherPriority.Send,refresh);
        }
        private void Reload(bool initial)
        {
            if(service.ActivePersona.Id!=persona.Id) { Close(); return; }
            world=service.GetDiaryWorld(persona.Id); colors=DiarySky.ColorGroups(world.Pages,world.Links);
            if(editing && world.Pages.All(p=>p.Id!=selected)) editing=false;
            var last=world.Visits.LastOrDefault();
            visiting=last==null ? null : last.PageId;
            if (!editing || initial) Render();
        }
        private List<DiaryPage> Matches()
        {
            string query=search.Text.Trim();
            var entries=world.Pages.AsEnumerable();
            if(datePicker.SelectedDate.HasValue) {
                string date=datePicker.SelectedDate.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                entries=entries.Where(p=>Stamp(p.UpdatedAtUtc,"yyyy-MM-dd")==date ||
                    p.Revisions!=null && p.Revisions.Any(r=>Stamp(r.AtUtc,"yyyy-MM-dd")==date));
            }
            if(query.Length>0) {
                var dates=new HashSet<string>(entries.Select(p=>p.Id),StringComparer.Ordinal);
                return CompanionService.RankDiaryPages(world,query,30).Where(p=>dates.Contains(p.Id)).ToList();
            }
            return entries.OrderByDescending(p=>p.UpdatedAtUtc,StringComparer.Ordinal).ThenBy(p=>p.Id,StringComparer.Ordinal).ToList();
        }
        private void Render()
        {
            if(world==null) return;
            var hits=Matches(); int total=Math.Max(1,(hits.Count+DiarySky.PageSize-1)/DiarySky.PageSize);
            page=Math.Max(0,Math.Min(page,total-1));
            earlier.Visibility=later.Visibility=total>1 ? Visibility.Visible : Visibility.Collapsed;
            earlier.IsEnabled=page>0; later.IsEnabled=page+1<total; earlier.Opacity=earlier.IsEnabled ? 1:.35; later.Opacity=later.IsEnabled ? 1:.35;
            var filtered=new HashSet<string>(hits.Select(p=>p.Id),StringComparer.Ordinal);
            int edgeCount=world.Links.Count(e=>filtered.Contains(e.FromId) && filtered.Contains(e.ToId));
            skyCaption.Text=String.Format(CultureInfo.InvariantCulture,"{0} 篇日记　·　{1} 条关联",hits.Count,edgeCount);
            if(total>1) skyCaption.Text+="　"+(page+1)+" / "+total;
            sky.Project(hits.Skip(page*DiarySky.PageSize).Take(DiarySky.PageSize).ToList(),world.Links,colors,selected,visiting);
            contents.Children.Clear(); reading.ScrollToTop();
            var item=world.Pages.FirstOrDefault(p=>p.Id==selected);
            if(relation!=null) {
                relation=world.Links.FirstOrDefault(e=>e.FromId==relation.FromId && e.ToId==relation.ToId && e.Kind==relation.Kind);
                if(relation!=null) { ShowLink(); return; }
            }
            if(selected=="@persona") { Back(); Section("人设恒星"); Paragraph(persona.Prompt); return; }
            if(item!=null) { ShowPage(item); return; }
            selected=null; Section("日记簿");
            if(hits.Count==0) { Paragraph(world.Pages.Count==0 ? "第一篇日记还在未来。她写下的经历，会在这里亮起来。" : "没有找到这条线索。"); return; }
            string previous="";
            foreach(var p in hits.Skip(page*DiarySky.PageSize).Take(DiarySky.PageSize)) {
                string date=Stamp(p.UpdatedAtUtc,"yyyy年 M月d日");
                if(date!=previous) { Subheading(date); previous=date; }
                var column=new StackPanel(); column.Children.Add(Words(p.Title,15,"#E8EDF7"));
                column.Children.Add(Words(DiarySky.KindLabel(p.Kind)+"  ·  "+DiarySky.Band(p.Strength)+" "+p.Strength+"%",11,"#B0C1D8"));
                var chosen=p.Id; var line=PlainButton(column,"翻开日记 · "+p.Title,delegate { Select(chosen); });
                line.Padding=new Thickness(4,6,4,7); contents.Children.Add(line);
            }
            if(total>1) {
                var bar=Actions(); if(page>0) bar.Children.Add(ActionButton("上一页",delegate { Move(-1); }));
                if(page+1<total) bar.Children.Add(ActionButton("下一页",delegate { Move(1); }));
            }
        }
        private void Move(int step) { page+=step; editing=false; relation=null; selected=null; Render(); }
        private void Select(string id)
        {
            editing=false; relation=null; selected=id; atBook=true;
            if(id!=null) {
                int pos=Matches().FindIndex(p=>p.Id==id);
                if(pos<0 && id!="@persona") {
                    search.Clear(); datePicker.SelectedDate=null; selected=id; pos=Matches().FindIndex(p=>p.Id==id);
                }
                if(pos>=0) page=pos/DiarySky.PageSize;
            }
            LayoutPanes(); Render();
        }
        private void OpenLink(DiaryLink link)
        { editing=false; selected=null; relation=link; atBook=true; LayoutPanes(); Render(); }
        private void Back()
        { contents.Children.Add(ActionButton("‹  日记簿",delegate { Select(null); })); }
        private void Section(string value)
        { var t=Words(value,21,"#FBEDD5"); t.Margin=new Thickness(0,4,0,8); contents.Children.Add(t); }
        private void Subheading(string value)
        { var t=Words(value,12,"#A0B8D8"); t.Margin=new Thickness(0,14,0,5); contents.Children.Add(t); }
        private void Paragraph(string value)
        { var t=Words(value,14,"#DCE5F0"); t.LineHeight=23; contents.Children.Add(t); }
        private WrapPanel Actions() { var bar=new WrapPanel { Margin=new Thickness(0,9,0,4) }; contents.Children.Add(bar); return bar; }
        private void ShowPage(DiaryPage item)
        {
            Back(); Subheading(Stamp(item.UpdatedAtUtc,"yyyy年 M月d日")+"　/　"+DiarySky.KindLabel(item.Kind));
            Section(item.Title); Paragraph(item.Text);
            Subheading(DiarySky.Band(item.Strength)+"　"+item.Strength+"%"+(String.IsNullOrWhiteSpace(item.State) ? "" : "　·　"+item.State));
            if(!String.IsNullOrWhiteSpace(item.Reason)) Paragraph(item.Reason);
            var nearby=world.Links.Where(e=>e.FromId==item.Id || e.ToId==item.Id).ToList();
            if(nearby.Count>0) Subheading("连着的经历");
            foreach(var e in nearby) {
                var other=world.Pages.FirstOrDefault(p=>p.Id==(e.FromId==item.Id ? e.ToId:e.FromId));
                if(other!=null) { var edge=e; contents.Children.Add(ActionButton("↗  "+other.Title,delegate { OpenLink(edge); })); }
            }
            var evidence=service.GetDiaryEvidence(persona.Id,item.Id);
            if(evidence.Count>0) {
                Subheading(evidence.All(e=>e.Id.StartsWith("c",StringComparison.Ordinal)) ? "手记更正" : "当时的聊天");
                foreach(var e in evidence) Quote(e);
            }
            if(item.Revisions!=null && item.Revisions.Count>0) {
                var history=new Expander { Header=Words("以前的写法",12,"#A9BCD8"), Margin=new Thickness(0,12,0,0), Foreground=Ink("#BDCCE1") };
                var old=new StackPanel();
                foreach(var r in item.Revisions) {
                    old.Children.Add(Words(Stamp(r.AtUtc,"yyyy-MM-dd")+"　"+r.Strength+"%",11,"#A3B6CF"));
                    old.Children.Add(Words(r.Text,13,"#D0DCEC"));
                }
                history.Content=old; contents.Children.Add(history);
            }
            var visit=world.Visits.LastOrDefault(v=>v.PageId==item.Id);
            if(visit!=null) Subheading("最近探访　"+Stamp(visit.AtUtc,"M月d日 HH:mm")+"　"+visit.Kind);
            var bar=Actions();
            bar.Children.Add(ActionButton("更正这一页",delegate { Edit(item,false); }));
            bar.Children.Add(ActionButton("忘记这一页",delegate { Edit(item,true); }));
        }
        private void ShowLink()
        {
            Back(); Section("两页之间");
            foreach(var p in world.Pages.Where(p=>p.Id==relation.FromId || p.Id==relation.ToId)) {
                var id=p.Id; contents.Children.Add(ActionButton(p.Title,delegate { Select(id); }));
            }
            if(!String.IsNullOrWhiteSpace(relation.Reason)) { Subheading("为什么相连"); Paragraph(relation.Reason); }
            var wanted=new HashSet<string>(relation.EvidenceIds ?? new List<string>(),StringComparer.Ordinal);
            var found=service.GetDiaryEvidence(persona.Id,relation.FromId).Concat(service.GetDiaryEvidence(persona.Id,relation.ToId))
                .Where(q=>wanted.Contains(q.Id)).GroupBy(q=>q.Id).Select(g=>g.First()).OrderBy(q=>q.AtUtc,StringComparer.Ordinal).ToList();
            if(found.Count>0) { Subheading("连线的出处"); foreach(var e in found) Quote(e); }
        }
        private void Quote(DiaryEvidence evidence)
        {
            bool correction=evidence.Id.StartsWith("c",StringComparison.Ordinal);
            string who=correction ? "你在日记中写下" : evidence.Role=="user" ? "你":persona.Name;
            var group=new StackPanel(); group.Children.Add(Words(who+"　"+Stamp(evidence.AtUtc,"M月d日 HH:mm"),11,"#AAC3DE"));
            group.Children.Add(Words(evidence.Text,13,"#DEE8F6"));
            if(correction) { contents.Children.Add(group); return; }
            var link=PlainButton(group,"回到原话 · "+evidence.Text,delegate {
                if(locate(evidence.Id)) Close(); else { Reload(true); Subheading("这条原话目前无法查看。"); }
            });
            link.Padding=new Thickness(9,5,3,6); link.BorderThickness=new Thickness(2,0,0,0); link.BorderBrush=Ink("#688AB1");
            link.Margin=new Thickness(1,3,0,5); link.ToolTip="回到聊天里的这一句"; contents.Children.Add(link);
        }
        private void Edit(DiaryPage item,bool forget)
        {
            editRevision=world.Revision; editing=true; contents.Children.Clear(); Section(forget ? "忘记这一页？" : "更正日记");
            if(forget) {
                Paragraph("「"+item.Title+"」将从日记和星图移除。");
                var choices=Actions();
                choices.Children.Add(ActionButton("保留",delegate { Select(item.Id); }));
                choices.Children.Add(ActionButton("确认忘记",delegate {
                    bool ok=service.ForgetDiaryPage(persona.Id,item.Id,editRevision); FinishedEdit(ok,null);
                }));
                return;
            }
            var title=Editor(item.Title,"日记标题",false); var body=Editor(item.Text,"日记正文",true);
            contents.Children.Add(title); contents.Children.Add(body);
            var act=Actions(); act.Children.Add(ActionButton("取消",delegate { Select(item.Id); }));
            act.Children.Add(ActionButton("保存更正",delegate {
                if(String.IsNullOrWhiteSpace(title.Text) || String.IsNullOrWhiteSpace(body.Text)) return;
                FinishedEdit(service.EditDiaryPage(persona.Id,item.Id,title.Text,body.Text,editRevision),item.Id);
            })); body.Focus();
        }
        private void FinishedEdit(bool ok,string id)
        {
            editing=false; selected=id; Reload(true); if(!ok) Subheading("这一页已经有了变化，请按新内容核对。");
        }
        private static TextBox Editor(string value,string label,bool multiline)
        {
            var t=new TextBox { Text=value, AcceptsReturn=multiline, MinHeight=multiline ? 100:28, MaxLength=multiline ? 1600:120,
                TextWrapping=TextWrapping.Wrap, Background=Ink("#1F304B"), Foreground=Ink("#F0F3FA"), CaretBrush=Brushes.White,
                Padding=new Thickness(6), BorderBrush=Ink("#5C7697"), Margin=new Thickness(0,4,0,4) };
            NameFor(t,label); return t;
        }
    }
}
