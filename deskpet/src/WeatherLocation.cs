using System;
using System.Device.Location;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal sealed class NetworkCity
    {
        public bool success { get; set; }
        public string city { get; set; }
        public string region { get; set; }
        public string country { get; set; }
        public double? latitude { get; set; }
        public double? longitude { get; set; }
    }

    internal sealed class WeatherLocationException : Exception
    {
        internal WeatherLocationException(string message) : base(message) { }
    }

    internal static class WeatherLocation
    {
        internal const string CityUrl = "https://ipwho.is/?lang=zh-CN&fields=success,city,region,country,latitude,longitude";

        internal static WeatherPlace Approximate(string name, string source, double? lat, double? lon)
        {
            var place = new WeatherPlace { name = name, latitude = lat, longitude = lon, Source = source };
            if (!place.Valid) return null;
            // Send only a roughly 10 km grid point to the forecast provider and cache.
            place.latitude = Math.Round(lat.Value, 1, MidpointRounding.AwayFromZero);
            place.longitude = Math.Round(lon.Value, 1, MidpointRounding.AwayFromZero);
            return place;
        }

        internal static WeatherPlace FromNetwork(NetworkCity reply)
        {
            if (reply == null || !reply.success) return null;
            var place = Approximate(reply.city, "ip", reply.latitude, reply.longitude);
            if (place != null) { place.admin1 = reply.region; place.country = reply.country; }
            return place;
        }

        internal static Task<WeatherPlace> ReadWindows(CancellationToken token)
        {
            return Task.Run(() =>
            {
                try
                {
                    // Release the provider after this one-shot lookup, before any HTTP request.
                    using (var watcher = new GeoCoordinateWatcher(GeoPositionAccuracy.Default))
                    {
                        token.ThrowIfCancellationRequested();
                        watcher.Start(true);
                        var timer = System.Diagnostics.Stopwatch.StartNew();
                        while (true)
                        {
                            token.ThrowIfCancellationRequested();
                            if (watcher.Permission == GeoPositionPermission.Denied) throw Denied();
                            var fix = watcher.Position;
                            if (watcher.Permission == GeoPositionPermission.Granted && fix != null &&
                                fix.Location != null && !fix.Location.IsUnknown &&
                                fix.Timestamp >= DateTimeOffset.UtcNow.AddMinutes(-30))
                                return Approximate("当前位置附近", "windows", fix.Location.Latitude, fix.Location.Longitude);
                            int left = 4000 - (int)timer.ElapsedMilliseconds;
                            if (left <= 0) return null;
                            token.WaitHandle.WaitOne(Math.Min(200, left));
                        }
                    }
                }
                catch (UnauthorizedAccessException) { throw Denied(); }
                catch (SecurityException) { throw Denied(); }
                catch (COMException ex)
                {
                    if (ex.ErrorCode == unchecked((int)0x80070005)) throw Denied();
                    return null;
                }
                catch (PlatformNotSupportedException) { return null; }
            }, token);
        }

        private static WeatherLocationException Denied()
        {
            return new WeatherLocationException("Windows 未允许访问位置。可以手动选择城市，或在系统位置设置中开启权限。");
        }
    }
}
