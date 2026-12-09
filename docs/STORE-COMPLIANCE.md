# Floud · Microsoft Store 合规与上架指南

本文档梳理将 **Floud（统一单包 MSIX：包含 Floud Notes、Floud Reminders 与 Floud.Host）** 分发到 **GitHub Releases 侧载** 与 **Microsoft Store** 时的技术、法律与政策合规要点。

---

## 1. 架构合规：统一单包 MSIX（已完成）

- **单一安装包**：`src/Floud/Floud.csproj` 将 `Floud Notes`、`Floud Reminders` 与 `Floud.Host` 打包进同一个 MSIX（`Identity Name="Floud"`），通过 `<Applications>` 中的两个独立 `<Application>` 入口在开始菜单与任务栏分别呈现独立图标与窗口，并用 `<uap3:VisualElements VisualGroup="Floud" />` 归组。
- **已移除高风险受限权限 `unvirtualizedResources`**：此前拆分为两个独立 MSIX 时为了共享 `%LOCALAPPDATA%\Floud` 不得不声明 `unvirtualizedResources`（该权限在 Microsoft Store 审核中属于受限能力，极易触发额外审核或拒审）。合并为单一 MSIX 包后，Notes、Reminders 与 Host 天然共享同一个包的 `LocalCache` / `LocalFolder`，Manifest 中**仅保留 WinUI 3 标准的 `runFullTrust`**。
- **开机自启合规**：`desktop:Extension Category="windows.startupTask"` 默认 `Enabled="false"`，严格遵循 Microsoft Store「开机自启必须由用户主动勾选」的政策。

---

## 2. 开源许可证合规（重点风险提示：GPL-3.0）

Floud 底层依赖 **Skykeep（GPL-3.0）**。在分发时需区分两种渠道的合规边界：

| 渠道 | 合规状态 | 说明与建议 |
| :--- | :--- | :--- |
| **GitHub Releases（签名 MSIX / 侧载 / Winget）** | ✅ 完全合规 | 公开对应版本的 `Floud` 与 `iCloud-Windows-SDK` 源码、随包附带 `THIRD-PARTY-NOTICES.md` 与 GPL-3.0 协议即可。 |
| **Microsoft Store（MSIX 托管分发）** | ⚠️ 需注意协议冲突 | 1. **Microsoft Store App Developer Agreement** 中存在关于 "Excluded License"（含 GPL/LGPL/AGPL）的条款；历史上虽有大量 GPL-3.0 桌面应用（如 GIMP、Inkscape、Krita、VLC）通过 Store 分发，但需确认：**使用自定义开源许可证条款**（不要选默认 SALT）、**禁止开启 Store DRM/付费加密**（保持免费无 DRM）、**在应用内「关于」与商店描述中明确链接对应源码仓库**。<br>2. **若希望彻底规避 MSIX 重签名与 Store 协议的 GPL 争议**：也可通过 Microsoft Store 的 **Win32 EXE/MSI 外部托管通道（或 Winget 社区源）** 提交，由 GitHub Releases 托管官方开源包。 |

---

## 3. 商标与非隶属声明（Apple Inc.）

根据 Microsoft Store 政策 **10.1.3（避免误导与商标侵权）**：
- **应用名称**：使用独立品牌名 **Floud**（副标题可写 "Third-party client for iCloud Notes & Reminders" / "第三方 iCloud 备忘录与提醒事项客户端"），切勿将主名设为 "Apple Notes" / "iCloud Notes"。
- **应用图标**：使用 Floud 原创 Fluent Design 图标，不得复用 Apple 官方图标素材。
- **非隶属声明**：已在应用内「设置 → 关于」卡片及 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) 中明确声明与 Apple Inc. 无隶属、背书或赞助关系；提交商店描述时须同步写入。

---

## 4. 隐私政策与账号审核（Microsoft Store 政策 10.5.1 & 10.1.2）

- **隐私政策链接（必填）**：Partner Center 提审时填写 `https://github.com/JordanQD/Floud/blob/main/PRIVACY.md`（已内置中英文完整隐私政策，说明零遥测、无中转服务器、直连 Apple iCloud、本地缓存与退出清除机制）。
- **审核演示账号 / 预览模式（必填）**：Microsoft Store 审核团队必须能够测试应用核心功能。由于 iCloud 登录涉及 Apple ID 双重认证（2FA），提审备注（Notes for certification）中应：
  1. 说明 `runFullTrust` 用途（原生 WinUI 3 桌面应用 + 本地 `Floud.Host` 后台同步与闹钟通知）；
  2. 提供 `--preview` 演示模式说明（或专用测试账户说明），确保审核人员可无障碍验证界面与核心交互。

---

## 5. 上架前技术检查清单（Partner Center & WACK）

1. **Partner Center 身份同步**：在 Partner Center 注册应用后，将 `src/Floud/Package.appxmanifest` 中的 `Identity.Name`、`Identity.Publisher`、`Properties.PublisherDisplayName` 替换为 Partner Center 分配的正式值。
2. **生成无签名商店包**：
   ```powershell
   pwsh -NoProfile -File scripts/package-msix.ps1 -StoreUpload
   ```
   （Partner Center 上传包不需要本地签名，微软上架时会自动签名。）
3. **运行 Windows App Certification Kit (WACK)**：在本地用 WACK 对生成的 `.msix` 跑完完整套件测试，确认无失败项。
4. **本地化与截图**：准备简体中文（`zh-CN`）与英文（`en-US`）商店描述、至少 3–4 张 16:9 高清桌面截图（备忘录编辑、提醒事项列表与详情、原生设置页、深浅色模式）。
