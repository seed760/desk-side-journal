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
using System.Windows.Shapes;

namespace ZhihuPet
{
    public sealed partial class AgendaView
    {
        private static readonly Brush ProjectFill = Paper.ColorOf("#ECF2F4"), ProjectLine = Paper.ColorOf("#D3DEE2"),
            CardLine = Paper.ColorOf("#D8DEDA");
        private readonly HashSet<string> selected = new HashSet<string>(StringComparer.Ordinal);
        private bool bulkMode;
        private Button manageButton, completeSelected, deleteSelected, selectAll;
        private Grid bulkHost;
        private Grid cardDialog;
        private IInputElement beforeDialog;

        private static Button CardIcon(string label, bool delete, Action action)
        {
            var b = SmallButton("", action);
            b.Width = 26; b.MinHeight = 26; b.Padding = new Thickness(5);
            b.Margin = new Thickness(2, 0, 0, 0);
            b.Background = Brushes.Transparent; b.BorderThickness = new Thickness(0);
            b.ToolTip = label; AutomationProperties.SetName(b, label);
            b.Content = new Path {
                Data = Geometry.Parse(delete ? "M 1,3 L 13,3 M 5,3 L 5,1 9,1 9,3 M 3,5 L 4,13 10,13 11,5 M 6,6 L 6,10 M 8,6 L 8,10"
                    : "M 2,10 L 2,13 5,12 13,4 10,1 Z M 8.5,2.5 L 11.5,5.5"),
                Width = 13, Height = 13, Stretch = Stretch.Uniform, Stroke = delete ? Paper.Coral : Paper.Soft,
                StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            return b;
        }

        private UIElement BulkActions()
        {
            var bar = new WrapPanel();
            selectAll = SmallButton("全选", delegate {
                if (selected.Count == items.Count) selected.Clear(); else selected.UnionWith(items.Select(i => i.Id));
                Render();
            });
            completeSelected = SmallButton("批量划去", delegate {
                if (TryUpdate(() => store.SetDone(selected, true))) { selected.Clear(); Render(); }
            });
            deleteSelected = SmallButton("批量删除", delegate { ConfirmDelete(selected.ToArray()); });
            deleteSelected.Foreground = Paper.Coral;
            foreach (var b in new[] { selectAll, completeSelected, deleteSelected })
            { b.Margin = new Thickness(0, 0, 4, 3); bar.Children.Add(b); }
            UpdateBulkActions();
            return bar;
        }

        private void UpdateBulkActions()
        {
            counts.Text = "已选择 " + selected.Count + " / " + items.Count + " 项";
            selectAll.Content = items.Count > 0 && selected.Count == items.Count ? "取消全选" : "全选";
            completeSelected.IsEnabled = items.Any(i => selected.Contains(i.Id) && !i.Done);
            deleteSelected.IsEnabled = selected.Count != 0;
        }

        private StackPanel OpenCardDialog(string headingText)
        {
            CloseCardDialog();
            beforeDialog = Keyboard.FocusedElement;
            var body = new StackPanel();
            body.Children.Add(Paper.Text(headingText, 18, Paper.Ink, true));
            var frame = Paper.Card(body, new Thickness(14), Paper.Cream, Paper.Line, 12);
            frame.MaxWidth = 335; frame.Margin = new Thickness(5);
            frame.VerticalAlignment = VerticalAlignment.Center;
            var surface = Paper.Scroll(frame); surface.VerticalAlignment = VerticalAlignment.Center;
            cardDialog = new Grid { Background = Paper.ColorOf("#ADF0F2EC"), Focusable = true };
            KeyboardNavigation.SetTabNavigation(cardDialog, KeyboardNavigationMode.Cycle);
            cardDialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; CloseCardDialog(); }
            };
            foreach (UIElement element in Children) element.IsEnabled = false;
            cardDialog.Children.Add(surface); Grid.SetRowSpan(cardDialog, RowDefinitions.Count);
            Children.Add(cardDialog); cardDialog.Focus();
            return body;
        }

        private void CloseCardDialog()
        {
            if (cardDialog == null) return;
            Children.Remove(cardDialog); cardDialog = null;
            foreach (UIElement element in Children) element.ClearValue(UIElement.IsEnabledProperty);
            var focus = beforeDialog as UIElement;
            if (focus != null && focus.IsVisible && focus.IsEnabled) focus.Focus();
            beforeDialog = null;
        }

        private void ConfirmDelete(string[] ids)
        {
            var targets = items.Where(i => ids.Contains(i.Id)).ToList();
            if (targets.Count == 0) return;
            var body = OpenCardDialog("删除待办？");
            var label = Paper.Text(targets.Count == 1 ? targets[0].Title : "已选择 " + targets.Count + " 项待办", 14, Paper.Ink);
            label.Margin = new Thickness(0, 8, 0, 14); body.Children.Add(label);
            var cancel = SmallButton("取消", CloseCardDialog);
            var failure = Paper.Text("", 12, Paper.Coral);
            var confirm = SmallButton("确认删除", delegate {
                if (TryUpdate(() => store.Delete(ids))) CloseCardDialog();
                else failure.Text = error.Text;
            }, true);
            confirm.Background = Paper.Coral; confirm.BorderBrush = Paper.Coral;
            body.Children.Add(Paper.Buttons(cancel, confirm)); body.Children.Add(failure); cancel.Focus();
        }

        private void ChangeDeadline(AgendaItem item)
        {
            var body = OpenCardDialog("修改截止时间");
            var caption = Paper.Text(item.Title, 13, Paper.Soft);
            caption.Margin = new Thickness(0, 3, 0, 9); body.Children.Add(caption);
            var due = item.DueUtc == null ? DateTimeOffset.Now.Date.AddHours(18) : AgendaStore.Parse(item.DueUtc).LocalDateTime;
            var fields = new WrapPanel();
            var date = new DatePicker { SelectedDate = due.Date, Width = 125, Language = Language, FontSize = 13 };
            date.DateValidationError += delegate(object sender, DatePickerDateValidationErrorEventArgs e) { e.ThrowException = false; };
            AutomationProperties.SetName(date, "截止日期"); fields.Children.Add(date);
            var time = Paper.Input(); time.Text = due.ToString("HH:mm", CultureInfo.InvariantCulture);
            time.MaxLength = 5; time.Width = 68; time.MinHeight = 27; time.Padding = new Thickness(4, 1, 4, 1);
            time.Margin = new Thickness(5, 0, 0, 0); time.ToolTip = "24 小时时间，例如 18:30";
            AutomationProperties.SetName(time, "截止时分"); fields.Children.Add(time); body.Children.Add(fields);
            var warning = Paper.Text("", 12, Paper.Coral); body.Children.Add(warning);
            Action<DateTimeOffset?> save = value => {
                if (TryUpdate(() => store.Reschedule(item.Id, value, DateTimeOffset.Now)))
                { CloseCardDialog(); CheckReminders(); }
                else warning.Text = error.Text;
            };
            var done = SmallButton("保存时间", delegate {
                DateTime clock;
                if (!date.SelectedDate.HasValue || !DateTime.TryParseExact(time.Text.Trim(),
                    new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out clock))
                { warning.Text = "请选择日期，并按 18:30 的格式填写时间。"; return; }
                var wall = date.SelectedDate.Value.Date + clock.TimeOfDay;
                if (TimeZoneInfo.Local.IsInvalidTime(wall)) { warning.Text = "所选时间在本地时区不存在。"; return; }
                // The editor displays minutes, while a relative reminder may include seconds.
                if (item.DueUtc != null && wall == due.Date.AddHours(due.Hour).AddMinutes(due.Minute))
                { CloseCardDialog(); return; }
                save(new DateTimeOffset(wall));
            }, true);
            var actions = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            foreach (var b in new[] { done, SmallButton("设为未定", delegate { save(null); }), SmallButton("取消", CloseCardDialog) })
            { b.Margin = new Thickness(0, 0, 4, 3); actions.Children.Add(b); }
            body.Children.Add(actions); time.Focus(); time.SelectAll();
        }

        private string dragging;
        private Border dropIndicator;
        private Brush previousStroke;
        private Thickness previousThickness;
        private const string DragFormat = "ZhihuPet.Agenda.TaskId";

        private void AttachDrag(Border card, string id)
        {
            Point? start = null;
            card.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                start = null;
                if (bulkMode) return;
                DependencyObject node = e.OriginalSource as DependencyObject;
                while (node != null && node != card)
                {
                    if (node is ButtonBase || !(node is Visual)) return;
                    node = VisualTreeHelper.GetParent(node);
                }
                start = e.GetPosition(card);
            };
            card.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (e.LeftButton != MouseButtonState.Pressed || !start.HasValue) { start = null; return; }
                var delta = e.GetPosition(card) - start.Value;
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                start = null; dragging = id;
                try { DragDrop.DoDragDrop(card, new DataObject(DragFormat, id), DragDropEffects.Move); }
                finally { dragging = null; ClearIndicator(); }
            };
            card.MouseLeftButtonUp += delegate { start = null; };
        }

        private void ClearIndicator()
        {
            if (dropIndicator == null) return;
            dropIndicator.BorderBrush = previousStroke; dropIndicator.BorderThickness = previousThickness;
            dropIndicator = null;
        }

        private void AttachDrop(Border card, string category, string project, string anchorId)
        {
            card.AllowDrop = true;
            DragEventHandler handle = delegate(object sender, DragEventArgs e) {
                if (dragging == null || !e.Data.GetDataPresent(DragFormat, false)) return;
                e.Handled = true;
                bool valid = dragging != anchorId && Equals(e.Data.GetData(DragFormat, false), dragging);
                e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
                if (!valid) { ClearIndicator(); return; }
                bool after = e.GetPosition(card).Y >= card.ActualHeight / 2;
                if (e.RoutedEvent == DragDrop.DropEvent)
                {
                    ClearIndicator(); TryUpdate(() => store.Move(dragging, category, project, anchorId, after));
                    return;
                }
                if (card != dropIndicator)
                {
                    ClearIndicator(); dropIndicator = card;
                    previousThickness = card.BorderThickness; previousStroke = card.BorderBrush;
                }
                card.BorderBrush = Paper.Blue;
                card.BorderThickness = anchorId == null ? new Thickness(2) :
                    new Thickness(1, after ? 1 : 3, 1, after ? 3 : 1);
                var scroll = list.Parent as ScrollViewer;
                if (scroll != null)
                {
                    double y = e.GetPosition(scroll).Y;
                    if (y < 24) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 8);
                    else if (y > scroll.ActualHeight - 24) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 8);
                }
            };
            card.DragOver += handle; card.Drop += handle;
            card.DragLeave += delegate { if (dropIndicator == card) ClearIndicator(); };
        }
    }
}
