# 发布到 GitHub

三步走：建仓库 → 推代码 → 打标签自动出安装包。

## 1. 在 GitHub 建一个空仓库

仓库名建议 `Hozine`，**不要**勾选 README / .gitignore / License（本地已经有了）。

## 2. 推送代码

在项目根目录（含 `Hozine.sln` 的那一层）依次执行：

```
git init
git add -A
git commit -m "feat: Hozine 1.0.0"
git branch -M main
git remote add origin https://github.com/HBrOcean/Hozine.git
git push -u origin main
```

之后日常更新直接用 `tools/push.bat`（Windows）或 `tools/push.sh`（macOS/Linux）。

## 3. 触发云打包并发布 Release

推送代码后，GitHub Actions 会自动在 6 个平台上构建：

| 平台 | 产物 |
| --- | --- |
| Windows x64 / arm64 | `.zip` |
| Linux x64 / arm64 | `.tar.gz` |
| macOS arm64 / x64 | `.tar.gz` |

打一个版本标签，就会自动创建 GitHub Release 并附上全部产物：

```
git tag v1.0.0
git push origin v1.0.0
```

稍等几分钟，到仓库的 **Releases** 页面就能看到安装包了。

## 4. 常见问题

**Actions 里 restore 失败**
检查 `nuget.config` 是否指向 `https://api.nuget.org/v3/index.json`。国内网络在 Actions 上不受影响。

**macOS 产物无法打开**
首次运行需解除隔离：

```
xattr -dr com.apple.quarantine /path/to/Hozine
```

**想改应用名/包名**
全局搜索 `Hozine` 替换即可；`Hozine.Desktop.csproj` 里的 `AssemblyName` 决定 exe 文件名。
