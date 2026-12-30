# Floud Privacy Policy / 隐私政策

**Last Updated / 最后更新日期**: 2026-12-08

## English

Floud ("Floud Notes" and "Floud Reminders") is an independent, open-source third-party Windows client for iCloud Notes and Reminders.

1. **No Developer Servers or Telemetry**: Floud does **not** operate any backend servers and does **not** collect, transmit, sell, or share any personal data, usage analytics, crash telemetry, or advertising identifiers with the developer or any third party.
2. **Direct Communication with Apple iCloud**: Your Apple Account credentials, two-factor authentication codes, notes, reminders, and attachments are communicated **directly** between your Windows device and Apple's iCloud servers.
3. **Local Storage on Your Device**: Session credentials, cached notes, reminders, attachments, and offline sync queues are stored locally on your Windows device under your user profile. Password-protected notes are decrypted strictly in memory during your session and are never written in plaintext to disk.
4. **Local Background Sync & Notifications**: When enabled by you in Settings, `Floud.Host` runs locally to sync pending changes with Apple iCloud and schedule local Windows notifications for due reminders.
5. **Minimal Permissions**: The MSIX package declares only `runFullTrust` (required by all WinUI 3 desktop apps) and requests no camera, microphone, location, contacts, calendar, or broad file-system capabilities. File access happens exclusively through standard Windows file pickers, and background startup (`StartupTask`) is disabled by default.
6. **Data Deletion**: Signing out of Floud removes your local session credentials and optionally deletes the local cached iCloud database copy on your PC. Uninstalling Floud removes the application package.
7. **Non-Affiliation**: Floud is not affiliated with, endorsed by, or sponsored by Apple Inc. iCloud, Apple Notes, and Apple Reminders are trademarks of Apple Inc.

For questions or privacy requests, please open an issue at https://github.com/JordanQD/Floud/issues.

---

## 简体中文

Floud（包含 Floud Notes 与 Floud Reminders）是面向 Windows 的独立第三方开源 iCloud 备忘录与提醒事项客户端。

1. **无开发者服务器与遥测**：Floud **不**运营任何中转或后端服务器，**不会**向开发者或任何第三方收集、上传、出售或共享您的个人信息、使用行为分析、崩溃遥测或广告标识符。
2. **直连 Apple iCloud 服务**：您的 Apple 账户凭据、双重认证验证码、备忘录、提醒事项与附件仅在您的 Windows 设备与 Apple 官方 iCloud 服务器之间**直接通信**。
3. **仅在本机存储**：登录会话凭据、离线缓存资料库、附件缓存与待上传队列仅保存在您当前 Windows 用户目录下。密码锁定的备忘录仅在会话内存中解密，明文与密码永不写入磁盘。
4. **本地后台同步与提醒通知**：仅在您于「设置」中开启后，`Floud.Host` 才会在本地后台排空待同步更改、接收推送并调度 Windows 本地到期提醒通知。
5. **最小权限边界**：MSIX 包仅声明 WinUI 3 桌面应用必需的 `runFullTrust` 能力，不申请摄像头、麦克风、位置、通讯录、日历或广域文件访问权限；文件读写仅通过系统原生文件选择器针对您显式选中的文件执行，开机自启默认关闭。
6. **数据清除**：在设置中退出登录会清除本机会话凭据，并可选择同时清除本机缓存的 iCloud 资料库副本；卸载应用将移除安装包。
7. **非隶属声明**：Floud 与 Apple Inc. 无任何隶属、背书或赞助关系。iCloud、Apple Notes 与 Apple Reminders 为 Apple Inc. 的注册商标。

如有隐私相关问题，请通过 https://github.com/JordanQD/Floud/issues 联系。
