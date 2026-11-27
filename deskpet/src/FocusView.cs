using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private DispatcherTimer focusClock;
        private DateTime focusUntil;
        private int focusSeconds = 25 * 60, focusLeft;
        private readonly string[] focusDraft = new string[3];
        private string durationIssue = "";
        private string focusName = "", focusState = "ready", focusDiskIssue = "";
        private TextBlock focusDisplay, focusCaption;
        private TimerDial focusDial;
        private TextBox focusTask;
        private FocusDurationInput focusLength, pocketLength;
        private Button focusToggle, focusReset;
        private string FocusFile { get { return Path.Combine(service.DataDirectory, "focus.xml"); } }
        private bool IsFocusRunning { get { return focusState == "running"; } }
        private bool CanEditFocus { get { return !IsFocusRunning && focusState != "paused"; } }
        private void InitializeFocus()
        {
            try
            {
                if (File.Exists(FocusFile))
                {
                    var d = new XmlDocument { XmlResolver = null }; d.Load(FocusFile); var el = d.DocumentElement;
                    int seconds, remaining; DateTime until;
                    if (el == null || el.Name != "focus") throw new InvalidDataException();
                    if (el.HasAttribute("seconds")) {
                        if (!Int32.TryParse(el.GetAttribute("seconds"), out seconds) ||
                            seconds < 1 || seconds > FocusDurationInput.MaxSeconds) throw new InvalidDataException();
                    } else {
                        int minutes;
                        if (!Int32.TryParse(el.GetAttribute("minutes"), out minutes) ||
                            minutes < 1 || minutes > FocusDurationInput.MaxSeconds / 60) throw new InvalidDataException();
                        seconds = minutes * 60;
                    }
                    focusSeconds = seconds; focusName = el.GetAttribute("title");
                    string state = el.GetAttribute("state");
                    if (state == "running" && DateTime.TryParseExact(el.GetAttribute("until"), "o", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out until)) { focusState = state; focusUntil = until.ToUniversalTime(); }
                    else if (state == "paused" && Int32.TryParse(el.GetAttribute("left"), out remaining) &&
                        remaining > 0 && remaining <= seconds) { focusLeft = remaining; focusState = state; }
                    else if (state == "done") focusState = "done";
                }
            }
            catch (Exception) { focusDiskIssue = "上次的专注记录未能读取。"; }
            focusDraft[0] = (focusSeconds / 3600).ToString("00", CultureInfo.InvariantCulture);
            focusDraft[1] = (focusSeconds / 60 % 60).ToString("00", CultureInfo.InvariantCulture);
            focusDraft[2] = (focusSeconds % 60).ToString("00", CultureInfo.InvariantCulture);
            focusClock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            focusClock.Tick += delegate { TickFocus(); };
            if (IsFocusRunning) focusClock.Start();
        }
        private void SaveFocus()
        {
            string temp = null;
            try
            {
                Directory.CreateDirectory(service.DataDirectory);
                temp = FocusFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var writer = XmlWriter.Create(temp, new XmlWriterSettings { Indent = false }))
                {
                    writer.WriteStartElement("focus"); writer.WriteAttributeString("state", focusState);
                    writer.WriteAttributeString("seconds", focusSeconds.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("title", focusName); writer.WriteAttributeString("left", focusLeft.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("until", focusUntil.ToString("o", CultureInfo.InvariantCulture)); writer.WriteEndElement();
                }
                if (File.Exists(FocusFile)) File.Replace(temp, FocusFile, null); else File.Move(temp, FocusFile);
                focusDiskIssue = "";
            }
            catch (Exception) { focusDiskIssue = "专注进度暂时无法保存到本机。"; }
            finally { if (temp != null && File.Exists(temp)) { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } } }
        }
        private void StopFocus() { if (focusClock != null) focusClock.Stop(); }
        private int SecondsLeft()
        {
            if (IsFocusRunning) return (int)Math.Max(0, Math.Min(focusSeconds, Math.Ceiling((focusUntil - DateTime.UtcNow).TotalSeconds)));
            return focusState == "paused" ? focusLeft : focusState == "done" ? 0 : focusSeconds;
        }
        private void TickFocus()
        {
            if (IsFocusRunning && SecondsLeft() == 0)
            {
                focusState = "done"; focusLeft = 0; focusClock.Stop(); SaveFocus();
                FocusStateChanged();
                Tell(String.IsNullOrWhiteSpace(focusName) ? "这次专注结束啦，起来歇一小会儿吧。" :
                    "「" + focusName + "」的专注时间到了，起来歇一小会儿吧。");
            }
            else PaintFocus();
        }
        private void FocusStateChanged()
        {
            if (currentPage == "focus") RefreshStage();
            else SignalActivity();
            PaintFocus();
        }
        private void ToggleFocus()
        {
            if (durationIssue.Length != 0) return;
            int seconds = SecondsLeft();
            if (IsFocusRunning && seconds == 0) { TickFocus(); return; }
            if (IsFocusRunning) { focusState = "paused"; focusLeft = seconds; focusClock.Stop(); }
            else
            {
                if (focusState != "paused")
                {
                    if (focusTask != null) focusName = focusTask.Text.Trim();
                    seconds = focusSeconds;
                }
                focusUntil = DateTime.UtcNow.AddSeconds(seconds); focusState = "running"; focusClock.Start();
            }
            SaveFocus(); FocusStateChanged();
        }
        private void ResetFocus()
        {
            focusClock.Stop(); focusState = "ready"; focusLeft = 0; SaveFocus(); FocusStateChanged();
        }
        private void EditFocusDuration()
        {
            if (!CanEditFocus) return;
            if (focusLength != null) focusLength.ShowDraft(focusDraft);
            if (pocketLength != null) pocketLength.ShowDraft(focusDraft);
            int seconds;
            durationIssue = FocusDurationInput.Validate(focusDraft, out seconds);
            if (durationIssue.Length == 0 && (seconds != focusSeconds || focusState != "ready"))
            {
                focusSeconds = seconds; focusState = "ready"; SaveFocus();
            }
            PaintFocus();
        }
        private void PaintFocus()
        {
            int left = SecondsLeft();
            string time = durationIssue.Length > 0 ? "––:––" :
                (focusSeconds >= 3600 ? (left / 3600).ToString("00", CultureInfo.InvariantCulture) + ":" : "") +
                String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", left / 60 % 60, left % 60);
            var status = durationIssue.Length > 0 ? durationIssue : focusDiskIssue.Length > 0 ? focusDiskIssue : IsFocusRunning ? "专注中" :
                focusState == "paused" ? "已暂停" : focusState == "done" ? "本轮已完成" : "准备开始";
            if (focusDisplay != null)
            {
                focusDisplay.Text = time;
                focusDisplay.FontSize = time.Length > 5 ? 31 : 40;
                focusCaption.Text = status;
                focusCaption.Foreground = durationIssue.Length > 0 ? Paper.Coral : Paper.Blue;
                focusToggle.IsEnabled = durationIssue.Length == 0;
                focusReset.Visibility = focusState == "ready" ? Visibility.Collapsed : Visibility.Visible;
                focusDial.SetTime(durationIssue.Length > 0 ? 0 : left, focusSeconds);
            }
            if (pocketClock != null)
            {
                pocketClock.Text = time;
                pocketClock.FontSize = time.Length > 5 ? 24 : 30;
                pocketFocusButton.Content = IsFocusRunning ? "暂停" : focusState == "paused" ? "继续" : "开始";
                pocketFocusButton.IsEnabled = durationIssue.Length == 0;
                pocketLength.Visibility = CanEditFocus ? Visibility.Visible : Visibility.Collapsed;
                pocketReset.Visibility = focusState == "ready" ? Visibility.Collapsed : Visibility.Visible;
                string caption = String.IsNullOrWhiteSpace(focusName) || focusDiskIssue.Length > 0 || durationIssue.Length > 0
                    ? status : focusName;
                pocketFocusCaption.Text = caption;
                pocketFocusCaption.ToolTip = caption;
                pocketFocusCaption.Foreground = durationIssue.Length > 0 ? Paper.Coral : Paper.Soft;
            }
        }
        private UIElement FocusView()
        {
            var layout = new Grid(); layout.RowDefinitions.Add(Paper.Row()); layout.RowDefinitions.Add(Paper.Row(true));
            var title = Paper.Text("专注计时", 26, Paper.Ink, true); title.Margin = new Thickness(0, 0, 0, 12); Paper.Put(layout, title);
            var grid = new Grid();
            grid.RowDefinitions.Add(Paper.Row(true)); grid.RowDefinitions.Add(Paper.Row()); grid.RowDefinitions.Add(Paper.Row());
            var clock = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            focusCaption = Paper.Text("", 14, Paper.Blue, true); focusCaption.HorizontalAlignment = HorizontalAlignment.Center;
            focusDisplay = Paper.Text("", 40, Paper.Ink); focusDisplay.FontFamily = new FontFamily("Bahnschrift, Consolas"); focusDisplay.TextAlignment = TextAlignment.Center;
            clock.Children.Add(focusDisplay); clock.Children.Add(focusCaption);
            var dial = new Grid { Width = 212, Height = 212 };
            focusDial = new TimerDial { IsHitTestVisible = false };
            dial.Children.Add(focusDial); dial.Children.Add(clock);
            var clockScale = new Viewbox { Child = dial, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 1, 0, 4) };
            Paper.Put(grid, clockScale);
            var fields = new Grid { Margin = new Thickness(0, 2, 0, 14) };
            fields.ColumnDefinitions.Add(Paper.Col(true)); fields.ColumnDefinitions.Add(Paper.Col());
            var names = new StackPanel(); focusTask = Paper.Input(); focusTask.MaxLength = 96; focusTask.Text = focusName;
            focusTask.IsEnabled = CanEditFocus;
            var thisTask = focusTask;
            thisTask.TextChanged += delegate { if (thisTask.IsEnabled) { focusName = thisTask.Text; PaintFocus(); } };
            thisTask.LostKeyboardFocus += delegate { if (thisTask.IsEnabled) SaveFocus(); };
            Paper.Labelled(names, "这一段想做什么（可选）", focusTask); Paper.Put(fields, names);
            var times = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            focusLength = new FocusDurationInput(focusDraft, EditFocusDuration) { IsEnabled = CanEditFocus };
            Paper.Labelled(times, "时长", focusLength); Paper.Put(fields, times, 0, 1); Paper.Put(grid, fields, 1);
            focusToggle = Paper.Button(IsFocusRunning ? "暂停" : focusState == "paused" ? "继续专注" : "开始专注", ToggleFocus, true);
            focusReset = Paper.Button("重置", ResetFocus);
            var buttons = Paper.Buttons(focusToggle, focusReset);
            Paper.Put(grid, buttons, 2); PaintFocus();
            Paper.Put(layout, Paper.Card(grid, new Thickness(17, 7, 17, 13), NotebookInserts.Ruled, Paper.Line, 5), 1); return layout;
        }
    }
}
