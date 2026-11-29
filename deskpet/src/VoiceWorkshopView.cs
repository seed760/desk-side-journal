using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ZhihuPet
{
    internal sealed class VoiceWorkshopView : Expander
    {
        private readonly CompanionService service;
        private readonly string persona;
        private readonly ComboBox scenes = Paper.Choice();
        private readonly StackPanel body = new StackPanel(), choices = new StackPanel(), suggestions = new StackPanel();
        private readonly TextBlock line = Paper.Text("", 16, Paper.Ink, true), status = Paper.Text("", 12, Paper.Soft);
        private readonly TextBox sample = Paper.Input(true), habit = Paper.Input(true);
        private readonly Button generate, save, toggle, remove;
        private WorkshopRule saved;
        private string origin;
        private bool filling;
        private CancellationTokenSource pending;
        private VoiceScene Current { get { return (VoiceScene)scenes.SelectedItem; } }

        internal VoiceWorkshopView(CompanionService service, string persona)
        {
            this.service = service; this.persona = persona; Header = "试说一句";
            AutomationProperties.SetName(this, "试说一句");
            var card = Paper.Card(body, new Thickness(14), Paper.White, Paper.Line, 7);
            card.Margin = new Thickness(0,7,0,0); Content = card;
            foreach (var scene in VoiceWorkshop.Scenes) scenes.Items.Add(scene);
            scenes.SelectedIndex = 0; AutomationProperties.SetName(scenes, "试演场景");
            body.Children.Add(scenes);
            line.Margin = new Thickness(0,11,0,8); body.Children.Add(line);
            body.Children.Add(suggestions);
            generate = Paper.Button("生成三种说法", Generate, true);
            generate.ToolTip = "按已保存的人设，用当前聊天模型试演一次。";
            var skip = Paper.Button("换一道题", delegate { scenes.SelectedIndex = (scenes.SelectedIndex + 1) % scenes.Items.Count; });
            body.Children.Add(Buttons(generate, skip));
            body.Children.Add(choices);
            sample.MaxLength = 180; sample.MinHeight = 45;
            AutomationProperties.SetName(sample,"自写试演回答"); Paper.Labelled(body, "我选的回答 · 也可以自己写", sample);
            habit.MaxLength = 160; habit.MinHeight = 45;
            AutomationProperties.SetName(habit,"表达习惯预览"); Paper.Labelled(body, "会怎样说 · 保存前可修改", habit);
            save = Paper.Button("保存这条习惯", delegate { Edit(delegate {
                service.SaveWorkshopRule(persona, Current.Key, habit.Text, sample.Text, true, origin);
                LoadScene("已采用，下次聊到这个场景时生效。");
            }); }, true);
            toggle = Paper.Button("暂停使用", delegate { Edit(delegate {
                bool enabled = !saved.Enabled;
                service.SaveWorkshopRule(persona, Current.Key, saved.Guidance, saved.Sample, enabled, saved.Origin);
                LoadScene(enabled ? "已恢复这个场景的习惯。" : "这条习惯已暂停，可随时恢复。");
            }); });
            remove = Paper.Button("撤回习惯", delegate { Edit(delegate {
                service.RemoveWorkshopRule(persona, Current.Key); LoadScene("已撤回这条习惯。");
            }); });
            body.Children.Add(Buttons(save, toggle, remove));
            status.Margin = new Thickness(0,6,0,0); body.Children.Add(status);
            sample.TextChanged += delegate {
                if (filling) return;
                AbandonRequest();
                if (String.IsNullOrWhiteSpace(habit.Text) && !String.IsNullOrWhiteSpace(sample.Text))
                    habit.Text = "借用我写的样句的节奏，换成眼前这件事自己的说法。";
            };
            habit.TextChanged += delegate { if (!filling) { AbandonRequest(); save.IsEnabled = !String.IsNullOrWhiteSpace(habit.Text); } };
            scenes.SelectionChanged += delegate { LoadScene(null); };
            Unloaded += delegate { AbandonRequest(); };
            Collapsed += delegate { AbandonRequest(); };
            LoadScene(null);
        }

        private static WrapPanel Buttons(params Button[] buttons)
        {
            var row = new WrapPanel { Margin = new Thickness(0,4,0,2) };
            foreach (var button in buttons) { button.Margin = new Thickness(0,0,6,4); row.Children.Add(button); }
            return row;
        }

        private void Edit(Action change)
        {
            try { change(); }
            catch (Exception ex) { Notice(ex.Message, true); }
        }
        private void Notice(string message, bool error = false)
        { status.Text = message ?? ""; status.Foreground = error ? Paper.Coral : Paper.Soft; }

        private void LoadScene(string message)
        {
            AbandonRequest(); choices.Children.Clear();
            saved = service.WorkshopRuleFor(persona,Current.Key);
            line.Text = (Current.Key == "letter" ? "" : "“") + Current.Line + (Current.Key == "letter" ? "" : "”");
            SetDraft(saved == null ? "" : saved.Sample, saved == null ? "" : saved.Guidance, saved == null ? null : saved.Origin);
            toggle.Visibility = remove.Visibility = saved == null ? Visibility.Collapsed : Visibility.Visible;
            toggle.Content = saved != null && !saved.Enabled ? "恢复使用" : "暂停使用";
            Notice(message ?? (saved == null ? "试演不进入聊天记录和记忆星图。" :
                saved.Enabled ? "正在使用这项场景习惯。" : "这项场景习惯已暂停。"));
            ShowSuggestion();
        }

        private void ShowSuggestion()
        {
            suggestions.Children.Clear();
            if (saved != null) return;
            var candidate = VoiceWorkshop.Suggestions.FirstOrDefault(s => s.SceneKey == Current.Key);
            if (candidate == null) return;
            var evidence = service.WorkshopSuggestionFor(persona,candidate);
            if (evidence.Length == 0) return;
            var content = new StackPanel(); content.Children.Add(Paper.Text("聊天里提过的说法",13,Paper.Blue,true));
            foreach (var phrase in evidence) content.Children.Add(Paper.Text("“" + phrase + "”",12,Paper.Soft));
            content.Children.Add(Paper.Text(candidate.Guidance,14));
            content.Children.Add(Buttons(Paper.Button("放入预览",delegate {
                AbandonRequest(); SetDraft("",candidate.Guidance,"聊天反馈"); Notice("保存后才会使用这项习惯。");
            }), Paper.Button("略过这个建议",delegate { Edit(delegate {
                service.DismissWorkshopSuggestion(persona,candidate); ShowSuggestion(); Notice("这项建议已收起。");
            }); })));
            suggestions.Children.Add(Paper.Card(content,new Thickness(10),Paper.BlueTint,Paper.Line,6));
        }

        private void SetDraft(string text, string guidance, string source = null)
        {
            origin = source ?? "用户自写";
            filling = true;
            try { sample.Text = text; habit.Text = guidance; }
            finally { filling = false; }
            save.IsEnabled = !String.IsNullOrWhiteSpace(habit.Text);
        }

        private void AbandonRequest()
        {
            if (pending == null) return;
            var stale = pending; pending = null; stale.Cancel(); generate.IsEnabled = true;
        }

        private async void Generate()
        {
            if (pending != null) return;
            choices.Children.Clear(); generate.IsEnabled = false; Notice("她在试着用三种方式接这句话……");
            var request = new CancellationTokenSource(); pending = request;
            try
            {
                var result = await service.TryWorkshopSceneAsync(persona, Current.Key, request.Token);
                if (pending != request) return;
                foreach (var option in result.OrderBy(x => Guid.NewGuid()))
                {
                    var button = Paper.Button("", delegate {
                        SetDraft(option.line, option.habit, "口吻试演"); Notice("这句已放进预览，可以改完再保存。");
                    });
                    button.Content = Paper.Text(option.line, 14, Paper.Ink);
                    button.HorizontalContentAlignment = HorizontalAlignment.Left;
                    AutomationProperties.SetName(button, "选用：" + option.line);
                    button.Margin = new Thickness(0,4,0,0); choices.Children.Add(button);
                }
                choices.Children.Add(Paper.Button("三句都不像", delegate {
                    choices.Children.Clear(); SetDraft("", ""); sample.Focus(); Notice("自己写一句，或换一道题。");
                }));
                Notice("选一句像她的，或自己写。");
            }
            catch (OperationCanceledException) { if (pending == request) Notice("这次试演已取消。"); }
            catch (Exception ex) { if (pending == request) Notice(ex.Message, true); }
            finally
            {
                if (pending == request) { pending = null; generate.IsEnabled = true; }
                request.Dispose();
            }
        }
    }
}
