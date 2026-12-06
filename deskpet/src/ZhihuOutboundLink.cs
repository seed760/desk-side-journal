using System;

namespace ZhihuPet
{
    internal static class ZhihuOutboundLink
    {
        // Zhihu puts the complete destination, including its query and fragment, in one encoded value.
        internal static string Destination(string address)
        {
            Uri wrapper;
            if (!Uri.TryCreate(address, UriKind.Absolute, out wrapper) ||
                !String.Equals(wrapper.Host, "link.zhihu.com", StringComparison.OrdinalIgnoreCase)) return address;
            if (!PublicWebsiteAddress.Allowed(address) || !wrapper.IsDefaultPort || wrapper.AbsolutePath != "/") return null;
            string target = null;
            foreach (string field in wrapper.Query.TrimStart('?').Split('&')) {
                if (!field.StartsWith("target=", StringComparison.Ordinal)) continue;
                if (target != null) return null;
                target = Uri.UnescapeDataString(field.Substring("target=".Length));
            }
            if (!PublicWebsiteAddress.Allowed(target) || String.Equals(new Uri(target).Host, wrapper.Host, StringComparison.OrdinalIgnoreCase))
                return null;
            return target;
        }
    }
}
