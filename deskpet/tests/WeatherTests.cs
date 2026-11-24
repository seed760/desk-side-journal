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
using System.Windows.Controls;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class WeatherTests
    {
        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }

        private sealed class WeatherServer : HttpMessageHandler
        {
            internal readonly List<Uri> Requests = new List<Uri>();
            internal bool Offline;
            internal string NetworkReply = "{\"success\":true,\"city\":\"北京\",\"region\":\"北京市\",\"country\":\"中国\",\"latitude\":39.9042,\"longitude\":116.4074}";

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                var uri = request.RequestUri;
                Requests.Add(uri);
                if (Offline) throw new HttpRequestException();
                string body;
                switch (uri.Host)
                {
                    case "ipwho.is": body = NetworkReply; break;
                    case "geocoding-api.open-meteo.com":
                        body = "{\"results\":[{\"name\":\"北京\",\"latitude\":39.9,\"longitude\":116.4}]}"; break;
                    case "api.open-meteo.com":
                        body = "{\"timezone\":\"Asia/Shanghai\",\"current\":{\"temperature_2m\":2.7,\"weather_code\":0,\"time\":\"2026-11-23T19:15\"}}"; break;
                    default: throw new Exception("Unexpected request: " + uri.Host);
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }

        private static IEnumerable<T> Elements<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is T) yield return (T)child;
                foreach (var nested in Elements<T>(child)) yield return nested;
            }
        }

        private static bool HasText(WeatherWindow window, string text)
        {
            return Elements<TextBlock>(window).Any(element => element.Text.Contains(text));
        }

        private static void Until(Func<bool> done)
        {
            if (done()) return;
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            timer.Tick += delegate { if (done() || elapsed.ElapsedMilliseconds > 3000) frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            Check(done(), "weather test timed out");
        }

        private static void Complete(Task task)
        {
            Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        private static void AutomaticForecast(string directory)
        {
            string file = Path.Combine(directory, "weather.json");
            var server = new WeatherServer();
            using (var http = new HttpClient(server))
            {
                var fix = new TaskCompletionSource<WeatherPlace>();
                int lookups = 0;
                var window = new WeatherWindow(directory, http, token => { lookups++; return fix.Task; });
                Check(lookups == 0, "no polling before the window opens");
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Complete(window.FindLocalWeather());
                Check(lookups == 1 && server.Requests.Count == 0, "only one pending location request");
                fix.SetResult(WeatherLocation.Approximate("当前位置附近", "windows", 39.9042, 116.4074));
                Until(() => File.Exists(file));
                string cache = File.ReadAllText(file);
                Check(server.Requests.Count == 1 && server.Requests[0].Host == "api.open-meteo.com" &&
                    server.Requests[0].Query.Contains("latitude=39.9&longitude=116.4&"), "forecast uses coarse device coordinates");
                Check(!cache.Contains("39.9042") && HasText(window, "Windows 近似位置") && HasText(window, "2.7 °C"), "device display and cache");
                window.Close();

                server.Requests.Clear();
                window = new WeatherWindow(directory, http, token => Task.FromResult<WeatherPlace>(null));
                Complete(window.FindLocalWeather());
                Check(server.Requests.Count == 2 && server.Requests[0].AbsoluteUri == WeatherLocation.CityUrl &&
                    server.Requests[1].Query.Contains("latitude=39.9&longitude=116.4&"), "network city fallback fetches a forecast");
                Check(HasText(window, "网络所在城市估算") && HasText(window, "北京"), "estimated city identified");
                cache = File.ReadAllText(file);
                window.Close();

                server.Requests.Clear();
                window = new WeatherWindow(directory, http, token => { throw new WeatherLocationException("Windows 未允许访问位置。"); });
                Complete(window.FindLocalWeather());
                Check(server.Requests.Count == 0 && Elements<Expander>(window).Single().IsExpanded &&
                    HasText(window, "未允许") && HasText(window, "上次查询"), "denial skips IP, offers manual correction and marks cache");
                window.Close();

                server.Offline = true;
                window = new WeatherWindow(directory, http, token => Task.FromResult<WeatherPlace>(null));
                Complete(window.FindLocalWeather());
                Check(File.ReadAllText(file) == cache && HasText(window, "连不上") && HasText(window, "上次查询") &&
                    HasText(window, "北京"), "offline leaves previous timestamp and city intact");
                window.Close();

                File.Delete(file);
                server.Offline = false; server.NetworkReply = "{\"success\":true,\"city\":\"北京\",\"latitude\":120,\"longitude\":9}";
                server.Requests.Clear();
                window = new WeatherWindow(directory, http, token => Task.FromResult<WeatherPlace>(null));
                Complete(window.FindLocalWeather());
                Check(server.Requests.Count == 1 && !File.Exists(file) && HasText(window, "无法估算"), "malformed location leads to manual choice");
                window.Close();

                server.Requests.Clear();
                var delayed = new TaskCompletionSource<WeatherPlace>();
                window = new WeatherWindow(directory, http, token => delayed.Task);
                var local = window.FindLocalWeather();
                var picker = Elements<Expander>(window).Single();
                picker.IsExpanded = true;
                Elements<TextBox>(picker).Single().Text = "北京";
                var search = Elements<Button>(picker).Single(b => Equals(b.Content, "搜索城市"));
                search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => Elements<ComboBox>(picker).Single().SelectedItem != null);
                var show = Elements<Button>(picker).Single(b => Equals(b.Content, "查看天气"));
                show.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => File.Exists(file));
                delayed.SetResult(null);
                Complete(local);
                Check(server.Requests.Count == 2 && !server.Requests.Any(uri => uri.Host == "ipwho.is") &&
                    HasText(window, "手动选择的城市"), "manual selection supersedes a stale device lookup");
                window.Close();
            }
        }

        [STAThread]
        public static int Main()
        {
            Check(WeatherWindow.Describe(0) == "晴", "WMO clear");
            Check(WeatherWindow.Describe(63) == "中雨", "WMO rain");
            Check(WeatherWindow.Describe(999).Contains("999"), "unknown WMO");
            var place = new WeatherPlace { name = "北京", admin1 = "北京市", country = "中国",
                latitude = 39.9, longitude = 116.4 };
            var item = new WeatherReading
            {
                Place = place,
                Observation = new WeatherResponse { timezone = "Asia/Shanghai",
                    timezone_abbreviation = "GMT+8",
                    current = new WeatherNow { time = "2026-11-23T19:15",
                        temperature_2m = 2.7, weather_code = 0 } },
                SavedUtc = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            };
            Check(item.Valid, "valid cache");
            string json = new JavaScriptSerializer().Serialize(item);
            var restored = new JavaScriptSerializer().Deserialize<WeatherReading>(json);
            Check(restored.Valid && restored.Place.ToString().Contains("北京"), "cache round trip");
            var invalid = new WeatherPlace { name = "", latitude = 500, longitude = 0 };
            Check(!invalid.Valid, "reject invalid place");
            var directory = Path.Combine(Path.GetTempPath(), "ZhihuDeskPet-weather-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                AutomaticForecast(directory);
            }
            finally
            {
                File.Delete(Path.Combine(directory, "weather.json"));
                Directory.Delete(directory);
            }
            Console.WriteLine("Weather tests passed: automatic lookup, duplicate requests, coarse coordinates, network fallback, denial, cache, offline, malformed response, manual override.");
            return 0;
        }
    }
}
