using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhihuPet
{
    // Both timer surfaces edit the same three strings. Keep incomplete drafts while
    // switching windows so correcting one field never restarts or changes a timer.
    internal sealed class FocusDurationInput : StackPanel
    {
        internal const int MaxSeconds = 99 * 3600 + 59 * 60 + 59;
        private readonly TextBox[] fields = new TextBox[3];
        private bool refreshing;

        internal FocusDurationInput(string[] draft, Action edited)
        {
            Orientation = Orientation.Horizontal;
            string[] names = { "小时", "分钟", "秒" };
            string[] units = { "时", "分", "秒" };
            for (int i = 0; i < fields.Length; i++)
            {
                int index = i;
                var field = Paper.Input();
                field.Width = 32; field.MinHeight = 28; field.Padding = new Thickness(1, 2, 1, 2);
                field.TextAlignment = TextAlignment.Center; field.Text = draft[i];
                field.ToolTip = names[i] + (i == 0 ? "（0–99）" : "（0–59）");
                AutomationProperties.SetName(field, "专注时长" + names[i]);
                field.GotKeyboardFocus += delegate { field.SelectAll(); };
                field.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                    if (!field.IsKeyboardFocusWithin) { field.Focus(); e.Handled = true; }
                };
                field.TextChanged += delegate {
                    if (refreshing) return;
                    draft[index] = field.Text; edited();
                };
                fields[i] = field; Children.Add(field);
                var label = Paper.Text(units[i], 12, Paper.Soft);
                label.Margin = new Thickness(3, 0, i == fields.Length - 1 ? 0 : 5, 0);
                Children.Add(label);
            }
        }

        internal void ShowDraft(string[] draft)
        {
            refreshing = true;
            try {
                for (int i = 0; i < fields.Length; i++)
                    if (fields[i].Text != draft[i]) fields[i].Text = draft[i];
            } finally { refreshing = false; }
        }

        internal static string Validate(string[] draft, out int seconds)
        {
            seconds = 0;
            for (int i = 0; i < draft.Length; i++)
            {
                string text = draft[i].Trim().Normalize(NormalizationForm.FormKC);
                if (text.Length == 0) continue; // An omitted component is zero.
                int number;
                if (!Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number))
                    return "时长请填整数";
                if (number > (i == 0 ? 99 : 59))
                    return i == 0 ? "小时请填 0–99" : i == 1 ? "分钟请填 0–59" : "秒请填 0–59";
                seconds += number * (i == 0 ? 3600 : i == 1 ? 60 : 1);
            }
            return seconds > 0 ? "" : "至少填 1 秒";
        }
    }
}
