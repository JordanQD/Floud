# Floud

Floud 是应用仓库。Phase 2.5 中 `src/Floud.Core` 保留应用的账户资料路径与 SDK 接入点，通过 NuGet 使用 **Skykeep.Windows.SDK 0.1.46**。

## 本地构建

工作区内的两个目录各自有独立 Git 元数据。

```text
Floud/
├── Floud.App/              Floud 应用仓库
└── iCloud-Windows-SDK/     SDK 源码与打包仓库
```

从 Floud.App 目录运行以下命令。

```powershell
& ../iCloud-Windows-SDK/eng/Pack-And-Test.ps1
dotnet build ./Floud.sln -c Release
```

`NuGet.Config` 默认从相邻 SDK 仓库的 `artifacts/nuget` 恢复固定包版本。单独检出应用时，可从 SDK 的 **Pack .NET SDK** 工作流下载 `skykeep-windows-sdk-nuget` 产物，解压后将命名源 `SkykeepSdk` 指向该目录。后台二进制和生成源随 NuGet 提供。 [SDK 仓库](https://github.com/JordanQD/iCloud-Windows-SDK) · [打包工作流](https://github.com/JordanQD/iCloud-Windows-SDK/actions/workflows/pack-dotnet-sdk.yml)

`FloudProfile.CreateClient()` 使用 Phase 2 相同的 `%LOCALAPPDATA%\Floud\Skykeep` 路径，以复用本机可能已有的会话与资料库。当需要复测这个应用资料目录时，可在本机交互运行 SDK 控制台。

```powershell
dotnet run --project ../iCloud-Windows-SDK/tools/Skykeep.Console -c Release -- --state-directory "$env:LOCALAPPDATA\Floud\Skykeep"
```

未来的 Notes、Reminders、UI 与 Host 项目可分别置于 `src/Floud.Notes`、`src/Floud.Reminders`、`src/Floud.UI` 和 `src/Floud.Host`。
