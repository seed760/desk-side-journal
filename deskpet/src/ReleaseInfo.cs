using System.Reflection;

[assembly: AssemblyTitle("知乎娘 · 桌面伙伴")]
[assembly: AssemblyProduct("知乎娘桌宠")]
[assembly: AssemblyVersion(ZhihuPet.ReleaseInfo.Version)]
[assembly: AssemblyFileVersion(ZhihuPet.ReleaseInfo.Version + ".0")]
[assembly: AssemblyInformationalVersion(ZhihuPet.ReleaseInfo.Version)]

namespace ZhihuPet
{
    internal static class ReleaseInfo
    {
        internal const string Version = "0.21.1";
    }
}
