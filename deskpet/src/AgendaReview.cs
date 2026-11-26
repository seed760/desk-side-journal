using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    public sealed partial class AgendaView
    {
        private List<AgendaEditor> editors;
        private string reviewNotice, originalText, editingId;
        private DateTime? messageDay;
        private Action afterSave;

        private async void StartReview(string raw, DateTime? referenceDate, Action saved)
        {
            if (stopped || parsing != null || String.IsNullOrWhiteSpace(raw)) return;
            bool recalculating = reviewing && editors != null;
            reviewing = true; notices = false; editingId = null;
            originalText = raw; afterSave = saved;
            var request = new CancellationTokenSource(); parsing = request;
            SwitchPage(false);
            try {
                var now = DateTimeOffset.Now;
                var stamp = referenceDate.HasValue
                    ? new DateTimeOffset(DateTime.SpecifyKind(referenceDate.Value.Date + now.TimeOfDay, DateTimeKind.Unspecified))
                    : now;
                var result = await AgendaParser.ParseAsync(service, raw, stamp, request.Token);
                if (request.IsCancellationRequested || stopped) return;
                if (result.Items == null || result.Items.Count == 0) throw new InvalidOperationException("没有识别到可整理的任务。");
                editors = result.Items.Select(i => new AgendaEditor(i)).ToList();
                messageDay = referenceDate; reviewNotice = result.Notice;
            }
            catch (OperationCanceledException)
            {
                if (!request.IsCancellationRequested && !stopped)
                {
                    parsing = null;
                    if (recalculating) SwitchPage(notices); else EndReview();
                    SetError("整理已中断，你可以用原消息重新整理。");
                }
                return;
            }
            catch (Exception ex) {
                if (!(ex is ArgumentException || ex is InvalidOperationException || ex is FormatException ||
                    ex is System.IO.IOException || ex is System.IO.InvalidDataException || ex is UnauthorizedAccessException ||
                    ex is TimeoutException)) throw;
                if (!request.IsCancellationRequested && !stopped)
                {
                    if (recalculating) { parsing = null; SwitchPage(notices); }
                    else EndReview();
                    SetError(ex.Message);
                }
                return;
            }
            finally {
                if (parsing == request) parsing = null;
                request.Dispose();
            }
            if (!notices) SwitchPage(false);
        }

        private void EditItem(AgendaItem item)
        {
            var draft = new AgendaDraft { Title = item.Title, People = item.People, Category = item.Category,
                Project = item.Project, Location = item.Location, Notes = item.Notes,
                Due = item.DueUtc == null ? (DateTimeOffset?)null : AgendaStore.Parse(item.DueUtc).ToLocalTime() };
            editors = new List<AgendaEditor> { new AgendaEditor(draft) };
            reviewing = true; editingId = item.Id; originalText = null; afterSave = null;
            reviewNotice = item.AutoClosed ? "调整为将来的截止时间，可以重新打开这项待办。" : null;
            SwitchPage(false);
        }

        private void EndReview()
        {
            if (parsing != null) { parsing.Cancel(); parsing = null; }
            reviewing = false; editors = null; editingId = null; afterSave = null; originalText = null;
            SwitchPage(false);
        }

        private void CancelParsing()
        {
            if (editors == null) { EndReview(); return; }
            if (parsing != null) { parsing.Cancel(); parsing = null; }
            SwitchPage(false);
        }

        private void ShowReview()
        {
            bool editing = editingId != null;
            heading.Text = editing ? "编辑待办" : "核对草稿";
            Render();
            if (parsing != null)
            {
                center.Children.Add(Paper.Text("正在从原文提取任务…", 15, Paper.Soft));
                footer.Children.Add(SmallButton("取消整理", CancelParsing)); return;
            }
            if (editors == null) return;
            var stack = new StackPanel();
            if (!String.IsNullOrEmpty(reviewNotice))
            {
                var hint = Paper.Text(reviewNotice, 12, Paper.Soft); hint.Margin = new Thickness(1, 0, 1, 6); stack.Children.Add(hint);
            }
            if (originalText != null)
            {
                var original = new StackPanel { Margin = new Thickness(9, 4, 0, 6) };
                original.Children.Add(Paper.Text(originalText, 12, Paper.Soft));
                var dateLine = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
                dateLine.Children.Add(Paper.Text("原消息日期", 12, Paper.Soft));
                var date = new DatePicker { SelectedDate = messageDay ?? DateTime.Today, Margin = new Thickness(5, 0, 5, 0),
                    Width = 115, Language = Language };
                AutomationProperties.SetName(date, "草稿原消息日期"); dateLine.Children.Add(date);
                var again = SmallButton("按此日期重算", delegate { StartReview(originalText, date.SelectedDate, afterSave); });
                again.ToolTip = "用原消息重新生成，替换当前草稿"; dateLine.Children.Add(again); original.Children.Add(dateLine);
                stack.Children.Add(new Expander { Header = "原消息及日期", Content = original, Margin = new Thickness(0, 0, 0, 5) });
            }
            foreach (var editor in editors)
            {
                if (editor.Card.Parent is Panel) ((Panel)editor.Card.Parent).Children.Remove(editor.Card);
                editor.Include.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
                editor.Card.IsExpanded = editor.WasExpanded || editors.Count == 1;
                stack.Children.Add(editor.Card);
            }
            center.Children.Add(Paper.Scroll(stack));
            var bottom = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 8, 0, 0) };
            var save = SmallButton(editing ? "保存更改" : "确认加入待办", SaveReview, true);
            DockPanel.SetDock(save, Dock.Right); bottom.Children.Add(save);
            var back = SmallButton("返回", EndReview);
            DockPanel.SetDock(back, Dock.Left); bottom.Children.Add(back);
            if (editing)
            {
                var remove = SmallButton("删除", null); remove.Margin = new Thickness(5, 0, 0, 0);
                remove.Foreground = Paper.Coral; remove.HorizontalAlignment = HorizontalAlignment.Left;
                bool confirmed = false;
                remove.Click += delegate {
                    if (!confirmed) { confirmed = true; remove.Content = "确认删除"; return; }
                    if (TryUpdate(() => store.Delete(editingId))) EndReview();
                };
                bottom.Children.Add(remove);
            }
            footer.Children.Add(bottom);
        }

        private void SaveReview()
        {
            if (editors == null) return;
            var drafts = new List<AgendaDraft>();
            try {
                foreach (var editor in editors)
                    if (editingId != null || editor.Include.IsChecked == true) drafts.Add(editor.Read());
                if (drafts.Count == 0) throw new ArgumentException("请至少选中一项待办。");
            }
            catch (ArgumentException ex) { SetError(ex.Message); return; }
            var now = DateTimeOffset.Now;
            if (!TryUpdate(() => editingId == null ? store.AddRange(drafts, now) : store.Edit(editingId, drafts.Single(), now))) return;
            if (editingId == null)
            {
                if (afterSave != null) afterSave();
                else if (source.Text == originalText) { source.Clear(); reference.SelectedDate = DateTime.Today; }
            }
            EndReview(); CheckReminders();
        }

        private sealed class AgendaEditor
        {
            internal readonly Expander Card;
            internal readonly CheckBox Include = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            internal bool WasExpanded;
            private readonly TextBox title, category, project, due, people, location, notes;
            private readonly AgendaDraft initial;

            internal AgendaEditor(AgendaDraft draft)
            {
                initial = draft;
                var body = new StackPanel { Margin = new Thickness(8, 5, 4, 7) };
                title = Field("事件", draft.Title, 120);
                category = Field("分类", draft.Category, 40); project = Field("子项目", draft.Project, 80);
                people = Field("相关人物", draft.People, 240); location = Field("地点", draft.Location, 240);
                notes = Field("说明与交付顺序", draft.Notes, 2000, true);
                due = Field("截止时间", draft.Due.HasValue ? draft.Due.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "", 24);
                due.ToolTip = "格式 2026-11-26 18:00，留空表示未定";
                body.Children.Add(WithLabel("事件", title));
                body.Children.Add(Pair(WithLabel("分类", category), WithLabel("子项目", project)));
                body.Children.Add(Pair(WithLabel("相关人物", people), WithLabel("地点", location)));
                body.Children.Add(WithLabel("截止时间（年-月-日 时:分，可留空）", due));
                body.Children.Add(WithLabel("说明与交付顺序", notes));
                var head = new DockPanel();
                AutomationProperties.SetName(Include, "选入：" + draft.Title);
                Include.Margin = new Thickness(0, 0, 7, 0); DockPanel.SetDock(Include, Dock.Left); head.Children.Add(Include);
                var summary = new StackPanel();
                var caption = Paper.Text(draft.Title, 14, Paper.Ink, true);
                var metadata = Paper.Text("", 11, Paper.Soft);
                Action sync = delegate {
                    caption.Text = title.Text;
                    metadata.Text = String.Join(" · ", new[] { String.IsNullOrWhiteSpace(due.Text) ? "截止未定" : due.Text,
                        people.Text, location.Text }.Where(s => !String.IsNullOrWhiteSpace(s)));
                };
                title.TextChanged += delegate { sync(); }; due.TextChanged += delegate { sync(); };
                people.TextChanged += delegate { sync(); }; location.TextChanged += delegate { sync(); }; sync();
                summary.Children.Add(caption); summary.Children.Add(metadata); head.Children.Add(summary);
                Card = new Expander { Header = head, Content = body, Margin = new Thickness(0, 0, 3, 6),
                    Padding = new Thickness(5), Background = Paper.White, BorderBrush = Paper.Line, BorderThickness = new Thickness(1) };
                AutomationProperties.SetName(Card, "草稿：" + draft.Title);
                Card.Expanded += delegate { WasExpanded = Card.IsExpanded; };
                Card.Collapsed += delegate { WasExpanded = Card.IsExpanded; };
            }

            private static TextBox Field(string label, string value, int limit, bool multiline = false)
            {
                var box = Paper.Input(multiline); box.Text = value ?? ""; box.MaxLength = limit;
                box.MinHeight = 27; box.Padding = new Thickness(5, 3, 5, 3); box.FontSize = 13;
                if (multiline) { box.MaxHeight = 100; box.MinHeight = 36; }
                AutomationProperties.SetName(box, label); return box;
            }
            private static FrameworkElement WithLabel(string label, Control control)
            {
                var block = new StackPanel { Margin = new Thickness(0, 1, 0, 3) };
                block.Children.Add(Paper.Text(label, 11, Paper.Soft)); block.Children.Add(control);
                return block;
            }
            private static UIElement Pair(FrameworkElement left, FrameworkElement right)
            {
                var grid = new Grid(); grid.ColumnDefinitions.Add(Paper.Col(true)); grid.ColumnDefinitions.Add(Paper.Col(true));
                left.Margin = new Thickness(0, 1, 4, 3); right.Margin = new Thickness(4, 1, 0, 3);
                Paper.Put(grid, left); Paper.Put(grid, right, 0, 1); return grid;
            }

            internal AgendaDraft Read()
            {
                if (String.IsNullOrWhiteSpace(title.Text)) throw new ArgumentException("请为选中的任务填入事件名称。");
                DateTimeOffset? deadline = null;
                if (!String.IsNullOrWhiteSpace(due.Text))
                {
                    DateTime wall;
                    if (!DateTime.TryParseExact(due.Text.Trim(), new[] { "yyyy-M-d H:mm", "yyyy/M/d H:mm" }, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out wall) || TimeZoneInfo.Local.IsInvalidTime(wall))
                        throw new ArgumentException("请检查「" + title.Text + "」的截止时间，例如 2026-11-26 18:00。");
                    deadline = (initial.Due.HasValue && initial.Due.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) == due.Text)
                        ? initial.Due : new DateTimeOffset(wall);
                }
                return new AgendaDraft { Title = title.Text.Trim(), Category = category.Text.Trim(), Project = project.Text.Trim(),
                    People = people.Text.Trim(), Location = location.Text.Trim(), Notes = notes.Text.Trim(), Due = deadline };
            }
        }
    }
}
