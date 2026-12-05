using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace ZhihuPet
{
    internal enum DeviceFeature { Location, Microphone }

    internal sealed class DevicePermissions
    {
        private sealed class Choices
        {
            public bool? Location { get; set; }
            public bool? Microphone { get; set; }
            public bool PreferSystemTyping { get; set; }
        }
        private static readonly object FileGate = new object();
        private readonly string file;
        private readonly Func<Window, DeviceFeature, bool?> ask;
        internal event Action<DeviceFeature> Changed;

        internal DevicePermissions(string directory, Func<Window, DeviceFeature, bool?> ask = null)
        {
            file = Path.Combine(directory, "device-access.json");
            this.ask = ask ?? ShowQuestion;
        }

        private Choices Load()
        {
            if (!File.Exists(file)) return new Choices();
            try { return new JavaScriptSerializer().Deserialize<Choices>(File.ReadAllText(file)) ?? new Choices(); }
            catch (ArgumentException) { return new Choices(); }
            catch (InvalidOperationException) { return new Choices(); }
        }

        internal bool? Get(DeviceFeature feature)
        {
            lock (FileGate)
            {
                var choices = Load();
                return feature == DeviceFeature.Location ? choices.Location : choices.Microphone;
            }
        }

        internal void Set(DeviceFeature feature, bool? value)
        {
            Save(choices => {
                if (feature == DeviceFeature.Location) choices.Location = value; else choices.Microphone = value;
            });
            var notify = Changed;
            if (notify != null) notify(feature);
        }

        internal bool PreferSystemTyping
        {
            get { lock (FileGate) return Load().PreferSystemTyping; }
            set { Save(choices => choices.PreferSystemTyping = value); }
        }

        private void Save(Action<Choices> change)
        {
            lock (FileGate)
            {
                var choices = Load();
                change(choices);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(choices), new UTF8Encoding(false));
                    if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
                }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
        }

        internal bool? Request(Window owner, DeviceFeature feature)
        {
            bool? known = Get(feature);
            if (known.HasValue) return known;
            var decision = ask(owner, feature);
            if (decision.HasValue) Set(feature, decision);
            return decision;
        }

        private bool? ShowQuestion(Window owner, DeviceFeature feature)
        {
            bool location = feature == DeviceFeature.Location;
            var dialog = new Window { Title = location ? "天气定位" : "语音输入", Width = 310,
                FontFamily = Paper.Face, Background = Paper.Canvas, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen };
            if (owner != null && owner.IsVisible) { dialog.Owner = owner; dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            var body = new StackPanel { Margin = new Thickness(17,14,17,15) };
            body.Children.Add(Paper.Text(location ? "想看你附近的天气吗？" : "允许用麦克风听写吗？", 19, Paper.Ink, true));
            var info = Paper.Text(location ? "允许后优先使用 Windows 大致位置。无结果时用 IP 向 ipwho.is 估算城市，再向 Open-Meteo 查天气。聊天中她能看到天气地点和观测，也能刷新。"
                : "点话筒才开始听写，默认使用本机中文识别。也可自行切换至微软在线语音键入。文字先放进输入框，由你决定是否发送。", 13, Paper.Soft);
            info.Margin = new Thickness(0,8,0,12); body.Children.Add(info);
            bool? result = null;
            bool online = false;
            var yes = Paper.Button(location ? "允许定位" : "本机听写", delegate { result = true; dialog.Close(); }, true);
            var no = Paper.Button(location ? "手动选城" : "继续打字", delegate { result = false; dialog.Close(); });
            no.IsCancel = true;
            if (location) body.Children.Add(Paper.Buttons(yes, no));
            else {
                var system = Paper.Button("系统听写（微软在线）", delegate { result = true; online = true; dialog.Close(); });
                var choices = new WrapPanel();
                foreach (var button in new[] { yes, system, no })
                { button.Margin = new Thickness(0, 0, 6, 5); choices.Children.Add(button); }
                body.Children.Add(choices);
            }
            dialog.Content = body; dialog.ShowDialog();
            if (!location && result == true) PreferSystemTyping = online;
            return result;
        }
    }
}
