using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private void BuildUsageSettings(StackPanel form)
        {
            form.Children.Add(Paper.Text("哪些事交给模型？", 20, Paper.Ink, true));
            var note = Paper.Text("勾选后使用当前聊天模型。每项单独保存，从下一次请求起生效。", 12, Paper.Soft);
            note.Margin = new Thickness(0, 4, 0, 8); form.Children.Add(note);
            var chat = UsageGroup(form, "聊天里的工具");
            UsageChoice(chat, "公开搜索", () => DesktopPrefs.ModelSearch, v => DesktopPrefs.ModelSearch = v,
                "她选查词和来源，读完结果再回你。", "明确说「在知乎搜柯南」时直接列出搜索结果。");
            UsageChoice(chat, "知乎主页与网页", () => DesktopPrefs.ModelProfile, v => DesktopPrefs.ModelProfile = v,
                "她按「知乎」页的授权查资料、读页面。看本人头像还需开启整站浏览。", "明确查询主页栏目时直接列条目。聊天里查看本人头像需要开启此项。");
            UsageChoice(chat, "搜图、取图和发图", () => DesktopPrefs.ModelImages, v => DesktopPrefs.ModelImages = v,
                "她可以自己想主题、取图并选择发哪张。", "明确索要图片时使用快速找图；也可以直接转发已有图片。");

            var tasks = UsageGroup(form, "手记和陪伴");
            UsageChoice(tasks, "自主阅读选帖", () => DesktopPrefs.ModelReadingChoice, v => DesktopPrefs.ModelReadingChoice = v,
                "允许她看知乎时，她会自己选来源、挑帖子，也可以暂时不看。", "本机按兴趣挑帖，读后感仍交给模型。");
            UsageChoice(tasks, "对话亲密度", () => DesktopPrefs.ModelBond, v => DesktopPrefs.ModelBond = v,
                "她结合这段对话判断关系有没有变化。", "保留当前亲密度，聊天照常影响心情。");
            UsageChoice(tasks, "主动来信", () => DesktopPrefs.ModelInitiative, v => DesktopPrefs.ModelInitiative = v,
                "有开口机会时，她自己决定要不要说、接哪件事。", "暂停主动来信。待办提醒和看山小知识照常。", Reader.SetInitiativeEnabled);
            UsageChoice(tasks, "待办文字整理", () => DesktopPrefs.ModelAgenda, v => DesktopPrefs.ModelAgenda = v,
                "复杂交代交给模型拆分；单次倒计时仍由本机计算。", "用本机规则拆分和提取时间，加入前可编辑。");
            UsageChoice(tasks, "看山小知识", () => DesktopPrefs.ModelKnowledge, v => DesktopPrefs.ModelKnowledge = v,
                "她读摘录，决定这次要不要分享。", "本机按兴趣匹配摘录，手动打开仍能查看。");
            UsageChoice(tasks, "聊天记忆整理", () => DesktopPrefs.ModelLearning, v => DesktopPrefs.ModelLearning = v,
                "后台分批提炼最近未整理的聊天，存进记忆星图。", "暂停自动提炼，仍可说「记住」；重新开启后可继续整理旧聊天。");
            form.Children.Add(Paper.Text("普通聊天回复仍会调用模型。网站访问权限在「知乎」页设置。", 11, Paper.Soft));
        }

        private static StackPanel UsageGroup(StackPanel form, string title)
        {
            var body = new StackPanel();
            body.Children.Add(Paper.Text(title, 15, Paper.Blue, true));
            var card = Paper.Card(body, new Thickness(12, 10, 12, 9), Paper.White, Paper.Line, 6);
            card.Margin = new Thickness(0, 0, 0, 9);
            form.Children.Add(card);
            return body;
        }

        private void UsageChoice(Panel group, string name, Func<bool> read, Action<bool> set, string on, string off, Action<bool> saved = null)
        {
            var choice = new CheckBox { Content = name, Foreground = Paper.Ink, IsChecked = read(),
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 0, 2) };
            AutomationProperties.SetName(choice, name);
            group.Children.Add(choice);
            var detail = Paper.Text(read() ? on : off, 12, Paper.Soft);
            detail.Margin = new Thickness(21, 0, 0, 2);
            group.Children.Add(detail);
            RoutedEventHandler change = delegate {
                bool before = read(), enabled = choice.IsChecked == true;
                if (before == enabled) return;
                set(enabled);
                try {
                    DesktopPrefs.Save(service.DataDirectory);
                    detail.Text = enabled ? on : off;
                    detail.Foreground = Paper.Soft;
                } catch (Exception ex) {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    set(before);
                    choice.IsChecked = before;
                    detail.Text = "这项选择未保存：" + ex.Message;
                    detail.Foreground = Paper.Coral;
                    return;
                }
                if (saved != null) saved(enabled);
            };
            choice.Checked += change;
            choice.Unchecked += change;
        }
    }
}
