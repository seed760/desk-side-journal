using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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
            BuildModelUsageLedger(form);

            var web = UsageGroup(form, "联网与图片");
            GradeRow(web, "公开搜索", p => p.SearchGrade, (p, v) => p.SearchGrade = v,
                new[] { "关闭", "快速查询", "她自己查" },
                new[] { "停用搜索服务。允许浏览时，她仍可在网页里使用站内搜索。", "你明确请她搜索时，本机直接列出结果和出处。",
                    "聊天时她选搜索词和来源，读到结果后决定要不要继续。" });
            BinaryRow(web, "公开网页", p => p.AllowPublicBrowsing, (p, v) => p.AllowPublicBrowsing = v,
                "关闭", "允许浏览", "暂停聊天里的公开网页浏览。知乎账号仍按原有授权访问。",
                "她可找回以前的网址，在公开网站点标签、填搜索框、翻页。");
            GradeRow(web, "搜图与发图", p => p.ImageGrade, (p, v) => p.ImageGrade = v,
                new[] { "关闭", "明确索图", "她自己挑" },
                new[] { "关闭联网找图和发送外部图片。", "你明确索图时由程序快速查找。",
                    "聊天时她可找图、取图，从实际取得的图片里选一张发给你。" });

            var reading = UsageGroup(form, "阅读与分享");
            GradeRow(reading, "她自己看知乎", p => p.ReadingGrade, (p, v) => p.ReadingGrade = v,
                new[] { "不主动看", "半自动", "自主阅读" },
                new[] { "暂停后台选帖，仍可手动一起看知乎。", "本机按兴趣挑帖，她读摘录、写心得，再决定想不想分享。",
                    "她能从知乎首页或热榜打开网页、翻页和接着读，也能随时离开。已授权整站时读登录页，也可用公开访客页。两种网页都关闭时，仅从可用的知乎接口选帖。" },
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
            var context = UsageGroup(form, "聊天和来信随附的资料");
            BinaryRow(context, "天气", p => p.IncludeChatWeather, (p,v) => p.IncludeChatWeather=v,
                "不自动带入", "自动带入", "需要天气时，她仍可按已有权限调用天气工具。",
                "把天气页已有的地点和天气带进聊天；来信还要开启天气话题。", ScheduleContextRead);
            BinaryRow(context, "待办清单", p => p.IncludeChatAgenda, (p,v) => p.IncludeChatAgenda=v,
                "不自动带入", "自动带入", "停止随聊天和来信附上清单，手记里的待办和到期提醒照常使用。",
                "把手记里的当前待办一并发给模型；来信还要开启待办话题。", ScheduleContextRead);
            BinaryRow(context, "内圈记忆星", p => p.IncludeChatMemoryStars, (p,v) => p.IncludeChatMemoryStars=v,
                "不自动带入", "自动带入", "需要回想时她仍可主动翻日记。相处约定沿用下方的篇幅设置。",
                "随聊天和来信附上一份内圈记忆短目录。", ScheduleContextRead);
            var diary = UsageGroup(form, "她的日记本");
            var budgets = DesktopPreferences.AgreementBudgets;
            UsageRow(diary, "每轮约定篇幅", p => Array.IndexOf(budgets, p.AgreementBudgetTokens),
                (p, i) => p.AgreementBudgetTokens = budgets[i],
                new[] { "轻量 · 480", "均衡 · 1200", "宽裕 · 2400" },
                new[] { "聊天和来信自动带入的约定短句最多约 480 token。她还可以翻有效约定目录。",
                    "约定较多时，每轮可带入最多约 1200 token 的相关短句。",
                    "每轮为约定短句留出最多约 2400 token，只按实际带入的内容占用上下文。" },
                ScheduleContextRead);
            var frequencies = new[] { "manual", "fortnightly", "light", "normal", "frequent" };
            var lastUsage=service.LastCatalogUsage();
            if (lastUsage!=null) diary.Children.Add(Paper.Text(lastUsage,12,Paper.Soft));
            UsageRow(diary, "回看旧日记", p => Array.IndexOf(frequencies, p.DiaryReviewFrequency),
                (p, i) => p.DiaryReviewFrequency = frequencies[i],
                new[] { "仅手动", "每两周", "每周", "每天", "每六小时" },
                new[] { "点「现在整理」可分批看完这轮旧页。", "一轮看完后等十四天，在线时每批最多回看三页。", "每隔七天开始一轮，在线时分批接着看。",
                    "每隔一天开始一轮，在线时分批接着看。", "每隔六小时开始一轮，在线时分批接着看。" });
            BuildDiaryReviewLimit(diary);
            diary.Children.Add(Paper.Text("日记超出上限时，至少四分之三的名额留给等得最久的页，其余优先看最近有新出处或由你改过的页。",12,Paper.Soft));
            var note = Paper.Text("巡检频率和每轮覆盖页数会影响后期的记忆召回和聊天选题。回看得越及时，旧事的分数和连线就越早有机会更新，她也可能更早想起相关的话题。还没有分数的旧手记会分批重读。压缩时她核对将移出的约定，早期压过或需要来源授权的原话可点「补查旧约定」。", 12, Paper.Soft);
            diary.Children.Add(note);
            var status = Paper.Text(service.MemoryLearningStatus, 12, Paper.Soft);
            var review = Paper.Button("现在整理", null);
            var backfill = Paper.Button("补查旧约定", null);
            review.HorizontalAlignment = HorizontalAlignment.Left;
            review.Click += async delegate {
                review.IsEnabled = backfill.IsEnabled = false;
                status.Text = "她在翻手记……";
                try {
                    await service.ReviewDiaryAsync(CancellationToken.None);
                    status.Text = service.MemoryLearningStatus;
                } catch (OperationCanceledException) {
                    status.Text = "这次整理已结束。";
                } finally { review.IsEnabled = backfill.IsEnabled = true; }
            };
            diary.Children.Add(review);
            backfill.HorizontalAlignment = HorizontalAlignment.Left;
            backfill.Click += async delegate {
                review.IsEnabled = backfill.IsEnabled = false;
                status.Text = "她在核对已经压缩的原话……";
                var progress = new Progress<string>(text => { if (!backfill.IsEnabled) status.Text = text; });
                try {
                    await Task.Run(() => service.BackfillLegacyAgreementsWithProgressAsync(CancellationToken.None, progress));
                    status.Text = service.MemoryLearningStatus;
                } catch (OperationCanceledException) {
                    status.Text = "补查已暂停，下次从已保存的进度继续。";
                } finally { review.IsEnabled = backfill.IsEnabled = true; }
            };
            diary.Children.Add(backfill);
            diary.Children.Add(status);
        }

        private void BuildDiaryReviewLimit(Panel diary)
        {
            var limits=DesktopPreferences.DiaryReviewLimits;
            var editor=new WrapPanel {Margin=new Thickness(0,2,0,4)};
            var field=Paper.Input();
            field.Width=88;
            field.Text=DesktopPrefs.CustomDiaryReviewPages.ToString(System.Globalization.CultureInfo.InvariantCulture);
            AutomationProperties.SetName(field,"自定义巡检页数");
            var save=Paper.Button("保存页数",null);
            var feedback=Paper.Text("",12,Paper.Soft);
            Action showEditor=delegate {
                editor.Visibility=DesktopPrefs.DiaryReviewLimit==-1 ? Visibility.Visible : Visibility.Collapsed;
                feedback.Visibility=editor.Visibility;
                field.Text=DesktopPrefs.CustomDiaryReviewPages.ToString(System.Globalization.CultureInfo.InvariantCulture);
                feedback.Text="";
            };
            UsageRow(diary,"每轮巡检上限",p=>Array.IndexOf(limits,p.DiaryReviewLimit),(p,i)=>p.DiaryReviewLimit=limits[i],
                new[]{"100 页","300 页","500 页","无上限","手动输入"},
                new[]{"每轮最多安排 100 页。","每轮最多安排 300 页。","每轮最多安排 500 页。","这一轮会排入当时可读的全部日记页。","填入正整数，按回车或点保存生效。"},showEditor);
            editor.Children.Add(field); editor.Children.Add(save);
            diary.Children.Add(editor); diary.Children.Add(feedback);
            Action apply=delegate {
                int count;
                if (!int.TryParse(field.Text.Trim(),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out count) || count<1) {
                    feedback.Text="请输入大于零的整数。当前上限为 "+DesktopPrefs.CustomDiaryReviewPages+" 页。";
                    return;
                }
                try {
                    DesktopPrefs.SaveChoice(service.DataDirectory,p=>p.CustomDiaryReviewPages=count);
                    feedback.Text="已保存，每轮最多 "+count+" 页。";
                } catch (Exception e) {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    feedback.Text="页数未保存。"+e.Message;
                }
            };
            save.Click+=delegate { apply(); };
            field.KeyDown+=(sender,e)=>{ if(e.Key==Key.Enter) { apply(); e.Handled=true; } };
            showEditor();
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
            string[] labels, string[] details, Action saved = null)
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
