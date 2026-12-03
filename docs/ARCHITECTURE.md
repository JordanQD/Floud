# Floud 应用架构

| 项目 | 当前职责 |
| --- | --- |
| `Floud.Notes` | Notes 的 WinUI 应用入口、主窗口、MSIX 标识、琥珀色图标及三栏界面预览 |
| `Floud.Reminders` | Reminders 的 WinUI 应用入口、主窗口、MSIX 标识、蓝色图标及双栏界面预览 |
| `Floud.UI` | Fluent 资源字典、共享启动页和 CommunityToolkit.Mvvm ViewModel |
| `Floud.Core` | 应用资料目录及 Skykeep SDK 调用边界，无 WinUI 依赖 |

依赖方向为 `Floud.Notes / Floud.Reminders → Floud.UI → Floud.Core → Skykeep.Windows.SDK`。两个应用分别启动各自的 WinUI 消息循环和原生标题栏，可并行运行。窗口使用系统 Mica 及其纯色回退。文本颜色和排版取自 WinUI 主题资源，启动页的文字位于各应用的 `.resw` 资源中。 [WinUI 应用结构与 Mica](https://learn.microsoft.com/en-us/windows/apps/develop/ui/windows-app-sdk-app-structure)

`Floud.Core` 保留 阶段 2 的 `%LOCALAPPDATA%\Floud\Skykeep` 资料路径及 SDK 客户端工厂。阶段 3.1 的基础窗口经 ViewModel 异步读取本机原生引擎版本，作为当时的 SDK 加载验证。该调用不初始化原生 Account，不打开资料库，也不访问 Apple 服务。SDK 仓库负责原生引擎、生成的绑定、认证、凭据、公共数据接口及 NuGet 分发。

CloudSession 统一管理账户所有权和 SDK 生命周期。Windows 文件句柄在整个真实资料会话期间独占打开，SDK 客户端释放后才释放句柄。

## Notes 界面预览

Notes 普通启动进入共享 iCloud 连接向导。启动参数为 `--preview` 时，NotesWorkspaceViewModel 从应用包的 Preview 目录加载本地示例文件。模型、查询和修改均留在应用当前窗口内，预览不访问 Floud 账户资料或 Apple 服务。ViewModel 负责文件夹、选择、过滤与草稿，视图负责窗口宽度、逐级导航和原生对话框。

Notes 使用 Windows App SDK 的 TitleBar 和 NavigationView 组成应用外壳。标题栏提供汉堡和窄窗返回按钮。导航菜单为一级文件夹，新建文件夹使用 FooterMenuItems，设置使用内建 Settings 项。预览设置中的外观在当前窗口生效。

有效宽度达到 1060 时默认并排显示三栏。720 到 1059 时文件夹使用可展开浮层，列表和正文并排。低于 720 时使用标题栏的返回按钮在列表和正文之间导航。示例文档包含纯文本、富文本和表格。锁定条目隐藏内容并禁用编辑。

### 控件对照

| 区域 | 采用的控件和参考 |
| --- | --- |
| 外壳与标题栏 | Windows App SDK 内建 TitleBar、NavigationView，包括系统按钮、选中态与自适应导航。 |
| 备忘录列表 | WinUI Gallery 的带图标列表模式。每行由原生 Image、文字和默认 ListViewItem 模板组成。普通与锁定条目使用 Microsoft Fluent System Icons。 |
| 搜索、操作与状态 | 原生 AutoSuggestBox、Button、MenuFlyout、ContentDialog、ProgressRing 和 InfoBar。 |
| 设置内容 | Windows Community Toolkit 的 SettingsCard、SettingsExpander 适用于正式多项设置页。当前外观对话框使用原生 ContentDialog 和 ComboBox。DevWinUI 的移植控件和导航样式已对照。 |
| 内容区 | 基础视图使用 Grid、ScrollViewer、TextBlock 和 TextBox，富文本阅读和编辑复用 WinUIRichEditor。分栏由窗口宽度决定。 |

[原生标题栏与 NavigationView](https://learn.microsoft.com/windows/apps/design/controls/title-bar) · [WinUI Gallery ListView 示例](https://github.com/microsoft/WinUI-Gallery/blob/main/WinUIGallery/Samples/ListView/ListViewPage.xaml) · [Toolkit 设置控件示例](https://github.com/CommunityToolkit/Windows/blob/main/components/SettingsControls/samples/SettingsPageExample.xaml)

## Reminders 界面预览

Reminders 沿用 Notes 的共享 Fluent 主题、原生 TitleBar 和 NavigationView 做法。左栏显示搜索、智能列表和自建列表，底部提供新建列表和设置。右栏以 ListView 显示提醒事项，底部提供快速添加。日期、时间、优先级、旗标及所属列表在原生 ContentDialog 中编辑。窗口变窄时，标题栏的汉堡按钮打开覆盖式侧栏。

普通启动进入共享 iCloud 连接向导。显式启用 `--preview` 时，视图从包内的本地示例资料加载列表。计数和筛选只用于示例交互，接入真实数据时使用 SDK 的智能视图和计数。预览中的列表管理、完成、编辑及主题变更只在当前窗口生效。

## iCloud 账户与真实资料

两个应用复用 Floud.UI 的连接、登录、验证码、设备批准及账户设置。最先启动的应用持有引导窗口的独占句柄。另一应用如果在引导期间启动，则恢复并激活现有的 **Floud · iCloud** 窗口。完成连接后，窗口切换到最先启动的应用主界面，同时释放引导句柄。两个独立应用都可以承载引导。

Floud.Core 的 CloudSession 在资料独占锁内初始化 SDK 并检查已有会话。有保存会话时尝试恢复，无保存会话时释放资料锁并显示欢迎页。点击继续后进入登录。资料目录由已连接的另一应用持有时，显示资料占用状态和重试操作。密码和验证码在提交后清空控件，仅在调用期间传递给 SDK。设置只保存外观偏好。

真实资料使用 `%LOCALAPPDATA%\Floud\Skykeep`。两个 MSIX 清单均按目录排除 `%LOCALAPPDATA%\Floud` 的文件写入重定向，保证资料和同级 `Skykeep.floud-owner.lock` 都位于同一个物理位置。这个按目录排除的配置需要 Windows 11。退出登录、返回连接页或关闭窗口时，应用在释放 SDK 对象后交出所有权。SDK 控制台等外部消费者应避免同时打开同一资料目录。 [MSIX 文件虚拟化](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization)

Notes 显示 SDK 返回的文件夹、摘要、搜索结果和正文。纯文本及符合条件的富文本段落可编辑，保存时 SDK 会核对本地快照。已有表格可单独编辑单元格，已有清单可勾选。复杂或未知结构限制正文编辑，锁定项隐藏正文。Reminders 使用 SDK 智能列表与计数，可编辑提醒事项的基础字段。

真实写入经 Floud.Core 串行调用 SDK。普通正文、富文本和提醒事项的基础更改先进入本地队列，由「同步并上传更改」发送。清单勾选通过 Skykeep 桌面端的段落接口直接写入并读回 iCloud，手动同步还会重读当前选中的备忘录。表格单元格、Notes 文件夹和 Reminders 列表管理直接调用 iCloud。删除 Notes 文件夹或 Reminders 列表前，会检查本地缓存中的内容。预览使用独立的内存数据。

两个资料页分别显示加载、读取失败和空内容。读取失败可用原生 InfoBar 的「重试」重新加载本地资料。重试用于刷新视图，上传仍由同步命令触发。
