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

    public sealed class WeatherWindow : Window
    {
        private static readonly HttpClient Client = MakeClient();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 128 * 1024, RecursionLimit = 16 };
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly string cacheFile;
        private readonly TextBox city = Paper.Input();
        private readonly ComboBox matches = Paper.Choice();
        private readonly TextBlock status = Paper.Text("", 13, Paper.Soft);
        private readonly StackPanel choices = new StackPanel(), reading = new StackPanel();
        private readonly Button search, show;
        private readonly Border card;
        private WeatherReading latest;
        private bool busy;

        public WeatherWindow(string dataDirectory)
        {
            cacheFile = Path.Combine(dataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZhihuDeskPet"), "weather.json");
            Title = "知乎娘 · 查天气";
            Width = 454; MinWidth = 340; Height = 475; MinHeight = 350;
            FontFamily = Paper.Face; Background = Paper.Canvas; UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var body = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };
            body.Children.Add(Paper.Text("查天气", 26, Paper.Ink, true));
            var label = Paper.Text("城市名称或拼音", 13, Paper.Soft);
            label.Margin = new Thickness(0, 13, 0, 5); body.Children.Add(label);
            city.MaxLength = 72;
            AutomationProperties.SetLabeledBy(city, label);
            search = Paper.Button("搜索城市", StartSearch, true);
            body.Children.Add(Pair(city, search));
            city.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Return) { e.Handled = true; StartSearch(); } };
            city.TextChanged += delegate { choices.Visibility = Visibility.Collapsed; };

            var placeLabel = Paper.Text("选择地点", 13, Paper.Soft);
            placeLabel.Margin = new Thickness(0, 10, 0, 5); choices.Children.Add(placeLabel);
            AutomationProperties.SetLabeledBy(matches, placeLabel);
            show = Paper.Button("查看天气", StartForecast);
            choices.Children.Add(Pair(matches, show));
            choices.Visibility = Visibility.Collapsed; body.Children.Add(choices);
            status.Margin = new Thickness(0, 9, 0, 7);
            body.Children.Add(status);
            card = Paper.Card(reading, new Thickness(16), Paper.White);
            card.Visibility = Visibility.Collapsed;
            body.Children.Add(card);
            var source = Paper.Text("天气数据  Open-Meteo    地点  GeoNames", 11, Paper.Soft);
            source.Margin = new Thickness(0, 13, 0, 0); body.Children.Add(source);
            Content = Paper.Scroll(body);
            Closing += delegate { lifetime.Cancel(); };
            Closed += delegate { if (!busy) lifetime.Dispose(); };
            LoadCache();
            Loaded += delegate { city.Focus(); };
        }

        private static HttpClient MakeClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 128 * 1024 };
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
        }
        private void StartSearch()
        {
            if (busy) return;
            string query = city.Text.Trim();
            if (query.Length < 2)
            {
                Feedback("请输入至少两个字母或汉字，例如 北京、武汉 或 Tokyo。", true);
                city.Focus(); return;
            }
            choices.Visibility = Visibility.Collapsed;
            RunQuery("正在查找城市…", async token =>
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
        private void StartForecast()
        {
            WeatherPlace place = matches.SelectedItem as WeatherPlace;
            if (busy || place == null) return;
            RunQuery("正在查询「" + place.name + "」的天气…", async token =>
            {
                string uri = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:R}&longitude={1:R}&current=temperature_2m,weather_code&temperature_unit=celsius&timezone=auto",
                    place.latitude.Value, place.longitude.Value);
                var observation = await Get<WeatherResponse>(uri, token);
                var result = new WeatherReading { Place = place, Observation = observation,
                    SavedUtc = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) };
                if (!result.Valid) throw new InvalidDataException();
                latest = result;
                RenderReading(false);
                Feedback("");
                try { SaveCache(); }
                catch (IOException) { Feedback("天气已取得，本次结果未能保存到本机。", true); }
                catch (UnauthorizedAccessException) { Feedback("天气已取得，本机缓存目录不可写。", true); }
            });
        }

        private async Task<T> Get<T>(string url, CancellationToken token) where T : class
        {
            using (var response = await Client.GetAsync(url, token))
            {
                if ((int)response.StatusCode == 429) throw new InvalidOperationException("天气服务繁忙，请稍后再试。");
                response.EnsureSuccessStatusCode();
                var data = await response.Content.ReadAsStringAsync();
                token.ThrowIfCancellationRequested();
                var result = json.Deserialize<T>(data);
                if (result == null) throw new InvalidDataException();
                return result;
            }
        }
        private async void RunQuery(string progress, Func<CancellationToken, Task> request)
        {
            busy = true; city.IsEnabled = matches.IsEnabled = search.IsEnabled = show.IsEnabled = false;
            RenderReading(true);
            Feedback(progress);
            try { await request(lifetime.Token); }
            catch (TaskCanceledException) { if (!lifetime.IsCancellationRequested) Feedback("查询超时了，可以再试一次。", true); }
            catch (OperationCanceledException) { if (!lifetime.IsCancellationRequested) Feedback("查询已取消，可以再试一次。", true); }
            catch (HttpRequestException) { Feedback("暂时连不上天气服务，请检查网络后重试。", true); }
            catch (InvalidDataException) { Feedback("天气服务返回的数据不完整，请稍后再试。", true); }
            catch (ArgumentException) { Feedback("天气数据格式暂时无法读取，请稍后再试。", true); }
            catch (InvalidOperationException ex) { Feedback(ex.Message == "天气服务繁忙，请稍后再试。" ? ex.Message : "天气服务暂时无法读取，请稍后再试。", true); }
            finally
            {
                busy = false;
                if (lifetime.IsCancellationRequested) lifetime.Dispose();
                else city.IsEnabled = matches.IsEnabled = search.IsEnabled = show.IsEnabled = true;
            }
        }
        private void RenderReading(bool cached)
        {
            if (latest == null) return;
            var forecast = latest.Observation;
            var current = forecast.current;
            reading.Children.Clear();
            reading.Children.Add(Paper.Text(latest.Place.ToString(), 14, Paper.Ink, true));
            var digits = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            digits.Children.Add(Paper.Text(current.temperature_2m.Value.ToString("0.#", CultureInfo.InvariantCulture) + " °C", 31, Paper.Blue, true));
            var condition = Paper.Text(Describe(current.weather_code.Value), 16, Paper.Ink);
            condition.Margin = new Thickness(12, 0, 0, 0); digits.Children.Add(condition);
            reading.Children.Add(digits);
            reading.Children.Add(Paper.Text("数据时间  " + current.time.Replace("T", " ") + "  " +
                (forecast.timezone_abbreviation ?? forecast.timezone), 12, Paper.Soft));
            if (cached)
            {
                var saved = DateTimeOffset.Parse(latest.SavedUtc, CultureInfo.InvariantCulture).ToLocalTime();
                reading.Children.Add(Paper.Text("上次查询  " + saved.ToString("yyyy-MM-dd HH:mm") + "（本机时间）", 12, Paper.Coral));
            }
            card.Visibility = Visibility.Visible;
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
                city.Text = cached.Place.name;
                matches.ItemsSource = new[] { cached.Place }; matches.SelectedIndex = 0;
                choices.Visibility = Visibility.Visible;
                RenderReading(true);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is InvalidDataException || ex is ArgumentException ||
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
