using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZhihuPet
{
    public sealed partial class AgendaView
    {
        internal event Action AgendaChanged;
        internal string PocketStorageIssue { get; private set; }

        internal IEnumerable<AgendaItem> OrderedItems
        {
            get
            {
                return AgendaStore.InDisplayOrder(items);
            }
        }

        private void OnAgendaChanged()
        {
            var handler = AgendaChanged;
            if (handler != null) handler();
        }

        internal void TogglePocketItem(string id, bool done)
        {
            TryUpdate(() => store.SetDone(id, done));
        }
    }

    public partial class DeskPanel
    {
        private string pocketAgendaDraft = "";
        private TextBox pocketAgendaEditor;
        private bool pocketAgendaComposing;
        private TextBlock pocketClock, pocketFocusCaption;
        private Button pocketFocusButton, pocketReset;

        public void OpenAgendaNotices()
        {
            Navigate("agenda");
            agenda.ShowNotices();
        }

        private UIElement BuildPocketAgenda()
        {
            var body = new StackPanel();
            var rows = new StackPanel();
            body.Children.Add(rows);

            var footer = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            footer.ColumnDefinitions.Add(Paper.Col(true));
            footer.ColumnDefinitions.Add(Paper.Col());
            var editorFrame = new Grid();
            var input = Paper.Input(true);
            pocketAgendaEditor = input;
            input.MaxLength = 3000; input.MaxHeight = 66;
            input.Text = pocketAgendaDraft;
            input.Padding = new Thickness(6, 2, 6, 2);
            input.MinHeight = 27; input.FontSize = 12;
            AutomationProperties.SetName(input, "便笺待办名称");
            editorFrame.Children.Add(input);
            var placeholder = Paper.Text("粘贴消息，整理待办…", 12, Paper.Soft);
            placeholder.Margin = new Thickness(8, 0, 0, 0);
            placeholder.IsHitTestVisible = false;
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            editorFrame.Children.Add(placeholder);
            Paper.Put(footer, editorFrame);
            Action submit = delegate {
                string draft = input.Text;
                if (String.IsNullOrWhiteSpace(draft)) return;
                if (IsPocketVisible) ExpandPocket();
                else Navigate("agenda");
                agenda.StartPocketReview(draft, delegate {
                    if (pocketAgendaDraft == draft) pocketAgendaEditor.Clear();
                });
            };
            var add = Paper.Button("整理", submit);
            add.Width = 40; add.MinHeight = 27; add.Padding = new Thickness(0);
            add.FontSize = 12; add.Margin = new Thickness(5, 0, 0, 0);
            add.Foreground = Paper.Blue; add.ToolTip = "在手记中核对草稿";
            AutomationProperties.SetName(add, "整理待办");
            Paper.Put(footer, add, 0, 1);
            add.IsEnabled = !String.IsNullOrWhiteSpace(input.Text);
            input.TextChanged += delegate {
                pocketAgendaDraft = input.Text;
                placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                add.IsEnabled = !String.IsNullOrWhiteSpace(input.Text);
            };
            TextCompositionManager.AddPreviewTextInputStartHandler(input, delegate { pocketAgendaComposing = true; });
            TextCompositionManager.AddPreviewTextInputUpdateHandler(input, delegate { pocketAgendaComposing = true; });
            TextCompositionManager.AddPreviewTextInputHandler(input, delegate { pocketAgendaComposing = false; });
            input.LostKeyboardFocus += delegate { pocketAgendaComposing = false; };
            input.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None && !pocketAgendaComposing &&
                    Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    submit();
                }
            };
            body.Children.Add(footer);

            var error = Paper.Text("", 11, Paper.Coral);
            body.Children.Add(error);
            Action render = delegate {
                rows.Children.Clear();
                var current = agenda.OrderedItems.Take(2).ToList();
                foreach (var item in current) rows.Children.Add(MakePocketAgendaRow(item));
                if (current.Count == 0 && agenda.PocketStorageIssue == null)
                {
                    var empty = Paper.Text("还没有待办", 13, Paper.Soft);
                    empty.Margin = new Thickness(2, 3, 0, 6);
                    rows.Children.Add(empty);
                }
                error.Text = agenda.PocketStorageIssue ?? "";
                error.Visibility = error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            };
            body.Loaded += delegate { agenda.AgendaChanged += render; render(); };
            body.Unloaded += delegate { agenda.AgendaChanged -= render; pocketAgendaComposing = false; };
            render();
            return body;
        }

        private UIElement MakePocketAgendaRow(AgendaItem item)
        {
            var row = new Grid { MinHeight = 24 };
            row.ColumnDefinitions.Add(Paper.Col(true));
            row.ColumnDefinitions.Add(Paper.Col());
            var label = Paper.Text(item.Title, 13, item.Done ? Paper.Soft : Paper.Ink);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            if (item.Done) label.TextDecorations = TextDecorations.Strikethrough;
            var check = new CheckBox {
                Content = label, IsChecked = item.Done, ToolTip = item.Title,
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(check, (item.Done ? "重新打开：" : "标为完成：") + item.Title);
            check.Click += delegate { agenda.TogglePocketItem(item.Id, check.IsChecked == true); };
            Paper.Put(row, check);
            if (item.DueUtc != null && !item.Done)
            {
                var due = BeijingTime.At(AgendaStore.Parse(item.DueUtc));
                string format = due.Date == BeijingTime.Today ? "HH:mm" : "M/d";
                var when = Paper.Text(due.ToString(format, CultureInfo.InvariantCulture), 11, Paper.Blue);
                when.Margin = new Thickness(5, 0, 0, 0);
                when.ToolTip = due.ToString("M 月 d 日 HH:mm", CultureInfo.InvariantCulture);
                Paper.Put(row, when, 0, 1);
            }
            return new Border { Child = row, BorderBrush = Paper.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        private UIElement BuildPocketFocus()
        {
            var body = new StackPanel();
            var controls = new Grid();
            controls.ColumnDefinitions.Add(Paper.Col(true)); controls.ColumnDefinitions.Add(Paper.Col());
            pocketClock = Paper.Text("", 30, Paper.Ink, true);
            pocketClock.FontFamily = new FontFamily("Bahnschrift, Segoe UI");
            AutomationProperties.SetName(pocketClock, "剩余专注时间");
            Paper.Put(controls, pocketClock);
            pocketFocusButton = Paper.Button("", ToggleFocus, true);
            pocketFocusButton.Padding = new Thickness(12, 2, 12, 2);
            pocketFocusButton.MinHeight = 26;
            pocketFocusButton.VerticalAlignment = VerticalAlignment.Center;
            Paper.Put(controls, pocketFocusButton, 0, 1);
            body.Children.Add(controls);
            pocketLength = new FocusDurationInput(focusDraft, EditFocusDuration) { Margin = new Thickness(0, 4, 0, 2) };
            body.Children.Add(pocketLength);
            var footer = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            pocketReset = Paper.Button("重置", ResetFocus);
            pocketReset.MinHeight = 23; pocketReset.Padding = new Thickness(7, 1, 7, 1); pocketReset.FontSize = 11;
            DockPanel.SetDock(pocketReset, Dock.Right); footer.Children.Add(pocketReset);
            pocketFocusCaption = Paper.Text("", 12, Paper.Soft);
            pocketFocusCaption.TextWrapping = TextWrapping.NoWrap;
            pocketFocusCaption.TextTrimming = TextTrimming.CharacterEllipsis;
            footer.Children.Add(pocketFocusCaption); body.Children.Add(footer);
            PaintFocus();
            return body;
        }
    }
}
