using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    public sealed partial class AgendaView : Grid
    {
        private readonly AgendaStore store;
        private readonly CompanionService service;
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly StackPanel list = new StackPanel();
        private readonly Grid center = new Grid();
        private readonly StackPanel footer = new StackPanel();
        private readonly TextBlock heading = Paper.Text("待办手帐", 25, Paper.Ink, true);
        private readonly TextBlock counts = Paper.Text("", 12, Paper.Soft);
        private readonly TextBlock error = Paper.Text("", 12, Paper.Coral);
        private readonly TextBox source = Paper.Input(true);
        private readonly DatePicker reference = new DatePicker();
        private bool referenceIsToday = true;
        private readonly HashSet<string> folded = new HashSet<string>(StringComparer.Ordinal);
        private Button noticesButton;
        private List<AgendaItem> items = new List<AgendaItem>();
        private bool stopped, notices, reviewing;
        private int retentionHours = 24;
        private CancellationTokenSource parsing;

        public event Action<string> ReminderDue;
        internal event Action NoticePageOpened;
        internal bool ShowsNotices { get { return notices; } }
        internal int UnseenNotices { get { return items.Count(i => i.NoticeHours.HasValue && !i.NoticeViewed); } }
        internal AgendaItem NextDisplay(AgendaItem current)
        {
            var pending = items.Where(AgendaStore.PendingDisplay);
            return pending.FirstOrDefault(i => AgendaStore.SameNotice(i, current)) ??
                pending.OrderBy(i => i.NoticeUtc, StringComparer.Ordinal).ThenBy(i => i.DueUtc, StringComparer.Ordinal).FirstOrDefault();
        }

        internal bool RecordDisplay(AgendaItem shown, long ticksLeft, bool read)
        {
            if (read || ticksLeft <= 0)
                return TryUpdate(() => store.RecordDisplay(shown, ticksLeft, read), true);
            // A periodic checkpoint does not change any visible row. Keep in-progress UI edits intact.
            try { store.RecordDisplay(shown, ticksLeft, false); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (InvalidDataException) { return false; }
        }
        internal void AcknowledgeDisplayedNotices()
        {
            if (UnseenNotices != 0) TryUpdate(() => store.MarkNoticesViewed(items));
        }

        public AgendaView(string dataDirectory) : this(dataDirectory, null) {}
        internal AgendaView(CompanionService companion) : this(companion.DataDirectory, companion) {}
        private AgendaView(string dataDirectory, CompanionService companion)
        {
            store = new AgendaStore(dataDirectory); service = companion;
            Language = XmlLanguage.GetLanguage("zh-CN");
            RowDefinitions.Add(Paper.Row()); RowDefinitions.Add(Paper.Row(true));
            RowDefinitions.Add(Paper.Row()); RowDefinitions.Add(Paper.Row());
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            noticesButton = SmallButton("知乎娘提醒", delegate { SwitchPage(!notices); });
            JournalFeedback.UseButtonSound(noticesButton);
            noticesButton.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(noticesButton, Dock.Right); head.Children.Add(noticesButton);
            head.Children.Add(heading); Children.Add(head);
            Paper.Put(this, center, 1);
            error.Margin = new Thickness(0, 4, 0, 3); SetError(null); Paper.Put(this, error, 2);
            Paper.Put(this, footer, 3);
            CreateComposer();
            SwitchPage(false);
            TryUpdate(store.Read);
            timer.Interval = TimeSpan.FromSeconds(5);
            timer.Tick += delegate { CheckReminders(); };
            timer.Start();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckReminders));
        }

        private static Button SmallButton(string caption, Action action, bool primary = false)
        {
            var b = Paper.Button(caption, action, primary);
            b.MinHeight = 28; b.FontSize = 12; b.Padding = new Thickness(9, 3, 9, 3);
            return b;
        }

        private readonly StackPanel composerPanel = new StackPanel();
        private void CreateComposer()
        {
            var inputFrame = new Grid();
            source.MaxLength = 3000; source.MaxHeight = 75; source.MinHeight = 38;
            source.Padding = new Thickness(7, 6, 7, 6);
            source.BorderThickness = new Thickness(0); source.Background = Brushes.Transparent;
            AutomationProperties.SetName(source, "待办原文");
            inputFrame.Children.Add(source);
            var hint = Paper.Text("把要做的事，或收到的一段消息贴在这里…", 13, Paper.Soft);
            hint.Margin = new Thickness(8, 5, 8, 4); hint.IsHitTestVisible = false;
            hint.VerticalAlignment = VerticalAlignment.Top; inputFrame.Children.Add(hint);
            var content = new StackPanel();
            content.Children.Add(inputFrame);
            var actions = new Grid { Margin = new Thickness(6, 0, 4, 4) };
            actions.ColumnDefinitions.Add(Paper.Col()); actions.ColumnDefinitions.Add(Paper.Col(true)); actions.ColumnDefinitions.Add(Paper.Col());
            Paper.Put(actions, Paper.Text("原消息日期", 11, Paper.Soft));
            reference.Width = 112; reference.FontSize = 12; reference.Language = Language;
            reference.SelectedDate = BeijingTime.Today;
            reference.SelectedDateChanged += delegate { referenceIsToday = !reference.SelectedDate.HasValue || reference.SelectedDate.Value.Date == BeijingTime.Today; };
            reference.Margin = new Thickness(4, 0, 3, 0); reference.HorizontalAlignment = HorizontalAlignment.Left;
            reference.ToolTip = "默认按北京日期理解“明天”和“下周一”";
            AutomationProperties.SetName(reference, "原消息日期"); Paper.Put(actions, reference, 0, 1);
            Action makeDraft = delegate { StartReview(source.Text, referenceIsToday ? BeijingTime.Today : reference.SelectedDate, null); };
            var extract = SmallButton("整理成待办", makeDraft, true);
            Paper.Put(actions, extract, 0, 2);
            extract.IsEnabled = false;
            source.TextChanged += delegate {
                hint.Visibility = source.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                extract.IsEnabled = !String.IsNullOrWhiteSpace(source.Text);
            };
            source.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter && e.ImeProcessedKey == Key.None && Keyboard.Modifiers == ModifierKeys.Control && extract.IsEnabled)
                { e.Handled = true; makeDraft(); }
            };
            content.Children.Add(actions);
            var card = Paper.Card(content, new Thickness(3), Paper.White, Paper.ColorOf("#B6C8C4"), 10);
            card.Margin = new Thickness(0, 8, 0, 0); composerPanel.Children.Add(card);
            composerPanel.Loaded += delegate { if (referenceIsToday) reference.SelectedDate = BeijingTime.Today; };
        }

        private void SwitchPage(bool showNotices)
        {
            notices = showNotices;
            CloseCardDialog();
            bulkMode = false; selected.Clear();
            SetError(null);
            center.Children.Clear(); footer.Children.Clear();
            if (reviewing && !notices) { ShowReview(); return; }
            var body = new Grid(); body.RowDefinitions.Add(Paper.Row()); body.RowDefinitions.Add(Paper.Row(true));
            var toolbar = new StackPanel();
            counts.Margin = new Thickness(2, 0, 0, 7);
            if (counts.Parent is Panel) ((Panel)counts.Parent).Children.Remove(counts);
            var summary = new DockPanel();
            var manage = SmallButton("批量管理", delegate {
                bulkMode = !bulkMode; selected.Clear(); Render();
            });
            JournalFeedback.UseButtonSound(manage);
            manage.Visibility = notices ? Visibility.Collapsed : Visibility.Visible;
            manage.Margin = new Thickness(4, 0, 2, 4);
            manageButton = manage; DockPanel.SetDock(manage, Dock.Right); summary.Children.Add(manage);
            summary.Children.Add(counts); toolbar.Children.Add(summary);
            bulkHost = new Grid(); toolbar.Children.Add(bulkHost); body.Children.Add(toolbar);
            if (list.Parent is ScrollViewer) ((ScrollViewer)list.Parent).Content = null;
            Paper.Put(body, Paper.Scroll(list), 1); center.Children.Add(body);
            if (notices) BuildRetention(); else footer.Children.Add(composerPanel);
            Render();
            if (notices && NoticePageOpened != null) NoticePageOpened();
        }

        internal void ShowNotices() { SwitchPage(true); }
        internal void StartPocketReview(string text, Action onSaved)
        {
            if (reviewing) { SwitchPage(false); SetError("请先保存或返回现有草稿，便笺原文仍会保留。"); return; }
            StartReview(text, null, onSaved);
        }

        private void Render()
        {
            int unread = UnseenNotices;
            noticesButton.Content = notices ? "返回待办" : "知乎娘提醒" + (unread == 0 ? "" : "  " + unread);
            AutomationProperties.SetName(noticesButton, notices ? "返回待办" : "知乎娘提醒");
            if (reviewing && !notices) return;
            heading.Text = notices ? "知乎娘提醒" : "待办手帐";
            list.Children.Clear();
            if (notices)
            {
                int total = items.Count(i => i.NoticeHours.HasValue);
                counts.Text = total == 0 ? "没有提醒" : total + " 条提醒";
                foreach (var item in items.Where(i => i.NoticeHours.HasValue).OrderByDescending(i => i.NoticeUtc))
                    list.Children.Add(NoticeRow(item));
                return;
            }
            int done = items.Count(i => i.Done);
            selected.IntersectWith(items.Select(i => i.Id));
            if (manageButton != null)
            {
                manageButton.Content = bulkMode ? "退出批量" : "批量管理";
                manageButton.IsEnabled = items.Count > 0 || bulkMode;
            }
            counts.Text = (items.Count - done) + " 项待办  ·  " + done + " 项已划掉";
            if (bulkHost != null)
            {
                bulkHost.Children.Clear();
                if (bulkMode) bulkHost.Children.Add(BulkActions());
            }
            if (items.Count == 0)
            {
                var empty = Paper.Text("还没有待办", 16, Paper.Soft, true);
                empty.HorizontalAlignment = HorizontalAlignment.Center; empty.Margin = new Thickness(0, 24, 0, 24);
                list.Children.Add(empty); return;
            }
            foreach (var group in OrderedItems.GroupBy(AgendaStore.CategoryOf))
            {
                var sections = new StackPanel();
                foreach (var project in group.GroupBy(t => t.Project ?? ""))
                {
                    var rows = new StackPanel();
                    foreach (var item in project) rows.Children.Add(TaskRow(item));
                    if (String.IsNullOrWhiteSpace(project.Key)) sections.Children.Add(rows);
                    else sections.Children.Add(FolderCard(project.Key, project.Count(), group.Key, project.Key, rows));
                }
                list.Children.Add(FolderCard(group.Key, group.Count(), group.Key, null, sections));
            }
        }

        private Border FolderCard(string label, int number, string category, string project, Panel content)
        {
            bool top = project == null;
            string key = top ? category : category + "\n" + project;
            var title = new DockPanel { LastChildFill = true };
            var count = Paper.Text(number.ToString(CultureInfo.InvariantCulture), 11, Paper.Blue);
            var badge = Paper.Card(count, new Thickness(5, 0, 5, 0), Paper.White, Brushes.Transparent, 6);
            badge.Margin = new Thickness(7, 0, 1, 0); DockPanel.SetDock(badge, Dock.Right); title.Children.Add(badge);
            var caption = Paper.Text(label, top ? 15 : 13, top ? Paper.Ink : Paper.Blue, true);
            caption.TextTrimming = TextTrimming.CharacterEllipsis; caption.ToolTip = label; title.Children.Add(caption);
            var group = new Expander { Header = title, Content = content, IsExpanded = !folded.Contains(key),
                Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(group, (top ? "分类：" : "项目：") + label);
            group.Expanded += delegate(object sender, RoutedEventArgs e) { if (e.OriginalSource == group) folded.Remove(key); };
            group.Collapsed += delegate(object sender, RoutedEventArgs e) { if (e.OriginalSource == group) folded.Add(key); };
            var card = Paper.Card(group, top ? new Thickness(7, 5, 7, 1) : new Thickness(5, 4, 5, 1),
                top ? Paper.Muted : ProjectFill, top ? Paper.Line : ProjectLine, top ? 7 : 5);
            card.Margin = top ? new Thickness(0, 0, 2, 8) : new Thickness(0, 3, 0, 5);
            AttachDrop(card, category, project, null);
            return card;
        }

        private UIElement TaskRow(AgendaItem item)
        {
            var body = new StackPanel();
            var row = new Grid();
            row.ColumnDefinitions.Add(Paper.Col()); row.ColumnDefinitions.Add(Paper.Col(true));
            row.ColumnDefinitions.Add(Paper.Col()); row.ColumnDefinitions.Add(Paper.Col());
            var check = new CheckBox { Template = Paper.TaskTick, IsChecked = bulkMode ? selected.Contains(item.Id) : item.Done,
                Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            string toggle = (bulkMode ? "选择：" : item.Done ? "重新打开：" : "标为完成：") + item.Title;
            check.ToolTip = toggle; AutomationProperties.SetName(check, toggle);
            check.Click += delegate {
                if (bulkMode)
                {
                    if (check.IsChecked == true) selected.Add(item.Id); else selected.Remove(item.Id);
                    UpdateBulkActions();
                }
                else TogglePocketItem(item.Id, check.IsChecked == true);
            };
            Paper.Put(row, check);
            var time = SmallButton(DueLabel(item), delegate { ChangeDeadline(item); });
            time.HorizontalAlignment = HorizontalAlignment.Left; Paper.FontRole(time, "Body");
            time.FontSize = 14; time.MinHeight = 27; time.Padding = new Thickness(7, 1, 7, 1);
            time.Background = item.DueUtc == null ? Paper.Muted : Paper.BlueTint;
            time.Foreground = item.DueUtc == null ? Paper.Soft : Paper.Blue;
            time.BorderThickness = new Thickness(0); time.ToolTip = "修改截止时间";
            AutomationProperties.SetName(time, "修改截止：" + item.Title); Paper.Put(row, time, 0, 1);
            Paper.Put(row, CardIcon("编辑：" + item.Title, false, delegate { EditItem(item); }), 0, 2);
            Paper.Put(row, CardIcon("删除：" + item.Title, true, delegate { ConfirmDelete(new[] { item.Id }); }), 0, 3);
            body.Children.Add(row);
            var title = Paper.Text(item.Title, 15, item.Done ? Paper.Soft : Paper.Ink, true);
            title.Margin = new Thickness(0, 5, 0, 1);
            if (item.Done) title.TextDecorations = TextDecorations.Strikethrough;
            var textLine = new DockPanel();
            var grip = Paper.Text("⠿", 14, Paper.Soft);
            grip.FontFamily = new FontFamily("Segoe UI Symbol"); grip.Opacity = .7;
            grip.Cursor = Cursors.SizeAll; grip.Margin = new Thickness(6, 4, 5, 0);
            grip.ToolTip = "拖动到另一张卡片或目录"; grip.Visibility = bulkMode ? Visibility.Collapsed : Visibility.Visible;
            DockPanel.SetDock(grip, Dock.Right); textLine.Children.Add(grip); textLine.Children.Add(title);
            body.Children.Add(textLine);
            var meta = new List<string>();
            if (item.AutoClosed) meta.Add("已到期");
            if (!String.IsNullOrWhiteSpace(item.People)) meta.Add(item.People);
            if (!String.IsNullOrWhiteSpace(item.Location)) meta.Add(item.Location);
            if (meta.Count != 0) body.Children.Add(Paper.Text(String.Join(" · ", meta), 12, Paper.Soft));
            if (!String.IsNullOrWhiteSpace(item.Notes)) body.Children.Add(Paper.Text(item.Notes, 12, Paper.Soft));
            var card = Paper.Card(body, new Thickness(9, 6, 7, 7), Paper.White, CardLine, 5);
            card.Margin = new Thickness(0, 3, 0, 3);
            AutomationProperties.SetName(card, "待办卡片：" + item.Title);
            AttachDrag(card, item.Id); AttachDrop(card, AgendaStore.CategoryOf(item), item.Project, item.Id);
            return card;
        }

        private static string DueLabel(AgendaItem item)
        {
            return item.DueUtc == null ? "截止未定" : BeijingTime.At(AgendaStore.Parse(item.DueUtc)).ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
        }

        internal static string NoticeLabel(AgendaItem item)
        {
            return item.NoticeHours == 0 ? "已到截止时间" : "提前 " + item.NoticeHours + " 小时提醒";
        }

        private UIElement NoticeRow(AgendaItem item)
        {
            var grid = new DockPanel();
            var read = SmallButton("已读", delegate { TryUpdate(() => store.DismissNotice(item.Id, item.NoticeHours.Value, item.NoticeUtc)); });
            AutomationProperties.SetName(read, "已读：" + item.Title); DockPanel.SetDock(read, Dock.Right); grid.Children.Add(read);
            var text = new StackPanel();
            text.Children.Add(Paper.Text(NoticeLabel(item) + "  ·  " + DueLabel(item), 12, item.NoticeHours == 0 ? Paper.Coral : Paper.Blue));
            text.Children.Add(Paper.Text(item.Title, 15, Paper.Ink, true)); grid.Children.Add(text);
            var card = Paper.Card(grid, new Thickness(9, 6, 8, 7), Paper.White, Paper.Line, 9);
            card.Margin = new Thickness(0, 1, 2, 5); return card;
        }

        private void BuildRetention()
        {
            var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            tools.Children.Add(Paper.Text("截止后保留", 12, Paper.Soft));
            var hours = Paper.Input(); hours.Width = 53; hours.MaxLength = 4;
            hours.Text = retentionHours.ToString(CultureInfo.InvariantCulture);
            hours.Margin = new Thickness(5, 0, 4, 0); hours.Padding = new Thickness(5, 2, 4, 2);
            AutomationProperties.SetName(hours, "到期保留小时"); tools.Children.Add(hours);
            tools.Children.Add(Paper.Text("小时", 12, Paper.Soft));
            var save = SmallButton("保存", delegate {
                int value;
                if (!Int32.TryParse(hours.Text.Trim(), out value) || value < 1 || value > 8760)
                { SetError("请输入 1 到 8760 之间的整数小时。"); return; }
                TryUpdate(() => store.SetRetentionHours(value));
            });
            save.Margin = new Thickness(7, 0, 0, 0); tools.Children.Add(save); footer.Children.Add(tools);
        }

        private bool TryUpdate(Func<List<AgendaItem>> change, bool background = false)
        {
            try {
                items = change();
                retentionHours = store.RetentionHours;
                PocketStorageIssue = null;
                if (!background || !reviewing) SetError(null);
                Render(); OnAgendaChanged(); return true;
            }
            catch (Exception ex) {
                if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is FormatException ||
                    ex is InvalidOperationException || ex is ArgumentException)) throw;
                PocketStorageIssue = "无法读写待办，请稍后重试。";
                SetError(ex is ArgumentException || ex is InvalidOperationException ? ex.Message : PocketStorageIssue);
                OnAgendaChanged(); return false;
            }
        }

        private void SetError(string text)
        {
            error.Text = text ?? ""; error.Visibility = String.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void CheckReminders()
        {
            if (stopped) return;
            DateTimeOffset now = BeijingTime.Now;
            if (PocketStorageIssue == null && !items.Any(i => AgendaStore.NeedsAdvance(i, now, retentionHours))) return;
            var changes = new List<AgendaItem>();
            if (!TryUpdate(() => store.Advance(now, changes), true) || changes.Count == 0) return;
            var notify = ReminderDue;
            if (notify != null)
                foreach (var item in changes) notify(NoticeLabel(item) + " · " + item.Title);
        }

        public void Stop()
        {
            stopped = true; timer.Stop();
            if (parsing != null) parsing.Cancel();
        }
    }
}
