using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhihuPet
{
    internal sealed class WeatherPlace
    {
        public string name { get; set; }
        public string admin1 { get; set; }
        public string admin2 { get; set; }
        public string country { get; set; }
        public string Source { get; set; }
        public double? latitude { get; set; }
        public double? longitude { get; set; }
        internal bool Valid
        {
            get { return !string.IsNullOrWhiteSpace(name) && latitude >= -90 && latitude <= 90 && longitude >= -180 && longitude <= 180; }
        }
        public override string ToString()
        {
            return string.Join(" · ", new[] { name, admin2, admin1, country }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
        }
    }

    internal sealed class CityMatches { public List<WeatherPlace> results { get; set; } }
    internal sealed class WeatherNow
    {
        public string time { get; set; }
        public double? temperature_2m { get; set; }
        public int? weather_code { get; set; }
    }
    internal sealed class WeatherResponse
    {
        public WeatherNow current { get; set; }
        public string timezone { get; set; }
        public string timezone_abbreviation { get; set; }
        public int? utc_offset_seconds { get; set; }

        internal DateTime? BeijingObservationTime()
        {
            DateTime wall;
            if (current == null || !DateTime.TryParseExact(current.time, "yyyy-MM-dd'T'HH:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out wall)) return null;
            if (timezone == "Asia/Shanghai") return wall;
            if (!utc_offset_seconds.HasValue || Math.Abs((long)utc_offset_seconds.Value) > 14 * 3600 ||
                utc_offset_seconds.Value % 60 != 0) return null;
            return BeijingTime.At(new DateTimeOffset(wall, TimeSpan.FromSeconds(utc_offset_seconds.Value))).DateTime;
        }
    }
    internal sealed class WeatherReading
    {
        public WeatherPlace Place { get; set; }
        public WeatherResponse Observation { get; set; }
        public string SavedUtc { get; set; }
        internal bool Valid
        {
            get
            {
                DateTime timestamp;
                DateTimeOffset saved;
                return Place != null && Place.Valid && Observation != null && Observation.current != null
                    && Observation.current.temperature_2m.HasValue && Observation.current.weather_code.HasValue
                    && !string.IsNullOrWhiteSpace(Observation.timezone)
                    && DateTime.TryParseExact(Observation.current.time, "yyyy-MM-dd'T'HH:mm",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp)
                    && DateTimeOffset.TryParse(SavedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out saved);
            }
        }
    }

    public sealed partial class WeatherWindow : Window
    {
        private static readonly HttpClient Client = MakeClient();
        private readonly HttpClient http;
        private readonly Func<CancellationToken, Task<WeatherPlace>> deviceLocation;
        private readonly DevicePermissions permissions;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 128 * 1024, RecursionLimit = 16 };
        private CancellationTokenSource activeQuery;
        private string activeKind;
        private bool closing, opened;
        private readonly string cacheFile;
        private readonly TextBox city = Paper.Input();
        private readonly ComboBox matches = Paper.Choice();
        private readonly TextBlock status = Paper.Text("", 13, Paper.Soft);
        private readonly StackPanel choices = new StackPanel(), reading = new StackPanel();
        private readonly Button locate, search, show;
        private readonly Expander manual;
        private readonly Border card;
        private WeatherReading latest;

        public WeatherWindow(string dataDirectory) : this(dataDirectory, Client, WeatherLocation.ReadWindows, null) { }
        internal WeatherWindow(string directory, DevicePermissions access) : this(directory, Client, WeatherLocation.ReadWindows, access) { }

        internal WeatherWindow(string dataDirectory, HttpClient http, Func<CancellationToken, Task<WeatherPlace>> deviceLocation,
            DevicePermissions access = null)
        {
            this.http = http;
            this.deviceLocation = deviceLocation;
            var directory = dataDirectory ?? ProjectStorage.PrepareDefault();
            permissions = access ?? new DevicePermissions(directory);
            cacheFile = Path.Combine(directory, "weather.json");
            Title = "知乎娘 · 查天气";
            Width = 420; MinWidth = 340; Height = 375; MinHeight = 305;
            FontFamily = Paper.Face; UseLayoutRounding = true;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = System.Windows.Media.Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var body = new StackPanel { Margin = new Thickness(20, 14, 20, 16) };
            var heading = new Grid();
            heading.ColumnDefinitions.Add(Paper.Col(true)); heading.ColumnDefinitions.Add(Paper.Col());
            Paper.Put(heading, Paper.Text("当地天气", 24, Paper.Ink, true));
            locate = Paper.Button("重新定位", async delegate { await FindLocalWeather(); });
            var headingActions = Paper.Buttons(locate, WeatherTool("↙", "收回天气小窗", ReturnToCompact),
                WeatherTool("×", "关闭天气", Close));
            Paper.Put(heading, headingActions, 0, 1); body.Children.Add(heading);
            heading.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ButtonState == MouseButtonState.Pressed && !headingActions.IsMouseOver) DragMove();
            };
            status.Margin = new Thickness(0, 10, 0, 10); body.Children.Add(status);
            card = Paper.Card(reading, new Thickness(16), Paper.White);
            card.Visibility = Visibility.Collapsed; body.Children.Add(card);
            var cityPicker = new StackPanel();
            var label = Paper.Text("城市名称或拼音", 13, Paper.Soft);
            label.Margin = new Thickness(0, 8, 0, 5); cityPicker.Children.Add(label);
            city.MaxLength = 72;
            AutomationProperties.SetLabeledBy(city, label);
            search = Paper.Button("搜索城市", StartSearch, true);
            cityPicker.Children.Add(Pair(city, search));
            city.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Return) { e.Handled = true; StartSearch(); } };
            city.TextChanged += delegate { choices.Visibility = Visibility.Collapsed; };

            var placeLabel = Paper.Text("选择地点", 13, Paper.Soft);
            placeLabel.Margin = new Thickness(0, 10, 0, 5); choices.Children.Add(placeLabel);
            AutomationProperties.SetLabeledBy(matches, placeLabel);
            show = Paper.Button("查看天气", StartForecast);
            choices.Children.Add(Pair(matches, show));
            choices.Visibility = Visibility.Collapsed; cityPicker.Children.Add(choices);
            manual = new Expander { Header = "手动选择城市", Content = cityPicker,
                FontFamily = Paper.Face, Foreground = Paper.Ink, Margin = new Thickness(0, 15, 0, 0) };
            body.Children.Add(manual);
            var source = Paper.Text("天气来自 Open-Meteo，城市检索来自 GeoNames。", 11, Paper.Soft);
            source.Margin = new Thickness(0, 13, 0, 0); body.Children.Add(source);
            detailContent = Paper.Card(Paper.Scroll(body), new Thickness(0), Paper.ColorOf("#FFFCF1"),
                Paper.ColorOf("#8EA8AB"), 14);
            Content = detailContent;
            pocketContent = MakeWeatherPocket();
            SizeChanged += delegate { if (IsVisible && IsCompact) PositionCompact(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && !matches.IsDropDownOpen)
                { e.Handled = true; Close(); }
            };
            permissions.Changed += OnPermissionChanged;
            Closed += delegate { closing = true; permissions.Changed -= OnPermissionChanged; if (activeQuery != null) activeQuery.Cancel(); };
            LoadCache();
            Loaded += async delegate
            {
                if (opened) return;
                opened = true;
                await FindLocalWeather();
            };
        }

        private static HttpClient MakeClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 128 * 1024 };
        }
        private static Grid Pair(Control input, Button action)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(Paper.Col(true)); g.ColumnDefinitions.Add(Paper.Col());
            action.Margin = new Thickness(7, 0, 0, 0); Paper.Put(g, input); Paper.Put(g, action, 0, 1);
            return g;
        }
        private void Feedback(string text, bool error = false)
        {
            status.Text = text; status.Foreground = error ? Paper.Coral : Paper.Soft;
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            SetPocketStatus(text, error);
        }
        private void OnPermissionChanged(DeviceFeature feature)
        {
            if (feature == DeviceFeature.Location && activeQuery != null && (activeKind == "local" || activeKind == "refresh"))
                activeQuery.Cancel();
        }

        internal async Task FindLocalWeather()
        {
            bool? granted;
            try { granted = permissions.Request(this, DeviceFeature.Location); }
            catch (IOException) { Feedback("未能保存定位选择，可以手动选城。", true); return; }
            catch (UnauthorizedAccessException) { Feedback("当前数据目录不可写，可以手动选城。", true); return; }
            if (closing) return;
            if (granted != true)
            {
                if (granted == false && latest != null && (latest.Place.Source == "manual" || String.IsNullOrEmpty(latest.Place.Source)))
                {
                    await RunQuery("forecast", "正在更新天气…", token => ReadForecast(latest.Place, token));
                    return;
                }
                if (IsCompact && IsVisible) ExpandWeather(true);
                manual.IsExpanded = true;
                Feedback(""); city.Focus();
                return;
            }
            await RunQuery("local", "正在查找你附近的天气…", async token =>
            {
                var place = await deviceLocation(token);
                token.ThrowIfCancellationRequested();
                if (place == null)
                {
                    Feedback("正在估算网络所在城市…");
                    var ip = await Get<NetworkCity>(WeatherLocation.CityUrl, token);
                    place = WeatherLocation.FromNetwork(ip);
                    if (place == null) throw new WeatherLocationException("暂时无法估算所在城市，可以手动选择。");
                }
                Feedback("正在获取「" + place.name + "」的天气…");
                await ReadForecast(place, token);
            });
        }

        private async Task RefreshWeather()
        {
            bool allowed = false;
            try { allowed = permissions.Get(DeviceFeature.Location) == true; }
            catch (IOException) { Feedback("未能读取定位选择，可以手动选城。",true); return; }
            catch (UnauthorizedAccessException) { Feedback("无法读取设备权限，可以手动选城。",true); return; }
            if (latest == null || (!String.IsNullOrEmpty(latest.Place.Source) && latest.Place.Source != "manual" && !allowed))
            { await FindLocalWeather(); return; }
            var place = latest.Place;
            await RunQuery("refresh", "正在更新天气…", token => ReadForecast(place, token));
        }

        private async void StartSearch()
        {
            string query = city.Text.Trim();
            if (query.Length < 2)
            {
                Feedback("请输入至少两个字母或汉字，例如 北京、武汉 或 Tokyo。", true);
                city.Focus(); return;
            }
            choices.Visibility = Visibility.Collapsed;
            await RunQuery("search", "正在查找城市…", async token =>
            {
                string uri = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=zh&format=json&name=" + Uri.EscapeDataString(query);
                var body = await Get<CityMatches>(uri, token);
                var results = (body.results ?? new List<WeatherPlace>()).Where(p => p != null && p.Valid).ToList();
                if (results.Count == 0)
                {
                    Feedback("没有找到「" + query + "」。可以去掉“市”或“区”，也可以试试拼音。", true);
                    return;
                }
                matches.ItemsSource = results; matches.SelectedIndex = 0;
                choices.Visibility = Visibility.Visible;
                Feedback(results.Count == 1 ? "" : "找到 " + results.Count + " 个地点，请按所在地区选择。");
            });
        }
        private async void StartForecast()
        {
            WeatherPlace place = matches.SelectedItem as WeatherPlace;
            if (place == null) return;
            place.Source = "manual";
            await RunQuery("forecast", "正在查询「" + place.name + "」的天气…", token => ReadForecast(place, token));
        }

        private async Task ReadForecast(WeatherPlace place, CancellationToken token)
        {
            string uri = string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:R}&longitude={1:R}&current=temperature_2m,weather_code&temperature_unit=celsius&timezone=Asia%2FShanghai",
                place.latitude.Value, place.longitude.Value);
            var observation = await Get<WeatherResponse>(uri, token);
            token.ThrowIfCancellationRequested();
            var result = new WeatherReading { Place = place, Observation = observation,
                SavedUtc = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) };
            if (!result.Valid) throw new InvalidDataException();
            latest = result;
            RenderReading(false);
            Feedback("");
            try { SaveCache(); }
            catch (IOException) { Feedback("天气已取得，本次结果未能保存到本机。", true); }
            catch (UnauthorizedAccessException) { Feedback("天气已取得，本机缓存目录不可写。", true); }
        }

        private async Task<T> Get<T>(string url, CancellationToken token) where T : class
        {
            using (var response = await http.GetAsync(url, token))
            {
                if ((int)response.StatusCode == 429) throw new InvalidOperationException("天气服务繁忙，请稍后再试。");
                response.EnsureSuccessStatusCode();
                var data = await response.Content.ReadAsStringAsync();
                token.ThrowIfCancellationRequested();
                T result;
                try { result = json.Deserialize<T>(data); }
                catch (FormatException) { throw new InvalidDataException(); }
                catch (OverflowException) { throw new InvalidDataException(); }
                catch (InvalidCastException) { throw new InvalidDataException(); }
                if (result == null) throw new InvalidDataException();
                return result;
            }
        }
        private async Task RunQuery(string kind, string progress, Func<CancellationToken, Task> request)
        {
            if (closing || activeKind == kind) return;
            if (activeQuery != null) activeQuery.Cancel();
            var query = new CancellationTokenSource();
            activeQuery = query; activeKind = kind;
            pocketRefresh.IsEnabled = false;
            locate.IsEnabled = kind != "local";
            city.IsEnabled = search.IsEnabled = kind != "search";
            matches.IsEnabled = show.IsEnabled = kind != "forecast";
            RenderReading(true);
            Feedback(progress);
            string issue = null;
            try { await request(query.Token); }
            catch (OperationCanceledException) { issue = "查询超时了，可以再试一次。"; }
            catch (HttpRequestException) { issue = "暂时连不上天气或定位服务，请检查网络后重试。"; }
            catch (WeatherLocationException ex) { issue = ex.Message; }
            catch (InvalidDataException) { issue = "服务返回的数据不完整，请稍后再试。"; }
            catch (ArgumentException) { issue = "数据格式暂时无法读取，请稍后再试。"; }
            catch (InvalidOperationException ex) { issue = ex.Message == "天气服务繁忙，请稍后再试。" ? ex.Message : "服务暂时无法读取，请稍后再试。"; }
            finally
            {
                if (!closing && activeQuery == query)
                {
                    if (issue != null)
                    {
                        Feedback(issue + (latest == null ? "" : " 下方是上次查询结果。"), true);
                        if (kind == "local") manual.IsExpanded = true;
                    }
                    activeQuery = null; activeKind = null;
                    pocketRefresh.IsEnabled = true;
                    locate.IsEnabled = city.IsEnabled = matches.IsEnabled = search.IsEnabled = show.IsEnabled = true;
                }
                query.Dispose();
            }
        }
        private void RenderReading(bool cached)
        {
            if (latest == null) return;
            var forecast = latest.Observation;
            var current = forecast.current;
            reading.Children.Clear();
            reading.Children.Add(Paper.Text(latest.Place.ToString(), 14, Paper.Ink, true));
            var source = latest.Place.Source == "windows" ? "Windows 近似位置" :
                latest.Place.Source == "ip" ? "网络所在城市估算 · ipwho.is" : "手动选择的城市";
            reading.Children.Add(Paper.Text(source, 12, Paper.Soft));
            var digits = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            digits.Children.Add(Paper.Text(current.temperature_2m.Value.ToString("0.#", CultureInfo.InvariantCulture) + " °C", 31, Paper.Blue, true));
            var condition = Paper.Text(Describe(current.weather_code.Value), 16, Paper.Ink);
            condition.Margin = new Thickness(12, 0, 0, 0); digits.Children.Add(condition);
            reading.Children.Add(digits);
            var observed = forecast.BeijingObservationTime();
            if (observed.HasValue)
                reading.Children.Add(Paper.Text("数据时间  " + observed.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "（北京时间）", 12, Paper.Soft));
            if (cached)
            {
                var saved = BeijingTime.At(DateTimeOffset.Parse(latest.SavedUtc, CultureInfo.InvariantCulture));
                reading.Children.Add(Paper.Text("上次查询  " + saved.ToString("yyyy-MM-dd HH:mm") + "（北京时间）", 12, Paper.Coral));
            }
            card.Visibility = Visibility.Visible;
            ShowPocketReading(cached);
        }

        private void LoadCache()
        {
            Feedback("");
            if (!File.Exists(cacheFile)) return;
            try
            {
                if (new FileInfo(cacheFile).Length > 64 * 1024) throw new InvalidDataException();
                var cached = json.Deserialize<WeatherReading>(File.ReadAllText(cacheFile, Encoding.UTF8));
                if (cached == null || !cached.Valid) throw new InvalidDataException();
                latest = cached;
                RenderReading(true);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is InvalidDataException || ex is ArgumentException ||
                    ex is FormatException || ex is OverflowException || ex is InvalidCastException ||
                    ex is InvalidOperationException || ex is UnauthorizedAccessException)) throw;
                Feedback("上次的天气记录无法读取，可以重新查询。", true);
            }
        }
        private void SaveCache()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile));
            string temporary = cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json.Serialize(latest), new UTF8Encoding(false));
                if (File.Exists(cacheFile)) File.Replace(temporary, cacheFile, null);
                else File.Move(temporary, cacheFile);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        internal static string Describe(int code)
        {
            switch (code)
            {
                case 0: return "晴";
                case 1: return "晴间少云";
                case 2: return "局部多云";
                case 3: return "阴";
                case 45: return "雾";
                case 48: return "雾凇";
                case 51: case 53: case 55: return "毛毛雨";
                case 56: case 57: return "冻毛毛雨";
                case 61: return "小雨";
                case 63: return "中雨";
                case 65: return "大雨";
                case 66: case 67: return "冻雨";
                case 71: return "小雪";
                case 73: return "中雪";
                case 75: return "大雪";
                case 77: return "米雪";
                case 80: case 81: case 82: return "阵雨";
                case 85: case 86: return "阵雪";
                case 95: return "雷雨";
                case 96: case 99: return "雷雨伴冰雹";
                default: return "天气代码 " + code;
            }
        }
    }
}
