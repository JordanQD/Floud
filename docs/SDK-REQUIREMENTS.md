# Skykeep SDK 交付核查与接口需求

## Phase 2.5 交付

本地 `Skykeep.Windows.SDK 0.1.46` 提供 `lib/net8.0/Skykeep.Sdk.dll`、`runtimes/win-x64/native/quince_mobile.dll`、构建元数据、GPL-3.0 许可证和对应源码。Floud 沿用已有本地包源和精准版本。SDK 仓库已有 NuGet 打包和 Actions artifact 上传流程。GitHub runner 的执行和公共包源发布尚未在本阶段确认。 [SDK 迁移记录](https://github.com/JordanQD/iCloud-Windows-SDK/blob/main/docs/phase-2.5.md)

| 0.1.46 公共接口 | Phase 2.5 能力与验证边界 |
| --- | --- |
| `ICloudClient.Account` | 初始化、Apple ID 登录、受信任设备和短信验证码、ADP 读取授权以及退出。初始化后可用 `HasSessionAsync` 检查会话提示，`RestoreSessionAsync` 返回 `Library`、`VerificationCode` 或 `SignIn`。Windows Credential Manager 存储会话。Phase 2.5 记录验证了离线凭据路径，真实登录和恢复留给用户复测。 |
| `ICloudClient.Notes` | 文件夹和备忘录列表、搜索、详情、附件元数据。模型包含文件夹层级和废纸篓标志、置顶、锁定、UTF-16 格式区间、清单及链接。当前公共包没有 Notes 写 API。 |
| `ICloudClient.Reminders` | 列表、智能视图、计数及本地详情查找。模型包含截止时间、全天、优先级、旗标、父任务、完成时间及重复标志。当前公共包没有 Reminders 写 API。 |
| `ICloudClient.Sync` | 分服务同步和进程内状态。当前实现检查跨服务未发送总数，发现积压时拒绝进入原生同步。原生同步可发送本地修改，队列为空的检查不构成跨进程的纯拉取保证。 |

Phase 2.5 记录了独立 NuGet 消费、x64 发布时自动复制原生 DLL、离线凭据及临时 SQLite 完整性检查。没有本版本针对真实账户的云端读写、跨设备同步或内容往返写入证据。

## 跨进程账户安全

上游 SQLite 使用 WAL 和 busy timeout。SDK 的 `SemaphoreSlim`、上游资料库锁及同步锁均为进程内协调。SQLite 的并发保护不能覆盖整个同步操作、会话持久化和凭据更新。上游有基于文件重命名的会话辅助写入机制，Windows 的会话密钥及凭据仍按账户资料目录寻址。C# 凭据回调在同一 Windows 用户下按 `service` 和 `name` 的哈希寻址，同一资料目录没有应用级凭据隔离。退出登录会清理会话及本地资料，因此另一进程仍持有旧账户或数据库句柄时会影响其继续工作。

Phase 3.4 应用层采用单一所有者。两个应用通过资料目录同级的独占文件句柄协调，在 SDK 客户端释放后交出所有权。直接使用 SDK 的外部进程不参与此协议。真实账户的同步和退出仍由用户验证。

## SDK 扩展清单

Floud 已引用 `Skykeep.Windows.SDK 0.1.46-write.1` 并接入两端的基础写操作。这一版本基于原有的 0.1.46 原生引擎，提供 Notes 纯文本新建与保存、移动、置顶、移至最近删除和文件夹管理，以及 Reminders 新建、编辑、完成、删除和清单管理。用户主动同步时，SDK 会发送当前服务的待提交队列。Notes 的恢复和永久删除，以及更完整的富文本编辑仍待 SDK 支持。真实 iCloud 写入与同步往返待使用专门的测试资料验证。

以下为应用需求和验证范围。公共 API 的最终签名以 SDK 仓库为准。

| 优先级 | 能力及建议接口 | 使用场景 |
| --- | --- | --- |
| P0 · Phase 3.4 | 增加 Notes 普通文本创建、安全更新、置顶、移动、删除与文件夹 CRUD。更新应提供冲突及内容拒绝结果，支持基于已读取版本检查修改。 | Notes 的基础编辑。锁定或未验证可安全往返的文档需要只读。 |
| P0 · Phase 3.4 | 增加 Reminders 项目和列表 CRUD，支持完成、标题、备注、日期、优先级、旗标、移动及颜色修改。 | Reminders MVP 的基础编辑。 |
| P0 · Phase 3.4 | 提供明确的只拉取模式、分服务的实时待提交计数以及分离的提交结果。文档化资料目录独占条件、退出影响和可验证的交接规则。 | 手动同步、展示本地待提交状态及两个应用的受控账户访问。 |
| P1 · Phase 4 | 提供保留原始结构的富文本读写、表格模型、格式区间校验、附件内容读取和最近删除管理。 | 安全编辑 Apple Notes 复杂结构和附件。 |
| P1 · Phase 4 | 提供完整重复规则、子任务操作、标签和位置等受支持的模型与写接口。 | 提醒事项高级特性。 |
| P1 · Phase 4 | 提供可取消或可恢复的操作状态以及冲突与失败明细。 | 取消长操作、安全重试、排查跨设备同步冲突。 |
