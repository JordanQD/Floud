# Floud 开发路线图与功能差距分析

> 在 Windows 上，以原生体验使用你的 iCloud 备忘录与提醒事项。

Floud 基于 WinUI 3 和 Fluent Design，为 Apple iCloud 备忘录（`Floud.Notes`）与提醒事项（`Floud.Reminders`）提供两个独立的 Windows 原生客户端，底层通过 `iCloud-Windows-SDK`（`Skykeep.Windows.SDK`）复用上游 [Skykeep](https://github.com/YashwanthKamireddi/Skykeep) 的 Rust 引擎。

## 项目范围

- **Floud Notes**：WinUI 3 原生 iCloud 备忘录客户端
- **Floud Reminders**：WinUI 3 原生 iCloud 提醒事项客户端
- **iCloud-Windows-SDK**：封装上游 Skykeep Rust 引擎的 Windows x64 原生库与 C# SDK
- **共享应用基础设施与 Windows 原生集成**：账户会话、共享宿主进程（Floud Host）、后台同步、系统通知与效率集成

项目范围之外包括 iCloud 照片、iCloud 云盘、日历、联系人及其他无关的 iCloud 服务。

## 仓库与基准版本

| 仓库 | 当前状态 / 基准版本 | 职责 |
| --- | --- | --- |
| [Floud](https://github.com/JordanQD/Floud) (`Floud.App`) | `v0.1.0-alpha`（阶段 4.3 实时同步已合入），引用 `Skykeep.Windows.SDK 0.1.46-write.8`、`WinUIRichEditor 1.4.1` | WinUI 3 双应用外壳、`Floud.Core`、`Floud.UI`、编辑器与工作区 |
| [iCloud-Windows-SDK](https://github.com/JordanQD/iCloud-Windows-SDK) | `0.1.46-write.8`（基于 Skykeep `v0.1.46` / `29594902` + `windows_notes.rs` / `windows_reminders.rs` / `windows_sync.rs` 扩展） | Rust 引擎构建、UniFFI C# 绑定、Windows 凭据桥接与公共 SDK |
| [上游 Skykeep](https://github.com/YashwanthKamireddi/Skykeep)（本地参考仓） | `v0.1.50-8-gdfe6ab50` | 协议实现（`quince-icloud`）、本地库（`quince-core`）、同步队列（`quince-sync`）及桌面端功能参考 |

---

## 全仓比对：Floud vs Skykeep 现状与缺失功能全景

以下结论基于对 `Floud.App`、`iCloud-Windows-SDK` 与本地 `Skykeep`（`v0.1.50+`）源码的逐层通读与交叉比对。

### 1. 上游引擎版本差（`v0.1.46` → `v0.1.50+`）

当前 SDK 固定在 Skykeep `v0.1.46`，升级并同步上游至 `v0.1.50+` 可直接获得以下与备忘录／提醒事项强相关的引擎修复与能力：

- **备忘录三方合并修复**（`45fd9d29`）：修复 iPhone 端删除词句后与本机临近编辑合并时被误恢复的问题。
- **表格原始数据留存**（`87a14429`）：本地库保存 Apple 原始 `MergeableDataEncrypted` 数据并在展示时解码，后续解析改进可自动惠及已同步表格。
- **备忘录列表缩略图索引**（`9c49ccb4`）：新增 `attached` 列与索引（migration 61），`note_first_pictures()` 无需全表扫描 `runs`。
- **提醒事项撤销删除**（`0e699bc0`）：`quince-sync` 新增 `record_reminder_delete_kept` 与 `record_reminder_restore`（通过 outbox `restore` 操作还原已软删记录与子任务）。
- **提醒事项按列表同步排序**（`b502b079`）：支持 `SortingStyle`（手动／截止日期／创建日期／优先级／标题，升序／降序）经 outbox 写回 iCloud；新增 `created_at` 列避免排序时解析大 JSON（`fff1c6ae`）。
- **提醒事项清理已完成项**（`b919da1f`）：支持按截止时间批量清理列表已完成提醒（`completed_in` / `record_clear_completed`）。
- **全天重复提醒夏令时修复**（`fe3df945`）：全天重复按 UTC 步进，避免跨夏令时切换日期偏移一天。
- **锁定账户恢复提示**（`b65f850e`）：会话恢复时准确区分“Apple 已锁定账户”与普通会话过期。

---

### 2. 备忘录 SDK 差距（`iCloud-Windows-SDK` vs Skykeep 引擎）

#### A. SDK 已实现，但 `Floud.Notes` 尚未接入

| 能力 | SDK 现有接口 | 当前缺失（应用层） |
| --- | --- | --- |
| 锁定备忘录解锁与密码提示 | `GetNotePasswordHintAsync`、`OpenLockedNoteAsync` | 无解锁输入界面、无会话级内存密码缓存与「立即锁定」清除机制 |
| 附件上传与移除 | `AddAttachmentAsync`、`RemoveAttachmentAsync` | 无选择文件／拖放上传、无上传中占位与反馈、无附件移除交互；此外 SDK 侧 `note_add_file` 目前同步阻塞等待整库 `notes_reread()`，可参考 Skykeep `lay_attached()` 立即本地落盘并后台刷新 |
| 废纸篓恢复与永久删除 | `RestoreFromTrashAsync`、`DeletePermanentlyAsync` | `NotesWorkspacePage.xaml.cs` 对真实账户禁用了废纸篓右键菜单，缺少「恢复」与「永久删除」入口及确认框 |
| Markdown 导出 | `ExportMarkdownAsync` | 无导出按钮与文件保存对话框 |
| 子文件夹创建与层级 | `CreateSubfolderAsync`、`NoteFolder.ParentId` | 侧栏将文件夹展平为一级，未按树形缩进展示，无「新建子文件夹」入口 |
| 表格增删行列（实验） | `InsertTableLineExperimentalAsync`、`RemoveTableLineExperimentalAsync` | 未接入右键菜单，需先用专用测试备忘录验证与 iPhone 的跨设备兼容性（上游 Skykeep 桌面端同样暂将 `TABLE_LINE_WRITES` 设为 `false`） |

#### B. Skykeep 引擎已有，但 `iCloud-Windows-SDK` 尚未暴露

| 缺失能力 | Skykeep 对应实现 | 对 Floud 的影响 |
| --- | --- | --- |
| 备忘录创建时间 `CreatedAt` | `quince_core::notes::Note.created_at`（`quince-mobile` 的 `NItem`/`NDoc` 未导出） | 无法实现「按创建时间排序」与日期分组 |
| 列表首图缩略图查询与附件尺寸 | `Library::note_first_pictures()`、`note_media::AttachmentInfo.{width,height}` | 列表项无法显示首图缩略图；图片／绘图加载前无法按原始宽高比占位 |
| 绘图深色模式反色／双图渲染 | Skykeep `noteMediaSrc(id, "drawing" / "drawing-dark")` | 深色主题下浅底黑墨绘图观感突兀，缺少深色墨迹适配 |
| Outbox 失败明细与重试／放弃 | `quince-mobile/src/outbox.rs` 实际已导出 `outbox_refused`、`outbox_resend`、`outbox_discard`，但 C# SDK 未封装 | 用户无法看到哪条修改被 Apple 拒绝、具体原因，也无法单独重试或放弃 |
| 按服务拆分的队列查询与控制 | `Library::outbox_pending(service)`；当前 C# SDK 仅有跨服务总数 `UnsentChanges()` | Notes 与 Reminders 无法各自准确展示待上传条目；无法区分“仅拉取”与“仅排空队列” |
| 非空文件夹删除 | `notes::delete_folder_cloudkit` 原生支持将文件夹及子文件夹内笔记移入最近删除 | `Floud.Core` 目前人为限制仅允许删除空文件夹 |
| 实时推送与轻量变更轮询 | `quince_icloud::courier`（WebSocket Web Push）+ `changes/database` token 轮询 | 目前只能手动点击同步，无法在 ~1 秒内自动收到 iPhone 修改 |
| 会话保活与账户信息 | `quince-auth` `ensure_session`、`account_info`、`apple_id`、`forget_account` | 缺少当前登录 Apple ID／姓名展示、服务条款／修复提示、以及退出时“保留／清除本地副本”选项 |

---

### 3. 备忘录 WinUI 端差距（`Floud.Notes` vs Skykeep `NotesView` / `NoteEditor`）

| 维度 | Skykeep 桌面端（ProseMirror 统一文档） | Floud.Notes 当前实现（WinUIRichEditor + 原生块混排） | 关键差距 |
| --- | --- | --- | --- |
| **编辑器架构** | 单一 ProseMirror 编辑器承载全部段落、清单、内联标签、表格与媒体节点 | 纯富文本走 `WinUIRichEditor`；含清单／等宽／表格／媒体的混合笔记退化为 `StackPanel` 拼接多个 `RichEditor` 孤岛与只读原生控件 | 混合笔记无法跨块选区、无法统一撤销重做、无法在正文任意位置新建清单／插入等宽或附件 |
| **行内格式** | 粗体、斜体、下划线、删除线、5 种强调色（紫／粉／橙／薄荷绿／蓝）+ 清除 | 仅有粗体、斜体、下划线、删除线按钮；`NoteFormattedDraft` 拒绝含 `Emphasis` 的笔记且阅读器未着色 | 缺 5 种强调色读写与色板工具栏 |
| **段落与列表** | 标题／小标题／副标题／正文／等宽、项目符号／短划线／编号列表、引用、0–8 级缩进、上移／下移段落、`Shift+Enter` 软换行（`U+2028`） | 可显示并保留部分既有样式，但工具栏无段落样式菜单、无列表切换、无等宽编辑、无引用／缩进／移动段落命令；含自定义 `ListStart` 或等宽的段落不可编辑 | 需补齐 `Aa` 样式下拉、列表／缩进／引用／移动段落命令，以及 `Monospaced`、`ListStart`、`\u2028` 的编辑映射 |
| **可交互清单** | 新建清单、段落互转清单、编辑清单文本、缩进、回车续建／空行退出、勾选与「自动将已勾选移至底部」 | 仅支持勾选既有清单项（直连 iCloud）；清单文本不可就地编辑，不可新增／缩进／重排／自动排序 | 缺完整的清单编辑闭环 |
| **超链接** | `Ctrl+K` 添加／修改／移除链接（自动识别剪贴板 URL）、纯文本 URL 自动检测高亮、支持点击 `applenotes://` 内部笔记跳转 | 仅展示与保留既有 `http`/`https`/`mailto` 链接 | 缺链接编辑弹窗、自动链接检测与笔记互链跳转 |
| **图片与附件** | 图片内联缩放 + 全屏灯箱查看原图、绘图明暗双态渲染、PDF／视频预览图、系统默认应用打开、选择器与拖放上传、移除附件、行内 `#tag`/`@mention` 样式 | 仅图片／绘图内联预览、录音内嵌播放、文件另存为副本 | 缺 PDF／视频预览图、大图灯箱、系统默认应用打开、附件上传／拖放／删除、行内标签视觉样式 |
| **列表与查找** | 嵌套文件夹树 + 计数 + 列宽拖拽记忆；按编辑时间／创建时间／标题排序 + 完整日期分组（今天／昨天／7 天／30 天／月／年）；搜索范围切换（全部／当前文件夹）+ 列表与正文命中高亮 + IME 防抖；行尾缩略图 | 一级平铺文件夹（不显示计数）；固定按修改时间排且仅有「置顶／备忘录」两组；搜索无范围切换与高亮；无缩略图 | 缺文件夹树与计数、排序与日期分组、搜索范围与高亮、行尾缩略图 |
| **自动同步与体验** | 编辑后自动排空 outbox、状态栏显示保存／待上传／已保存、失败条目内联提示重试／放弃、相邻笔记预读、记忆上次打开位置、完整快捷键 | 仅本地自动保存进队列，需手动点击同步；无失败明细；无预读与记忆位置；快捷键稀缺 | 缺运行时自动上传、队列状态／失败处理、预读、状态恢复与常用快捷键 |

---

### 4. 提醒事项 SDK 与 WinUI 差距（`iCloud-Windows-SDK` + `Floud.Reminders` vs Skykeep）

目前提醒事项在 SDK 层缺口明显大于备忘录（`quince-mobile` 原版仅面向移动端基础读写，而 Skykeep 桌面端在 `quince-icloud` / `quince-core` / `quince-sync` 中已有极完整的实现）：

| 能力领域 | Skykeep 引擎／桌面端能力 | `iCloud-Windows-SDK` 现状 | `Floud.Reminders` 现状 |
| --- | --- | --- | --- |
| **子任务** | 嵌套展示、折叠／展开、添加子任务、缩进／取消缩进、随父任务移动与删除 | 仅读 `ParentId`；`REdit` 缺失 `parent_guid` 写入 | 完全未渲染父子层级，也无子任务编辑 |
| **重复规则** | 完整读取与写入：每小时／每天／工作日／周末／每周／每两周／每月／每 3 月／每 6 月／每年／自定义（频率 + 间隔 + 指定星期）+ 结束重复日期 + 末次勾选完成判定 | 仅布尔 `Repeats`，无频率／间隔／星期／结束日期，无写入接口 | 未显示重复标记，也无重复编辑 |
| **标签（Hashtags）** | 账户全部标签及计数、按标签筛选视图、行内标签芯片、新增／移除标签（`Hashtag` 记录） | 缺失 | 缺失 |
| **分区与列表组** | 侧栏列表组（`ReminderGroup` 折叠文件夹）、置顶列表磁贴、列表图标（`emblem`）、列表内分区（`ListSection`）创建／重命名／移动提醒到分区 | 缺失（`ReminderList` 仅有 id/title/colour/open） | 缺失 |
| **自定义智能列表** | 读取 Apple `SmartList` 记录并本地执行 `FilterData` 筛选与计数，对未识别规则给出提示 | 缺失 | 缺失（仅内置 5 个智能视图） |
| **URL、提前提醒与更多元数据** | 链接读写、提前提醒（5 分钟–1 月）读写、提醒图片附件读取展示、时区显示、紧急（Urgent）异步读取、地点触发与发信息时提醒只读展示 | 缺失 | 缺失 |
| **排序、重排、清理与撤销** | 手动拖拽排序（同步 `ReminderIDs`）、按列表 `Sort By` 同步 iCloud、清理已完成项（全部／早于 1 月等）、撤销删除（`Ctrl+Z` + Toast，经 outbox `restore`） | 缺失 | 缺失（列表中固定显示全部已完成，无显示／隐藏开关） |
| **搜索与快速添加** | 全库 FTS5 搜索（跨全部列表）；自然语言快速添加（解析日期、时间、重复、`!`/`!!`/`!!!` 优先级并实时预览） | 缺失 `search_reminders`（`Floud.Reminders` 仅内存过滤当前视图） | 基础快速添加；且存在明显体验限制：多列表时在「今天／计划／全部」等智能视图中禁用了快速添加（未选定默认列表） |
| **列表颜色与图标** | 12 种 Apple 颜色 + 列表图标；创建列表时即可选色 | 已支持 12 色 `SetListColourAsync` | 仅暴露 5 色，且新建列表时不可选色 |
| **提醒本地闹钟数据** | `quince_core::alarms` + `reminders_due_between` + 稍后提醒（Snooze）状态表 | `quince_mobile.dll` 已有 `reminders_due_between`，但 C# SDK 未封装；闹钟表未暴露 | 无本地提醒通知调度 |

---

### 5. 架构与系统集成差距（含同步机制对比）

1. **双应用无法同时连接同一真实账户**：当前 `Floud.Core` 通过 `ProfileLease` 独占 `%LOCALAPPDATA%\Floud\Skykeep`，打开 Notes 后再打开 Reminders 会提示资料被占用。长期必须由 **Floud Host**（单一后端进程 + 命名管道 IPC）统一持有 `ICloudClient` 与 SQLite／Outbox／Push 通道，使 Notes、Reminders 与后台通知真正并行运行。
2. **同步机制对比：Floud 现状 vs Skykeep 三层同步架构**

| 维度 | Floud 当前实现（阶段 4.1） | Skykeep 桌面端（`outbox.rs` / `push.rs` / `refresh.rs`） | 差距与演进方向 |
| --- | --- | --- | --- |
| **本地保存时机** | 停止输入 900ms、失焦、切换或关窗时落盘本地 SQLite 并写入 SDK outbox | 任何编辑在同一事务里「写本地表 + 写 `outbox`」立即返回 UI，绝不阻塞窗口 | Floud 已改为非阻塞 `SaveQueuedAsync` 落盘，仍受单 `SemaphoreSlim` 串行约束 |
| **上行自动上传** | 本地入队后连续 5 秒无新输入，触发一次静默后台同步（`SyncInBackgroundAsync`） | 独立持久 `outbox` Worker：`kick()` 立即唤醒发送；断网按指数退避重试（跨重启保留）；被拒绝标记 `refused` 并通知 UI 重试／放弃；拉取时自动 `replay` 叠加未发修改 | 阶段 4.0 在 SDK 暴露独立 `drain_outbox`、`outbox_pending(service)`、`outbox_refused` / `resend` / `discard` |
| **下行实时拉取** | **无自动推送、无后台轮询**；iPhone 侧修改需手动点同步或等待电脑端编辑触发同步 | **主通道**：Apple 官方 Web Push 长连接（`quince_icloud::courier`），订阅 `notes` / `reminders` / `photos`，实测 0.7–1.5 秒到达，`SETTLE = 250ms` 合并同次编辑爆发推送，每 11h 续订、23h 换令牌 | 阶段 4.0 导出 `courier` 推送订阅回调，阶段 4.3 接入实时增量刷新 |
| **下行降级轮询** | 无 | **兜底通道**：推送在线时不轮询；断开后降级为轻量 `changes/database` token 探测（聚焦高频、后台低频、托盘极低频；获焦／恢复联网立即 `wake()`），仅 token 变化时拉取；底层再配低频全量兜底 pass | 阶段 4.0 导出轻量 token 探测接口，供推送断开或网络切换时秒级补齐 |
| **锁与并发原则** | `CloudSession` 通过单一 `SemaphoreSlim` 串行调用 SDK，长网络请求会阻塞同进程读取 | 核心原则：**网络请求期间绝不持有 SQLite 锁**（先拉网络、再极短事务落盘），UI 读取永远不卡顿；单服务失败不影响其它服务 | 阶段 4.0 在 SDK Rust 层拆离网络 I/O 与本地读写锁；阶段 5 由 Floud Host 统一托管 |

3. **跨进程与会话体验不足**：`CloudSettings` 未展示登录账户信息，退出登录前未校验未发送更改数量，未区分保留／清理本地数据；缺少本地诊断报告与整库开放格式导出。

---

### 6. 上游 Skykeep 自身尚未覆盖的 iCloud 协议边界（需单独调研）

以下能力在当前上游 Skykeep（`v0.1.50+`）中同样尚未实现，接入前需单独开展 CloudKit 协议抓包与安全性验证，**不建议在未验证跨设备往返前盲目开放写入**：

- **备忘录**：从零新建表格（`com.apple.notes.table` CRDT 初始化）、表格增删行列的正式放开（`TABLE_LINE_WRITES` 待真机验证）、锁定备忘录写入／设备密码锁定解锁／超长 `TextDataAsset` 锁定笔记、共享备忘录与协作权限（`CKShare` / `shared` 数据库）、备忘录智能文件夹与新建行内 `#tag`/`@mention` 记录、创建内部笔记链接、新建涂鸦／录音／扫描文档、超 700KB（`TextDataAsset`）长笔记编辑、iOS 18+ 可折叠标题分区。
- **提醒事项**：共享提醒列表与「已分配给我的」视图（`CKShare` / `shared` 数据库）、创建／编辑自定义智能列表规则、写入基于位置的触发器／发信息时触发器／紧急闹钟、上传提醒事项图片／文件附件、购物清单自动分类。

---

## 阶段 1 · Windows SDK

状态为已完成。工作位于 SDK 仓库。

- [x] 分析上游 Skykeep 架构
- [x] 固定上游源码版本
- [x] 构建 Windows x64 Rust 引擎
- [x] 生成 UniFFI C# 绑定
- [x] 解决 C# 绑定兼容性问题
- [x] 配置 GitHub Actions
- [x] 配置原生二进制缓存
- [x] 验证原生 DLL 加载
- [x] 验证从 C# 调用 Rust
- [x] 上传 SDK 构建产物

交付预编译的 Windows SDK。

---

## 阶段 2 · 后端验证

状态为已完成，依据开发者验证。工作位于 SDK 相关源码。

- [x] 接入 C# 后端
- [x] 验证 iCloud 后端功能

后端验证涵盖 Apple ID 认证、双重认证、会话恢复、安全凭据存储、备忘录与提醒事项读取、同步、已验证的写入操作及错误处理。交付经过验证的 C# 后端服务。

---

## 阶段 2.5 · SDK 拆分与打包

本地 SDK 打包和消费已验证。公共包源分发仍待验证。涉及 SDK 和 Floud 两个仓库。

- [x] 将通用后端代码与应用代码分离
- [x] 迁移可复用的 C# 后端服务
- [x] 建立公共 SDK API
- [x] 封装生成的 UniFFI 绑定
- [x] 打包原生 DLL 和托管程序集
- [x] 配置 NuGet 打包
- [x] 验证独立项目通过 NuGet 消费 SDK
- [x] 更新 SDK 的 GitHub Actions
- [ ] 验证带版本号的 NuGet 包通过托管包源分发
- [x] 建立 SDK API 文档
- [ ] 验证仓库排除账户数据
- [x] 记录上游许可证义务
- [x] 将 Floud 的原生直接引用替换为 SDK 包引用

本阶段交付带本地 NuGet 包源和 Actions 产物工作流的 `Skykeep.Windows.SDK 0.1.46`。[SDK 交付核查与接口需求](SDK-REQUIREMENTS.md)

---

## 阶段 3 · 原生界面与最小可用版本

阶段 3.1 至 3.5 已完成。用户已确认阶段 3.4 的真实账户验收。工作位于 Floud，目标版本为 `v0.1.0-alpha`。

### 阶段 3.1 · 项目基础

- [x] 在 Floud 解决方案中建立独立 x64 WinUI 启动项目
- [x] 建立 `Floud.Notes` 应用，配置独立窗口、标识和图标
- [x] 建立 `Floud.Reminders` 应用，配置独立窗口、标识和图标
- [x] 保留 `Floud.Core` 作为应用调用 SDK 的边界
- [x] 建立 `Floud.UI`，共享 Fluent 主题资源和启动页
- [x] 固定 `Skykeep.Windows.SDK`，集中管理包版本
- [x] 建立 CommunityToolkit.Mvvm 和启动页本地化资源
- [x] 分别以 Release x64 构建解决方案和两个启动项目
- [x] 验证两个应用窗口独立启动并加载原生 SDK

### 阶段 3.2 · Floud Notes 界面

- [x] 原生 `TitleBar`，提供导航开关和返回按钮
- [x] 三栏布局、一级文件夹 `NavigationView` 和底部操作
- [x] 使用原生 `ListView` 显示图标、置顶分组、日期、摘要和锁定状态
- [x] 本地即时搜索、文本阅读器和锁定状态
- [x] 基础纯文本草稿编辑，支持保存和取消
- [x] 用原生上下文菜单置顶、移动、移至废纸篓和恢复（预览）
- [x] 新建、重命名和删除空文件夹
- [x] 响应式抽屉和窄窗列表到阅读器的逐级导航
- [x] 加载、加载失败、空文件夹和无结果状态
- [x] 使用隔离示例数据的显式预览模式
- [x] 搜索栏的新建按钮和原生预览外观设置

### 阶段 3.3 · Floud Reminders 界面

- [x] 原生 `TitleBar`、侧栏开关和响应式双栏 `NavigationView`
- [x] 今天、计划、全部、旗标和已完成视图及预览计数
- [x] 自建列表、颜色和空列表删除
- [x] 搜索、任务列表和完成控件
- [x] 底部快速添加，支持回车和按钮操作
- [x] 按需打开提醒事项详情，选择日期、时间、优先级、旗标和所属列表
- [x] 原生上下文菜单、底部设置和预览外观
- [x] 加载、加载失败、空列表和无结果状态
- [x] 使用隔离示例数据的显式预览模式

### 阶段 3.4 · 账户与数据接入

- [x] 共享欢迎页、登录页和账户设置
- [x] 两个应用入口复用同一个首次使用引导窗口，并保留当前登录步骤
- [x] 通过 SDK 接入受信任设备和短信验证码、已保存会话恢复及高级数据保护批准
- [x] SDK 在验证码挑战中返回零台设备时，仍提供受信任设备验证码输入
- [x] 接入 Notes 的只读文件夹、列表、搜索和详情
- [x] 接入 Reminders 的只读智能列表、计数、自建列表和详情
- [x] 接入手动同步、待提交更改、同步状态及网络错误处理
- [x] 让 Notes 和 Reminders 独占访问共享资料
- [x] 在本机用真实账户验证登录及双重认证，用户已确认
- [x] 在本机用真实账户验证会话恢复、iCloud 读取及同步，用户已确认
- [x] 引用公开基础写入 API 的 SDK 包
- [x] 接入 Notes 和 Reminders 的基础编辑，通过手动同步提供显式上传
- [x] 使用专用 iCloud 测试数据验证基础增删改查及上传，用户已确认

### 阶段 3.5 · 最小可用版本稳定性验证

- [x] 浅色主题、深色主题与跟随系统主题
- [x] 100% 与 200% DPI 下的响应式窗口布局
- [x] 常用操作的键盘导航与 UI Automation 初步辅助功能验证
- [x] 应用生命周期处理、数据完整性验证与独立启动验证
- [x] SDK 接口需求文档

交付两个可独立运行、已验证基础 iCloud 功能的 WinUI 3 应用。

---

## 阶段 4 · 功能完善（v0.2 – v0.5）

阶段 4.1 进行中。结合全仓差距分析，将阶段 4 细分为 **4.0（SDK 基线升级与扩展优先）**、**4.1（备忘录编辑与管理完善）**、**4.2（提醒事项完整功能）**、**4.3（实时同步、离线队列与数据可靠性）**、**4.4（超上游协议边界探索）**，确保应用开发不再被 SDK 缺口反复阻塞。

### 阶段 4.0 · SDK 基线升级与引擎能力全量补齐（`iCloud-Windows-SDK`）

目标：将上游 Skykeep 引擎从 `v0.1.46` 升级至 `v0.1.50+`，并把 Skykeep 引擎中**已经实现但尚未导出到 Windows SDK** 的备忘录、提醒事项、实时推送与 Outbox 队列能力一次性补齐并打包（例如 `Skykeep.Windows.SDK 0.1.50-win.1`），同时修复在真实账户实测中发现的协议解析与并发锁瓶颈。

#### 4.0.1 上游基线升级、同步引擎与并发基础设施
- [x] **升级上游基线至 Skykeep `v0.1.60`（`0.1.60-win.1`）**：合入三方合并修复、表格原始 base64 负载缓存、`note_first_pictures` 局部索引、提醒事项排序／撤销／清理／夏令时修复、锁定账户识别、网页链接卡片、Windows 读锁优化与共享备忘录只读拉取（`shared_by`）
- [x] **网络与本地读写解耦**：拆分生命周期锁与 Notes/Reminders 同步锁，本机 SQLite 列表读取与详情秒开不再被网络同步阻塞（`0.1.46-write.7`）
- [x] **封装完整 `Outbox` 队列接口**：
  - 暴露 `outbox_pending_count(service)` / `outbox_pending_items(service)`（按 Notes / Reminders 查询待上传条目详情）
  - 暴露 `outbox_refused`、`outbox_resend`、`outbox_discard`（冲突／拒绝条目可视化重发或放弃）
  - 区分独立「仅排空上传（`drain_outbox`）」、「仅拉取增量（`pull_only`）」与「手动全量对账（`notes_reconcile`）」，确保拉取时自动 `replay` 叠加未上传修改
- [x] **导出实时下行推送与降级轮询**：
  - 封装 `quince_icloud::courier` Web Push 长连接与事件回调（订阅 `com.apple.notes` / `com.apple.reminders`，支持中国区 `REGIONAL_REGISTRY` 识别、250ms 合并防抖、11h 续订 / 23h 换令牌、断线指数退避）
  - 内置轻量 `changes/database` token 降级轮询（推送断开时按窗口焦点/最小化动态调整间隔 5s / 15s / 60s）
- [x] **补齐 `AccountService` 会话与账户信息**：暴露 `ensure_session`（会话保活）、`account_info`（姓名、Apple ID、中国区标识、条款／修复状态）与 `forget_account`（本地数据清理）

#### 4.0.2 备忘录 SDK 补齐与真实账户缺陷修复
- [x] **修复锁定备忘录在列表中缺失与删除残留（`0.1.46-write.7` / `0.1.46-write.8`）**：补充同步 `PasswordProtectedNote` 记录，修复 `MarkedForDeletion`、布尔 `Deleted`、`PasswordProtectedNote_UserSpecific` 引用及前缀 Tombstone 删除同步，并支持手动同步全量对账清理历史残留
- [ ] **修复自定义密码锁定备忘录解密（等待上游 Skykeep 修复）**：`0.1.60-win.1` 脱敏诊断已实测确认 Apple 返回的 `PasswordProtectedNote` 记录中 `CryptoIterationCount` 为 `0`（`type=INT64, value=number(0)`），尽管该备忘录可在 `icloud.com` 网页端用自定义密码正常打开；等待上游 Skykeep 适配该新版自定义密码派生协议后再跟进
- [x] **导出 `note_first_pictures()` 与附件尺寸**：已导出 `GetFirstPicturesAsync()`（一次 SQL 走 `notes_attached` 索引返回各备忘录首张图片／绘图／PDF 预览图附件 ID），并在 `NoteAttachment` 补齐 `Width` / `Height` / `Url`（已透传至 `Floud.Host`）
- [x] **补齐 `created_at` 与 `shared_by` 字段**：已在 `NoteSummary` / `NoteDocument` 暴露 `CreatedUnixSeconds` 与 `SharedBy`、`NoteFolder` 暴露 `SharedBy`
- [x] **优化 `note_add_file`**：已参照 Skykeep `lay_attached()` 立即在本地事务更新正文、`title`/`snippet`、`runs` 并 replay outbox，不再阻塞等待整库 `notes_reread()`
- [x] **深色模式绘图墨迹适配**：已基于 `quince_media::drawing_ink` 导出 `RenderDrawingInkAsync(sourcePath, destinationPath, darkMode)` 并透传至 `Floud.Host`，且已在 `Floud.Notes` 内联绘图与大图灯箱接入随亮/暗主题自动切换渲染

#### 4.0.3 提醒事项 SDK 补齐（对齐 Skykeep 桌面端）
- [x] `ReminderItem` 与 `ReminderUpdate` 补齐：`ParentId` 写入（子任务创建／缩进／取消缩进）、`SectionId`、`TimeZone`、`RecurFrequency`、`RecurInterval`（底层 SQLite Migration #60 `created_ms` 自动加速创建时间排序）
- [x] `ReminderList` 补齐：`Emblem`、`GroupId`、`Pinned`、`PinnedAtUnixMilliseconds`、`Sorting`；导出 `GetGroupsAsync()`（列表组文件夹）
- [x] 导出完整重复规则读写：`GetMoreAsync`（`RepeatRule`、`DaysOfWeek`、`EndAt`、`TimeZone`、`Location`、`Messaging`、`Urgent`）、`SetRepeatAsync`、`GetEndingRepeatingIdsAsync`
- [x] 导出提醒事项详情与扩展读写：`GetDetailAsync`、`GetMarksAsync`、`GetExtrasAsync`、标签 CRUD（`GetTagsAsync` / `GetRemindersByTagAsync` / `AddTagAsync` / `RemoveTagAsync`）、URL 读写（`SetUrlAsync`）、提前提醒读写（`SetEarlyAlertAsync`）、提醒图片读取（`DownloadAttachmentAsync`）
- [x] 导出分区与自定义智能列表：`GetSectionsAsync`、`CreateSectionAsync`、`RenameSectionAsync`、`MoveToSectionAsync`、`GetSmartListsAsync`、`GetSmartListRemindersAsync`
- [x] 导出列表体验与数据操作：全库 FTS5 搜索（`SearchAsync`）、手动重排（`ReorderReminderAsync`）、按列表排序写回（`SetListSortingAsync`）、无上限单事务清理已完成项（`CountCompletedAsync` / `ClearCompletedAsync`）、删除撤销（`DeleteReminderWithUndoAsync` / `RestoreDeletedReminderAsync`），全部透传至 `Floud.Host`
- [x] 导出本地闹钟调度接口：封装 `GetRemindersDueBetweenAsync` 及 `quince_core::alarms` 到期查询、单定时器唤醒、去重标记与 Snooze 写回（`GetDueAlarmsAsync` / `GetNextAlarmAfterAsync` / `MarkAlarmFiredAsync` / `SnoozeReminderAsync`），全部透传至 `Floud.Host`

---

### 阶段 4.1 · 备忘录编辑与管理完善（`Floud.Notes`）

阶段 4.1 已接入 `WinUIRichEditor 1.4.1`、基础富文本保存、已有表格原位单元格编辑、清单勾选、照片／绘图预览与录音／文件读取。[富文本控件调研](PHASE-4.1-EDITOR-RESEARCH.md)

#### 4.1.1 直接编辑、自动保存与跨设备往返验收（最高优先级）
- [x] 新建和符合条件的现有备忘录共用可直接输入的 `WinUIRichEditor`，首行默认采用标题样式（含中文 IME 上屏字号与粗体同步），有内容后才创建，删空离开时自动删除空备忘录
- [x] 接入 `CreateFormattedAsync` 与基础富文本保存（`SaveFormattedAsync`）并通过离线 SDK 测试
- [x] 接入停顿自动保存（900ms）、列表原地无闪更新、非阻塞保存与基准冲突自动恢复，以及切换笔记、失焦和关窗前提交
- [x] 混合备忘录支持原位编辑普通段落与本地自动保存，保留清单、表格和附件；详情采用两阶段渲染避免纯文本闪烁
- [ ] 用专用备忘录验证纯富文本与混合备忘录在 Floud 与 iPhone 间的双向回读（正文、标题、列表、清单、表格、附件均保持原位且无冲突副本）
- [ ] 接入应用运行时保存后自动调度上传，在编辑器右上角／状态区细化「正在保存 / 待上传 / 已保存 / 上传失败」提示，并保留手动同步入口（已接入 `CloudAccountViewModel` 5 秒防抖非阻塞后台上传；状态细化提示与真机验证延后处理）
- [x] 升级至 `WinUIRichEditor 1.4.1`（上游 Issue #92 已修复首行标题空行与非空行光标垂直错位及删空/中文 IME 丢格式问题），并同步将段落缩进步长对齐 `20 DIP`、清理旧版标题重绘 hack

#### 4.1.2 富文本格式工具栏与完整编辑能力
按 [PHASE-4.1-EDITOR-RESEARCH.md](PHASE-4.1-EDITOR-RESEARCH.md#格式工具栏方案) 的 Files 风格 `CommandBar` 方案落地：
- [x] 一级工具栏接入粗体、斜体、下划线、删除线，下拉按钮采用 Files 风格 `ToolBarAppBarButtonFlyoutStyle`
- [x] 接入 `Aa 样式 ▾` 下拉菜单：标题（0）、小标题（1）、副标题（2）、正文，分隔线后提供项目符号（100）、短划线（101）、编号列表（102）；菜单项渲染实际格式预览且打开时准确勾选当前选区样式（等宽段落编辑待 `WinUIRichEditor` 段落级等宽方案或后续补齐）
- [x] 接入 `A 颜色 ▾` 文字强调色选择器：自动（清除）+ Apple Notes 5 种强调色（紫、粉、橙、薄荷绿、蓝），完成 WinUI 文本模型与 SDK `NoteSpan.Emphasis` 的双向映射、工具栏高亮反馈及阅读器渲染（已完成 `--preview` 验证，待真实账户 iPhone 回读验证）
- [ ] 接入 `…` 更多排版命令：已接入引用（`Quote`）、增加缩进、减少缩进（0–8 级）、清除字符格式；待补上移／下移段落、`Shift+Enter` 软换行（`U+2028`）与编号列表自定义起始值（`ListStart`）
- [ ] 接入超链接创建、编辑与移除：已接入 `Ctrl+K` / 工具栏链接弹窗（支持自动识别剪贴板 URL、协议校验、移除链接，超链接统一采用 `#EAB81B` 渲染）；待补纯文本 URL 自动识别与 `applenotes://` 笔记间跳转
- [ ] 评估混合笔记的统一编辑体验与撤销／重做栈：确保跨段落编辑、格式更改与清单操作在自动保存后仍支持可靠 `Ctrl+Z` / `Ctrl+Y`

#### 4.1.3 清单、表格与附件闭环
- [ ] 可交互清单完整编辑
  - [x] 在真实备忘录中用原生复选框显示保存的状态，并通过离线与真实账户验证勾选同步
  - [ ] 在专用清单上记录 iPhone 双向回读验收结果
  - [ ] 支持新建清单、将当前段落转为清单／还原正文、就地编辑清单项文本、缩进、回车续建／空行退出清单
  - [ ] 支持设置项「自动将已勾选项目移至底部」（对齐 Skykeep `checklistMove`）
- [ ] 表格能力完善
  - [x] 读取渲染现有表格，支持原位单元格编辑（回车／失焦保存、Escape 撤销、失败保留输入并提示重试）
  - [ ] 用专用表格备忘录完成 Floud 与 iPhone 双向单元格修改回读验证
  - [ ] 待阶段 4.4 验证实验性行列写入兼容性后，在表格单元格右键菜单开放增删行／列
- [ ] 图片、媒体与附件闭环
  - [x] 解码并内联显示照片与绘图预览，提供录音播放与文件另存为副本入口
  - [x] 补齐 PDF／文档／视频的 `HasPreview` 缩略图加载与「使用系统默认应用打开」（待真实账户含 PDF/视频笔记验收）
  - [x] 支持点击照片／绘图打开大图预览灯箱（含默认应用打开与保存副本），并已接入深色主题透明底绘图墨迹适配与网页链接卡片（`kind == "link"`）展示/浏览器打开
  - [ ] 接入 SDK 已有 `AddAttachmentAsync` 与 `RemoveAttachmentAsync`（已接入工具栏文件选择上传与附件移除二次确认，待真实账户跨设备回读验收与拖放上传补齐）
  - [x] 在正文中以清晰强调样式渲染行内 `#标签` 与 `@提及`（`kind == "inline"`）

#### 4.1.4 文件夹、废纸篓、锁定笔记与查找管理
- [x] 接入真实废纸篓操作：复用 SDK 已有 `RestoreFromTrashAsync` 与 `DeletePermanentlyAsync`，在最近删除视图提供详情横幅与列表右键「恢复」与「永久删除」（含带标题二次确认；已完成 `--preview` 验证，待真实账户同步验证）
- [ ] 升级文件夹侧栏：已接入文件夹笔记计数（`Count`）；子文件夹树形缩进展开与新建子文件夹（`CreateSubfolderAsync`）待结合单级导航策略评估后落地
- [x] 列表排序与日期分组：已新增排序／分组菜单（按修改时间／创建时间／标题排序，以及「按日期分组」开关：置顶、今天、昨天、过去 7 天、过去 30 天、按月、按年）
- [x] 列表行尾缩略图：已移除左侧固定占位图标，已接入 `0.1.60-win.1` `GetFirstPicturesAsync()` 一次 SQL 批量索引，仅当笔记含图片／绘图／PDF 预览附件时在行尾右侧异步显示首张 48×48 圆角缩略图并缓存
- [ ] 增强搜索（延后处理）：支持「全部 / 当前文件夹」范围切换、中文 IME 输入防抖、在列表标题／摘要与正文内高亮命中词
- [x] 接入 Markdown 导出：复用 SDK 已有 `ExportMarkdownAsync`（预览与解锁只读态使用内置 Markdown 格式化兜底）与 `FileSavePicker`，并在导出提示中说明不含附件
- [x] 接入密码锁定备忘录（只读）：复用 SDK 已有 `GetNotePasswordHintAsync` 与 `OpenLockedNoteAsync`，提供 Fluent 密码输入卡片、密码提示、会话内内存缓存与「立即锁定」按钮（明文与密码永不落盘；已完成 `--preview` 完整解锁/重锁验证，待真实锁定笔记验证）
- [ ] 记忆上次打开的文件夹与笔记（延后处理），补充键盘快捷键（已接入 `Ctrl+N` 新建、`Ctrl+F` 聚焦搜索、`Ctrl+K` 链接；其余快捷键与位置记忆待补）

---

### 阶段 4.2 · 高级提醒事项（`Floud.Reminders`）

基于 `Skykeep.Windows.SDK 0.1.46-write.6`（`v0.1.46` 稳定基线 + `windows_reminders.rs` 扩展）已落地绝大多数核心功能，仅 3 项上游 `v0.1.50` 协议级能力保留演进接口：

#### 4.2.1 基础体验修正与列表增强
- [x] 修复智能列表快速添加：提供目标列表选择器与默认列表记忆，在「旗标」视图自动打旗标，解除多列表下「今天／计划／全部／旗标」无法快速添加的限制
- [x] 补齐 Apple 12 种列表颜色选择（新建与编辑列表均可选色）与列表图标（`emblem`）展示
- [x] 接入侧栏列表组（`ReminderGroup` 折叠分组）、顶部统一置顶区（按 iCloud 云端置顶状态展示内置项／自定义智能列表／普通列表，支持「紧急」视图并移除重复项）与自定义智能列表齿轮角标
- [ ] **同步 iCloud 侧栏与置顶区自定义排序（含拖拽重排）**：解析 Apple CloudKit 侧栏与顶部置顶区跨类型顺序（`SmartListOrder` 等），并评估将提醒事项侧栏替换为支持 `CanReorderItems` / `AllowDrop` 的 `ListView` 以支持拖拽排序、置顶管理与拖拽归类
- [x] 接入自建列表的「显示／隐藏已完成」开关与「清理已完成」（全部／早于 1 个月／6 个月／1 年；通过 `CloudSession.ClearCompletedRemindersAsync` 抽象契约，未来升级 `v0.1.50+` 可无感切换为单事务原子清理）
- [x] 接入全库 FTS5 搜索（跨全部列表检索，支持 220ms 防抖）
- [x] 接入「计划」视图日期分组（已逾期／今天／明天／本周／下周／按月）与「全部」视图按列表分组
- [x] 接入非阻塞写入、5 秒后台自动上传及被 Apple 拒绝变更的 `InfoBar` 重试／放弃处理

#### 4.2.2 任务深度功能（子任务、重复、标签、分区与元数据）
- [x] 子任务：树形缩进渲染、折叠／展开按钮、子任务计数、添加子任务、缩进／取消缩进（`ParentId` / `ClearParent`）
- [x] 完整重复规则：行内重复标签展示，OmniDown 风格右侧可折叠详情栏（窄屏回退弹窗）支持全部 10 项预设 + 自定义（频率／间隔／多选星期）+ 结束重复日期；完成末次重复时正确识别结束状态
- [x] 标签（Hashtags）：侧栏标签列表与计数、点击标签筛选视图、任务行内标签芯片、详情栏内新增（含自动补全）／删除标签
- [x] 分区（Sections）：在自建列表中按分区标题分组展示，支持新建分区、重命名分区、将提醒移入／移出分区
- [x] 链接、提前提醒与更多详情：支持 URL 芯片点击与编辑、提前提醒（5 分钟–1 月）设置、图片附件缩略图与大图灯箱查看；只读展示时区、紧急（Urgent）标记、地点触发（到达／离开）与发信息时提醒
- [x] 排序、重排与撤销：已接入 `manual` 模式列表内拖拽重排（`ReorderReminderAsync`）、自建列表 `Sort By` 写回 iCloud（`SetListSortingAsync`）与删除后 `InfoBar` / `Ctrl+Z` 撤销恢复（`DeleteReminderWithUndoAsync` + `RestoreDeletedReminderAsync`）
- [x] 自然语言快速添加：在快速添加输入框实时解析中英文日期、时间、重复与 `!`/`!!`/`!!!` 优先级并展示解析预览条（支持一键切换「按原文本添加」）
- [ ] 使用真实 iCloud 账户与 iPhone 完成双向回读验收（自然语言新建、分区、子任务、工作日重复+结束日期、标签、URL、提前提醒、手动拖拽重排）

---

### 阶段 4.3 · 实时同步、离线队列与数据可靠性

涉及 `iCloud-Windows-SDK`、`Floud.Core`、`Floud.UI` 与双应用：

- [x] 接入保存后 3 秒防抖自动调度上传（`DrainOutboxAsync`）与失败指数退避重试 + 断网恢复监听（`NetworkInformation.NetworkStatusChanged`）+ 关窗前 4 秒限时排空，区分「本地已保存 / 正在同步 / 待上传 / 上传失败」状态
- [x] 接入 Apple CloudKit Web Push（`courier`）与轻量变更令牌轮询 fallback（按窗口聚焦/失焦/最小化自动降频），实现 iPhone 修改秒级静默刷新到桌面
- [x] 在 `Floud.UI` 提供统一的「未发送／被拒绝更改」横幅与管理界面（`SyncChangesDialog`，列出记录摘要、失败原因，支持逐条「重试」与二次确认后「放弃」）
- [x] 完善账户设置页：显示当前 Apple ID／姓名、中国区标识、实时推送状态、高级数据保护状态、退出登录前检查未发送变更数量，并提供「保留本地数据 / 清除本机数据」选项
- [ ] 验证离线自动保存、断网恢复自动续传、进程异常退出恢复队列、以及多设备并发编辑三方合并（正文、清单、表格、附件、重复提醒均不丢数据、不覆盖正在输入的草稿）
- [ ] 大资料库与混合笔记性能优化：正文优先渲染、图片／附件按需懒加载与本地缓存管理、相邻笔记预读（`ahead`）、列表虚拟化验证

---

### 阶段 4.4 · 超上游协议边界调研与扩展

仅针对上游 Skykeep 尚未实现或处于实验开关的高级协议能力，坚持「先只读验证、再专用测试数据写入、最后开放」原则：

- [ ] **表格结构编辑与新建表格**：使用专用测试备忘录验证实验性增删行列（`InsertTableLineExperimentalAsync` / `RemoveTableLineExperimentalAsync`）在 iPhone 上的回读；评估从零构造 `com.apple.notes.table` CRDT 记录的可行性
- [ ] **共享备忘录与共享提醒列表**：调研 CloudKit `shared` 数据库拉取、`CKShare` 权限模型与可编辑边界，明确只读展示与协作写入范围
- [ ] **备忘录标签与智能文件夹（含侧栏展示与新建）**：上游 Skykeep 至 `v0.1.60` 仅识别正文行内 `#tag` 附件（`com.apple.notes.inlinetextattachment.hashtag`），尚未建 `note_tags` 索引表，亦未解析 Apple Notes 文件夹记录上的 `SmartFolderQueryJSON`。后续在 SDK 层补齐本地 `note_tags` 索引与 `SmartFolderQueryJSON` 拉取／筛选后，在 `Floud.Notes` 侧栏补齐「标签」与「智能文件夹」展示，并在协议写入验证后支持新建与编辑智能文件夹
- [ ] **锁定备忘录写入与长笔记编辑**：评估 `TextDataAsset`（>700KB）长笔记及密码锁定笔记写入的安全边界（若风险过高则保持只读并清晰提示）
- [ ] **提醒事项高级写入**：评估自定义智能列表写入、提醒图片上传及位置触发器在 Windows 端的实际需求与协议可行性

---

## 阶段 5 · Windows 集成（v0.6 – v0.9 Beta）

工作位于 Floud，目标是将两个独立客户端升级为可真正**同时运行、后台保活、系统级集成**的 Windows 原生套件。

### 阶段 5.1 · Floud Host（解决双应用同时运行与单一所有权）

- [x] 设计共享后台宿主进程 `Floud.Host`（由 Notes / Reminders 按需拉起，单一实例独占 `ICloudClient` 与资料库）
- [x] 定义基于命名管道（Named Pipes）的本地 IPC 服务接口，严格限制访问权限（ACL 仅限当前登录 Windows 用户）
- [x] 集中管理账户会话、Token 保活、SQLite 读写、Outbox 队列与推送事件广播（实时通知所有已打开的 Notes / Reminders 窗口刷新）
- [x] 解除当前 `ProfileBusy` 互斥限制，实现 `Floud.Notes` 与 `Floud.Reminders` 真正并行使用同一 iCloud 账户
- [x] 处理宿主进程崩溃自动恢复、窗口全部关闭后的退出／排空策略（10 秒空闲宽限 + 退出前 4 秒限时排空待上传队列；托盘驻留随 5.2 补齐）

### 阶段 5.2 · 后台同步与电源管理

- [x] 由 `Floud.Host` 支持关闭应用窗口后继续排空待上传队列与接收推送（`HostBackgroundSyncWorker` + `HostPushHub` 后台保活与静默增量拉取）
- [x] 增量同步调度与窗口焦点感知降频（聚焦高频、后台低频、电池／节能模式降频，通过 `WM_POWERBROADCAST` + `GetSystemPowerStatus` 对齐 Skykeep `push.rs` + `power.rs`）
- [x] 处理网络可用性变化（`NetworkChange` 防抖）、系统休眠／唤醒恢复（`PBT_APMSUSPEND` / `PBT_APMRESUMEAUTOMATIC`）与电池感知指数退避重试
- [x] 可选开机静默启动（MSIX `StartupTask` `FloudBackgroundHost`）与设置页开关（`CloudSettings`）、后台无窗口时自动内存整理（`GCCollectionMode.Optimized`）；托盘图标随 5.4 补齐

### 阶段 5.3 · Windows 通知（Reminders 闹钟）

- [x] 基于 `Floud.Host` 与 `quince_core::alarms` 实现本地精确提醒调度（`HostAlarmScheduler` 单定时器唤醒、24 小时休眠补发窗口与 `MarkAlarmFiredAsync` SQLite 去重）
- [x] 接入 Windows App Notifications（`ToastNotificationManager` 按 `Floud.Reminders` AUMID 归属应用图标与名称，点击通知正文直接打开定位，操作按钮支持：**完成**、**1 小时后提醒**）
- [x] 通过自定义协议激活（`floud-alert:`）与单实例路由（`AppInstance.FindOrRegisterForKey`）处理进程已运行、已关闭或重启后的通知中心按钮回调（后台静默完成/稍后提醒，点击打开定位并展开详情）
- [x] 通知偏好设置（`CloudSettings`「提醒事项到期通知」开关）、`WM_TIMECHANGE` 时区监听与 1 小时最大步长夏令时边界重算

### 阶段 5.4 · 原生效率功能与设置页重构

- [x] **设置页重构（`Floud.UI`）**：将现有 `CloudSettings` 弹窗重构为 WinUI 3 原生全页设置视图（点击侧栏「设置」在主内容区切换，采用 Windows 11 `SettingsCard` / `SettingsExpander` 分组呈现：账户与 iCloud 同步、外观、后台与通知、待同步队列管理、关于与许可证），双应用共享并按需展示各自专属设置项
- [ ] 任务栏跳转列表（快速新建备忘录／快速新建提醒）与深度链接（跨应用打开指定笔记或提醒）
- [ ] 可选系统托盘图标与全局快速捕捉窗口（Quick Capture）
- [ ] Notes / Reminders 各自独立多窗口支持（如将单条备忘录置顶浮窗）
- [ ] 完整键盘快捷键体系与快捷键速查表
- [ ] 拖放集成（外部文件拖入备忘录附件、提醒事项跨列表／分区／父任务拖放）与 Windows 剪贴板富文本／图片集成
- [ ] 整库开放格式导出（Notes Markdown + Reminders JSON/CSV）与脱敏本地诊断报告

---

## 阶段 6 · 分发与发行（v1.0.0）

涉及 Floud 和 SDK 两个仓库。

### 阶段 6.1 · 应用打包

- [x] 统一单包 MSIX 安装包（`src/Floud/Floud.csproj` + `scripts/package-msix.ps1`）：单一 `Floud_0.1.0.0_x64.msix` 自包含打包 `Floud Notes`、`Floud Reminders` 与唯一共享 `Floud.Host`，双独立开始菜单入口，移除受限权限 `unvirtualizedResources`
- [x] 验证统一安装包打包（107.53 MB 自包含 `.msix`）及双应用入口同时并行启动
- [ ] 正式 Partner Center 应用标识、代码签名证书与卸载/升级全流程回归

### 阶段 6.2 · 品牌与本地化

- [x] 正式 Fluent Design 应用图标（Notes / Reminders 全尺寸 `StoreLogo`、`Square150x150Logo`、`Square44x44Logo` 及 unplated 变体）
- [x] 简体中文与英文完整本地化覆盖（`Floud` / `Floud.Notes` / `Floud.Reminders` 键对齐 `diff=0`，含设置页、关于页与非隶属声明）
- [x] 合规文档与隐私声明（`PRIVACY.md`、`THIRD-PARTY-NOTICES.md`、`docs/STORE-COMPLIANCE.md`）
- [ ] 辅助功能评审（讲述人完整流程、高对比度主题、键盘全可达性）与商店截图

### 阶段 6.3 · 发行工程

- [ ] Floud GitHub Actions 自动构建、测试与按版本发行
- [ ] 锁定 SDK 版本与原生 DLL 校验和（SHA-256）
- [ ] 发行说明、应用更新机制、数据迁移／回滚方案与卸载数据保留策略

### 阶段 6.4 · 安全与合规

- [ ] 审查凭据存储、命名管道 IPC 安全与敏感信息脱敏日志（不记录 Apple ID、查询参数与明文笔记）
- [ ] 确认仓库排除用户隐私数据
- [ ] 审查依赖许可证（GPL-3.0 合规、上游 Skykeep 对应源码分发、Files / WinUIRichEditor MIT 声明、非隶属关系声明）
- [ ] 最终真实账户稳定性回归验收

交付 Floud `v1.0.0`。

---

## 版本管理与开发原则

- **版本锁定**：应用与 SDK 各自维护版本（例如上游 Skykeep `0.1.50`、`Skykeep.Windows.SDK 0.1.50-win.1`、Floud `0.2.0`）。Floud 必须精确锁定 SDK 版本，升级原生引擎前须通过离线与真机兼容验证。
- **原生优先**：优先选用官方 WinUI 3 / Windows App SDK 控件与 Fluent Design 交互规范。
- **数据完整性优先于功能覆盖率**：不确定的富文本或协议结构保持只读或拒绝写入，绝不以丢失原始格式、附件或跨设备数据为代价换取功能上线。
- **清晰分层与可验证性**：应用开发无需本地 Rust 工具链；每次变更进行最小且相关的构建与沙盒／离线／真机验证，仅将已验证能力标为完成。
- **阶段完成标准**：所需交付物齐备、Release x64 构建 0 错误 0 警告、必要功能完成验证、已知限制与数据安全风险已记录或解除、路线图与代码现状一致。
