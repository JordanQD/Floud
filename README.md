# Floud

在 Windows 上，以原生体验使用你的 iCloud。

Floud Notes 和 Floud Reminders 是两个独立的 WinUI 3 应用。两个应用共用 Fluent 主题和 Skykeep 基础设施。Notes 提供三栏界面，Reminders 提供双栏界面。两个应用均有显式启用的示例预览。

## 本地构建和启动

需要 Windows 11 x64、.NET 10 SDK、Windows App Runtime 2.7.0，以及用于部署开发包的 WinApp CLI 0.8.0 或兼容版本。开发包部署使用 Windows 开发人员模式。

连接 iCloud 还需要 Visual C++ v14 x64 运行库。Skykeep 的原生引擎依赖其中的 `VCRUNTIME140.dll`。在干净的 Windows 上先安装微软提供的运行库，再启动 Floud。 [微软下载说明](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/)

应用通过 `Floud.Core` 精确依赖 `Skykeep.Windows.SDK` **0.1.46-write.5**。`NuGet.Config` 将 `SkykeepSdk` 源指向同级 SDK 仓库中的 `artifacts/nuget`。从 SDK 的 **Build Windows SDK** 工作流下载 `skykeep-windows-sdk-nuget-from-native` 产物，将其中的 `Skykeep.Windows.SDK.0.1.46-write.5.nupkg` 放入该目录。单独检出应用时，将包源指向解压后包含该文件的目录即可。NuGet 包自带 Windows x64 原生引擎。 [SDK 仓库](https://github.com/JordanQD/iCloud-Windows-SDK) · [打包工作流](https://github.com/JordanQD/iCloud-Windows-SDK/actions/runs/46788513729)

在 `Floud.App` 中执行整个解决方案的构建。

```powershell
dotnet build ./Floud.sln -c Release -p:Platform=x64
```

可以单独构建包含 Notes、Reminders 和后台宿主的应用项目。

```powershell
dotnet build ./src/Floud/Floud.csproj -c Release -p:Platform=x64
```

在 VS 打开 `Floud.sln`，选 `x64`，并将 **Floud** 主项目设为启动项目。在运行下拉框选择启动配置：

| 启动配置 | 打开的窗口 |
| --- | --- |
| **Floud (Package)** | 从整包的默认入口启动 Notes |
| **Floud Notes (Package)** | Notes |
| **Floud Reminders (Package)** | Reminders |

**F5** 构建、部署并附加调试器，**Ctrl+F5** 启动开发包供手动测试，**Ctrl+Shift+B** 只执行生成。三个配置都部署同一个 `Floud.Dev` 包，Notes 和 Reminders 的开始菜单入口均隐藏。Reminders 调试项通过启动参数选择窗口。要验证系统从 Reminders 自身的应用标识激活，请使用正式安装包的 Reminders 入口。移动源码目录后，从新路径打开解决方案并重新部署开发包。

也可以从 `Floud.App` 使用 WinApp CLI 启动开发包。

```powershell
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders
```

## 生成并安装 MSIX

在 Visual Studio 中选择 **Release | x64**，右键 **Floud → 打包和发布 → 创建应用程序包 → 旁加载**，选择 `CN=Jordan_QD` 签名证书。也可以在仓库根目录运行：

```powershell
.\scripts\package-msix.ps1 -Configuration Release -Architecture x64
```

脚本默认从当前用户证书库选用已有的 `CN=Jordan_QD` 证书。输出在 `artifacts/packages`，文件名结尾为 `_Jordan_QD.msix`。也可用 `-CertPath` 指定其他签名证书，或用 `-Unsigned` 生成供检查的未签名包。 正式包包含 Notes、Reminders、后台宿主和应用运行时。

在已信任这张 `Jordan_QD` 证书的电脑上直接双击签名后的 `.msix` 或 `.msixbundle`。其他电脑首次安装时须信任对应的公钥证书 `.cer`。安装正式包后，分别从开始菜单打开 Notes 和 Reminders 验证两个入口。

## 应用界面预览

从应用仓库启动带隔离示例数据的界面预览。

```powershell
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --preview
winapp run ./src/Floud/Floud.csproj -c Release --arch x64 --devtools off --detach -- --reminders --preview
```

Notes 预览支持浏览和搜索。打开普通示例或「富文本编辑预览」后，可以直接在正文区输入并格式化，停顿后更改会自动保存到当前预览。“富文本与表格预览”可通过“编辑单元格”试改已有表格。Reminders 预览支持智能列表、搜索、快速添加、完成和详情编辑。预览更改只保留在当前窗口内，重新启动即复原。

普通启动会尝试恢复已保存的会话。首次连接时，从 Notes 或 Reminders 打开共享的 **Floud · iCloud** 引导窗口。引导已打开时，再启动任一应用会激活同一个窗口，登录完成后进入首先打开的应用。当前 SDK 一次只能由一个应用连接共享资料。要切换应用，可以关闭已连接的窗口，然后在另一端重试，登录会话会保留。

- [开发路线图](docs/ROADMAP.md)
- [应用架构](docs/ARCHITECTURE.md)
- [开发约束](AGENTS.md)
- [SDK 交付核查与接口需求](docs/SDK-REQUIREMENTS.md)
- [阶段 4.1 富文本控件调研](docs/PHASE-4.1-EDITOR-RESEARCH.md)
