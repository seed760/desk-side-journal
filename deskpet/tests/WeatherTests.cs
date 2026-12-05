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
            internal string Observed="2026-11-23T19:15";
            internal Action BeforeForecast;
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
                        if (BeforeForecast!=null) BeforeForecast();
                        body = "{\"timezone\":\"Asia/Shanghai\",\"current\":{\"temperature_2m\":2.7,\"weather_code\":0,\"time\":\""+Observed+"\"}}"; break;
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

        private static void Click(DependencyObject root, string label)
        {
            var button = Elements<Button>(root).Single(b => AutomationProperties.GetName(b) == label ||
                Object.Equals(b.Content, label));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void FirstChoice(string directory)
        {
            var httpLog = new WeatherServer();
            int prompts = 0, positions = 0;
            bool approved = false;
            var consent = new DevicePermissions(directory, (owner, feature) => {
                Check(feature == DeviceFeature.Location, "Request only weather access");
                prompts++; return approved;
            });
            Func<CancellationToken,Task<WeatherPlace>> device = token => { positions++; return Task.FromResult<WeatherPlace>(null); };
            using (var http = new HttpClient(httpLog))
            {
                var work = new Rect(0,0,800,600); var anchor = new Rect(350,240,100,160);
                var window = new WeatherWindow(directory,http,device,consent) { Opacity = 0 };
                window.ShowCompact(work,anchor);
                Until(() => !window.IsCompact && Elements<Expander>(window).Single().IsExpanded);
                Check(prompts == 1 && positions == 0 && httpLog.Requests.Count == 0, "Refusal directly opens the city picker without location requests.");
                var picker = Elements<Expander>(window).Single();
                Elements<TextBox>(picker).Single().Text = "北京"; Click(picker,"搜索城市");
                Until(() => Elements<ComboBox>(picker).Single().SelectedItem != null); Click(picker,"查看天气");
                Until(() => File.Exists(Path.Combine(directory,"weather.json")));
                window.Close();
                var reopened = new DevicePermissions(directory, (owner, feature) => { throw new Exception("Asked twice"); });
                window = new WeatherWindow(directory,http,device,reopened) { Opacity = 0 };
                window.ShowCompact(work,anchor); Until(() => httpLog.Requests.Count == 3);
                Check(positions == 0 && HasText(window,"北京"),"A previously selected manual city can refresh without asking again.");
                window.Close();
                consent.Set(DeviceFeature.Location,null); approved = true;
                window = new WeatherWindow(directory,http,device,consent) { Opacity = 0 };
                window.ShowCompact(work,anchor); Until(() => HasText(window,"网络估算"));
                Check(positions == 1 && prompts == 2 && httpLog.Requests.Any(u => u.Host == "ipwho.is"), "Opt-in obtains the city forecast automatically.");
                window.Close();
                Check(reopened.Get(DeviceFeature.Location) == true && reopened.Get(DeviceFeature.Microphone) == null, "Each device has a separate persistent choice.");
            }
        }

        private static void PocketForecast(string directory)
        {
            string file = Path.Combine(directory, "weather.json");
            File.Delete(file);
            var server = new WeatherServer();
            using (var http = new HttpClient(server))
            {
                int lookups = 0;
                var place = WeatherLocation.Approximate("杭州", "windows", 30.3, 120.2);
                var window = new WeatherWindow(directory, http, token => { lookups++; return Task.FromResult(place); });
                window.Opacity = 0;
                var work = new Rect(100, 100, 800, 600);
                var pet = new Rect(740, 510, 137, 180);
                window.ShowCompact(work, pet);
                Until(() => File.Exists(file));
                window.UpdateLayout();
                Check(window.IsCompact && window.Width == 256 && window.ActualHeight < 128 &&
                    window.Left + window.ActualWidth <= work.Right && window.Top + window.ActualHeight <= work.Bottom,
                    "A weather pocket fits beside the pet at the monitor edge");
                Check(lookups == 1 && HasText(window, "杭州") && HasText(window, "2.7°") &&
                    HasText(window, "设备定位") && HasText(window, "19:15") && HasText(window, "北京时间") &&
                    Uri.UnescapeDataString(server.Requests.Single().Query).Contains("timezone=Asia/Shanghai"),
                    "the weather pocket requests and shows a Beijing observation time for the selected city's coordinates");
                var newPet = new Rect(120, 220, 100, 140);
                window.FollowPet(work, newPet);
                Check(window.Left >= newPet.Right && lookups == 1, "move follows pet without fetching location");
                Click(window, "展开天气详情");
                Check(!window.IsCompact && HasText(window, "Windows 近似位置") && lookups == 1, "expanding reuses observation");
                Click(window, "收回天气小窗");
                Check(window.IsCompact && lookups == 1 && server.Requests.Count == 1, "returning reuses observation");
                Click(window, "刷新天气");
                Until(() => server.Requests.Count == 2);
                Check(lookups == 1, "refresh reuses coarse coordinates");
                Click(window, "关闭天气");

                int queries = server.Requests.Count;
                window = new WeatherWindow(directory, http, token => { throw new WeatherLocationException("位置权限已关闭"); });
                window.Opacity = 0;
                window.ShowCompact(work, pet);
                Until(() => HasText(window, "位置权限已关闭"));
                Check(HasText(window, "缓存") && HasText(window, "19:15") && server.Requests.Count == queries,
                    "offline or denied permissions keep the last reading distinct");
                Click(window, "手动选城");
                Check(!window.IsCompact && Elements<Expander>(window).Single().IsExpanded,
                    "permission denial opens city selection directly from pocket");
                window.Close();
            }
        }

        private static void PocketExclusivity(string directory)
        {
            new DevicePermissions(directory).Set(DeviceFeature.Location,true);
            var panel = new DeskPanel(new CompanionService("test persona", directory));
            var pet = new PetWindow(panel, directory) { Opacity = 0, ShowActivated = false };
            var server = new WeatherServer();
            using (var http = new HttpClient(server))
            {
                var window = new WeatherWindow(directory, http, token =>
                    Task.FromResult(WeatherLocation.Approximate("杭州", "windows", 30.3, 120.2))) { Opacity = 0 };
                pet.AttachWeather(window);
                try
                {
                    pet.Show();
                    var scene = (Grid)((Viewbox)pet.Content).Child;
                    var weatherButton = Elements<Button>(scene).Single(b => AutomationProperties.GetName(b).EndsWith("W"));
                    weatherButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(() => HasText(window, "杭州"));
                    foreach (string route in new[] { "agenda", "chat", "focus", "journal" })
                    {
                        Click(window, "展开天气详情");
                        pet.OpenPage(route);
                        Check(window.IsVisible && !window.IsCompact, "Weather details remain independent of " + route);
                        Check(route == "journal" ? panel.IsVisible : route == "chat" ?
                            panel.IsMiniChatVisible : panel.IsPocketVisible, "Pet opens route " + route);
                        Click(window, "收回天气小窗");
                        Check(window.IsVisible && window.IsCompact && !panel.IsVisible &&
                            !panel.IsPocketVisible && !panel.IsMiniChatVisible, "Weather is the only pocket after " + route);
                    }
                    pet.OpenPage("journal");
                    Check(!window.IsVisible && panel.IsVisible && server.Requests.Count == 1,
                        "Opening the full journal closes compact weather, without duplicate weather requests");
                }
                finally { pet.Hide(); pet.Cleanup(); panel.ShutdownPanel(); }
            }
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
                    HasText(window, "手动选择的城市") &&
                    new JavaScriptSerializer().Deserialize<WeatherReading>(File.ReadAllText(file)).Place.Source == "manual",
                    "Manual selection supersedes a stale device lookup and records an explicit city selection");
                window.Close();
            }
        }

        private static void ModelWeather(string directory)
        {
            DateTime now=DateTime.UtcNow;
            var source=new WeatherServer {Observed=BeijingTime.FromUtc(now).ToString("yyyy-MM-dd'T'HH:mm",CultureInfo.InvariantCulture)};
            var permissions=new DevicePermissions(directory);
            var place=WeatherLocation.Approximate("西湖区","manual",30.2,120.1);
            int lookups=0;
            bool enabled=true;
            using (var http=new HttpClient(source)) {
                Func<Task<string>> read=()=>LocalWeather.ReadForModelAsync(directory,http,ct=>{
                    lookups++; return Task.FromResult<WeatherPlace>(null);
                },()=>enabled,CancellationToken.None);
                Check(read().GetAwaiter().GetResult().Contains("暂无可用") && lookups==0 && source.Requests.Count==0,
                    "A model request cannot implicitly ask for device or network location");
                var old=new WeatherReading {Place=place,SavedUtc=now.AddDays(-1).ToString("o"),Observation=new WeatherResponse {
                    timezone="Asia/Shanghai",current=new WeatherNow{time=source.Observed,temperature_2m=39,weather_code=63}}};
                LocalWeather.Store(directory,old);
                string cached=LocalWeather.CachedContext(directory,now);
                Check(cached.Contains("西湖区") && !cached.Contains("39℃") && !cached.Contains("中雨"),"Place remains known without relabeling old weather as current");
                permissions.Set(DeviceFeature.Location,false);
                string updated=read().GetAwaiter().GetResult();
                Check(updated.Contains("手动选择") && updated.Contains("2.7℃") && !updated.Contains("120.1") &&
                    read().GetAwaiter().GetResult()==updated && source.Requests.Count==1 && lookups==0,
                    "Manual choice refreshes via forecast only, is cached, and sends no coordinates to the model");
                enabled=false;
                Check(read().GetAwaiter().GetResult().Contains("关闭") && source.Requests.Count==1,"A muted letter cannot use the weather tool");
                enabled=true;
                old.Place=WeatherLocation.Approximate("私有位置","windows",30.2,120.1);
                LocalWeather.Store(directory,old);
                Check(!LocalWeather.CachedContext(directory,now).Contains("私有位置") && !read().GetAwaiter().GetResult().Contains("私有位置") &&
                    source.Requests.Count==1 && lookups==0,"Device permission revocation hides cached location and avoids all lookups");
                permissions.Set(DeviceFeature.Location,true);
                source.BeforeForecast=()=>permissions.Set(DeviceFeature.Location,false);
                string cancelled=read().GetAwaiter().GetResult();
                Check(lookups==1 && source.Requests.Count==3 && !cancelled.Contains("北京") && !cancelled.Contains("℃") &&
                    LocalWeather.ReadCache(directory).Place.name=="私有位置","Revocation in flight discards the located city before saving or returning it");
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
            var oldZone = new WeatherResponse { timezone="America/Los_Angeles", current=new WeatherNow { time="2026-11-30T08:45" } };
            Check(!oldZone.BeijingObservationTime().HasValue, "Do not relabel an unconvertible old city's wall time as Beijing");
            oldZone.utc_offset_seconds = -28800;
            Check(oldZone.BeijingObservationTime() == new DateTime(2026,12,1,0,45,0), "Cached observation with offset can be converted across midnight");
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
                new DevicePermissions(directory).Set(DeviceFeature.Location,true);
                AutomaticForecast(directory);
                PocketForecast(directory);
                PocketExclusivity(Path.Combine(directory, "pocket-routing"));
                FirstChoice(Path.Combine(directory,"consent"));
                ModelWeather(Path.Combine(directory,"model"));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            Console.WriteLine("Weather tests passed: auto lookup, pocket placement, cached readings, refresh, expand/return, location denial and manual override.");
            return 0;
        }
    }
}
