using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ZhihuPet
{
    public sealed partial class WeatherWindow
    {
        private const double PocketWidth = 256;
        private readonly Border detailContent, pocketContent;
        private Rect petAnchor = Rect.Empty, petWorkArea = Rect.Empty;
        private readonly TextBlock pocketCity = Paper.Text("当地天气", 15, Paper.Ink, true);
        private readonly TextBlock pocketTemperature = Paper.Text("—°", 30, Paper.Ink, true);
        private readonly TextBlock pocketCondition = Paper.Text("", 13, Paper.Ink);
        private readonly TextBlock pocketTime = Paper.Text("", 11, Paper.Soft);
        private readonly TextBlock pocketStatus = Paper.Text("", 11, Paper.Soft);
        private readonly System.Windows.Controls.Image pocketIcon = new System.Windows.Controls.Image { Width = 36, Height = 36 };
        private Button pocketRefresh, chooseCity;
        internal bool IsCompact { get; private set; }
        internal event Action CompactRequested;

        internal void ShowCompact(Rect workArea, Rect petBounds)
        {
            petAnchor = petBounds; petWorkArea = workArea;
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            IsCompact = true;
            Title = "知乎娘 · 天气小窗";
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
            MinWidth = 0; MinHeight = 0;
            MaxHeight = workArea.Height; Width = Math.Min(PocketWidth, workArea.Width);
            Height = Double.NaN; SizeToContent = SizeToContent.Height;
            Content = pocketContent;
            pocketContent.Measure(new Size(Width, MaxHeight));
            PositionWithin(workArea, petBounds, Width, Math.Min(MaxHeight, pocketContent.DesiredSize.Height));
            if (!IsVisible) Show();
            PositionCompact();
            Activate();
        }

        internal void FollowPet(Rect workArea, Rect petBounds)
        {
            petAnchor = petBounds; petWorkArea = workArea;
            if (!IsCompact || !IsVisible) return;
            Width = Math.Min(PocketWidth, workArea.Width); MaxHeight = workArea.Height;
            PositionCompact();
        }

        private void PositionCompact()
        {
            if (petWorkArea.IsEmpty || ActualHeight <= 0 || !IsCompact) return;
            PositionWithin(petWorkArea, petAnchor, Width, ActualHeight);
        }

        private void PositionWithin(Rect area, Rect anchor, double width, double height)
        {
            Point p = DeskPanel.MiniPosition(area, anchor, width, height);
            Left = p.X; Top = p.Y;
        }

        private void ReturnToCompact()
        {
            var requested = CompactRequested;
            if (requested != null) { requested(); return; }
            if (petWorkArea.IsEmpty) {
                var area = SystemParameters.WorkArea;
                ShowCompact(area, new Rect(Left, Top, 0, 0));
                return;
            }
            ShowCompact(petWorkArea, petAnchor);
        }

        private void ExpandWeather(bool selectCity)
        {
            IsCompact = false;
            Title = "知乎娘 · 查天气";
            Topmost = false; ShowInTaskbar = true;
            var area = petWorkArea.IsEmpty ? SystemParameters.WorkArea : petWorkArea;
            SizeToContent = SizeToContent.Manual; MaxHeight = Double.PositiveInfinity;
            MinWidth = Math.Min(area.Width, 330); MinHeight = Math.Min(area.Height, 270);
            Width = Math.Min(area.Width, 420); Height = Math.Min(area.Height, 396);
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Content = detailContent;
            if (!petAnchor.IsEmpty) PositionWithin(area, petAnchor, Width, Height);
            if (selectCity) { manual.IsExpanded = true; city.Focus(); }
            Activate();
        }

        private static Button WeatherTool(string symbol, string label, Action action)
        {
            var button = Paper.Button(symbol, action);
            button.Width = 25; button.Height = 25; button.MinHeight = 0;
            button.FontFamily = new FontFamily("Segoe UI Symbol"); button.FontSize = 16;
            button.Foreground = Paper.Ink; button.Background = Brushes.Transparent;
            button.BorderThickness = new Thickness(0); button.Padding = new Thickness(0);
            button.ToolTip = label; AutomationProperties.SetName(button, label);
            return button;
        }

        private Border MakeWeatherPocket()
        {
            var body = new StackPanel();
            var header = new Grid();
            header.ColumnDefinitions.Add(Paper.Col(true)); header.ColumnDefinitions.Add(Paper.Col());
            pocketCity.TextTrimming = TextTrimming.CharacterEllipsis;
            pocketCity.TextWrapping = TextWrapping.NoWrap;
            pocketCity.FontFamily = Paper.Face;
            Paper.Put(header, pocketCity);
            pocketRefresh = WeatherTool("↻", "刷新天气", async delegate
            {
                if (latest == null) { await FindLocalWeather(); return; }
                var place = latest.Place;
                await RunQuery("forecast", "正在更新天气…", token => ReadForecast(place, token));
            });
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(pocketRefresh);
            actions.Children.Add(WeatherTool("↗", "展开天气详情", delegate { ExpandWeather(false); }));
            actions.Children.Add(WeatherTool("×", "关闭天气", Close));
            Paper.Put(header, actions, 0, 1);
            body.Children.Add(header);

            var observation = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            observation.ColumnDefinitions.Add(Paper.Col()); observation.ColumnDefinitions.Add(Paper.Col());
            observation.ColumnDefinitions.Add(Paper.Col(true));
            pocketIcon.Margin = new Thickness(0, 0, 8, 0);
            pocketIcon.Source = WeatherSymbol(-1);
            Paper.Put(observation, pocketIcon);
            pocketTemperature.FontFamily = new FontFamily("Bahnschrift, Segoe UI");
            Paper.Put(observation, pocketTemperature, 0, 1);
            pocketCondition.Margin = new Thickness(7, 0, 0, 0);
            Paper.Put(observation, pocketCondition, 0, 2);
            body.Children.Add(observation);
            body.Children.Add(pocketTime);
            pocketStatus.MaxHeight = 38;
            pocketStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            body.Children.Add(pocketStatus);
            chooseCity = Paper.Button("手动选城", delegate { ExpandWeather(true); });
            chooseCity.MinHeight = 22; chooseCity.Padding = new Thickness(7, 1, 7, 1);
            chooseCity.FontSize = 12; chooseCity.HorizontalAlignment = HorizontalAlignment.Left;
            chooseCity.Margin = new Thickness(0, 3, 0, 0); chooseCity.Visibility = Visibility.Collapsed;
            body.Children.Add(chooseCity);
            var result = Paper.Card(body, new Thickness(12, 6, 8, 8), Paper.ColorOf("#E7F1F0"),
                Paper.ColorOf("#90ABB4"), 12);
            result.Margin = new Thickness(5, 3, 5, 6);
            result.Effect = new DropShadowEffect { Color = Color.FromRgb(54, 81, 91), BlurRadius = 6,
                ShadowDepth = 2, Opacity = .18 };
            return result;
        }

        private void SetPocketStatus(string text, bool error)
        {
            pocketStatus.Text = text; pocketStatus.ToolTip = text;
            pocketStatus.Foreground = error ? Paper.Coral : Paper.Soft;
            pocketStatus.Visibility = String.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            chooseCity.Visibility = error && (latest == null || activeKind == "local") ? Visibility.Visible : Visibility.Collapsed;
            if (latest == null) pocketTime.Visibility = Visibility.Collapsed;
        }

        private void ShowPocketReading(bool cached)
        {
            var now = latest.Observation.current;
            pocketCity.Text = latest.Place.name; pocketCity.ToolTip = latest.Place.ToString();
            pocketTemperature.Text = now.temperature_2m.Value.ToString("0.#", CultureInfo.InvariantCulture) + "°";
            AutomationProperties.SetName(pocketTemperature, pocketTemperature.Text.TrimEnd('°') + " 摄氏度");
            pocketCondition.Text = Describe(now.weather_code.Value);
            pocketIcon.Source = WeatherSymbol(now.weather_code.Value);
            var timestamp = DateTime.ParseExact(now.time, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
            string source = latest.Place.Source == "windows" ? "设备定位" :
                latest.Place.Source == "ip" ? "网络估算" : "手动选城";
            pocketTime.Text = (cached ? "缓存 · " : "") + source + "  ·  " +
                timestamp.ToString(cached ? "MM/dd HH:mm" : "HH:mm", CultureInfo.InvariantCulture) + " 当地";
            pocketTime.ToolTip = now.time.Replace("T", " ") + "  " + latest.Observation.timezone;
            pocketTime.Visibility = Visibility.Visible;
        }

        // Simple weather pictograms use vector strokes so they remain sharp at desktop scaling.
        private static DrawingImage WeatherSymbol(int code)
        {
            var drawing = new DrawingGroup();
            var sun = Paper.ColorOf("#E3AA43"); var cloud = Paper.ColorOf("#A1C1CA");
            var ink = new Pen(Paper.ColorOf("#537987"), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            using (var dc = drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 40, 38));
                if (code >= 0 && code < 3) {
                    var center = code == 0 ? new Point(20, 18) : new Point(26, 13);
                    dc.DrawEllipse(sun, null, center, 7, 7);
                    var rays = new Pen(sun, 1.5);
                    for (int i = 0; i < 8; i++) {
                        var delta = new Vector(Math.Cos(i * Math.PI / 4), Math.Sin(i * Math.PI / 4));
                        dc.DrawLine(rays, center + 9.5 * delta, center + 12 * delta);
                    }
                }
                if (code != 0) dc.DrawGeometry(cloud, ink, Geometry.Parse("M 8,26 C 1,25 2,15 9,15 C 11,5 25,7 26,15 C 38,13 39,26 30,26 Z"));
                if (code >= 51 && code <= 69 || code >= 80 && code <= 82) {
                    for (int i = 0; i < 3; i++) dc.DrawLine(ink, new Point(12 + 7 * i, 29), new Point(10 + 7 * i, 33));
                } else if (code >= 71 && code <= 77 || code == 85 || code == 86) {
                    for (int i = 0; i < 3; i++) dc.DrawEllipse(ink.Brush, null, new Point(11 + i * 8, 31), 1.4, 1.4);
                } else if (code == 45 || code == 48) {
                    dc.DrawLine(ink, new Point(7, 29), new Point(28, 29));
                    dc.DrawLine(ink, new Point(12, 32), new Point(33, 32));
                } else if (code >= 95 && code <= 99) {
                    dc.DrawGeometry(sun, null, Geometry.Parse("M 17,25 L 25,24 21,29 24,29 15,37 18,31 14,31 Z"));
                }
            }
            var image = new DrawingImage(drawing); image.Freeze(); return image;
        }
    }
}
