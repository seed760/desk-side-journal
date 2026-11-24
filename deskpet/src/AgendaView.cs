using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class AgendaItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string CreatedUtc { get; set; }
        public string DueUtc { get; set; }
        public bool Done { get; set; }
        public bool Reminded { get; set; }
    }

    internal sealed class AgendaStore
    {
        private readonly string directory;
        private readonly string path;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        internal AgendaStore(string dataDirectory)
        {
            directory = string.IsNullOrWhiteSpace(dataDirectory)
                ? ProjectStorage.PrepareDefault()
                : Path.GetFullPath(dataDirectory);
            path = Path.Combine(directory, "agenda.json");
        }

        internal static string Stamp(DateTimeOffset time)
        {
            return time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
        }

        internal static DateTimeOffset Parse(string stamp)
        {
            return DateTimeOffset.ParseExact(stamp, "o", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        }

        internal List<AgendaItem> Read()
        {
            return Change(null);
        }

        internal List<AgendaItem> Add(string title, DateTimeOffset? due, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 120)
                throw new ArgumentException("待办名称需要 1 至 120 个字符。");
            return Change(items =>
            {
                items.Add(new AgendaItem
                {
                    Id = Guid.NewGuid().ToString("N"), Title = title.Trim(),
                    CreatedUtc = Stamp(now), DueUtc = due.HasValue ? Stamp(due.Value) : null
                });
                return true;
            });
        }

        internal List<AgendaItem> SetDone(string id, bool done)
        {
            return Change(items =>
            {
                var item = items.FirstOrDefault(x => x.Id == id);
                if (item == null || item.Done == done) return false;
                item.Done = done;
                return true;
            });
        }

        internal List<AgendaItem> Delete(string id)
        {
            return Change(items => items.RemoveAll(x => x.Id == id) > 0);
        }

        internal List<AgendaItem> TakeDue(DateTimeOffset now, List<string> titles)
        {
            return Change(items =>
            {
                foreach (AgendaItem item in items)
                {
                    if (!IsDue(item, now)) continue;
                    item.Reminded = true;
                    titles.Add(item.Title);
                }
                return titles.Count > 0;
            });
        }

        internal static bool IsDue(AgendaItem item, DateTimeOffset now)
        {
            return !item.Done && !item.Reminded && item.DueUtc != null && Parse(item.DueUtc) <= now;
        }

        // Read the latest state while holding the writer lock, including for timer updates.
        private List<AgendaItem> Change(Func<List<AgendaItem>, bool> update)
        {
            Directory.CreateDirectory(directory);
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var items = File.Exists(path)
                    ? json.Deserialize<List<AgendaItem>>(File.ReadAllText(path, Encoding.UTF8))
                    : new List<AgendaItem>();
                if (items == null || items.Any(x => x == null || string.IsNullOrEmpty(x.Id) || string.IsNullOrEmpty(x.Title)))
                    throw new InvalidDataException("待办文件格式有误。");
                foreach (AgendaItem item in items)
                {
                    Parse(item.CreatedUtc);
                    if (item.DueUtc != null) Parse(item.DueUtc);
                }
                if (update != null && update(items)) Save(items);
                return items;
            }
        }

        private void Save(List<AgendaItem> items)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] data = new UTF8Encoding(false).GetBytes(json.Serialize(items));
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }

    public sealed partial class AgendaView : Grid
    {
        private readonly AgendaStore store;
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly TextBlock counts = new TextBlock();
        private readonly TextBlock error = new TextBlock();
        private readonly TextBox name = new TextBox();
        private readonly TextBox time = new TextBox();
        private readonly DatePicker date = new DatePicker();
        private readonly CheckBox wantsReminder = new CheckBox { Content = "到点提醒" };
        private readonly WrapPanel schedule = new WrapPanel();
        private readonly StackPanel list = new StackPanel();
        private List<AgendaItem> items = new List<AgendaItem>();
        private bool stopped;

        public event Action<string> ReminderDue;

        public AgendaView(string dataDirectory)
        {
            store = new AgendaStore(dataDirectory);
            Language = XmlLanguage.GetLanguage("zh-CN");
            RowDefinitions.Add(Paper.Row()); RowDefinitions.Add(Paper.Row(true));
            RowDefinitions.Add(Paper.Row()); RowDefinitions.Add(Paper.Row());
            BuildHeader();
            BuildEntry();
            error.Foreground = Paper.Coral;
            error.FontSize = 13;
            error.TextWrapping = TextWrapping.Wrap;
            error.Visibility = Visibility.Collapsed;
            error.Margin = new Thickness(0, 0, 0, 8);
            Place(error, 2);
            var scroll = new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Place(scroll, 1);
            TryUpdate(store.Read);
            timer.Interval = TimeSpan.FromSeconds(5);
            timer.Tick += delegate { CheckReminders(); };
            timer.Start();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckReminders));
        }

        public void Stop()
        {
            stopped = true;
            timer.Stop();
        }

        private void Place(UIElement control, int row)
        {
            SetRow(control, row);
            Children.Add(control);
        }

        private void BuildHeader()
        {
            var header = new StackPanel();
            header.Children.Add(Paper.Text("学习待办", 29, Paper.Ink, true));
            counts.FontSize = 13;
            counts.FontFamily = Paper.BodyFace; counts.Foreground = Paper.Soft;
            counts.Margin = new Thickness(1, 6, 0, 0);
            header.Children.Add(counts);
            Place(new Border { Child = header, BorderBrush = Paper.ColorOf("#AEC2C8"),
                BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 12) }, 0);
        }

        private void BuildEntry()
        {
            var fields = new StackPanel();
            var input = new Grid { Background = Brushes.Transparent };
            input.ColumnDefinitions.Add(Paper.Col());
            input.ColumnDefinitions.Add(new ColumnDefinition());
            input.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var plus = Paper.Text("＋", 20, Paper.Blue);
            plus.Margin = new Thickness(4, 0, 3, 0); input.Children.Add(plus);
            name.MaxLength = 120;
            name.FontSize = 14; name.FontFamily = Paper.BodyFace;
            name.Foreground = Paper.Ink;
            name.Padding = new Thickness(8, 5, 8, 5);
            name.VerticalContentAlignment = VerticalAlignment.Center;
            name.BorderThickness = new Thickness(0);
            name.ToolTip = "例如：整理第三章的笔记";
            AutomationProperties.SetName(name, "待办名称");
            name.Background = Brushes.Transparent; name.CaretBrush = Paper.Blue;
            var editor = new Grid(); editor.Children.Add(name);
            var hint = Paper.Text("记一件事…", 14, Paper.Soft);
            hint.Margin = new Thickness(9, 0, 0, 0); hint.IsHitTestVisible = false;
            name.TextChanged += delegate { hint.Visibility = name.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            editor.Children.Add(hint); Paper.Put(input, editor, 0, 1);
            var add = Paper.Button("添加", AddItem, true);
            add.Margin = new Thickness(6, 0, 0, 0);
            add.MinWidth = 57; add.MinHeight = 29;
            SetColumn(add, 2);
            input.Children.Add(add);
            name.KeyDown += OnEnter;
            time.KeyDown += OnEnter;
            fields.Children.Add(new Border { Child = input, Background = Paper.Muted, BorderBrush = Paper.Line,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5) });
            wantsReminder.Foreground = Paper.Soft;
            wantsReminder.FontSize = 13;
            wantsReminder.Margin = new Thickness(4, 7, 0, 0);
            wantsReminder.VerticalContentAlignment = VerticalAlignment.Center;
            wantsReminder.Checked += delegate
            {
                var future = DateTime.Now.AddMinutes(30);
                date.SelectedDate = future.Date;
                time.Text = future.ToString("HH:mm", CultureInfo.InvariantCulture);
                schedule.Visibility = Visibility.Visible;
            };
            wantsReminder.Unchecked += delegate { schedule.Visibility = Visibility.Collapsed; };
            fields.Children.Add(wantsReminder);
            schedule.Visibility = Visibility.Collapsed;
            schedule.Margin = new Thickness(0, 9, 0, 0);
            date.Width = 147;
            date.FontSize = 14;
            date.SelectedDateFormat = DatePickerFormat.Short;
            date.DisplayDateStart = DateTime.Today;
            AutomationProperties.SetName(date, "提醒日期");
            schedule.Children.Add(date);
            time.Width = 65;
            time.FontSize = 14;
            time.TextAlignment = TextAlignment.Center;
            time.VerticalContentAlignment = VerticalAlignment.Center;
            time.MaxLength = 5;
            time.Margin = new Thickness(8, 0, 0, 0);
            time.ToolTip = "24 小时制，如 16:30";
            AutomationProperties.SetName(time, "提醒时间，24 小时制");
            schedule.Children.Add(time);
            fields.Children.Add(schedule);
            fields.Margin = new Thickness(0, 10, 0, 0);
            Place(fields, 3);
        }

        private void OnEnter(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                e.Handled = true;
                AddItem();
            }
        }

        private void AddItem()
        {
            string title = name.Text.Trim();
            if (title.Length == 0)
            {
                SetError("先写下要做的事。");
                name.Focus();
                return;
            }
            DateTimeOffset? due = null;
            if (wantsReminder.IsChecked == true)
            {
                DateTime clock;
                if (!date.SelectedDate.HasValue || !DateTime.TryParseExact(time.Text.Trim(),
                    new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out clock))
                {
                    SetError("请选择日期，并输入 24 小时制时间，例如 16:30。");
                    return;
                }
                DateTime wall = DateTime.SpecifyKind(date.SelectedDate.Value.Date + clock.TimeOfDay, DateTimeKind.Unspecified);
                if (TimeZoneInfo.Local.IsInvalidTime(wall))
                {
                    SetError("这个时间处于夏令时跳转时段，请换一个时间。");
                    return;
                }
                due = new DateTimeOffset(wall, TimeZoneInfo.Local.GetUtcOffset(wall));
                if (due.Value <= DateTimeOffset.Now)
                {
                    SetError("提醒时间需要晚于现在。");
                    return;
                }
            }
            if (TryUpdate(() => store.Add(title, due, DateTimeOffset.Now)))
            {
                name.Clear();
                wantsReminder.IsChecked = false;
                name.Focus();
            }
        }

        private bool TryUpdate(Func<List<AgendaItem>> change)
        {
            try
            {
                items = change();
                PocketStorageIssue = null;
                SetError(null);
                Render();
                OnAgendaChanged();
                return true;
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is FormatException ||
                      ex is InvalidOperationException || ex is ArgumentException || ex is InvalidDataException)) throw;
                Render();
                PocketStorageIssue = "无法读写待办，请稍后重试。";
                SetError("无法读写待办。请检查数据文件和目录权限后重试。");
                OnAgendaChanged();
                return false;
            }
        }

        private void SetError(string message)
        {
            error.Text = message ?? "";
            error.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Render()
        {
            list.Children.Clear();
            int done = items.Count(i => i.Done);
            counts.Text = (items.Count - done) + " 项待办 · " + done + " 项已完成";
            if (items.Count == 0)
            {
                list.Children.Add(new TextBlock { Text = "还没有待办", Foreground = Paper.Soft, FontSize = 14,
                    Margin = new Thickness(0, 17, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
                return;
            }
            foreach (AgendaItem item in OrderedItems)
            {
                list.Children.Add(MakeRow(item));
            }
        }

        private UIElement MakeRow(AgendaItem item)
        {
            var row = new Grid { MinHeight = 48 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var check = new CheckBox { Template = Paper.TaskTick, IsChecked = item.Done, VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 11, 0) };
            string toggle = (item.Done ? "重新打开" : "标为完成") + "：" + item.Title;
            check.ToolTip = toggle;
            AutomationProperties.SetName(check, toggle);
            check.Click += delegate { TryUpdate(() => store.SetDone(item.Id, check.IsChecked == true)); };
            row.Children.Add(check);
            var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var title = new TextBlock { Text = item.Title, FontSize = 16, FontFamily = Paper.BodyFace, Foreground = item.Done ? Paper.Soft : Paper.Ink,
                TextWrapping = TextWrapping.Wrap };
            if (item.Done) title.TextDecorations = TextDecorations.Strikethrough;
            detail.Children.Add(title);
            if (item.DueUtc != null)
            {
                string when = AgendaStore.Parse(item.DueUtc).ToLocalTime().ToString("M 月 d 日 HH:mm",
                    CultureInfo.InvariantCulture);
                detail.Children.Add(new TextBlock { Text = (item.Reminded ? "已提醒 · " : "提醒 · ") + when,
                    Foreground = item.Reminded || item.Done ? Paper.Soft : Paper.Blue, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
            }
            SetColumn(detail, 1);
            row.Children.Add(detail);
            var delete = Paper.Button("×", () => TryUpdate(() => store.Delete(item.Id)));
            delete.ToolTip = "删除这项待办"; delete.FontSize = 17; delete.Foreground = Paper.Soft;
            delete.MinWidth = 26; delete.MinHeight = 26; delete.Padding = new Thickness(3, 0, 3, 0);
            delete.Background = Brushes.Transparent; delete.BorderThickness = new Thickness(0);
            delete.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(delete, "删除：" + item.Title);
            SetColumn(delete, 2);
            row.Children.Add(delete);
            return new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Paper.Line,
                Padding = new Thickness(3, 2, 0, 2), Child = row };
        }

        private void CheckReminders()
        {
            var notify = ReminderDue;
            if (stopped || notify == null) return;
            DateTimeOffset now = DateTimeOffset.Now;
            if (!items.Any(item => AgendaStore.IsDue(item, now))) return;
            var due = new List<string>();
            if (!TryUpdate(() => store.TakeDue(now, due)) || due.Count == 0) return;
            string title = due[0].Length > 38 ? due[0].Substring(0, 38) + "…" : due[0];
            notify(due.Count == 1 ? "到时间了：" + title : "有 " + due.Count + " 项待办到时间了，第一项是「" + title + "」。");
        }
    }
}
