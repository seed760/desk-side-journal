using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private void BuildUsageSettings(StackPanel form)
        {
            form.Children.Add(Paper.Text("用量偏好", 22, Paper.Ink, true));
            var intro = Paper.Text("为每件事选一种方式，点选即保存。", 12, Paper.Soft);
            intro.Margin = new Thickness(0, 3, 0, 12);
            form.Children.Add(intro);

            var web = UsageGroup(form, "联网与图片");
            GradeRow(web, "公开搜索", p => p.SearchGrade, (p, v) => p.SearchGrade = v,
                new[] { "关闭", "快速查询", "她自己查" },
                new[] { "不发起关键词搜索。公开网页开启时，仍能读你给的网址。", "你明确请她搜索时，本机直接列出结果和出处。",
                    "聊天时她选搜索词和来源，读到结果后决定要不要继续。" });
            BinaryRow(web, "公开网页", p => p.AllowPublicBrowsing, (p, v) => p.AllowPublicBrowsing = v,
                "关闭", "允许浏览", "暂停聊天里的公开网页浏览。知乎账号仍按原有授权访问。",
                "她可打开公开网址、顺着链接读下一页。使用独立的访客会话。");
            GradeRow(web, "搜图与发图", p => p.ImageGrade, (p, v) => p.ImageGrade = v,
                new[] { "关闭", "明确索图", "她自己挑" },
                new[] { "关闭联网找图和发送外部图片。", "你明确索图时由程序快速查找。",
                    "聊天时她可找图、取图，从实际取得的图片里选一张发给你。" });

            var reading = UsageGroup(form, "阅读与分享");
            GradeRow(reading, "她自己看知乎", p => p.ReadingGrade, (p, v) => p.ReadingGrade = v,
                new[] { "不主动看", "半自动", "自主阅读" },
                new[] { "暂停后台选帖，仍可手动一起看知乎。", "本机按兴趣挑帖，她读摘录、写心得，再决定想不想分享。",
                    "当前由她选择来源和候选帖子，也可跳过。自主连续翻页将在后续接入。" },
                delegate { ReadingChoiceSaved(true); });
            GradeRow(reading, "看山小知识", p => p.KnowledgeGrade, (p, v) => p.KnowledgeGrade = v,
                new[] { "不自动弹", "本机挑", "她来决定" },
                new[] { "停止自动分享。手点看山仍可取卡。",
                    "按兴趣匹配摘录，选卡不调用模型。", "每次机会让她读一条摘录，自选分享或沉默。" },
                NotifyKnowledgeChoice);

            var notebook = UsageGroup(form, "手记和陪伴");
            BinaryRow(notebook, "知乎主页与网页", p => p.ModelProfile, (p, v) => p.ModelProfile = v,
                "栏目摘要", "模型协助", "明确查询时由程序列出栏目条目。",
                "聊天时可调用已授权的资料。账号和栏目授权在「知乎」页设置。");
            BinaryRow(notebook, "主动来信", p => p.ModelInitiative && !p.MuteLetters,
                (p, v) => { p.ModelInitiative = v; p.MuteLetters = !v; },
                "暂停", "允许来信", "看山小知识和待办提醒仍各自运行。",
                "有开口机会时，她自己决定接哪件事，也可以沉默。",
                delegate { Reader.SetInitiativeEnabled(DesktopPrefs.ModelInitiative); });
            BinaryRow(notebook, "对话亲密度", p => p.ModelBond, (p, v) => p.ModelBond = v,
                "暂停变化", "随聊天变化", "保留当前亲密度，心情照常变化。", "她结合原话和前情判断这次相处的感受。");
            BinaryRow(notebook, "待办文字整理", p => p.ModelAgenda, (p, v) => p.ModelAgenda = v,
                "本机整理", "智能整理", "用本机规则把交代拆成草稿，加入前可编辑。",
                "复杂交代可交给模型拆分。已有待办和简单倒计时由本机处理。");
            var memory = Paper.Text("聊天记忆由她分批整理，已有星点可在「记忆」里查看。", 12, Paper.Soft);
            memory.Margin = new Thickness(2, 3, 0, 7);
            form.Children.Add(memory);
        }

        private static StackPanel UsageGroup(Panel form, string title)
        {
            var body = new StackPanel();
            body.Children.Add(Paper.Text(title, 16, Paper.Blue, true));
            var card = Paper.Card(body, new Thickness(13, 10, 13, 8), Paper.White, Paper.Line, 6);
            card.Margin = new Thickness(0, 0, 0, 10);
            form.Children.Add(card);
            return body;
        }

        private void GradeRow(Panel group, string name, Func<DesktopPreferences, UsageGrade> read,
            Action<DesktopPreferences, UsageGrade> write, string[] labels, string[] details, Action saved = null)
        {
            UsageRow(group, name, p => (int)read(p), (p, i) => write(p, (UsageGrade)i), labels, details, saved);
        }

        private void BinaryRow(Panel group, string name, Func<DesktopPreferences, bool> read,
            Action<DesktopPreferences, bool> write, string off, string on, string offDetail, string onDetail, Action saved = null)
        {
            UsageRow(group, name, p => read(p) ? 1 : 0, (p, i) => write(p, i == 1),
                new[] { off, on }, new[] { offDetail, onDetail }, saved);
        }

        private void UsageRow(Panel group, string name, Func<DesktopPreferences, int> read, Action<DesktopPreferences, int> write,
            string[] labels, string[] details, Action saved)
        {
            var heading = Paper.Text(name, 14, Paper.Ink, true);
            heading.Margin = new Thickness(0, 10, 0, 5);
            group.Children.Add(heading);
            var choices = new WrapPanel();
            AutomationProperties.SetLabeledBy(choices, heading);
            group.Children.Add(choices);
            var detail = Paper.Text(details[read(DesktopPrefs)], 12, Paper.Soft);
            detail.Margin = new Thickness(0, 2, 0, 4);
            group.Children.Add(detail);
            for (int i = 0; i < labels.Length; i++) {
                int index = i;
                var choice = new RadioButton { Content = labels[i], FontSize = 13, MinHeight = 29,
                    VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(9, 4, 9, 4),
                    Margin = new Thickness(0, 0, 5, 3), Cursor = Cursors.Hand, ToolTip = details[i],
                    IsChecked = read(DesktopPrefs) == i };
                Paper.FontRole(choice, "Face");
                if (!SystemParameters.HighContrast) choice.Template = (ControlTemplate)Stationery.Resources["UsageTab"];
                AutomationProperties.SetName(choice, name + " · " + labels[i]);
                AutomationProperties.SetHelpText(choice, details[i]);
                choices.Children.Add(choice);
                choice.Checked += delegate {
                    int before = read(DesktopPrefs);
                    if (before == index) return;
                    try { DesktopPrefs.SaveChoice(service.DataDirectory, p => write(p, index)); }
                    catch (Exception ex) {
                        if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                        ((RadioButton)choices.Children[before]).IsChecked = true;
                        detail.Text = "保存失败，仍使用「" + labels[before] + "」。" + ex.Message;
                        detail.Foreground = Paper.Coral;
                        return;
                    }
                    detail.Text = details[index];
                    detail.Foreground = Paper.Soft;
                    if (saved != null) saved();
                };
            }
        }
    }
}
