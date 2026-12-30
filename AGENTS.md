# Floud Agent & Contributor Guide (`AGENTS.md`)

## 1. 仓库拓扑与职责边界

本项目由两个同级仓库组成（全部使用相对路径约定，不依赖固定盘符）：

```text
<workspace>/
├── Floud.App/            # WinUI 3 应用套件（C# / XAML / MSIX）
└── iCloud-Windows-SDK/   # 独立维护的 Windows SDK（封装上游 Skykeep Rust 核心 + UniFFI C# 绑定）
```

### 严格边界
- **应用层（`Floud.App`）** 通过 [NuGet.Config](NuGet.Config) 将 `SkykeepSdk` 源指向 `../iCloud-Windows-SDK/artifacts/nuget`，并在 [Directory.Packages.props](Directory.Packages.props) 中精确锁定 `Skykeep.Windows.SDK` 版本（例如 `[0.2.1-win.2]`）。
- **SDK 独立维护**：禁止在应用任务内直接修改 SDK 仓库、安装 Rust 工具链、执行 Cargo、编译 Rust、生成或复制 UniFFI Bindings、绕过 `Skykeep.Sdk` 公共 API 调用原生 FFI，或在应用层重复实现 iCloud 协议、认证、凭据和底层同步。SDK 缺口记录到 [docs/SDK-REQUIREMENTS.md](docs/SDK-REQUIREMENTS.md)，写明能力、接口建议、场景及优先级。
- **按阶段推进**：按 [docs/ROADMAP.md](docs/ROADMAP.md) 的子阶段执行，每次只做已授权的子阶段。禁止擅自提交、推送、合并或删除 Git 分支。
- **范围控制**：日历、联系人、照片与 iCloud Drive 当前在范围外；优先使用系统控件和微软维护的依赖，不引入网页套壳或无关 UI 框架。
- **机密与产物隔离**：真实账户数据、凭据、验证码、Token、Cookie、签名私钥（`.pfx`）和打包产物（`.msix`）严禁进入代码、日志、配置、Git 或 CI。

---

## 2. 应用架构（`Floud.App`）

| 项目 | 职责 |
| --- | --- |
| `src/Floud` | 统一 MSIX 宿主包（单包同时注册 `Notes` 与 `Reminders` 两个应用入口，托管 `Floud.Host.exe`） |
| `src/Floud.Notes` | 备忘录 WinUI 3 类库（三栏布局、富文本/表格/清单；PRI 子树 `Floud.Notes/Resources`） |
| `src/Floud.Reminders` | 提醒事项 WinUI 3 类库（双栏布局、智能列表/重复/标签/子任务；PRI 子树 `Floud.Reminders/Resources`） |
| `src/Floud.UI` | 共享 Fluent 主题、登录引导页、原生设置页（`CloudSettingsView`）、同步队列弹窗 |
| `src/Floud.Core` | SDK 调用边界、独占资料锁（`CloudSession`）与宿主设置，无 WinUI 依赖 |
| `src/Floud.Host` | 后台静默同步与到期提醒调度进程（由 `StartupTask` 触发，默认关闭，用户手动开启） |

依赖方向：`Floud` → `Floud.Notes` / `Floud.Reminders` → `Floud.UI` → `Floud.Core` → `Skykeep.Windows.SDK`。

### 双清单机制（开发态 vs 正式态）
- **开发调试**：默认使用 `src/Floud/Package.Dev.appxmanifest`（包名 `Floud.Dev`，带 `AppListEntry="none"` 隐藏开始菜单入口，避免污染桌面）。
- **正式打包**：当 `UseProductionPackageIdentity=true`（或 `GenerateAppxPackageOnBuild=true` / `PublishAppxPackage=true`）时自动切换 `src/Floud/Package.appxmanifest`（包名 `Floud`，开启 `FloudSelfContained=true` 自包含运行时，并在开始菜单注册双语入口 `Floud 备忘录` / `Floud 提醒事项`）。

---

## 3. 环境要求与本地构建 / 运行

### 前置依赖
- Windows 11 x64（开启 Windows 开发人员模式）
- .NET 10 SDK、Windows App SDK 2.7.0、WinApp CLI 0.8.0+
- Visual C++ v14 x64 运行库（原生引擎 `quince_mobile.dll` 依赖 `VCRUNTIME140.dll`）
- 准备 SDK：将对应版本的 `Skykeep.Windows.SDK.<version>.nupkg` 放入 `../iCloud-Windows-SDK/artifacts/nuget/`

### 常用命令（推荐使用 PowerShell 7 / `pwsh`）

```powershell
# 全方案构建（必须保持 Release | x64 下 0 警告、0 错误）
dotnet build ./Floud.slnx -c Release -p:Platform=x64

# 仅构建统一宿主包
dotnet build ./src/Floud/Floud.csproj -c Release -p:Platform=x64

# 通过 WinApp CLI 启动开发包（Notes / Reminders）
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders

# 启动隔离示例预览（不访问真实 iCloud 资料）
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --preview
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders --preview
```

> **Visual Studio**：打开 `Floud.slnx` → 选 `x64` → 将 `Floud` 设为启动项目，可选 `Floud (Package)` / `Floud Notes (Package)` / `Floud Reminders (Package)` 启动配置。

---

## 4. MSIX 打包与签名

使用仓库内置脚本 [scripts/package-msix.ps1](scripts/package-msix.ps1)（输出到 `artifacts/packages/`）：

```powershell
# 1. 生成未签名包（供 Microsoft Store 上传或本地结构检查）
pwsh -NoProfile -File ./scripts/package-msix.ps1 -StoreUpload

# 2. 使用自定义 .pfx 证书旁加载签名
pwsh -NoProfile -File ./scripts/package-msix.ps1 -CertPath <path-to.pfx> -CertPassword <pwd>

# 3. 首次本地测试自动生成开发证书并签名
pwsh -NoProfile -File ./scripts/package-msix.ps1 -GenerateCert
```

### 关键构建与 Store 合规约束
- **新功能打包必须提升版本号**：凡是有新功能加入并需要执行 MSIX 打包时，**必须先提升版本号**（同步更新 `src/Floud/Package.appxmanifest` 与 `src/Floud/Package.Dev.appxmanifest` 的 `Identity/@Version`），**具体提升到哪个版本号必须在打包前先询问用户确认**。
- **禁止在命令行全局传 `-p:WindowsAppSDKSelfContained=true`**：会破坏 WinUI 类库（`Floud.Notes` / `Floud.Reminders`）。自包含开关必须通过 `-p:FloudSelfContained=true` 仅作用域到 `Floud.csproj` 和 `Floud.Host.csproj`。
- **Store 合规**：仅声明 `runFullTrust` 能力，不引入 `unvirtualizedResources`；`StartupTask` 默认 `Enabled="false"`；合规与 GPL-3.0 披露细则见 [docs/STORE-COMPLIANCE.md](docs/STORE-COMPLIANCE.md)、[PRIVACY.md](PRIVACY.md)、[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

---

## 5. 同步上游 Skykeep 与 GitHub Actions 构建（`iCloud-Windows-SDK`）

`iCloud-Windows-SDK` 通过两条 GitHub Actions 工作流（均运行在 `windows-2025`）完成上游同步与 NuGet 打包，**无需在本机安装 Rust 工具链**：

### 工作流总览
1. **`.github/workflows/build-windows-sdk.yml`（`Build Windows SDK`，手动 `workflow_dispatch` 触发）**
   - 检出指定 `UPSTREAM_SHA` 的上游 `YashwanthKamireddi/Skykeep` 源码。
   - 应用 `eng/skykeep/` 下的 3 个 Windows 扩展补丁脚本：
     - `Apply-NotesExtension.ps1`（富文本、表格、附件、锁定笔记解密、清单同步）
     - `Apply-RemindersExtension.ps1`（分组、子任务、重复规则、标签、智能列表、FTS5 搜索）
     - `Apply-SyncExtension.ps1`（待同步队列与被拒变更管理）
   - 使用上游 Rust 工具链编译 `x86_64-pc-windows-msvc` 的 `quince_mobile.dll`（带 Actions Cache）。
   - 使用固定的 `uniffi-bindgen-cs`（`v0.12.0+v0.32.0`）生成 C# 绑定，并执行托管命名冲突补丁（`RView.Completed` → `RView.CompletedOnly`）。
   - 打包 GPL-3.0 对应的 `skykeep-source.zip` 与 `BUILD-INFO.txt` / `SHA256SUMS.txt`。
   - 运行 C# Smoke Test（校验 `EngineVersion`）+ 5 组 Rust 离线单元测试 + `eng/Pack-And-Test.ps1`（校验 `.nupkg` 内部清单、独立消费项目还原与 `publish` 后 DLL 哈希一致）。
   - 上传两个产物：`skykeep-windows-sdk-x64-v<ver>`（原始 DLL/Bindings/源码包）和 **`skykeep-windows-sdk-nuget-from-native`**（最终 `.nupkg`）。
2. **`.github/workflows/pack-dotnet-sdk.yml`（`Pack .NET SDK`，Push / PR 自动触发）**
   - 仅修改 C# 封装层（`src/Skykeep.Sdk`）时触发，直接基于仓库内 `vendor/skykeep/` 预编译产物运行 `eng/Pack-And-Test.ps1 -SkipCredentialCheck` 并上传 `skykeep-windows-sdk-nuget`。

### 同步上游新版本标准步骤（例如升级到 `v0.2.1`）
1. **查明目标上游 Release 的完整 Commit SHA**（来自 `YashwanthKamireddi/Skykeep`）。
2. **核对并适配扩展补丁**：检查 `eng/skykeep/Apply-{Notes,Reminders,Sync}Extension.ps1` 对应的上游文件（`crates/quince-mobile/src/*`、`crates/quince-icloud/src/*`）是否有上下文冲突或已被上游原生吸收（例如锁定备忘录解密）。
3. **更新版本号、固定提交与 SDK README**：
   - `iCloud-Windows-SDK/.github/workflows/build-windows-sdk.yml`：更新 `UPSTREAM_SHA`、`UPSTREAM_VERSION`、缓存 key、Smoke Test 预期版本、产物名。
   - `iCloud-Windows-SDK/Directory.Build.props`：同步更新 `SkykeepUpstreamVersion`、`SkykeepUpstreamCommit`、`SkykeepPackageVersion`、`SkykeepExtendedNotesPackageVersion`（如 `0.5.0-win.1`）。
   - `iCloud-Windows-SDK/README.md`：**每次同步上游版本时必须同步更新**（包括锁定的上游版本与 SHA、最新 NuGet 包版本、扩展能力变更与分发说明）。
4. **推送到临时分支并在 GitHub Actions 手动运行 `Build Windows SDK`**：先切出临时分支（如 `upgrade/skykeep-0.2.1`）提交并推送，在 GitHub Actions 中选择该临时分支触发 `Build Windows SDK`，确认全部 Rust 单测与 `Pack-And-Test.ps1` 通过后，再决定是否合入 `main`。
5. **拉取产物接入 `Floud.App`**：
   - 下载 `skykeep-windows-sdk-nuget-from-native`，将 `Skykeep.Windows.SDK.<ver>.nupkg` 放入 `../iCloud-Windows-SDK/artifacts/nuget/`。
   - （可选）若要同步更新仓库预编译基线，将 `skykeep-windows-sdk-x64-v<ver>` 解压覆盖 `iCloud-Windows-SDK/vendor/skykeep/`。
   - 在 `Floud.App/Directory.Packages.props` 更新 `Skykeep.Windows.SDK` 精确版本号，在 `Floud.App` 执行全量 `Release | x64` 构建与真机登录/同步回归验证。

---

## 6. Windows 原生体验、数据安全与本地化约定

- **视觉与主题**：遵循 Windows Fluent Design、原生标题栏、系统字体与 Mica（含系统回退）；支持浅色、深色、高对比度主题、高 DPI、键盘导航与辅助功能。Notes 使用琥珀色品牌标识，Reminders 使用蓝色品牌标识；套件整体图标（`src/Floud/Assets/AppIcon.ico` 与 `StoreLogo*.png`）与子应用独立图标（`Assets/Notes/*`、`Assets/Reminders/*`）分离维护，互不覆盖。
- **多语言**：支持 `zh-CN` 与 `en-US`（`<DefaultLanguage>en-US</DefaultLanguage>`），修改文案时保持两个 `.resw` 键位 100% 对齐；Manifest 中的应用名、描述、开机自启项与协议名统一走 `ms-resource:`。
- **类库资源路径**：`Floud.Notes` 与 `Floud.Reminders` 内部 `ResourceDictionary.Source` 必须带程序集前缀（`ms-appx:///Floud.Notes/...`），`ResourceLoader` 显式指定 `"Floud.Notes/Resources"` / `"Floud.Reminders/Resources"`。
- **宽屏自适应**：设置页与 Reminders 主列表采用 1064 DIP 最大宽度居中容器（在 `ScrollViewer.SizeChanged` 中计算宽度，避免直接给子项设 `MaxWidth` 导致右边缘裁切或标题错位；底部留白放在内部 `StackPanel.Margin` 而非 `ScrollViewer.Padding`）。
- **数据与验证安全**：
  - View 通过 ViewModel 和应用服务访问 SDK，网络与阻塞性原生调用在 UI 线程外执行，文本输入与云端同步解耦。
  - 同一资料目录的真实账户访问保持单一所有者 / 互斥策略，不复制状态绕过安全边界。
  - 锁定或不能安全往返的备忘录保持只读，富文本、清单、附件或未知结构禁止经由纯文本覆盖。
  - 预览数据必须显式通过 `--preview` 启用，普通运行不得回退到示例数据；真实登录、写入、删除与并发同步由用户授权并在专门测试文件夹/列表中验证。
  - 每个子阶段必须报告实际构建、启动、UI 操作及数据验证范围，避免把“编译通过”视为功能完成。

详见 [应用架构](docs/ARCHITECTURE.md)、[开发路线图](docs/ROADMAP.md)、[SDK 交付与缺口](docs/SDK-REQUIREMENTS.md)、[商店合规清单](docs/STORE-COMPLIANCE.md) 与 [构建说明](README.md)。
