using System.Reflection;

[assembly:AssemblyTitle(VisionDesk.AppInfo.Name)]
[assembly:AssemblyProduct(VisionDesk.AppInfo.Name)]
[assembly:AssemblyCompany(VisionDesk.AppInfo.Author)]
[assembly:AssemblyVersion("1.0.5.0")]
[assembly:AssemblyFileVersion("1.0.5.0")]
[assembly:AssemblyInformationalVersion(VisionDesk.AppInfo.Version)]

namespace VisionDesk {
    internal static class AppInfo {
        internal const string Name="GuardCamera";
        internal const string Version="1.0.5";
        internal const string DisplayName=Name+" "+Version;
        internal const string Author="Зейналов У.Р.о.";
    }
}
