using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class WeatherAccessReceipt
    {
        private string deviceDirectory;
        internal bool UsedDeviceLocation { get { return deviceDirectory!=null; } }
        internal void Record(WeatherPlace place,string directory)
        {
            if (place.Source=="windows" || place.Source=="ip") deviceDirectory=directory;
        }

        internal bool Current
        {
            get {
                if (deviceDirectory==null) return true;
                try { return new DevicePermissions(deviceDirectory).Get(DeviceFeature.Location)==true; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }
        internal void Check()
        {
            if (!Current) throw new OperationCanceledException("本轮所用的天气定位授权已变化，请重新发送。");
        }
    }

    internal static class LocalWeather
    {
        private static readonly object CacheGate=new object();
        internal static readonly HttpClient Client=MakeClient();
        private static HttpClient MakeClient()
        {
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler {AllowAutoRedirect=false}) {
                Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=128*1024
            };
        }
        private static JavaScriptSerializer Json()
        { return new JavaScriptSerializer {MaxJsonLength=128*1024,RecursionLimit=16}; }

        internal static async Task<T> Get<T>(HttpClient http,string url,CancellationToken token) where T:class
        {
            using (var response=await http.GetAsync(url,token).ConfigureAwait(false)) {
                if ((int)response.StatusCode==429) throw new InvalidOperationException("天气服务繁忙，请稍后再试。");
                response.EnsureSuccessStatusCode();
                string data=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                try {
                    var value=Json().Deserialize<T>(data);
                    if (value==null) throw new InvalidDataException();
                    return value;
                }
                catch (Exception e) {
                    if (!(e is FormatException || e is OverflowException || e is InvalidCastException || e is ArgumentException || e is InvalidOperationException)) throw;
                    throw new InvalidDataException("天气服务返回的数据无法读取。",e);
                }
            }
        }
        internal static async Task<WeatherReading> Forecast(HttpClient http,WeatherPlace place,CancellationToken token)
        {
            string url=String.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:R}&longitude={1:R}&current=temperature_2m,weather_code&temperature_unit=celsius&timezone=Asia%2FShanghai",
                place.latitude.Value,place.longitude.Value);
            var observation=await Get<WeatherResponse>(http,url,token).ConfigureAwait(false);
            var result=new WeatherReading {Place=place,Observation=observation,SavedUtc=DateTimeOffset.UtcNow.ToString("o",CultureInfo.InvariantCulture)};
            if (!result.Valid) throw new InvalidDataException();
            return result;
        }

        internal static WeatherReading ReadCache(string directory)
        {
            string path=Path.Combine(directory,"weather.json");
            lock (CacheGate) {
                var file=new FileInfo(path);
                if (!file.Exists) return null;
                if (file.Length>65536) throw new InvalidDataException();
                var reading=Json().Deserialize<WeatherReading>(File.ReadAllText(path,Encoding.UTF8));
                if (reading==null || !reading.Valid) throw new InvalidDataException();
                return reading;
            }
        }

        internal static void Store(string directory,WeatherReading reading)
        {
            lock (CacheGate) {
                Directory.CreateDirectory(directory);
                string path=Path.Combine(directory,"weather.json");
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    File.WriteAllText(temp,Json().Serialize(reading),new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
                } finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }

        internal static bool Allowed(WeatherPlace place,bool? deviceAllowed)
        {
            return place!=null && place.Valid && (place.Source=="manual" ||
                deviceAllowed==true && (place.Source=="windows" || place.Source=="ip"));
        }

        internal static bool Fresh(WeatherReading reading,DateTime now)
        {
            if (reading==null || !reading.Valid) return false;
            var observed=reading.Observation.BeijingObservationTime();
            var wall=BeijingTime.FromUtc(now);
            var saved=DateTimeOffset.Parse(reading.SavedUtc,CultureInfo.InvariantCulture).UtcDateTime;
            double temp=reading.Observation.current.temperature_2m.Value;
            return observed.HasValue && observed<=wall && wall-observed.Value<=TimeSpan.FromHours(2) &&
                saved<=now && now-saved<=TimeSpan.FromHours(2) && !Double.IsNaN(temp) && temp>=-95 && temp<=65 &&
                !WeatherWindow.Describe(reading.Observation.current.weather_code.Value).Contains("代码");
        }

        private static string PlaceLabel(WeatherPlace p)
        {
            string name=DesktopOccasion.ShortLabel(p.name,60);
            if (name==null) return null;
            return name+(p.Source=="ip" ? "（按网络 IP 估算，可能是代理出口）" :
                p.Source=="windows" ? (name=="当前位置附近" ? "（Windows 大致位置，未提供城市名）" : "（Windows 大致位置）") : "（天气页手动选择）");
        }

        private static string Report(WeatherReading reading,DateTime now)
        {
            string place=PlaceLabel(reading.Place);
            if (place==null) return "当前天气地点不可读。";
            if (!Fresh(reading,now)) return "天气地点："+place+"。目前没有近两小时的有效观测。";
            return "天气地点："+place+"。观测时间（北京时间）："+
                reading.Observation.BeijingObservationTime().Value.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)+
                "。Open-Meteo 观测："+WeatherWindow.Describe(reading.Observation.current.weather_code.Value)+"，"+
                reading.Observation.current.temperature_2m.Value.ToString("0.#",CultureInfo.InvariantCulture)+"℃。";
        }

        private static bool Unavailable(Exception e)
        { return e is IOException || e is InvalidDataException || e is ArgumentException || e is InvalidOperationException ||
            e is FormatException || e is OverflowException || e is InvalidCastException || e is UnauthorizedAccessException; }

        internal static string CachedContext(string directory,DateTime now,WeatherAccessReceipt access=null)
        {
            try {
                var reading=ReadCache(directory);
                var allowed=new DevicePermissions(directory).Get(DeviceFeature.Location);
                if (reading!=null && Allowed(reading.Place,allowed)) {
                    if (access!=null) access.Record(reading.Place,directory);
                    return Report(reading,now);
                }
                return allowed==true ? "已允许天气定位，尚无可用的本地天气记录。" :
                    "暂无可用天气地点。用户可打开天气页，允许定位或手动选城。";
            } catch (Exception e) { if (!Unavailable(e)) throw; return "当前天气记录无法读取。"; }
        }

        internal static async Task<string> ReadForModelAsync(string directory,HttpClient http,
            Func<CancellationToken,Task<WeatherPlace>> locate,Func<bool> enabled,CancellationToken token,WeatherAccessReceipt access=null)
        {
            try {
                token.ThrowIfCancellationRequested();
                if (!enabled()) return "本次来信的天气来源已关闭。";
                var permission=new DevicePermissions(directory);
                WeatherReading before;
                try { before=ReadCache(directory); }
                catch (Exception e) { if (!Unavailable(e)) throw; before=null; }
                bool? granted=permission.Get(DeviceFeature.Location);
                WeatherPlace place=before!=null && Allowed(before.Place,granted) ? before.Place : null;
                if (place!=null && Fresh(before,DateTime.UtcNow)) {
                    if (access!=null) access.Record(place,directory);
                    return Report(before,DateTime.UtcNow);
                }
                if (place==null || place.Source!="manual") {
                    if (granted!=true) return "暂无可用天气地点。请让用户在天气页允许定位或手动选城。";
                    place=await locate(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (!enabled() || permission.Get(DeviceFeature.Location)!=true) return "天气读取已停止，授权发生变化。";
                    if (place==null) place=WeatherLocation.FromNetwork(await Get<NetworkCity>(http,WeatherLocation.CityUrl,token).ConfigureAwait(false));
                }
                if (place==null) return "未能确定当前城市。可以在天气页手动选择。";
                if (!enabled() || !Allowed(place,permission.Get(DeviceFeature.Location))) return "天气读取已停止，授权发生变化。";
                var updated=await Forecast(http,place,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                lock (CacheGate) {
                    if (!enabled() || !Allowed(place,permission.Get(DeviceFeature.Location))) return "天气读取已停止，授权发生变化。";
                    WeatherReading latest;
                    try { latest=ReadCache(directory); }
                    catch (Exception e) { if (!Unavailable(e)) throw; latest=null; }
                    if (latest==null && before!=null || latest!=null && (before==null || latest.SavedUtc!=before.SavedUtc || latest.Place.name!=before.Place.name ||
                        latest.Place.Source!=before.Place.Source || latest.Place.latitude!=before.Place.latitude || latest.Place.longitude!=before.Place.longitude))
                        return CachedContext(directory,DateTime.UtcNow,access);
                    if (Fresh(updated,DateTime.UtcNow)) Store(directory,updated);
                    if (access!=null) access.Record(place,directory);
                    return Report(updated,DateTime.UtcNow);
                }
            } catch (OperationCanceledException) {
                token.ThrowIfCancellationRequested(); return "天气服务查询超时，当前气温和天气未核实。";
            } catch (Exception e) {
                if (!Unavailable(e) && !(e is HttpRequestException || e is WeatherLocationException)) throw;
                if (!enabled()) return "本次来信的天气来源已关闭。";
                return "暂时无法获取新的观测。"+CachedContext(directory,DateTime.UtcNow,access);
            }
        }
    }
}
