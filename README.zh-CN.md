<p align="center">
  <img src="docs/assets/cover-zh.png" alt="Floud — 面向 Windows 11 的原生 iCloud 客户端" />
</p>

<p align="center">
  <a href="README.md">English</a> · <strong>简体中文</strong>
</p>

<p align="center">
  <a href="https://github.com/JordanQD/Floud/releases"><img src="https://img.shields.io/github/v/release/JordanQD/Floud?include_prereleases&label=Release" alt="Release" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPLv3-blue.svg" alt="License: GPL v3" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2011%20(x64%20%7C%20ARM64)-0078D6.svg" alt="Platform: Windows 11 x64 / ARM64" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-512BD4.svg" alt="WinUI 3" />
</p>

---

> **声明**：Floud 是独立第三方开源客户端，与 Apple Inc. 无任何隶属、背书或赞助关系。Floud **不设任何开发者服务器，不收集任何遥测数据**，你的账户凭据与所有资料仅在你的设备与 Apple 官方 iCloud 服务器之间直连通信。详情见 [隐私政策](PRIVACY.md)。

## 界面预览

### Floud Notes（备忘录）

![Floud Notes 主界面](docs/assets/备忘录-主要页面.png)

### Floud Reminders（提醒事项）

![Floud Reminders 主界面](docs/assets/提醒事项-主要页面.png)

### 设置与同步

![Floud 设置页面](docs/assets/提醒事项-设置.png)

## 主要特性

Floud 将 **Floud Notes（备忘录）** 与 **Floud Reminders（提醒事项）** 打包为同一套 WinUI 3 原生应用，安装后在开始菜单分别提供独立入口，共享 iCloud 会话与后台同步宿主。

### Floud Notes（备忘录）
- **三栏原生布局**：可折叠文件夹与 `#标签` 侧栏、支持置顶与按日期分组的备忘录列表、流畅的富文本编辑区。
- **完整富文本与清单**：支持标题/小标题/正文样式、粗体/斜体/下划线/删除线、项目符号/编号列表、**原生交互式复选框清单**、表格编辑与附件查看。
- **安全与搜索**：支持锁定备忘录（仅内存解密，明文不落盘）、全局快速搜索、废纸篓恢复与永久删除。

### Floud Reminders（提醒事项）
- **智能列表与自定义列表**：支持「今天」「计划」「全部」「旗标」「紧急」「已完成」及 `#标签` 筛选，自定义列表支持图标与颜色。
- **分区管理与子任务**：支持创建、重命名、删除、上下移动与拖拽排序分区，支持嵌套子任务、优先级、重复规则、提前提醒与 URL 链接。
- **自适应详情面板**：宽屏常驻右侧详情编辑栏，窄屏自动切换为弹窗；支持底部快速新建与后台到期 Windows 通知。

### 通用体验
- **Windows 11 原生质感**：Mica 材质、深浅色自适应、系统强调色跟随、流畅的切换与排序动画。
- **中英双语**：完整支持简体中文与英文界面。
- **本地离线缓存与后台同步**：可选开启 `Floud.Host` 后台宿主，开机自启并同步待上传队列与提醒通知。

---

## 下载与安装

### 系统要求
- **操作系统**：Windows 11（x64 或 ARM64，Build 22000 及以上）
- **运行库**：首次运行前请确保已安装 [Visual C++ v14 运行库](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)（底层原生引擎依赖 `VCRUNTIME140.dll`）

### 安装步骤
1. 前往 [GitHub Releases](https://github.com/JordanQD/Floud/releases) 下载 `Install-Floud.ps1`，并按需下载对应架构的 `.msix`（离线安装）或 `.appinstaller`（联网安装并注册系统自动更新），放在同一个文件夹。
2. 在该文件夹内打开终端运行：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-Floud.ps1
   ```
   脚本会自动识别本机架构，首次安装时仅将内置、经指纹核验的公开 `CN=Jordan_QD` 签名证书导入「本地计算机 → 受信任人」，随后为当前用户完成安装。若同一目录同时存在两种文件，默认优先使用本地 MSIX。
3. 也可以只下载 `Install-Floud.ps1`，直接联网安装最新版本并开启系统自动更新（默认安装 **Lite 轻量版**，自动检测并仅补齐缺失的 `.NET 10 Desktop Runtime` / `Windows App Runtime 2.7+` / `VC++ v14`）：
   ```powershell
   # 推荐：联网安装 Lite 轻量版
   powershell -ExecutionPolicy Bypass -File .\Install-Floud.ps1 -Online

   # 如需离线自包含的 Full 全量版
   powershell -ExecutionPolicy Bypass -File .\Install-Floud.ps1 -Online -Variant Full
   ```
   Lite 与 Full 共享同一包身份，可随时互相覆盖安装且保留全部登录态与数据。
4. 如需手动安装图文步骤，请查看 **[安装教程 (docs/INSTALL.md)](docs/INSTALL.md)**。
5. **更新**：通过 AppInstaller 安装后由 Windows 自动检查更新；也可在应用内 **设置 → 关于** 检查更新，或直接双击新版 `.msix` 覆盖升级。

### 多窗口并行说明
- Floud 内置共享的本地后台宿主 `Floud.Host`，**Floud Notes 与 Floud Reminders 支持同时打开并共用同一套 iCloud 登录会话**，互不冲突。

---

## 本地构建与开发

### 环境要求
- Windows 11（x64 或 ARM64）
- .NET 10 SDK
- Windows App Runtime 2.7.0
- WinApp CLI 0.8.0 或兼容版本（开启 Windows 开发人员模式以部署开发包）

### 依赖包说明
`Floud` 依赖以下两个自维护 NuGet 包（版本定义于 [Directory.Packages.props](Directory.Packages.props)，包源配置于 [NuGet.Config](NuGet.Config)）：
- **`Skykeep.Windows.SDK` (`0.5.0-win.2`)**：支持 Windows x64 与 ARM64，来自 [JordanQD/iCloud-Windows-SDK](https://github.com/JordanQD/iCloud-Windows-SDK) Releases。
- **`WinUIRichEditor` (`1.4.2-floud.9`)**：带原生清单支持的 fork，来自 [JordanQD/WinUIRichEditor](https://github.com/JordanQD/WinUIRichEditor) Releases。

首次构建前运行一键还原脚本自动拉取依赖包至 `artifacts/nuget`：

```powershell
pwsh -NoProfile -File ./scripts/restore-packages.ps1
```

### 构建命令

```powershell
# 构建整个解决方案（x64 或 ARM64）
dotnet build ./Floud.slnx -c Release -p:Platform=x64
dotnet build ./Floud.slnx -c Release -p:Platform=ARM64
```

### 运行与调试

在 Visual Studio 中打开 `Floud.slnx`，选择 `x64`，将 **Floud** 设为启动项目后可选择 `Floud Notes (Package)` / `Floud Reminders (Package)` 启动，或直接使用 WinApp CLI：

```powershell
# 启动正式数据模式
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders

# 启动隔离示例数据预览模式（适合界面调试与截图）
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --preview
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders --preview
```

### 打包 MSIX

```powershell
pwsh -NoProfile -File ./scripts/package-msix.ps1 -Configuration Release -Architecture x64
pwsh -NoProfile -File ./scripts/package-msix.ps1 -Configuration Release -Architecture ARM64
```

脚本默认使用本地证书库中的签名证书并输出至 `artifacts/packages`，也支持 `-CertPath` 或 `-Unsigned` 参数。

---

## 文档与合规

- [安装教程](docs/INSTALL.md)
- [隐私政策](PRIVACY.md)
- [第三方开源声明](THIRD-PARTY-NOTICES.md)
- [应用架构](docs/ARCHITECTURE.md)
- [开发路线图](docs/ROADMAP.md)
- [开发约束](AGENTS.md)

## 开源许可

本项目采用 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 开源许可协议。底层 iCloud 同步引擎基于 [Skykeep](https://github.com/YashwanthKamireddi/Skykeep)（GPL-3.0）。
