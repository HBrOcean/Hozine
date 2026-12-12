# Hozine

> 一个用 Avalonia 写的跨平台 Minecraft 启动器 —— 简洁、快、够用。

[![Build & Release](https://github.com/HBrOcean/Hozine/actions/workflows/build.yml/badge.svg)](https://github.com/HBrOcean/Hozine/actions/workflows/build.yml)
[![License](https://img.shields.io/badge/license-MIT-3FB950.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-555.svg)](#)

![主界面](docs/screenshots/home.png)

## ✨ 功能

| 能力 | 说明 |
| --- | --- |
| **原版全版本** | 直接读取 Mojang 官方版本清单，从远古版本到最新快照都能装 |
| **模组加载器** | Fabric / Quilt / Forge / NeoForge 一键安装，Forge 系自动运行官方安装器 |
| **微软正版登录** | 设备码登录（不需要在启动器里输密码），自动刷新令牌 |
| **离线账户** | 起个名字就能玩单人世界与离线服务器 |
| **整合包导入** | 支持 Modrinth `.mrpack` 与 CurseForge `.zip`，自动装加载器、下模组、解压 overrides |
| **模组 / 资源包 / 光影** | 内置 Modrinth 搜索，按实例版本与加载器自动过滤，一键安装 |
| **联网搜索增强** | 支持中文关键词（「钠」→ sodium、「小地图」→ minimap）；按相关度/下载量/最新/关注排序；加载更多分页；已安装项标绿；主页「搜模组」可直接带词跳转 |
| **前置依赖自动装** | 安装模组时自动解析并补装必需的 Fabric API、Cloth Config 等前置，不再启动即崩 |
| **模组更新检查** | 按文件 SHA1 反查 Modrinth，列出可更新的已装模组，支持逐个或一键全部更新 |
| **崩溃诊断** | 游戏异常退出时读取日志尾部，自动识别内存不足 / Java 版本不符 / 模组冲突等原因并给出处置建议 |
| **崩溃包一键打包** | 把 latest.log、crash-report、启动脚本打成一个 zip，直接发给模组作者 |
| **启动阶段可见** | 状态栏显示「解析版本 → 检查 Java → 下载 → 启动进程」，卡在哪一步一眼看到 |
| **缺 Java 自动装** | 找不到匹配版本的 Java 时自动下载并继续启动，不用手动去设置里找 |
| **原生扫描** | 日志关键字匹配由 x86-64 汇编实现（SSE2 / AVX2 双路径），1.2 GB 全量扫描约 36 ms |
| **实时日志** | 独立窗口实时跟随 `latest.log`，支持关键字过滤（如只看 ERROR），文件轮转自动重读 |
| **模组预检** | 启动前读 jar 元数据，检测重复 modid（几乎必崩）与缺失前置，重复项会先弹窗确认 |
| **实例副本** | 连同存档一起复制实例，开新世界不用重新配置 |
| **磁盘管理** | 安装前检查剩余空间；一键清理没被任何实例引用的版本目录与过期日志 |
| **存档备份** | 一键把存档打包成 zip，随时还原成新存档，不怕手滑 |
| **服务器列表** | 直接读写 `servers.dat`，保存常用服务器并一键启动进服 |
| **整合包导出** | 把当前实例打包成 `.mrpack` 分享给别人 |
| **整合包更新检测** | 关联 Modrinth 整合包后可检查新版本，提示先备份存档 |
| **CurseForge 安装** | 粘贴项目链接或 slug（如 `jei`）直接列出文件并安装，不需要 API Key |
| **深色 / 浅色主题** | 深色、浅色、跟随系统三档，立即生效 |
| **多语言** | 简体中文 / English（Beta），主要界面即时切换 |
| **系统托盘** | 关闭窗口可选最小化到托盘，不打断正在下载的任务 |
| **启动器更新** | 检查 GitHub Releases，可下载并自动替换为新版本后重启 |
| **配置自愈** | settings.json 写坏时自动回滚到上一份备份，不会丢光照/内存/账户设置 |
| **快捷键** | `Ctrl+1..7` 切页、`Ctrl+L` 实时日志、`Ctrl+F` 聚焦搜索 |
| **多实例隔离** | 每个实例独立 `minecraft/` 目录，mods、存档、配置互不干扰 |
| **启动参数** | 自定义窗口大小、全屏启动、启动前选择账户 |
| **自动装 Java** | 一键从 Adoptium 下载对应版本 JDK，无需手动配置 |
| **下载源测速** | 自动对比官方与 BMCLAPI 的实测速度并选快的；单个文件失败会自动换另一个源重试 |
| **断点续传** | 下载中断后从断点继续，不会把几百 MB 重新下一遍 |
| **国内镜像** | 内置 BMCLAPI，可选手动指定或自定义镜像根地址 |
| **下载加速** | 最高 32 线程并发 + SHA1 校验 + 跳过已下载文件；并发数与限速可调 |
| **启动诊断** | 每次启动生成 `launch.bat` / `launch.sh` 与完整日志，出问题好排查 |

## 📸 截图

| 模组与资源 | 服务器 |
| --- | --- |
| ![模组](docs/screenshots/mods.png) | ![服务器](docs/screenshots/servers.png) |

| 新建实例 | 账户 |
| --- | --- |
| ![新建实例](docs/screenshots/new.png) | ![账户](docs/screenshots/acc.png) |

| 存档 | 设置 |
| --- | --- |
| ![存档](docs/screenshots/saves.png) | ![设置](docs/screenshots/set.png) |

![浅色主题](docs/screenshots/light.png)

| 实时日志 | 模组预检 |
| --- | --- |
| ![实时日志](docs/screenshots/logviewer.png) | ![模组预检](docs/screenshots/preflight.png) |

## 🚀 下载

到 [Releases](https://github.com/HBrOcean/Hozine/releases) 下载对应平台压缩包：

- Windows：`Hozine-windows-x64.zip`
- macOS（Apple Silicon）：`Hozine-macos-arm64.tar.gz`
- macOS（Intel）：`Hozine-macos-x64.tar.gz`
- Linux：`Hozine-linux-x64.tar.gz`

解压后直接运行 `Hozine` 即可，**无需安装 .NET 运行时**（自包含单文件发布）。

> macOS 首次打开若提示“未验证的开发者”，执行：
> ```bash
> xattr -dr com.apple.quarantine Hozine.app  # 或解压后的可执行文件
> ```

## 🔧 从源码构建

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download)。

```bash
git clone https://github.com/HBrOcean/Hozine.git
cd Hozine
dotnet build src/Hozine.Desktop
dotnet run --project src/Hozine.Desktop
```

自检（验证版本解析、规则、下载、命令行构建）：

```bash
dotnet run --project src/Hozine.Desktop -- --selftest
```

发布单文件：

```bash
dotnet publish src/Hozine.Desktop -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

## 🔑 微软正版登录配置

微软 OAuth 需要一个 **client_id**（免费，3 分钟）：

1. 打开 <https://portal.azure.com>，进入 **Microsoft Entra ID → 应用注册 → 新注册**
2. 名称随意；账户类型选「**个人 Microsoft 账户**」（或“任何组织目录中的账户和个人 Microsoft 账户”）
3. 注册完成后进入 **身份验证**，开启「**允许公共客户端流**」并保存
4. 复制「**应用程序(客户端) ID**」，粘贴到启动器 **设置 → 微软登录 client_id**
5. 回到 **账户** 页点击「使用微软账户登录」，按提示在浏览器输入设备码

不填也能正常玩离线模式。

## 📁 数据目录

| 系统 | 位置 |
| --- | --- |
| Windows | `%APPDATA%\Hozine` |
| macOS | `~/Library/Application Support/Hozine` |
| Linux | `~/.local/share/Hozine` |

```
Hozine/
├── instances/          # 每个实例一个目录（含独立 minecraft/）
├── versions/           # 版本 json 与客户端 jar
├── libraries/          # 依赖库
├── assets/             # 资源（材质、音效、语言）
├── runtimes/           # 自动安装的 JDK
├── logs/               # 启动日志与 launch 脚本
└── settings.json
```

## ❓ 常见问题

**启动报 “找不到 Java”**
到「设置」点「自动安装 Java 21」，或手动指定已安装的 `java` 可执行文件。Minecraft 1.17+ 需要 Java 17+，1.20.5+ 需要 Java 21。

**Forge 安装失败**
Forge/NeoForge 的官方安装器需要联网下载大量文件，首次安装可能需要 3~10 分钟。若失败，请检查网络或开启镜像后重试。

**CurseForge 整合包模组下载失败**
不填 API Key 也能导入：启动器会回退到公开的 cfwidget 接口解析文件地址。只有极少数被作者隐藏的项目需要自备 Key 再试。

**游戏启动后闪退、看不到原因**
启动器会自动读 `logs/<实例>/latest.log` 的尾部并做归类，直接告诉你「内存不足 / Java 版本不符 / 模组依赖冲突」。如果提示不够明确，点「打开日志目录」把 `latest.log` 发给模组作者。

**想换 Java / 内存**
「设置」里全局配置；实例可在 `instances/<id>/instance.json` 中单独设置 `memoryMb` 与 `javaPath`。

## ⚙️ 关于那部分汇编

崩溃诊断需要在 500 KB 的游戏日志里同时找 20 多个关键字，是纯粹的 CPU 密集扫描，
这部分交给 x86-64 汇编（`src/Hozine.Core/native/hznative.asm`）：

| 函数 | 做法 |
| --- | --- |
| `hzn_count_byte` | SSE2 一次比较 16 字节，`pcmpeqb` + `pmovmskb` + `popcnt` 统计某字节出现次数 |
| `hzn_find_substring` | SSE2 把首字节 16 字节并行比对，命中候选后再逐字节核对完整关键字 |
| `hzn_find_substring_avx2` | 同上，一次 32 字节（AVX2） |

一份源码支持两套调用约定：`nasm -f elf64 -DHZN_SYSV` 走 System V（rdi/rsi/rdx/rcx），
`nasm -f win64` 走 Microsoft x64（rcx/rdx/r8/r9），不必维护两个版本。

加载方式：编译产物作为**嵌入资源**随程序发布，首次调用时解压到 `%TEMP%/hznative/1.2.1/`
再 `NativeLibrary.Load`，所以 Windows 交付仍然是单个 exe。
macOS、ARM64 或缺少 POPCNT 的机器会**自动回退到托管实现**，调用方无感知。

重新编译原生库（需要 nasm 与 mingw-w64）：

```bash
bash src/Hozine.Core/native/build-native.sh
```

实测（1 MB 缓冲 × 6 个不存在的关键字 × 200 轮，共 1.2 GB 扫描，AVX2 机器）：

```
托管 Span.IndexOf   102.0 ms  (11.8 MB/ms)
AVX2 汇编            35.6 ms  (33.7 MB/ms)   2.86x
```


## 🏗 项目结构

```
src/
├── Hozine.Core/        # 无 UI 的核心库
│   ├── Models/                  # 版本 / 实例 / 账户模型
│   └── Services/
│       ├── MojangApi.cs         # 官方元数据 API
│       ├── VersionResolver.cs   # inheritsFrom 版本继承合并
│       ├── RuleEvaluator.cs     # os / features 规则引擎
│       ├── FileDownloader.cs    # 并发下载 + SHA1 + 限速
│       ├── CrashAnalyzer.cs     # 异常退出日志归类
│       ├── CacheCleaner.cs      # 清理未引用的版本
│       ├── ModUpdateChecker.cs  # 已装模组更新检查
│       ├── DiskSpace.cs         # 磁盘空间预检
│       ├── MemoryAdvisor.cs     # 内存建议
│       ├── Native/NativeFast.cs # 原生扫描库加载 + 托管回退
│       ├── ModPreflight.cs      # 模组冲突 / 缺失前置静态检查
│       ├── GameInstaller.cs     # 客户端/库/资源/natives
│       ├── LaunchCommandBuilder.cs
│       ├── JavaService.cs       # Java 扫描 + Adoptium 安装
│       ├── Auth/                # 离线 + 微软设备码登录
│       ├── Loaders/             # Fabric/Quilt/Forge/NeoForge
│       ├── Modpack/             # .mrpack / CurseForge 导入
│       └── native/              # x86-64 汇编扫描库（NASM 源码 + 构建脚本）
└── Hozine.Desktop/     # Avalonia 界面（MVVM）
```

## 📜 免责声明

本项目与 Mojang Studios / Microsoft 无任何关联。Minecraft 是 Mojang Studios 的商标。
请通过官方渠道购买游戏以支持开发者；本启动器不提供任何盗版游戏文件。

## 📄 License

[MIT](LICENSE) © 2026 Oceaniat
