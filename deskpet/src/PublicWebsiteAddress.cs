using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    // One cache per guest conversation, used from the tab's dispatcher for documents and subresources.
    internal sealed class PublicWebsiteResolver
    {
        private readonly Func<string, Task<IPAddress[]>> local;
        private readonly Func<Uri, bool> proxied;
        private readonly Func<string, Task<bool>> independent;
        private readonly Dictionary<string, Task<IPAddress[]>> addresses = new Dictionary<string, Task<IPAddress[]>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Task<bool>> confirmations = new Dictionary<string, Task<bool>>(StringComparer.OrdinalIgnoreCase);

        internal PublicWebsiteResolver() : this(PublicWebsiteAddress.ResolveHost, PublicWebsiteAddress.HasWindowsProxy, PublicWebsiteAddress.VerifyPublicDns) {}
        internal PublicWebsiteResolver(Func<string,Task<IPAddress[]>> local, Func<Uri,bool> proxied, Func<string,Task<bool>> independent)
        { this.local = local; this.proxied = proxied; this.independent = independent; }

        internal async Task<bool> Allows(string address)
        {
            if (!PublicWebsiteAddress.Allowed(address)) return false;
            var uri = new Uri(address);
            string host = uri.IdnHost.Trim('[', ']').TrimEnd('.');
            Task<IPAddress[]> lookup;
            if (!addresses.TryGetValue(host, out lookup)) {
                if (addresses.Count >= 256) addresses.Clear();
                addresses[host] = lookup = local(host);
            }
            var ips = await lookup;
            if (ips.Length > 0 && ips.All(PublicWebsiteAddress.PublicIp)) return true;
            if (!PublicWebsiteAddress.NeedsProxyVerification(ips)) return false;
            // PAC/bypass decisions can depend on the requested URL, not just the hostname.
            if (await Task.Run(() => proxied(uri))) return true;
            Task<bool> proof;
            if (!confirmations.TryGetValue(host, out proof)) {
                if (confirmations.Count >= 32) return false;
                confirmations[host] = proof = independent(host);
            }
            return await proof;
        }
    }

    // The same test applies to the requested document, redirects and resources requested by the guest page.
    internal static class PublicWebsiteAddress
    {
        private static readonly HashSet<string> LocalSuffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "localhost", "local", "internal", "intranet", "lan", "localdomain", "home", "corp", "arpa", "invalid", "test", "onion"
        };

        internal static bool Allowed(string value)
        {
            Uri uri;
            if (String.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
                value.Any(c => Char.IsControl(c) || Char.IsWhiteSpace(c) || c == '\\') ||
                !Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
                uri.UserInfo.Length != 0 || uri.IsLoopback || uri.Port <= 0) return false;
            var host = uri.IdnHost.Trim('[', ']').TrimEnd('.');
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) return PublicIp(ip);
            return uri.HostNameType == UriHostNameType.Dns && host.Contains('.') &&
                !LocalSuffixes.Contains(host.Substring(host.LastIndexOf('.') + 1));
        }

        internal static bool PublicIp(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            var b = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetworkV6) {
                // Global unicast only. Exclude documentation, Teredo, 6to4 and other protocol assignments.
                return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x01 &&
                    (b[2] < 2 || (b[2] == 0x0d && b[3] == 0xb8))) && !(b[0] == 0x20 && b[1] == 0x02);
            }
            return address.AddressFamily == AddressFamily.InterNetwork && b[0] != 0 && b[0] != 10 &&
                b[0] != 127 && b[0] < 224 && !(b[0] == 100 && b[1] >= 64 && b[1] <= 127) &&
                !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] >= 16 && b[1] <= 31) &&
                !(b[0] == 192 && (b[1] == 168 || (b[1] == 0 && (b[2] == 0 || b[2] == 2)) || (b[1] == 88 && b[2] == 99))) &&
                !(b[0] == 198 && (b[1] == 18 || b[1] == 19 || (b[1] == 51 && b[2] == 100))) &&
                !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        private static bool BenchmarkIp(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var b = ip.GetAddressBytes();
            return b.Length == 4 && b[0] == 198 && (b[1] == 18 || b[1] == 19);
        }

        internal static bool NeedsProxyVerification(IPAddress[] addresses)
        {
            return addresses != null && addresses.Length != 0 && addresses.All(BenchmarkIp);
        }

        internal static bool HasWindowsProxy(Uri address)
        {
            try {
                var routes = WebRequest.GetSystemWebProxy();
                if (routes == null || routes.IsBypassed(address)) return false;
                var endpoint = routes.GetProxy(address);
                return endpoint != null && endpoint != address && !String.IsNullOrEmpty(endpoint.Host);
            } catch (InvalidOperationException) { return false; }
        }

        internal static async Task<IPAddress[]> ResolveHost(string host)
        {
            IPAddress literal;
            if (IPAddress.TryParse(host, out literal)) return new[] { literal };
            try {
                return await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
            } catch (SocketException) { return new IPAddress[0]; } catch (ArgumentException) { return new IPAddress[0]; }
        }

        private static readonly HttpClient Resolver = MakeResolver();
        private static HttpClient MakeResolver()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false })
                { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 24 * 1024 };
        }

        private sealed class DnsResult
        {
            public int? Status { get; set; }
            public Record[] Answer { get; set; }
            public sealed class Record { public int type { get; set; } public string data { get; set; } }
        }

        // Transparent proxy/TUN mode can give a real domain only 198.18/15 placeholders with no
        // system proxy route. Confirm both address families independently over authenticated HTTPS.
        private static async Task<IPAddress[]> ResolveFamily(string hostname, string family)
        {
            string url = "https://dns.google/resolve?name=" + Uri.EscapeDataString(hostname) + "&type=" + family;
            using (var response = await Resolver.GetAsync(url).ConfigureAwait(false)) {
                if (!response.IsSuccessStatusCode) return null;
                var raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var row = new JavaScriptSerializer().Deserialize<DnsResult>(raw);
                if (row == null || row.Status != 0) return null;
                var records = row.Answer ?? new DnsResult.Record[0];
                return records.Where(r => r.type == 1 || r.type == 28).Select(r => IPAddress.Parse(r.data)).ToArray();
            }
        }

        internal static async Task<bool> VerifyPublicDns(string hostname)
        {
            try {
                var families = await Task.WhenAll(ResolveFamily(hostname, "A"), ResolveFamily(hostname, "AAAA")).ConfigureAwait(false);
                if (families.Any(f => f == null)) return false;
                var answers = families.SelectMany(f => f).ToArray();
                return answers.Length > 0 && answers.All(PublicIp);
            } catch (HttpRequestException) { return false; } catch (OperationCanceledException) { return false; }
              catch (FormatException) { return false; } catch (ArgumentException) { return false; }
              catch (InvalidOperationException) { return false; }
        }
    }
}
