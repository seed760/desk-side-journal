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
        private readonly Action<string> openPost;
        private readonly Border paper = new Border();
        private readonly Grid field = new Grid();
        private readonly StackPanel contents = new StackPanel();
        private readonly ScrollViewer reading = new ScrollViewer();
        private readonly TextBox search = new TextBox();
        private readonly StackPanel filters = new StackPanel();
        private readonly DatePicker datePicker = new DatePicker();
        private readonly TextBlock count = Words("",11,"#94AAC8");
        private readonly DiarySky sky;
        private readonly Button searchToggle, labelToggle, backToList;
        private DiaryWorldSnapshot world;
        private DiaryWorldSnapshot searchedWorld;
        private List<DiaryPage> matched, projected;
        private string searchedText;
        private DateTime? searchedDate;
        private Dictionary<string,int> colors;
        private string selected, visiting;
        private DiaryLink relation;
        private int page;
        private const int ListPageSize = 12;
        private bool panelOpen, editing, resettingFilters, closed;
        private long editRevision;
        internal string PersonaId { get { return persona.Id; } }

        internal DiaryWorldWindow(CompanionService service, PersonaProfile owner, Func<string,bool> locate, Action<string> openPost = null)
        {
            this.service=service; this.persona=owner; this.locate=locate; this.openPost=openPost;
            Title="她的世界"; Icon=Art.Portrait; Background=Ink("#090F20");
            var area=SystemParameters.WorkArea;
            Width=Math.Min(1000,area.Width); Height=Math.Min(660,area.Height);
            MinWidth=Math.Min(350,area.Width); MinHeight=Math.Min(360,area.Height);
            WindowStartupLocation=WindowStartupLocation.CenterOwner; ShowInTaskbar=false; UseLayoutRounding=true;
            WindowStyle=WindowStyle.None;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this,new System.Windows.Shell.WindowChrome {
                GlassFrameThickness=new Thickness(0), ResizeBorderThickness=new Thickness(6),
                CaptionHeight=54, CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false });
            FontFamily=Paper.Face; Foreground=Ink("#E8EEFA"); Language=System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");

            sky=new DiarySky(Select,OpenLink); field.Children.Add(sky); Content=field;
            var heading=new Grid { Margin=new Thickness(26,16,18,0), VerticalAlignment=VerticalAlignment.Top };
            heading.ColumnDefinitions.Add(new ColumnDefinition());
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            var name=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center, IsHitTestVisible=false };
            // A small orbit seal sets off the book title and leaves the view of the sky uninterrupted.
            var seal=new Grid { Width=35,Height=35, Margin=new Thickness(0,0,11,0) };
            seal.Children.Add(Glyph("M18,3 A15,15 0 1 1 17.9,3 M5,26 C-1,26 2,17 14,11 C26,5 36,6 33,11 C29,18 14,26 5,26",32,"#A4B8D1",.86));
            seal.Children.Add(Glyph("M17,9 Q17,15 23,17 Q17,18 17,25 Q16,19 11,17 Q16,15 17,9 Z",13,"#F8D69A",.8,true));
            name.Children.Add(seal);
            var title=Words(Title,30,"#F4F2EF"); title.FontFamily=Paper.TitleFace;
            title.VerticalAlignment=VerticalAlignment.Center; name.Children.Add(title); heading.Children.Add(name);
            var tools=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(tools,true);
            searchToggle=ToolButton("查找日记","M15,9 A6,6 0 1 1 3,9 A6,6 0 1 1 15,9 M13.5,13.5 L20,20",ToggleSearch);
            labelToggle=ToolButton("显示星名",EyeOff,delegate { sky.ShowLabels=!sky.ShowLabels; UpdateTools(); });
            tools.Children.Add(searchToggle); tools.Children.Add(labelToggle);
            var close=ToolButton("关闭她的世界","M5,5 L17,17 M17,5 L5,17",Close);
            close.Margin=new Thickness(13,0,0,0); tools.Children.Add(close);
            Grid.SetColumn(tools,1); heading.Children.Add(tools); field.Children.Add(heading);

            paper.Background=Ink("#F3142038"); paper.BorderBrush=Ink("#70597698"); paper.BorderThickness=new Thickness(1);
            paper.CornerRadius=new CornerRadius(16); paper.Padding=new Thickness(17,13,15,13);
            paper.HorizontalAlignment=HorizontalAlignment.Right; paper.VerticalAlignment=VerticalAlignment.Top;
            var book=new Grid();
            book.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            book.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            book.RowDefinitions.Add(new RowDefinition { Height=new GridLength(1,GridUnitType.Star) });
            var top=new DockPanel();
            var dismiss=ToolButton("收起日记","M5,5 L17,17 M17,5 L5,17",CloseDrawer);
            dismiss.Width=26; dismiss.Height=26; dismiss.Padding=new Thickness(6); dismiss.Margin=new Thickness(4,0,0,0);
            DockPanel.SetDock(dismiss,Dock.Right); top.Children.Add(dismiss);
            var navigation=new Grid();
            count.Margin=new Thickness(1,2,0,1); count.VerticalAlignment=VerticalAlignment.Center; navigation.Children.Add(count);
            backToList=ActionButton("‹  日记簿",delegate { Select(null); }); navigation.Children.Add(backToList);
            top.Children.Add(navigation); book.Children.Add(top);
            var searchArea=new DockPanel();
            var calendar=ActionButton("按日期",delegate {
                if(datePicker.Visibility==Visibility.Visible) { datePicker.SelectedDate=null; datePicker.Visibility=Visibility.Collapsed; }
                else { datePicker.Visibility=Visibility.Visible; datePicker.IsDropDownOpen=true; }
            });
            DockPanel.SetDock(calendar,Dock.Right); searchArea.Children.Add(calendar);
            var searchBox=new Grid();
            search.Background=Ink("#162640"); search.BorderThickness=new Thickness(1);
            search.BorderBrush=Ink("#465E80"); search.Foreground=Ink("#EEF5FF"); search.CaretBrush=Ink("#D5ECFF");
            search.FontFamily=Paper.Face; search.Padding=new Thickness(7,5,4,5); search.FontSize=14; search.MaxLength=500; NameFor(search,"查找日记");
            var hint=Words("查找日记",13,"#9CADC5"); hint.Margin=new Thickness(8,5,0,4); hint.IsHitTestVisible=false;
            searchBox.Children.Add(search); searchBox.Children.Add(hint); searchArea.Children.Add(searchBox);
            filters.Margin=new Thickness(0,9,0,6); filters.Children.Add(searchArea); filters.Children.Add(datePicker);
            datePicker.Visibility=Visibility.Collapsed; datePicker.Margin=new Thickness(0,6,0,0); NameFor(datePicker,"按北京日期翻日记");
            Grid.SetRow(filters,1); book.Children.Add(filters);
            reading.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; reading.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            reading.Resources[typeof(ScrollBar)]=NightScrollBar(); reading.Content=contents; Grid.SetRow(reading,2); book.Children.Add(reading);
            paper.Child=book; field.Children.Add(paper);
            datePicker.SelectedDateChanged+=delegate { if (!resettingFilters) ChangedFilter(); };
            search.TextChanged+=delegate {
                hint.Visibility=search.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
                if (!resettingFilters) ChangedFilter();
            };
            field.SizeChanged+=delegate { LayoutDrawer(); };
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Escape) { e.Handled=true; if(editing) Select(selected); else if(panelOpen) CloseDrawer(); else Close(); }
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) { e.Handled=true; OpenSearch(); }
            };
            service.DiaryWorldChanged+=OnDiaryChanged; service.Zhihu.Changed+=OnPermissionChanged;
            Activated+=delegate { if (service.ActivePersona.Id!=persona.Id) Close(); };
            Closed+=delegate { closed=true; service.DiaryWorldChanged-=OnDiaryChanged; service.Zhihu.Changed-=OnPermissionChanged; };
            LayoutDrawer(); Reload(true);
        }

        private const string Eye="M1,11 Q6,3 11,4 Q17,3 22,11 Q16,19 11,18 Q5,18 1,11 Z M14,11 A3,3 0 1 1 8,11 A3,3 0 1 1 14,11";
        private const string EyeOff="M2,10 Q4,7 7,5 M10,4 Q17,3 22,11 Q20,14 18,15 M15,17 Q8,21 1,11 M12,8 Q15,8 15,12 M2,2 L21,21";
        private static System.Windows.Shapes.Path Glyph(string data,double size,string colour,double stroke,bool fill=false)
        {
            return new System.Windows.Shapes.Path { Data=Geometry.Parse(data), Width=size,Height=size,Stretch=Stretch.Uniform,
                Stroke=Ink(colour),Fill=fill ? Ink(colour):null,StrokeThickness=stroke,StrokeStartLineCap=PenLineCap.Round,
                StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round, HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
        }
        private static Button ToolButton(string name,string icon,Action action)
        {
            var button=PlainButton(Glyph(icon,17,"#DDE9FA",1.35),name,action);
            button.ToolTip=name; button.Width=35; button.Height=35; button.Margin=new Thickness(5,0,0,0);
            button.Padding=new Thickness(7); button.Background=Ink("#A317243B"); button.BorderBrush=Ink("#684A627F");
            button.BorderThickness=new Thickness(1); return button;
        }
        private void UpdateTools()
        {
            bool listing=panelOpen && selected==null && relation==null;
            searchToggle.Background=Ink(listing ? "#344665":"#A317243B");
            string label=sky.ShowLabels ? "隐藏星名":"显示星名";
            if (!Equals(labelToggle.ToolTip,label)) {
                NameFor(labelToggle,label); labelToggle.ToolTip=label; labelToggle.Background=Ink(sky.ShowLabels ? "#344665":"#A317243B");
                labelToggle.Content=Glyph(sky.ShowLabels ? Eye:EyeOff,17,"#DDE9FA",1.35);
            }
        }
        private void LayoutDrawer()
        {
            double width=field.ActualWidth>0 ? field.ActualWidth : Width;
            double height=field.ActualHeight>0 ? field.ActualHeight : Height;
            double side=width<460 ? 10:20;
            paper.Margin=new Thickness(side,68,side,side);
            paper.Width=Math.Min(338,Math.Max(30,width-side*2)); paper.MaxHeight=Math.Max(40,height-68-side);
        }
        private void ToggleSearch()
        {
            if(panelOpen && selected==null && relation==null) CloseDrawer();
            else OpenSearch();
        }
        private void OpenSearch()
        {
            editing=false; selected=null; relation=null; panelOpen=true; Render();
            search.Focus(); search.SelectAll();
        }
        private void CloseDrawer()
        {
            editing=false; panelOpen=false; selected=null; relation=null; page=0;
            resettingFilters=true; search.Clear(); datePicker.SelectedDate=null; datePicker.Visibility=Visibility.Collapsed; resettingFilters=false;
            Render(); searchToggle.Focus();
        }
        private void ChangedFilter()
        {
            editing=false; relation=null; selected=null; page=0; Render();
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
                TextWrapping=TextWrapping.Wrap, FontFamily=Paper.Face };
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
            shell.SetValue(Border.CornerRadiusProperty,new CornerRadius(9));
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
            world=service.GetDiaryLibrary(persona.Id); colors=DiarySky.ColorGroups(world.Pages,world.Links);
            if(editing && world.Pages.All(p=>p.Id!=selected)) editing=false;
            var last=world.Visits.LastOrDefault();
            visiting=last==null ? null : last.PageId;
            if (!editing || initial) Render();
        }
        private List<DiaryPage> Matches()
        {
            string query=search.Text.Trim();
            if(searchedWorld==world && searchedText==query && searchedDate==datePicker.SelectedDate) return matched;
            searchedWorld=world; searchedText=query; searchedDate=datePicker.SelectedDate;
            var entries=world.Pages.AsEnumerable();
            if(datePicker.SelectedDate.HasValue) {
                string date=datePicker.SelectedDate.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                entries=entries.Where(p=>Stamp(p.UpdatedAtUtc,"yyyy-MM-dd")==date ||
                    p.Revisions!=null && p.Revisions.Any(r=>Stamp(r.AtUtc,"yyyy-MM-dd")==date));
            }
            if(query.Length>0) {
                var scope=world;
                if(searchedDate.HasValue) {
                    var pages=entries.ToList();
                    var ids=new HashSet<string>(pages.Select(p=>p.Id),StringComparer.Ordinal);
                    scope=new DiaryWorldSnapshot {Pages=pages,Links=world.Links.Where(e=>ids.Contains(e.FromId) && ids.Contains(e.ToId)).ToList()};
                }
                matched=CompanionService.RankDiaryPages(scope,query);
            } else matched=entries.OrderByDescending(p=>p.UpdatedAtUtc,StringComparer.Ordinal).ThenBy(p=>p.Id,StringComparer.Ordinal).ToList();
            return matched;
        }
        private void Render()
        {
            if(world==null) return;
            var hits=Matches(); int total=Math.Max(1,(hits.Count+ListPageSize-1)/ListPageSize);
            page=Math.Max(0,Math.Min(page,total-1));
            var item=world.Pages.FirstOrDefault(p=>p.Id==selected);
            if(item==null && selected!="@persona") selected=null;
            if(relation!=null) relation=world.Links.FirstOrDefault(e=>e.FromId==relation.FromId && e.ToId==relation.ToId && e.Kind==relation.Kind);
            if (projected!=hits) {
                sky.Project(hits,world.Links,colors,selected,visiting);
                projected=hits;
            } else sky.SelectStar(selected);
            paper.Visibility=panelOpen ? Visibility.Visible : Visibility.Collapsed;
            bool listing=selected==null && relation==null;
            filters.Visibility=listing ? Visibility.Visible : Visibility.Collapsed;
            count.Text=hits.Count+" 篇笔记"+(total>1 ? "　·　"+(page+1)+" / "+total:"");
            count.Visibility=listing ? Visibility.Visible : Visibility.Collapsed;
            backToList.Visibility=listing ? Visibility.Collapsed : Visibility.Visible;
            UpdateTools();
            contents.Children.Clear(); reading.ScrollToTop();
            if(!panelOpen) return;
            if(relation!=null) { ShowLink(); return; }
            if(selected=="@persona") { Section("人设恒星"); Paragraph(persona.Prompt); return; }
            if(item!=null) { ShowPage(item); return; }
            selected=null;
            if(hits.Count==0) { Paragraph(world.Pages.Count==0 ? "第一篇日记还在未来。她写下的经历，会在这里亮起来。" : "没有找到这条线索。"); return; }
            string previous="";
            foreach(var p in hits.Skip(page*ListPageSize).Take(ListPageSize)) {
                string date=Stamp(p.UpdatedAtUtc,"yyyy年 M月d日");
                if(date!=previous) { Subheading(date); previous=date; }
                var column=new StackPanel(); column.Children.Add(Words(p.Title,15,"#E8EDF7"));
                column.Children.Add(Words(p.NotebookSource==null ? DiarySky.KindLabel(p.Kind)+"  ·  "+DiarySky.Band(p.Strength)+" "+p.Strength+"%" : "旧手记  ·  "+p.State,11,"#B0C1D8"));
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
            editing=false; relation=null; selected=id; panelOpen=true;
            if(id!=null) {
                int pos=Matches().FindIndex(p=>p.Id==id);
                if(pos<0 && id!="@persona") {
                    resettingFilters=true; search.Clear(); datePicker.SelectedDate=null; resettingFilters=false;
                    pos=Matches().FindIndex(p=>p.Id==id);
                }
                if(pos>=0) page=pos/ListPageSize;
            }
            Render();
        }
        private void OpenLink(DiaryLink link)
        { editing=false; selected=null; relation=link; panelOpen=true; Render(); }
        private void Section(string value)
        { var t=Words(value,22,"#FBEDD5"); t.FontFamily=Paper.TitleFace; t.Margin=new Thickness(0,4,0,8); contents.Children.Add(t); }
        private void Subheading(string value)
        { var t=Words(value,12,"#A0B8D8"); t.Margin=new Thickness(0,14,0,5); contents.Children.Add(t); }
        private void Paragraph(string value)
        { var t=Words(value,14,"#DCE5F0"); t.LineHeight=23; contents.Children.Add(t); }
        private WrapPanel Actions() { var bar=new WrapPanel { Margin=new Thickness(0,9,0,4) }; contents.Children.Add(bar); return bar; }
        private void ShowPage(DiaryPage item)
        {
            if(item.NotebookSource!=null) { ShowNotebookPage(item); return; }
            Subheading(Stamp(item.UpdatedAtUtc,"yyyy年 M月d日")+"　/　"+DiarySky.KindLabel(item.Kind));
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
        private void ShowNotebookPage(DiaryPage item)
        {
            var note=item.NotebookSource;
            Subheading(Stamp(item.UpdatedAtUtc,"yyyy年 M月d日")+"　/　旧手记");
            Section(item.Title); Paragraph(item.Text); Subheading(item.State);
            if(!String.IsNullOrWhiteSpace(note.Source)) { Subheading("记录来源"); Paragraph(note.Source); }
            if(!String.IsNullOrWhiteSpace(note.LearnedWith)) { Subheading("整理时使用"); Paragraph(note.LearnedWith); }
            if(note.Evidence!=null && note.Evidence.Length>0) {
                Subheading("当时保存的摘录");
                foreach(string excerpt in note.Evidence) Paragraph(excerpt);
            }
            if(openPost!=null && ZhihuOfficialClient.IsPostUrl(note.Url)) {
                contents.Children.Add(ActionButton("打开原帖 ↗",delegate {
                    var url=service.NotebookPostUrl(persona.Id,item);
                    if(url!=null) openPost(url);
                    else Reload(true);
                }));
            }
            var bar=Actions();
            bar.Children.Add(ActionButton(note.Pinned ? "取消固定":"固定笔记",delegate {
                FinishedEdit(service.SetNotebookPinned(persona.Id,item,!note.Pinned),item.Id);
            }));
            bar.Children.Add(ActionButton("更正这一页",delegate { Edit(item,false); }));
            bar.Children.Add(ActionButton("忘记这一页",delegate { Edit(item,true); }));
        }
        private void ShowLink()
        {
            Section("两页之间");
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
                    bool ok=item.NotebookSource!=null ? service.ChangeNotebookNote(persona.Id,item,null,null) : service.ForgetDiaryPage(persona.Id,item.Id,editRevision); FinishedEdit(ok,null);
                }));
                return;
            }
            var title=Editor(item.Title,"日记标题",false); var body=Editor(item.Text,"日记正文",true);
            if(item.NotebookSource!=null) body.MaxLength=CompanionService.MaxMemoryText;
            contents.Children.Add(title); contents.Children.Add(body);
            var act=Actions(); act.Children.Add(ActionButton("取消",delegate { Select(item.Id); }));
            act.Children.Add(ActionButton("保存更正",delegate {
                if(String.IsNullOrWhiteSpace(title.Text) || String.IsNullOrWhiteSpace(body.Text)) return;
                bool ok=item.NotebookSource!=null ? service.ChangeNotebookNote(persona.Id,item,title.Text,body.Text) : service.EditDiaryPage(persona.Id,item.Id,title.Text,body.Text,editRevision);
                FinishedEdit(ok,item.Id);
            })); body.Focus();
        }
        private void FinishedEdit(bool ok,string id)
        {
            editing=false; selected=id; if(ok && id==null) { CloseDrawer(); Reload(true); return; } Reload(true); if(!ok) Subheading("这一页已经有了变化，请按新内容核对。");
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
