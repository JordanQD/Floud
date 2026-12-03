# 阶段 4.1 · 备忘录富文本控件调研

## 选型

优先验证 **WinUIRichEditor 1.3.0**。项目采用 MIT 许可证，提供 WinUI 3 控件、可独立嵌入的工具栏和公开文档模型。编辑区通过 Win2D 排版和绘制，支持标题、行内格式、有序与无序列表、链接、表格、图片、撤销重做和只读模式。源代码包含 中日韩输入法适配和 UI Automation 文本接口。内建界面资源包括韩语、英语和西班牙语，宿主可以注册中文资源。源码中未找到能直接对应 Apple Notes 已完成状态的待办清单节点。 [项目与功能](https://github.com/centwon/WinUIRichEditor) · [MIT 许可证](https://github.com/centwon/WinUIRichEditor/blob/main/LICENSE) · [NuGet 1.3.0](https://www.nuget.org/packages/WinUIRichEditor/1.3.0)

| 候选 | 适合的范围 |
| --- | --- |
| WinUIRichEditor | 适合优先验证只读富文本展示和后续编辑。已有精简工具栏及表格、图片操作，可沿用 Floud 当前窗口。需要验证打包启动、中文输入、辅助功能和最低支持系统。 |
| WinUI `RichEditBox` + WinUI Gallery | 原生备选。已有文本对象模型、常见字形与段落格式、链接、图片和撤销。Gallery 有现成工具栏示例。公开 API 与示例没有提供可直接采用的 Apple Notes 待办清单和表格编辑界面。 |
| Community Toolkit Labs `MarkdownTextBlock` / DevWinUI `RichTextFormatterHelper` | 可用于渲染。前者基于 Markdig，后者将有限的 HTML 式标签转为 WinUI 文本元素。它们适合参考展示做法，编辑、选区、撤销和原文结构适配由其他组件承担。 |

[Microsoft RichEditBox](https://learn.microsoft.com/windows/apps/develop/ui/controls/rich-edit-box) · [WinUI Gallery 示例](https://github.com/microsoft/WinUI-Gallery/tree/main/WinUIGallery/Samples/RichEditBox) · [Community Toolkit Labs 示例](https://github.com/CommunityToolkit/Labs-Windows/blob/main/components/MarkdownTextBlock/samples/MarkdownTextBlock.md)

Floud 当前目标为 `net10.0-windows10.0.26100.0`，使用 Windows App SDK 2.7.0，应用清单最低系统版本为 Windows 11 build 22000。WinUIRichEditor 源码面向同一 .NET 目标，引用 Windows App SDK WinUI 2.2.1、Win2D 1.4.0 和 HtmlAgilityPack。上游 README 声明 build 26100+，项目文件中的最低平台声明更低。早于 26100 的实际运行范围需要单独验证。 [控件项目配置](https://github.com/centwon/WinUIRichEditor/blob/main/src/WinUIRichEditor/WinUIRichEditor.csproj)

独立编译探针使用 Floud 的目标框架、Windows App SDK 2.7.0、x64 和 WinUIRichEditor 1.3.0，编译了构建只读 `RichEditorView` 的代码。样例正文含标题、粗体、中文、表情符号 和表格。Release 编译通过，0 警告、0 错误。探针用于确认包还原与 API 可编译，界面渲染、安装和实际启动需要另测。

## 调研时的 Skykeep 接口边界

- 调研时的 `NoteDocument` 提供正文和 UTF-16 格式区间，可用于适配标题、普通段落、列表、字形和链接。显示端需要验证中文、表情符号、多段落以及未知样式的回退。
- 已封装的附件 API 返回元数据。固定版本的原生绑定已有 `NoteAttachmentFile` 和 `NoteCheck`，分别可以作为附件读取和切换现有清单项的基础。它们需要由 SDK 公开并验证。表格单元格、合并关系、附件插入和删除需要进一步确认 SDK 实际能否提供完整结构与操作。
- 调研时的公共保存接口只接受纯文本。原生 `note_save` 根据原文尝试搬移原有格式，方法参数仍只有正文。要写入新格式、表格和附件，需要可保留结构的 SDK 接口。编辑器的 HTML、RTF 和 JSON 只能作为界面模型或中间格式，生产保存必须以 Apple Notes 内容模型和结构化修改为准。
- 锁定、共享和最近删除的账户行为由 SDK 负责。控件可用只读模式呈现 SDK 允许读取的内容。

## 调研确定的验证顺序

1. 用合成文档做只读原型。验证标题、粗体、链接、清单标记、表格占位、图片占位、100% 和 200% DPI、中文输入法候选和讲述人。校验 Floud 打包运行和较早 Windows 11 版本，保留当前阅读器作为兼容回退。
2. SDK 优先验证已有原生操作的 C# 封装。先覆盖现有清单项的勾选和附件读出，再评估结构化写入接口。
3. 开启富文本写入前，用专门的测试备忘录验证往返。对比 Apple 设备上的段落、格式、清单状态、链接、表格和附件。未知结构保持只读，拒绝会丢失原始内容的保存。

## 实际接入与编辑验证

Notes 通过 `NoteDocument.Text` 和 `NoteSpan` 构建 WinUIRichEditor 的文档模型。表格单元格来自 `GetTableAsync`。控件负责布局、绘制和滚动。含清单、等宽段落或媒体的笔记使用 WinUI 阅读布局。等宽段落采用等宽字体和主题背景，清单由原生复选框显示，正文中的文字和 表情符号 保留。SDK 提供的照片和绘图预览在原处解码显示，录音提供播放入口，文件提供保存副本入口。新建和现有备忘录共用正文编辑体验，第一行参与列表标题派生。对没有复杂结构的现有笔记，可编辑普通段落的粗体、斜体、下划线、删除线和既有链接文本。保存经 SDK 进入 Notes 待同步队列。直接编辑已有表格的单元格时，SDK 会直接写入 iCloud。文字强调色和附件增删仍待适配。

Windows Sandbox 的隔离预览已验证中文标题、粗斜体、表情符号、表格行列、表格后正文和普通／富文本切换。示例数据只在 `--preview` 模式加载。用户在本机新版 Notes 中复用了已登录会话，并确认目标 iCloud 备忘录的表格已显示。富文本与表格写入的跨设备往返仍待验证。

已在本机部署的 Notes 中复用已登录会话验证混合笔记。测试确认等宽段落、原生清单、原表格、录音和文件入口同时存在，照片与绘图均解码成功。本次验证未触发账户写入、录音播放或文件保存。

普通及富文本正文、置顶、移动和移至最近删除先写入 Notes 队列，由「同步并上传更改」发送。清单点击复用 Skykeep 桌面端的段落更新，直接写入并读回 iCloud 笔记。手动同步额外向 iCloud 请求当前打开的笔记。表格单元格和文件夹管理直接调用 iCloud。附件预览、录音播放和保存副本只读取内容。提醒事项的新增、编辑、完成和删除进入 Reminders 队列，列表管理直接写入。两个应用显示共用资料的待提交总数，各自的同步入口只发送对应服务的队列。

用户已确认现有清单项的勾选更改可以同步。下一项编辑验收是用专用备忘录检查富文本正文和现有表格单元格在 Floud 与 iPhone 间的双向回读。更完整的编辑能力和 SDK 依赖见 [开发路线图](ROADMAP.md#阶段-41--备忘录编辑) 与 [SDK 接口需求](SDK-REQUIREMENTS.md)。

## 对照 Skykeep 的格式编辑范围

| Skykeep 功能 | Floud 当前状态 |
| --- | --- |
| 粗体、斜体、下划线、删除线 | 已有工具栏按钮，可在正文直接使用。 |
| 标题、小标题、副标题、正文 | 可显示并保存受支持的既有样式。现有控件提供部分键盘快捷键，待补段落样式菜单。 |
| 项目符号、短划线、编号列表 | 可显示和保留常见格式，待补完整列表切换与编号起始值编辑。 |
| 引用、增加和减少缩进、上移和下移段落 | 受支持的既有引用和缩进可显示和保留。待补显式命令及段落移动。 |
| 超链接 | 可显示并保留受支持的现有链接，待补添加、改地址和移除链接。 |
| 等宽、强调色与清除颜色 | 等宽已有显示，待补设置和编辑。强调色仍需在 WinUI 编辑模型和 SDK 格式区间之间做双向映射。 |
| 创建清单、切换段落为清单、编辑清单正文、缩进和重排 | 已有清单项可以勾选并同步，其余清单编辑命令仍待接入。 |

## 格式工具栏方案

复用现有 Files 风格的 WinUI `CommandBar`。一级保留常用操作，段落样式与文字颜色各用一个下拉入口。 [WinUI CommandBar 文档](https://learn.microsoft.com/windows/apps/design/controls/command-bar)

| 位置 | 命令 |
| --- | --- |
| 一级工具栏（从左到右） | `Aa 样式 ▾`、粗体、斜体、下划线、删除线、`A 颜色 ▾`、链接、清单 |
| 样式下拉 | 标题、小标题、副标题、正文、等宽。分隔线后直接显示项目符号、短划线、编号列表。 |
| `…` 更多 | 引用、增加缩进、减少缩进、上移段落、下移段落。 |

样式入口用原生 `AppBarButton` 打开 `MenuFlyout`。打开时勾选当前段落的样式，选区跨越不同样式时不勾选任何一项。清单在一级提供独立入口，便于创建清单和把当前段落转为清单项。

文字颜色入口参考 Office 的 A 字、下方色条和下拉箭头。打开后显示「自动」和 Skykeep 支持的五种强调色（紫、粉、橙、薄荷绿、蓝）。「自动」清除显式颜色并恢复默认文字颜色。 [Word 字体颜色交互](https://support.microsoft.com/en-gb/word/change-the-font-color-in-a-word-document)

先接入已有保存支持的标题、正文和列表样式。等宽在格式往返验证后启用。色板需要先完成 WinUI 编辑模型与 SDK 强调色区间的双向映射，再验证读取、修改、清除和同步回读。一级的链接入口待添加、改地址和移除接通后启用。清单入口待创建和段落转换接通后启用，另行验证清单正文、缩进和重排。以上为实施方案，当前接入状态见前表。
