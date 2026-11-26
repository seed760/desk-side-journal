using System.Reflection;

[assembly: AssemblyTitle("知乎娘 · 动作测试版")]
[assembly: AssemblyProduct("知乎娘桌宠")]
[assembly: AssemblyVersion(ZhihuPet.ReleaseInfo.Version)]
[assembly: AssemblyFileVersion(ZhihuPet.ReleaseInfo.Version + ".0")]
[assembly: AssemblyInformationalVersion(ZhihuPet.ReleaseInfo.Version + "-motion-preview.2")]

namespace ZhihuPet
{
    internal static class ReleaseInfo
    {
        internal const string Version = "0.11.0";
    }
}
