using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal static class WeatherTests
    {
        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }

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
            Console.WriteLine("Weather tests passed: WMO labels, cache validation and round-trip.");
            return 0;
        }
    }
}
