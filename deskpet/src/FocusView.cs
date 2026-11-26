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
        private int focusMinutes = 25, focusLeft;
        private string focusName = "", focusState = "ready", focusDiskIssue = "";
        private TextBlock focusDisplay, focusCaption;
        private TimerDial focusDial;
        private TextBox focusTask;
        private ComboBox focusLength;
        private Button focusToggle;
        private string FocusFile { get { return Path.Combine(service.DataDirectory, "focus.xml"); } }
        private bool IsFocusRunning { get { return focusState == "running"; } }
        private static readonly int[] durations = { 1, 5, 15, 25, 45, 60 };
        private void InitializeFocus()
        {
            try
            {
                if (File.Exists(FocusFile))
                {
                    var d = new XmlDocument { XmlResolver = null }; d.Load(FocusFile); var el = d.DocumentElement;
                    int minutes, remaining; DateTime until;
                    if (el.Name != "focus" || !Int32.TryParse(el.GetAttribute("minutes"), out minutes) ||
                        Array.IndexOf(durations, minutes) < 0) throw new InvalidDataException();
                    focusMinutes = minutes; focusName = el.GetAttribute("title");
                    string state = el.GetAttribute("state");
                    if (state == "running" && DateTime.TryParseExact(el.GetAttribute("until"), "o", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out until)) { focusState = state; focusUntil = until.ToUniversalTime(); }
                    else if (state == "paused" && Int32.TryParse(el.GetAttribute("left"), out remaining) &&
                        remaining > 0 && remaining <= minutes * 60) { focusLeft = remaining; focusState = state; }
                    else if (state == "done") focusState = "done";
                }
            }
            catch (Exception) { focusDiskIssue = "上次的专注记录未能读取。"; }
            focusClock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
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
                    writer.WriteAttributeString("minutes", focusMinutes.ToString(CultureInfo.InvariantCulture));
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
            if (IsFocusRunning) return (int)Math.Max(0, Math.Min(86400, Math.Ceiling((focusUntil - DateTime.UtcNow).TotalSeconds)));
            return focusState == "paused" ? focusLeft : focusState == "done" ? 0 : focusMinutes * 60;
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
            int seconds = SecondsLeft();
            if (IsFocusRunning && seconds == 0) { TickFocus(); return; }
            if (IsFocusRunning) { focusState = "paused"; focusLeft = seconds; focusClock.Stop(); }
            else
            {
                if (focusState != "paused")
                {
                    if (focusTask != null) focusName = focusTask.Text.Trim();
                    seconds = focusMinutes * 60;
                }
                focusUntil = DateTime.UtcNow.AddSeconds(seconds); focusState = "running"; focusClock.Start();
            }
            SaveFocus(); FocusStateChanged();
        }
        private void ResetFocus()
        {
            focusClock.Stop(); focusState = "ready"; focusLeft = 0; SaveFocus(); FocusStateChanged();
        }
        private void PaintFocus()
        {
            int left = SecondsLeft();
            var time = String.Format("{0:00}:{1:00}", left / 60, left % 60);
            var status = focusDiskIssue.Length > 0 ? focusDiskIssue : IsFocusRunning ? "专注中" :
                focusState == "paused" ? "已暂停" : focusState == "done" ? "本轮已完成" : "准备开始";
            if (focusDisplay != null)
            {
                focusDisplay.Text = time;
                focusCaption.Text = status;
                focusDial.SetTime(left, focusMinutes * 60);
            }
            if (pocketClock != null)
            {
                pocketClock.Text = time;
                pocketFocusButton.Content = IsFocusRunning ? "暂停" : focusState == "paused" ? "继续" : "开始";
                string caption = String.IsNullOrWhiteSpace(focusName) || focusDiskIssue.Length > 0
                    ? status : focusName;
                pocketFocusCaption.Text = caption;
                pocketFocusCaption.ToolTip = caption;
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
            focusTask.IsEnabled = !IsFocusRunning && focusState != "paused";
            var thisTask = focusTask;
            thisTask.TextChanged += delegate { if (thisTask.IsEnabled) focusName = thisTask.Text; };
            thisTask.LostKeyboardFocus += delegate { if (thisTask.IsEnabled) SaveFocus(); };
            Paper.Labelled(names, "这一段想做什么（可选）", focusTask); Paper.Put(fields, names);
            var times = new StackPanel { Width = 96, Margin = new Thickness(12, 0, 0, 0) };
            focusLength = Paper.Choice(); foreach (var duration in durations) focusLength.Items.Add(duration + " 分钟");
            focusLength.SelectedIndex = Array.IndexOf(durations, focusMinutes); focusLength.IsEnabled = focusTask.IsEnabled;
            var thisLength = focusLength;
            thisLength.SelectionChanged += delegate {
                if (thisLength.SelectedIndex < 0) return;
                focusMinutes = durations[thisLength.SelectedIndex]; focusState = "ready"; SaveFocus(); PaintFocus();
            };
            Paper.Labelled(times, "时长", focusLength); Paper.Put(fields, times, 0, 1); Paper.Put(grid, fields, 1);
            focusToggle = Paper.Button(IsFocusRunning ? "暂停" : focusState == "paused" ? "继续专注" : "开始专注", ToggleFocus, true);
            var buttons = Paper.Buttons(focusToggle);
            if (focusState != "ready") buttons.Children.Add(Paper.Button("重置", ResetFocus));
            Paper.Put(grid, buttons, 2); PaintFocus();
            Paper.Put(layout, Paper.Card(grid, new Thickness(17, 7, 17, 13), NotebookInserts.Ruled, Paper.Line, 5), 1); return layout;
        }
    }
}
