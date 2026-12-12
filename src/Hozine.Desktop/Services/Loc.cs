using System.ComponentModel;

namespace Hozine.Desktop.Services;

/// <summary>
/// 极简多语言表：XAML 里用
/// {Binding [nav.home], Source={x:Static services:Loc.I}}
/// 绑定；切换语言时通知 Item[]，界面即时刷新。
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc I { get; } = new();

    private Dictionary<string, string>? _table;

    public string Language { get; private set; } = "zh";

    public string this[string key] => (_table ??= Zh).TryGetValue(key, out var value) ? value : key;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetLanguage(string? language)
    {
        var lang = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
        if (lang == Language) return;
        Language = lang;
        _table = lang == "en" ? En : Zh;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        Changed?.Invoke(lang);
    }

    /// <summary>语言变化后需要重算的文案（如页标题）用这个钩子。</summary>
    public static event Action<string>? Changed;

    public static readonly Dictionary<string, string> Zh = new()
    {
        ["nav.home"] = "我的实例",
        ["nav.new"] = "新建实例",
        ["nav.mods"] = "模组与资源",
        ["nav.servers"] = "服务器",
        ["nav.saves"] = "存档",
        ["nav.accounts"] = "账户",
        ["nav.settings"] = "设置",

        ["page.home.sub"] = "选择一个实例开始游戏",
        ["page.new.sub"] = "下载原版与模组加载器",
        ["page.mods.sub"] = "从 Modrinth 搜索并安装",
        ["page.saves.sub"] = "备份、还原与清理",
        ["page.servers.sub"] = "保存常用服务器，一键进服",
        ["page.accounts.sub"] = "管理离线账户与微软正版登录",
        ["page.settings.sub"] = "Java、内存与网络",
        ["page.settings"] = "设置",

        ["common.ready"] = "就绪",
        ["common.search"] = "搜索",
        ["common.install"] = "安装",
        ["common.cancel"] = "取消",
        ["common.save"] = "保存",
        ["common.close"] = "关闭",
        ["common.delete"] = "删除",
        ["common.launch"] = "启动",
        ["common.refresh"] = "刷新",
        ["common.check"] = "检查",

        ["settings.appearance"] = "外观",
        ["settings.theme"] = "主题",
        ["settings.language"] = "界面语言",
        ["settings.network"] = "网络",
        ["settings.mirror"] = "使用国内镜像",
        ["settings.mirrorBase"] = "自定义镜像地址",
        ["settings.concurrency"] = "并发下载数",
        ["settings.speedLimit"] = "下载限速（KB/s，0 为不限）",
        ["settings.java"] = "Java",
        ["settings.memory"] = "内存",
        ["settings.storage"] = "存储",
        ["settings.cleanup"] = "清理无用文件",
        ["settings.launch"] = "启动行为",
        ["settings.tray"] = "关闭时最小化到托盘",
        ["settings.accountPicker"] = "启动前选择账户",
        ["settings.fullscreen"] = "全屏启动",
        ["settings.about"] = "关于",
        ["settings.update"] = "检查更新",
        ["settings.suggestMemory"] = "按当前设备推荐",
        ["settings.dataDir"] = "数据目录"
    };

    public static readonly Dictionary<string, string> En = new()
    {
        ["nav.home"] = "Instances",
        ["nav.new"] = "New Instance",
        ["nav.mods"] = "Mods & Content",
        ["nav.servers"] = "Servers",
        ["nav.saves"] = "Saves",
        ["nav.accounts"] = "Accounts",
        ["nav.settings"] = "Settings",

        ["page.home.sub"] = "Pick an instance to start playing",
        ["page.new.sub"] = "Download vanilla or a mod loader",
        ["page.mods.sub"] = "Search and install from Modrinth",
        ["page.saves.sub"] = "Back up, restore and clean",
        ["page.servers.sub"] = "Save favorite servers, join in one click",
        ["page.accounts.sub"] = "Offline accounts and Microsoft sign-in",
        ["page.settings.sub"] = "Java, memory and network",
        ["page.settings"] = "Settings",

        ["common.ready"] = "Ready",
        ["common.search"] = "Search",
        ["common.install"] = "Install",
        ["common.cancel"] = "Cancel",
        ["common.save"] = "Save",
        ["common.close"] = "Close",
        ["common.delete"] = "Delete",
        ["common.launch"] = "Launch",
        ["common.refresh"] = "Refresh",
        ["common.check"] = "Check",

        ["settings.appearance"] = "Appearance",
        ["settings.theme"] = "Theme",
        ["settings.language"] = "Language",
        ["settings.network"] = "Network",
        ["settings.mirror"] = "Use mirror in mainland China",
        ["settings.mirrorBase"] = "Custom mirror base URL",
        ["settings.concurrency"] = "Concurrent downloads",
        ["settings.speedLimit"] = "Speed limit (KB/s, 0 = unlimited)",
        ["settings.java"] = "Java",
        ["settings.memory"] = "Memory",
        ["settings.storage"] = "Storage",
        ["settings.cleanup"] = "Clean up unused files",
        ["settings.launch"] = "Launch behavior",
        ["settings.tray"] = "Minimize to tray on close",
        ["settings.accountPicker"] = "Choose account before launch",
        ["settings.fullscreen"] = "Start fullscreen",
        ["settings.about"] = "About",
        ["settings.update"] = "Check for updates",
        ["settings.suggestMemory"] = "Recommend for this device",
        ["settings.dataDir"] = "Data folder"
    };
}
