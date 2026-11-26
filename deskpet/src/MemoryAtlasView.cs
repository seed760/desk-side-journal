using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZhihuPet
{
    internal sealed class MemoryAtlasView : StackPanel
    {
        private const int PageSize = 4;
        private static readonly MemoryKind[] Categories = { MemoryKind.Interest, MemoryKind.Shared, MemoryKind.Reading, MemoryKind.Letter };
        private static readonly Brush[] Colors = { Paper.ColorOf("#FFE5A6"), Paper.ColorOf("#95E2D5"), Paper.ColorOf("#FFBDA9"),
            Paper.ColorOf("#A9D7FF"), Paper.ColorOf("#E4C3FF") };
        private static readonly Point[] Positions = { new Point(.20,.20), new Point(.79,.15), new Point(.82,.68), new Point(.17,.70) };
        private static readonly Geometry Star = Geometry.Parse("M 8,0 Q 9,6 16,8 Q 9,9 8,16 Q 7,10 0,8 Q 7,7 8,0 Z");
        private readonly CompanionService service;
        private readonly Action openPersona;
        private readonly string personaId, personaName;
        private readonly TextBlock summary = Paper.Text("", 12, Paper.Soft);
        private readonly Canvas sky = new Canvas { Height = 146, ClipToBounds = true };
        private readonly StackPanel detail = new StackPanel();
        private readonly ComboBox filter = Paper.Choice();
        private readonly TextBlock paging = Paper.Text("", 12, Paper.Soft);
        private readonly Button previous, next;
        private List<MemoryNode> nodes, shown;
        private MemoryNode selected;
        private int page;

        internal MemoryAtlasView(CompanionService service, Action openPersona)
        {
            this.service = service; this.openPersona = openPersona;
            var persona = service.ActivePersona; personaId = persona.Id; personaName = persona.Name;
            var header = new DockPanel();
            var refresh = SmallButton("刷新星图", delegate { Reload(selected.Id); });
            DockPanel.SetDock(refresh, Dock.Right); header.Children.Add(refresh);
            header.Children.Add(summary); header.Margin = new Thickness(0,0,0,6); Children.Add(header);

            var night = new LinearGradientBrush(Color.FromRgb(35,55,81), Color.FromRgb(54,76,102), 18);
            Children.Add(Paper.Card(sky, new Thickness(2), night, night, 12));
            var controls = new DockPanel { Margin = new Thickness(0,6,0,8) };
            var pager = new StackPanel { Orientation = Orientation.Horizontal };
            previous = SmallButton("‹", delegate { MovePage(-1); }); SetName(previous, "上一页星点");
            next = SmallButton("›", delegate { MovePage(1); }); SetName(next, "下一页星点");
            paging.Margin = new Thickness(5,0,5,0);
            pager.Children.Add(previous); pager.Children.Add(paging); pager.Children.Add(next);
            DockPanel.SetDock(pager, Dock.Right); controls.Children.Add(pager);
            filter.HorizontalAlignment = HorizontalAlignment.Left; SetName(filter, "筛选记忆分类");
            filter.Items.Add("全部星点"); foreach (var kind in Categories) filter.Items.Add(Label(kind));
            filter.SelectedIndex = 0; controls.Children.Add(filter); Children.Add(controls);
            Children.Add(Paper.Card(detail, new Thickness(12,9,12,9), Paper.Muted, Paper.Line, 10));
            filter.SelectionChanged += delegate { page = 0; Project(true); };
            sky.SizeChanged += delegate { DrawSky(); };
            Loaded += delegate { service.MemoriesLearned += OnMemoriesLearned; };
            Unloaded += delegate { service.MemoriesLearned -= OnMemoriesLearned; };
            Reload(null);
        }
        private void OnMemoriesLearned(string owner)
        {
            if (owner != personaId || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                // Preserve the draft of a correction being typed; saving/cancelling refreshes it.
                if (IsLoaded && !detail.Children.OfType<TextBox>().Any()) Reload(selected.Id);
            }));
        }

        private static string Label(MemoryKind kind)
        {
            switch (kind)
            {
                case MemoryKind.Interest: return "兴趣";
                case MemoryKind.Shared: return "相处回忆";
                case MemoryKind.Reading: return "阅读手记";
                case MemoryKind.Letter: return "知乎娘来信";
                default: return "人设";
            }
        }
        private static string NodeLabel(MemoryNode node)
        {
            if (CompanionService.IsInteractionPreference(node)) return "相处偏好";
            return node.LearningKind == "focus" ? "近期关注" : Label(node.Kind);
        }
        private static MemoryKind DisplayCategory(MemoryNode node)
        { return CompanionService.IsInteractionPreference(node) ? MemoryKind.Shared : node.Kind; }
        private static string OneLine(string value)
        { return String.Join(" ", (value ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries)); }
        private static void SetName(DependencyObject element, string text)
        { AutomationProperties.SetName(element, text); }
        private static Button SmallButton(string label, Action action)
        {
            var b = Paper.Button(label, action); b.MinHeight = 27; b.Padding = new Thickness(7,2,7,2);
            SetName(b, label); return b;
        }
        private void Reload(string selectId)
        {
            nodes = service.GetMemoryNodes(personaId);
            selected = nodes.FirstOrDefault(x => x.Id == selectId) ?? nodes.First(x => x.Kind == MemoryKind.Identity);
            summary.Text = personaName + "  ·  1 个常驻人设，" + (nodes.Count - 1) + " 段长期记忆";
            Project(false);
        }
        private void Project(bool selectFirst)
        {
            var remaining = nodes.Where(x => x.Kind != MemoryKind.Identity).OrderByDescending(x => x.UpdatedUtc).ToList();
            if (filter.SelectedIndex > 0)
                shown = remaining.Where(x => DisplayCategory(x) == Categories[filter.SelectedIndex-1]).ToList();
            else
            {
                // In the overview each kind gets a place before any kind gets a second star.
                var groups = Categories.Select(k => new Queue<MemoryNode>(remaining.Where(x => DisplayCategory(x) == k))).ToArray();
                shown = new List<MemoryNode>();
                while (groups.Any(g => g.Count > 0))
                    foreach (var group in groups.Where(g => g.Count > 0)) shown.Add(group.Dequeue());
            }
            int pages = Math.Max(1, (shown.Count + PageSize - 1) / PageSize);
            int index = shown.FindIndex(x => x.Id == selected.Id);
            if (!selectFirst && index >= 0) page = index / PageSize;
            page = Math.Min(page, pages-1);
            if (selectFirst || (selected.Kind != MemoryKind.Identity && index < 0))
                selected = shown.Skip(page * PageSize).FirstOrDefault() ?? nodes.First(x => x.Kind == MemoryKind.Identity);
            var visible = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            previous.Visibility = paging.Visibility = next.Visibility = visible;
            previous.IsEnabled = page > 0; next.IsEnabled = page + 1 < pages;
            paging.Text = (page+1) + " / " + pages;
            DrawSky(); ShowDetail();
        }
        private void MovePage(int step) { page += step; Project(true); }

        private void DrawSky()
        {
            if (nodes == null || sky.ActualWidth <= 0) return;
            sky.Children.Clear();
            double width = sky.ActualWidth, height = sky.Height;
            var identity = nodes.First(x => x.Kind == MemoryKind.Identity);
            var center = new Point(width * .5, height * .43);
            var ring = new Ellipse { Width = width*.78, Height = height*.59, Stroke = Paper.ColorOf("#567089"),
                StrokeDashArray = new DoubleCollection {1,5}, IsHitTestVisible = false };
            Canvas.SetLeft(ring, width*.11); Canvas.SetTop(ring, height*.20); sky.Children.Add(ring);
            var visible = shown.Skip(page * PageSize).Take(PageSize).ToList();
            for (int i = 0; i < visible.Count; i++)
            {
                var p = Positions[i];
                var target = new Point(width*p.X, height*p.Y);
                var edge = new Line { X1 = center.X, Y1 = center.Y, X2 = target.X, Y2 = target.Y,
                    Stroke = Paper.ColorOf("#839AAD"), StrokeThickness = 1, IsHitTestVisible = false };
                if (!visible[i].Pinned) edge.StrokeDashArray = new DoubleCollection {3,4};
                sky.Children.Add(edge);
                AddStar(visible[i], target, Math.Min(142, width*.29));
            }
            AddStar(identity, center, Math.Min(124, width*.245));
            if (visible.Count == 0)
            {
                string hint = filter.SelectedIndex == 0 ? "聊过的兴趣和经历，会慢慢变成星点。" : "这个分类还没有记忆。";
                var label = Paper.Text(hint, 12, Paper.ColorOf("#D3E1E8")); label.Width = width-12;
                label.TextAlignment = TextAlignment.Center; Canvas.SetLeft(label,6); Canvas.SetTop(label,height*.77); sky.Children.Add(label);
            }
        }
        private void AddStar(MemoryNode node, Point center, double maxWidth)
        {
            bool identity = node.Kind == MemoryKind.Identity, current = selected.Id == node.Id;
            var b = SmallButton("", delegate { selected = node; DrawSky(); ShowDetail();
                var active = sky.Children.OfType<Button>().FirstOrDefault(x => Equals(x.Tag, node.Id));
                if (active != null) active.Focus();
            });
            string title = identity ? "我是谁" : String.IsNullOrWhiteSpace(node.Topic) ? OneLine(node.Text) : node.Topic;
            b.Tag = node.Id; b.Width = maxWidth; b.MinHeight = 44; b.Padding = new Thickness(0); b.Background = Brushes.Transparent;
            b.BorderBrush = Brushes.Transparent; b.BorderThickness = new Thickness(0);
            SetName(b, "星点 · " + NodeLabel(node) + " · " + title);
            AutomationProperties.SetItemStatus(b, current ? "已选中" : ""); b.ToolTip = identity ? personaName + "的人设" : title;
            var stack = new StackPanel { Width = maxWidth };
            Brush color = Colors[identity ? 0 : 1 + Array.IndexOf(Categories,DisplayCategory(node))];
            var dot = new Grid { Width = 24, Height = 24 };
            if (current) dot.Children.Add(new Ellipse { Stroke = color, StrokeThickness = 1, Margin = new Thickness(.5) });
            double size = identity ? 15 : 7 + 7*node.Strength;
            dot.Children.Add(new Path { Data = Star, Width = size, Height = size, Stretch = Stretch.Fill, Fill = color,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(dot);
            var caption = Paper.Text(title, identity ? 13 : 12, color, current);
            caption.TextWrapping = TextWrapping.NoWrap; caption.TextTrimming = TextTrimming.CharacterEllipsis; caption.TextAlignment = TextAlignment.Center;
            stack.Children.Add(caption);
            var category = Paper.Text(identity ? "常驻人设" : NodeLabel(node), 10, Paper.ColorOf("#DFE8EE"));
            category.TextAlignment = TextAlignment.Center; stack.Children.Add(category); b.Content = stack;
            Canvas.SetLeft(b, center.X-maxWidth/2); Canvas.SetTop(b, center.Y-12); sky.Children.Add(b);
        }

        private void ShowDetail()
        {
            detail.Children.Clear();
            var node = selected;
            var meta = node.Kind == MemoryKind.Identity ? "常驻 · 每次聊天都会想起" :
                (node.Pinned ? "已固定 · 长期保留" : "记忆强度 " + node.Strength.ToString("P0")) +
                "  ·  " + node.UpdatedUtc.ToLocalTime().ToString("MM.dd");
            var heading = new WrapPanel();
            var kind = Paper.Text(NodeLabel(node), 15, Paper.Ink, true); kind.Margin = new Thickness(0,0,9,1); heading.Children.Add(kind);
            heading.Children.Add(Paper.Text(meta, 11, Paper.Soft)); detail.Children.Add(heading);
            string body = node.Text;
            if (node.Kind == MemoryKind.Identity)
            {
                string paragraph = body.Split(new[]{'\n','\r'}, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim()).FirstOrDefault(s => s.Length > 0 && !s.StartsWith("#"));
                body = paragraph ?? OneLine(body);
                if (body.Length > 110) body = body.Substring(0,110) + "…";
            }
            var content = Paper.Text(body,13,Paper.Ink); content.Margin = new Thickness(0,5,0,5); detail.Children.Add(content);
            if (node.Kind == MemoryKind.Identity)
            { var edit = SmallButton("查看或编辑人设", openPersona); edit.HorizontalAlignment = HorizontalAlignment.Left; detail.Children.Add(edit); return; }
            if (!String.IsNullOrWhiteSpace(node.Source)) detail.Children.Add(Paper.Text("来源 · " + node.Source +
                (String.IsNullOrWhiteSpace(node.LearnedWith) ? "" : "  ·  " + node.LearnedWith), 11, Paper.Soft));
            if (node.Evidence != null && node.Evidence.Length > 0)
            {
                var excerpts = new StackPanel();
                foreach (string quote in node.Evidence.Where(q => !String.IsNullOrWhiteSpace(q)))
                {
                    var line = Paper.Text("「" + quote + "」", 12, Paper.Ink);
                    line.Margin = new Thickness(4,3,0,0); excerpts.Children.Add(line);
                }
                var evidence = new Expander { Header = "查看聊天原句", Content = excerpts,
                    Foreground = Paper.Soft, FontSize = 12, Margin = new Thickness(0,4,0,0) };
                SetName(evidence,"查看聊天原句"); detail.Children.Add(evidence);
            }
            var actions = new WrapPanel { Margin = new Thickness(0,6,0,0) };
            if (ZhihuOfficialClient.IsPostUrl(node.Url))
                AddAction(actions, "打开原帖 ↗", delegate {
                    if (node.Binding != service.Zhihu.ReadingScope) { Reload(null); return; }
                    try { Process.Start(new ProcessStartInfo(node.Url) { UseShellExecute = true }); }
                    catch (Win32Exception) { Error("请先设置系统默认浏览器。"); }
                });
            AddAction(actions, node.Pinned ? "取消固定" : "固定", delegate {
                Change(delegate { service.SetMemoryPinned(personaId,node.Id,!node.Pinned); }, node.Id);
            });
            AddAction(actions,"更正", delegate { Edit(node); });
            AddAction(actions,"遗忘", delegate {
                actions.Children.Clear(); var hint = Paper.Text("遗忘这段记忆？",12,Paper.Coral); hint.Margin = new Thickness(0,0,8,0); actions.Children.Add(hint);
                AddAction(actions,"确认遗忘", delegate { Change(delegate { service.DeleteMemory(personaId,node.Id); }, null); });
                AddAction(actions,"保留",ShowDetail);
            });
            detail.Children.Add(actions);
        }
        private static Button AddAction(Panel actions, string label, Action action)
        {
            var b = SmallButton(label,action); b.Margin = new Thickness(0,0,5,3); actions.Children.Add(b); return b;
        }
        private void Edit(MemoryNode node)
        {
            detail.Children.Clear(); var input = Paper.Input(true); input.Text = node.Text; input.MaxLength = CompanionService.MaxMemoryText;
            input.MinHeight = 65; input.MaxHeight = 125; SetName(input,"更正记忆内容");
            detail.Children.Add(Paper.Text("更正这段记忆",15,Paper.Ink,true)); detail.Children.Add(input);
            var actions = new WrapPanel { Margin = new Thickness(0,6,0,0) };
            var save = AddAction(actions,"保存更正", delegate { Change(delegate { service.EditMemory(personaId,node.Id,input.Text); },node.Id); });
            input.TextChanged += delegate { save.IsEnabled = !String.IsNullOrWhiteSpace(input.Text); };
            AddAction(actions,"取消",delegate { Reload(node.Id); }); detail.Children.Add(actions); input.Focus();
        }
        private void Change(Action write, string selectId)
        {
            try { write(); Reload(selectId); }
            catch (Exception e) { Error(e.Message); }
        }
        private void Error(string message) { detail.Children.Add(Paper.Text(message,12,Paper.Coral)); }
    }
}
