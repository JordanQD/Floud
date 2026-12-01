# Floud Roadmap

> Your iCloud, fluently on Windows.

Floud is a native Windows productivity suite providing independent clients for Apple iCloud Notes and Reminders, built with WinUI 3 and Fluent Design.

## Project Scope

- Floud Notes
- Floud Reminders
- Shared application infrastructure
- Native Windows integration

Out of scope:

- iCloud Photos
- iCloud Drive
- Calendar
- Contacts
- Other unrelated iCloud services

## Repositories

- Application: https://github.com/JordanQD/Floud
- Backend SDK: https://github.com/JordanQD/iCloud-Windows-SDK
- Upstream: https://github.com/YashwanthKamireddi/Skykeep

---

## Phase 1 — Windows SDK

Status: Completed

Repository: Skykeep-Windows-SDK

- [x] Analyze upstream Skykeep architecture
- [x] Pin upstream source version
- [x] Build Rust engine for Windows x64
- [x] Generate UniFFI C# bindings
- [x] Resolve C# binding compatibility issues
- [x] Configure GitHub Actions
- [x] Configure native binary caching
- [x] Verify native DLL loading
- [x] Verify C# to Rust invocation
- [x] Upload SDK build artifacts

Deliverable: Precompiled Windows SDK.

---

## Phase 2 — Backend Validation

Status: Completed, based on developer verification

Repository: SDK-related source

- [x] Establish C# backend integration
- [x] Validate iCloud backend functionality

Record the actual verification results and supported API coverage before marking individual advanced capabilities as complete.

Backend verification scope:

- Apple ID authentication
- Two-factor authentication
- Session restoration
- Secure credential storage
- Notes retrieval
- Reminders retrieval
- Synchronization
- Validated write operations
- Error handling

Deliverable: Verified C# backend services.

---

## Phase 2.5 — SDK Separation & Packaging

Status: Local SDK package and consumption verified. Hosted distribution remains unverified.

Repository: Skykeep-Windows-SDK / Floud

- [x] Separate generic backend code from application code
- [x] Migrate reusable C# backend services
- [x] Establish public SDK API
- [x] Encapsulate generated UniFFI bindings
- [x] Package native DLL and managed assemblies
- [x] Configure NuGet packaging
- [x] Verify standalone NuGet consumption
- [x] Update SDK GitHub Actions
- [ ] Verify hosted distribution of the versioned NuGet package
- [x] Establish SDK API documentation
- [ ] Verify account data is excluded from repositories
- [x] Document upstream license obligations
- [x] Replace direct native references in Floud with SDK package references

Deliverable: Skykeep.Windows.SDK 0.1.46 with a local NuGet feed and an Actions artifact workflow. The package provides authentication, read APIs and guarded sync. Real-account revalidation, public write APIs and cross-process account ownership remain open. See [SDK delivery and requirements](SDK-REQUIREMENTS.md).

---

## Phase 3 — Native UI & MVP

Status: Phase 3.1 through 3.3 completed. Phase 3.4 account, read and basic write paths are implemented. Real-account sign-in was verified locally. Real-account session restoration, reads, write round trips and synchronization still need verification.

Repository: Floud

Target: v0.1.0-alpha

### Phase 3.1 — Project Foundation

- [x] Extend the Floud solution with separate x64 WinUI startup projects
- [x] Create Floud.Notes application with its own window, identity and icon
- [x] Create Floud.Reminders application with its own window, identity and icon
- [x] Retain Floud.Core as the application SDK boundary
- [x] Create Floud.UI and share Fluent theme resources and the startup page
- [x] Pin Skykeep.Windows.SDK 0.1.46 and centralize package versions
- [x] Establish CommunityToolkit.Mvvm and localized startup strings
- [x] Build the solution and each startup project separately in Release x64
- [x] Verify independent startup and native SDK loading in both application windows

Verified 2026-11-30 on Windows x64. All three builds completed with zero warnings and zero errors. Each app opened a responsive window under its own development package identity and displayed the native Skykeep engine version 0.1.46. Both windows also ran concurrently with separate taskbar buttons. Both deployed native DLLs matched the Phase 2.5 artifact by SHA-256. Startup does not open the account profile. Windows theme variants, release signing and installation, real-account integration and safe shared-profile access remain future work.

### Phase 3.2 — Floud Notes UI

- [x] Native TitleBar with navigation toggle and back button
- [x] Three-pane layout with a flat NavigationView and footer actions
- [x] Native ListView with images, pinned groups, dates, excerpts and lock state
- [x] Live local search and a text reader with a locked state
- [x] Basic plain-text draft editor with save and cancel
- [x] Native context menus for pin, move, trash and restore
- [x] Folder creation, rename and empty-folder removal
- [x] Responsive drawer and narrow list-to-reader flow
- [x] Loading, load-error, empty-folder and no-results states
- [x] Explicit preview mode with isolated sample data
- [x] Search-row new-note button and native preview appearance settings

Verified 2026-11-30 with a Release x64 solution build with zero warnings and errors, and Windows Sandbox UI Automation. Tested folder navigation, filtering, empty and locked states, draft creation, edit and cancel, note pin, move, trash and restore, and folder management. Tested wide, medium and narrow layouts at 200% DPI, including the title-bar toggle, footer actions and native back navigation. See the [development rules](../AGENTS.md) and [preview launch command](../README.md#应用界面预览).

The preview stores changes only in the active window. Ordinary launch shows the disconnected state. Live accounts, safe cloud writes and real synchronization are Phase 3.4 work. Theme variants and broader accessibility checks remain in Phase 3.5.

### Phase 3.3 — Floud Reminders UI

- [x] Native TitleBar with pane toggle and a responsive two-pane NavigationView
- [x] Today, Scheduled, All, Flagged and Completed views with preview counts
- [x] User-created lists, colors and empty-list removal
- [x] Search, task list and completion controls
- [x] Bottom quick-add field with Enter and button actions
- [x] On-demand reminder details with date, time, priority, flag and list selection
- [x] Native context menus, footer settings and preview appearance
- [x] Loading, load-error, empty-list and no-results states
- [x] Explicit preview mode with isolated sample data

Verified 2026-11-30 with a Release x64 solution build with zero warnings and errors. Windows Sandbox UI Automation covered smart navigation, search and empty states, quick add, completion and reopening, date and time selection, detail edits and flag actions, list creation, color selection, rename and empty-list deletion, dark appearance and narrow navigation.

Preview edits are held in memory. The shared iCloud connection flow and the live SDK read paths are tracked in Phase 3.4.

### Phase 3.4 — Account & Data Integration

- [x] Shared welcome, sign-in and account settings UI
- [x] Reuse one OOBE window across both app launchers and preserve the current sign-in step
- [x] Connect trusted-device and SMS verification, saved-session restoration and Advanced Data Protection approval to the SDK
- [x] Keep trusted-device code entry available even when the SDK reports zero devices for a code challenge
- [x] Connect read-only Notes folders, list, search and detail to the SDK
- [x] Connect read-only Reminders smart views, counts, user lists and task detail to the SDK
- [x] Connect manual synchronization, pending changes, sync status and network error paths
- [x] Implement exclusive access to the shared profile for Notes and Reminders
- [x] Verify sign-in and two-factor verification with a real account locally (confirmed by the user)
- [ ] Verify session restoration, iCloud reads and synchronization with a real account locally
- [x] Reference the SDK build that exposes basic write APIs
- [x] Connect basic Notes and Reminders edits to the SDK and expose explicit upload via manual sync
- [ ] Verify basic CRUD and upload against dedicated iCloud test data

The Release x64 solution builds with zero warnings and errors. Both apps started independently in Windows Sandbox. UI Automation verified the welcome page, the blank sign-in form, empty-field validation, the profile-in-use message in the other app, and profile handoff after Back and window close. The test initialized Skykeep against an empty sandbox profile. Both apps also started in `--preview` and displayed their sample lists.

The shared OOBE follow-up was verified in both launch orders. Starting the second application reused the existing onboarding window. The sign-in step and form validation state were preserved. Closing onboarding allowed the other application to start it, and both preview modes skipped onboarding.

On clean Windows, the Skykeep native engine requires the Visual C++ v14 x64 Redistributable. The final Sandbox run used the installed Microsoft-signed runtime. The MSIX manifests use a path-specific exclusion for the shared profile, which requires Windows 11. See the [local setup](../README.md#本地构建和启动).

Skykeep.Windows.SDK 0.1.46-write.1 exposes basic writes in addition to reads and synchronization. Both apps consume the package downloaded from the SDK workflow. Notes saves only eligible plain-text content and supports moving items to Recently Deleted. Reminders supports creating and updating tasks, completion and deletion. Folder and list management uses the corresponding SDK operations, and deletion is gated by the cached container being empty. See [SDK requirements](SDK-REQUIREMENTS.md) for outstanding capabilities and validation. [Verified SDK build](https://github.com/JordanQD/iCloud-Windows-SDK/actions/runs/46560925419)

The Release x64 write integration builds with zero warnings or errors. The offline fixture verified local Notes and Reminders writes through Floud.Core, stale note edit rejection, nonempty container deletion guards, queued changes and SQLite integrity. The fixture used a temporary profile and synthetic records. Sandbox previews verified note creation, editing and trash, and reminder creation, editing, completion, reopening and deletion. Cloud folder/list mutations and upload require real-account verification.

### Phase 3.5 — MVP Stabilization

- [ ] Light theme
- [ ] Dark theme
- [ ] System theme
- [ ] DPI scaling
- [ ] Responsive window layout
- [ ] Keyboard navigation
- [ ] Accessibility
- [ ] Application lifecycle handling
- [ ] Data integrity verification
- [ ] Independent application startup verification
- [ ] SDK requirements documentation

Deliverable: Two independently runnable WinUI 3 applications with verified basic iCloud functionality.

---

## Phase 4 — Feature Completeness

Status: Planned

Repositories: Floud / Skykeep-Windows-SDK

Target: v0.2–v0.5

### Phase 4.1 — Notes Editing

- [ ] Rich text display fidelity
- [ ] Headings and paragraph styles
- [ ] Bold, italic and other supported emphasis
- [ ] Bulleted and numbered lists
- [ ] Interactive checklists
- [ ] Safe rich text editing
- [ ] Hyperlinks
- [ ] Tables
- [ ] Images and attachments
- [ ] Locked note support
- [ ] Recently Deleted management
- [ ] Shared note behavior
- [ ] Undo and redo
- [ ] Safe content round-trip verification

### Phase 4.2 — Advanced Reminders

- [ ] Subtasks
- [ ] Tags
- [ ] Repeating reminders
- [ ] Advanced recurrence rules
- [ ] Sections and groups
- [ ] Attachments
- [ ] Advanced scheduling
- [ ] List sharing behavior
- [ ] Custom smart lists where supported
- [ ] Additional reminder metadata
- [ ] Location-based feature feasibility assessment

### Phase 4.3 — Data Reliability

- [ ] Offline editing
- [ ] Pending operation management
- [ ] Synchronization retry
- [ ] Conflict handling
- [ ] Cross-device synchronization verification
- [ ] Large library performance
- [ ] Recovery from interrupted synchronization

### Phase 4.4 — SDK Expansion

- [ ] Identify missing public SDK APIs
- [ ] Analyze upstream implementation availability
- [ ] Extend native API only where necessary
- [ ] Update C# SDK public interfaces
- [ ] Publish versioned SDK packages
- [ ] Update Floud package references
- [ ] Verify data compatibility after SDK updates

Advanced features are subject to actual iCloud protocol and SDK support. Unsupported features must not be presented as completed.

Deliverable: Feature-complete clients within the verified capabilities of the backend.

---

## Phase 5 — Windows Integration

Status: Planned

Repository: Floud

Target: v0.6–v0.9 Beta

### Phase 5.1 — Floud Host

- [ ] Design shared backend process
- [ ] Establish single backend ownership
- [ ] Introduce IPC service contracts
- [ ] Implement secure Named Pipe communication
- [ ] Restrict IPC access to authorized local users
- [ ] Centralize account session management
- [ ] Centralize data access
- [ ] Centralize synchronization queue management
- [ ] Coordinate multiple application instances
- [ ] Handle process lifecycle and recovery

If safe simultaneous use of both apps requires a shared backend process earlier, move the minimum required Host implementation into Phase 3.

### Phase 5.2 — Background Synchronization

- [ ] Automatic synchronization
- [ ] Incremental synchronization scheduling
- [ ] Network availability handling
- [ ] Exponential retry strategy
- [ ] Power and sleep state handling
- [ ] Resume synchronization
- [ ] Optional startup behavior
- [ ] Background process resource management

### Phase 5.3 — Windows Notifications

- [ ] Local reminder scheduling
- [ ] Windows App Notifications
- [ ] Notification activation
- [ ] Open reminder from notification
- [ ] Complete reminder from notification
- [ ] Snooze
- [ ] Notification preferences
- [ ] Duplicate notification prevention
- [ ] Time zone and daylight saving handling

### Phase 5.4 — Native Productivity Features

- [ ] Jump Lists where useful
- [ ] Deep links
- [ ] Keyboard shortcuts
- [ ] Optional system tray integration
- [ ] Multi-window support where useful
- [ ] Drag and drop
- [ ] Windows clipboard integration
- [ ] File associations where appropriate

Deliverable: Integrated native Windows productivity experience.

---

## Phase 6 — Distribution & Release

Status: Planned

Repositories: Floud / Skykeep-Windows-SDK

Target: v1.0.0

### Phase 6.1 — Application Packaging

- [ ] Independent Floud Notes package
- [ ] Independent Floud Reminders package
- [ ] Shared Host installation strategy
- [ ] Independent installation and uninstallation
- [ ] MSIX or appropriate installer configuration
- [ ] Application identity
- [ ] Code signing strategy
- [ ] Installation and upgrade validation

### Phase 6.2 — Branding & Localization

- [ ] Final Fluent application icons
- [ ] Required Windows icon sizes
- [ ] Consistent application branding
- [ ] English localization
- [ ] Simplified Chinese localization
- [ ] Accessibility review
- [ ] Application screenshots
- [ ] User-facing documentation

### Phase 6.3 — Release Engineering

- [ ] Application GitHub Actions
- [ ] Versioned releases
- [ ] SDK dependency version locking
- [ ] Release notes
- [ ] Distribution checksums
- [ ] Application update mechanism
- [ ] Upgrade and migration strategy
- [ ] Rollback considerations
- [ ] Data retention during uninstall

### Phase 6.4 — Security & Compliance

- [ ] Credential storage review
- [ ] IPC security review
- [ ] Sensitive logging review
- [ ] Private user data exclusion
- [ ] Dependency license review
- [ ] GPL-3.0 compliance
- [ ] Corresponding source distribution
- [ ] Third-party notices
- [ ] Non-affiliation disclaimer
- [ ] Final stability validation

Deliverable: Floud v1.0.0.

---

## Versioning

The application and SDK use independent version schemes.

Example:

- Skykeep upstream: 0.1.46
- Skykeep Windows SDK: 0.1.46-write.1
- Floud: 0.1.0-alpha

SDK versions must be explicitly pinned in Floud.

Do not automatically upgrade native dependencies without compatibility verification.

## Development Principles

- Native Windows experience first.
- Prefer official WinUI controls and APIs.
- Maintain clear repository boundaries.
- Reuse the existing backend.
- Never sacrifice data integrity for feature completeness.
- No local Rust toolchain required for application development.
- Keep Notes and Reminders independently usable.
- Use minimal, relevant verification for each change.
- Do not mark unverified features as completed.
- Maintain compatibility with the actual supported SDK capabilities.

## Definition of Done

A phase is completed only when:

- Its required deliverables exist.
- Relevant builds succeed.
- Required functionality has been verified.
- Known limitations are documented.
- No unresolved data integrity or security blocker remains.
- The roadmap reflects actual implementation status.
