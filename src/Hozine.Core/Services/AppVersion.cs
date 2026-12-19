using System.Reflection;

namespace Hozine.Core.Services;

/// <summary>
/// 启动器版本号的唯一来源：程序集版本（Hozine.Desktop.csproj 里的 &lt;Version&gt;）。
/// 更新检查、上报给游戏的 launcher_version、界面角标都从这里取，不再各写一份 ——
/// 以前更新检查里写死的旧版本号会让所有用户永远看到「新版本可用」。
/// </summary>
public static class AppVersion
{
    public static string Current { get; } = Resolve();

    private static string Resolve()
    {
        // 优先取入口程序集（Hozine）；被别的宿主加载时退回核心库自身
        var version = (Assembly.GetEntryAssembly() ?? typeof(AppVersion).Assembly).GetName().Version;
        return version == null ? "0.0.0" : version.ToString(3);
    }
}
