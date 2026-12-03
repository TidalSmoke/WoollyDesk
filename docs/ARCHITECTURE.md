# WoollyDesk 架构说明（V0.10）

## 1. 设计目标

1. **唯一写入入口**：任何真实图标修改都必须经过 `IIconEngine` 的 Windows 实现。
2. **失败安全**：任何一步失败都不能破坏用户原始文件；最坏情况留下可恢复事务。
3. **可恢复性独立**：快照与事务日志不依赖 SQLite，数据库损坏不阻断恢复。
4. **可扩展**：AI、季节主题、托盘等后续能力在应用层组合，不改变安全引擎。

## 2. 分层与依赖

```
┌──────────────────────────────┐
│ WoollyDesk.App (WPF/MVVM)    │  视图、ViewModel、DI 组合根
└──────────────┬───────────────┘
               │
┌──────────────▼───────────────┐
│ WoollyDesk.Application       │  用例编排：应用主题、撤销、启动恢复
└──────────────┬───────────────┘
               │
┌──────────────▼───────────────┐        ┌────────────────────────────┐
│ WoollyDesk.Domain            │◄───────│ WoollyDesk.Infrastructure   │
│ 模型 / 分类 / 安全规则 / 接口 │        │ SQLite、快照、日志、主题资产 │
└──────────────▲───────────────┘        └────────────────────────────┘
               │
┌──────────────┴───────────────┐
│ WoollyDesk.Windows           │  Shell API、扫描、desktop.ini 引擎
└──────────────────────────────┘
```

依赖方向：

- `Domain` 不依赖任何其他项目，不含文件系统写入。
- `Application` 只依赖 `Domain`，通过接口调用能力。
- `Infrastructure` 与 `Windows` 都只依赖 `Domain`，互不引用。
- `App` 是唯一组合根，负责注册实现。
- 界面层与未来的 AI 模块**没有**文件系统写权限；只调用 `Application` / `IIconEngine`。

## 3. 项目职责

| 项目 | 职责 | 关键类型 |
| --- | --- | --- |
| Domain | 分类 ID、文件夹投影、分类映射、快照/事务模型、路径安全规则、端口接口 | `CategoryCatalog`、`PathSafety`、`IconSnapshot`、`IconTransaction`、`IIconEngine` |
| Application | 桌面会话、分类持久化、主题解析、批量应用、历史查询、启动恢复、AI 匹配编排、季节调度、更新检查编排 | `DesktopSession`、`IconApplicationService`、`HistoryService`、`AiMatchingService`、`SeasonThemeService`、`UpdateCheckService` |
| Infrastructure | SQLite（事务/文件夹/分类/设置/AI 配置）、快照日志、主题资产、ICO/PNG 校验、ZIP 导入/移除、AI 客户端、DPAPI 凭据、GitHub Releases 客户端、Creator 图像处理/草稿/主题打包 | `SqliteIconTransactionRepository`、`FileSystemSnapshotStore`、`SecureZipThemeInstaller`、`AiProviderClient`、`DpapiCredentialStore`、`GitHubReleaseFeed`、`IconQualityAnalyzer`、`ImageNormalizer`、`MultiSizeIcoEncoder`、`CreatorThemePackager` |
| Windows | Known Folder、只读扫描、目录身份、desktop.ini 编解码、原子写入、Shell 通知、开机启动注册表、桌面视图图标大小 | `WindowsDesktopScanner`、`WindowsIconEngine`、`RegistryAutoStartService`、`WindowsDesktopIconSizeService` |
| App | 马卡龙 WPF 外壳、七个页面、托盘/运行机制、组合根 | `MainViewModel`、`AiMatchViewModel`、`SeasonSettingsViewModel`、`RuntimeController` |

## 4. 关键流程

### 4.1 扫描（只读）

```
KnownFolderDesktopPathProvider
  → SHGetKnownFolderPath(FOLDERID_Desktop)
  → Directory.EnumerateDirectories(第一层)
  → WindowsFolderInspector.Probe（属性 / 重解析点 / 卷序列号 + 文件索引）
  → DesktopIniReader.Read（只读解析现有图标，拒绝不支持的编码）
  → ScanResult
```

扫描不创建、不写入、不修改任何文件。

### 4.2 应用图标

```
IconApplicationService（主题分类 → ICO 绝对路径）
  → WindowsIconEngine.ApplyManyAsync
      1. 逐项校验：本地绝对路径、操作范围、存在性、重解析点、身份、ICO 头
      2. 读取当前 desktop.ini，构造新文档，计算 plannedHash
      3. 保存快照（独立目录）
      4. 写事务日志（独立目录）+ SQLite 镜像   ← 必须先于真实修改
      5. Prepared → Applying
      6. 逐项：重新校验身份与 desktop.ini 哈希 → 原子替换 → 文件夹 ReadOnly
         → SHChangeNotify → 记录 Applied
      7. 汇总状态：Applied / RolledBack / RecoveryRequired
```

### 4.3 更新检查（只读）

```
UpdateCheckService
  → IUpdateFeed.GetLatestAsync（GitHubReleaseFeed）
  → https://api.github.com/repos/TidalSmoke/WoollyDesk/releases/latest
  → 跳过 draft / prerelease
  → 解析 tag、发布页、setup.exe 资产、发布时间
  → AppVersion 比较当前程序集版本
  → UpdateCheckResult（UpToDate / UpdateAvailable / Failed）
```

- 15 秒超时；异常只记录日志并返回失败，不影响启动。
- 不下载、不安装、不写 `desktop.ini`；发布页与安装包链接仅允许 `https://github.com/...`。
- 启动检查结果每个新版本只提示一次；偏好存入 `app_settings`。

### 4.4 撤销 / 恢复

- `RestoreTransactionAsync`：读取原事务每个条目的**操作前快照**，逐项恢复。
- `RestoreSnapshotAsync`：恢复单个快照。
- 恢复前捕获“恢复前状态”为新快照，因此恢复本身也可再撤销。
- 冲突判定：当前 `desktop.ini` 既不是原始状态、也不是程序写入结果 → 视为外部修改，安全终止。
- 原文件不存在时，仅当当前内容哈希等于程序计划写入哈希才允许删除。

### 4.5 启动恢复

```
TransactionRecoveryService
  → IIconTransactionRepository.GetRecoverableAsync()
      （独立 Journal 为主，SQLite 为辅）
  → 对每个未完成事务：RollingBack
  → 逐项按快照恢复；已处于原始状态则跳过
  → 全部成功：RolledBack；任一项冲突：RecoveryRequired
```

恢复同样经过 `IIconEngine`，因此同样受身份、路径、范围、冲突校验保护。

### 4.6 V0.2 界面与业务编排

**UI 结构**

```
MainWindow（侧边栏 + 页面宿主）
  ├─ OverviewView / OverviewViewModel
  ├─ DesktopView  / DesktopViewModel    ← 分类选择、选择集、应用
  ├─ ThemeCenterView / ThemeCenterViewModel
  ├─ PreviewView  / PreviewViewModel    ← 纯模拟，不写桌面
  ├─ HistoryView  / HistoryViewModel    ← 三种恢复操作
  └─ SettingsView / SettingsViewModel
```

- `MainViewModel` 只负责导航与页头；`NavigationService` 让页面按 key 跳转，避免互相引用。
- `DesktopSession` 是六个页面共享的会话状态：扫描结果、人工分类、当前主题、主题图标路径。
- `DesktopViewModel` 的每一行是 `FolderItemViewModel`；分类下拉框变更即持久化，并刷新该行主题图标预览。
- `PreviewViewModel` 直接读取 `IThemeRepository` 解析所选主题的图标，**不改变当前主题**；只有明确的“使用所选主题”才写入设置。
- `HistoryViewModel` 通过 `HistoryService` 读取事务与前后快照；三种恢复操作分别调用：
  - `RestoreTransactionAsync`（整笔撤销）
  - `RestoreSnapshotAsync`（条目原始配置）
  - `ResetToWindowsDefaultAsync`（移除图标键，保留其他 desktop.ini 设置）

**分类持久化**

```
用户选择分类
  → DesktopSession.SetCategoryAsync
      → IFolderMetadataRepository.SetCategoryAsync（SQLite）
      → 更新会话中的 DesktopFolderState 与主题图标路径
      → 界面刷新
```

扫描时按路径 upsert `folders` 表，FolderId 保持不变；分类映射按 FolderId 关联，因此重扫、重启后仍然有效。

**主题切换**

```
主题中心 / 桌面管理 / 预览“使用此主题”
  → DesktopSession.SetCurrentThemeAsync
      → 写入 app_settings.current_theme_id
      → 重新解析 10 个分类的 ICO 路径
      → 重建文件夹状态（仅界面，不写桌面）
```

主题切换本身不修改任何 `desktop.ini`；用户仍需点击应用。

**安全移除主题**

```
ThemeCenterViewModel.RemoveTheme
  → FileSystemThemeRemovalService
      1. 拒绝内置主题
      2. 只读扫描桌面，检查是否有 IconResource 位于该主题目录
      3. 有引用 → 拒绝并列出文件夹
      4. 无引用 → 移动到 %LOCALAPPDATA%\WoollyDesk\RemovedThemes\<id>-<version>-<timestamp>
```

**预览**

- 图标由 `IconPreviewService` 从 ICO 选择最接近目标尺寸的图层，PNG 直接解码；结果冻结缓存。
- 背景、壁纸、尺寸、整套主题均为内存渲染，不接触真实桌面或 `desktop.ini`。

**开发沙箱**

Debug 构建可通过 `WOLLYDESK_DESKTOP_OVERRIDE` / `WOLLYDESK_DATA_OVERRIDE` 指向隔离目录，用于 UI 验收；Release 构建不包含该分支。

### 4.7 AI 智能匹配（V0.3）

```
桌面文件夹（仅可访问项，排除已人工确认）
  → LocalCategoryRuleEngine（关键词 / 别名 / 同名已确认映射）
       ├─ 可靠命中 → 建议（Rule / UserHistory）
       └─ 未命中 → 交给 AI
  → AiMatchingService
       ├─ 读取启用配置 + DPAPI 中的 API Key
       ├─ 按批次（30 个/批）+ 并发上限发送
       │     AiProviderClient：OpenAI 兼容 / Ollama
       │     只发送 folder_id + 文件夹名称 + 分类描述
       ├─ AiJsonParser 严格校验 folder_id / category / confidence / reason
       └─ 失败 → 保留本地建议 + 错误消息
  → UI 建议列表 → 人工接受 / 忽略 / 手动调整 / 全部接受
       → DesktopSession.SetCategoryAsync（仅写分类，不写桌面）
```

- 建议结果不持久化为“已应用”；只有人工接受才写入分类映射。
- AI 调用失败、超时、认证失败或返回非法数据时，界面仍可用本地规则与人工选择。
- API Key 通过 `ICredentialStore`（DPAPI）保存；配置表只保存地址、模型、超时、并发。

### 4.8 季节与节日主题（V0.4）

```
SeasonThemeService.Evaluate(today)
  → 读规则 / 节日 / 模式 / 暂停 / 手动锁定
  → 优先级：手动锁定 > 节日 > 季节 > 当前不变
  → 目标主题未安装 → TargetMissing，保持当前
  → CheckStartup：
       已符合 → 无动作
       模式 Off / 暂停 → 无动作
       模式 Auto → 自动切换并应用到已匹配文件夹
       模式 Remind → 启动时询问；同日不重复提醒
  → ApplyAsync：
       DesktopSession.SetCurrentTheme
       → DesktopSession.ApplyAsync（统一事务引擎）
       → 重新扫描刷新状态
```

季节切换只应用“已匹配分类”的文件夹；未匹配文件夹保持原样。

### 4.9 桌面图标大小（V0.7）

```
WPF UI（STA）
  → DesktopIconSizeManager（范围校验、原值/应用值持久化）
  → IDesktopIconSizeService
  → WindowsDesktopIconSizeService
       → IShellWindows.FindWindowSW(CSIDL_DESKTOP, SWC_DESKTOP)
       → IServiceProvider.QueryService(SID_STopLevelBrowser)
       → IShellBrowser.QueryActiveShellView
       → IFolderView2.SetViewModeAndIconSize(FVM_ICON, pixels)
```

- 只调整 Explorer 桌面视图，不写注册表、不重启 Explorer。
- 首次应用保存原值；恢复前检查当前值是否等于最近应用值，外部修改则冲突终止。
- 不支持按文件夹设置图标大小；这是 Windows 桌面视图的全局限制。

### 4.10 历史查询与分页（V0.8）

```
HistoryViewModel（类型/状态筛选、关键词、页码）
  → TransactionQuery
  → HistoryService.GetPageAsync
  → IIconTransactionRepository.QueryAsync
       → SQLite 参数化 WHERE + COUNT + LIMIT/OFFSET
       → 数据库不可读时：事务日志内存筛选，语义一致
```

- 只读查询，不进入写入事务或恢复流程。
- LIKE 的 `%`、`_`、`\` 转义；limit 1–200，offset 非负。
- 搜索结果包含文件夹路径或事务备注，大小写不敏感。

### 4.11 Creator Studio（V0.9 / V0.10）

```
CreatorStudioViewModel
  → CreatorStudioService（导入/质量检测/标准化/草稿/导出/安装编排）
       → ICreatorImageService（Infrastructure/Imaging，CPU 线程池）
            IconQualityAnalyzer → ImageNormalizer → AlphaEdgeProcessor
            → CreatorMaskCodec（Gray8 蒙版读写与 alpha 合成）
            → MultiSizeIcoEncoder
       → ICreatorDraftStore（CreatorDrafts/<draftId>/draft.json + Sources/Processed）
       → CreatorEditOptions（留白/缩放/偏移/边缘强度，非破坏性重处理）
       → CreatorDraft.Clone（撤销/重做内存快照）
       → ICreatorThemePackager（Staging → theme.json + ico/png/previews → ZIP）
       → IThemeInstaller（现有 SecureZipThemeInstaller，重新校验并安装）
  → PersonalIconLibraryService（收藏/复用/归档）
       → IPersonalIconLibraryStore（IconLibrary/<iconId>/icon.{json,png,ico}）
  → ICustomCategoryStore（Data/custom-categories.json，启动时载入 CategoryCatalog）
```

- 图像解码/编码使用 WPF `BitmapDecoder`/`PngBitmapEncoder`，不引入第三方图像库。
- 标准化与缩放使用预乘 alpha；输出 1024×1024 透明 PNG。
- `AlphaEdgeProcessor` 只清理与透明背景相连的低 alpha 白/黑边缘，不全局删除白色主体。
- 参数化重处理从草稿 `Sources` 重新生成带唯一文件名的 PNG/ICO，旧处理结果保留，支持撤销/重做。
- 手绘画笔保存不可变底图与 Gray8 蒙版：擦除/恢复只改蒙版；应用时生成新的 PNG/ICO，旧输出保留。
- `CategoryId` 是字符串 key 的强类型值，内置 10 个分类与最多 32 个用户自定义分类走同一解析、持久化与主题映射路径。
- 主题 Schema 1.1 可选 `category_names` 携带自定义分类显示名；无该字段的 1.0 主题继续按本地分类目录读取。
- 个人图标库是独立副本，不与草稿或正式主题共享文件；移除时移动到 `RemovedIconLibrary` 归档。
- ICO 七层均为真实 PNG 图层；编码后调用 `IcoValidator`。
- 草稿、图标库与正式主题分离；支持从已安装主题复制草稿，原主题版本不覆盖。
- 创作、收藏、画笔、预览与草稿保存均不调用 `WindowsIconEngine`，不触碰真实桌面。

### 4.12 运行机制（V0.5）

- `RuntimeController`（App 层）负责托盘、开机启动、关闭行为与 30 分钟低频检查。
- 托盘使用 `NotifyIcon`；菜单：打开主界面、切换主题、暂停季节主题、退出。
- 开机启动只写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，仅用户显式开启。
- 单实例通过命名互斥量；系统注销/关机时 `PrepareForExit` 释放托盘。
- 关闭窗口：托盘已启用 → 隐藏；未启用 → 退出。托盘“退出”调用 Application.Shutdown。

## 5. 事务状态机

```
Prepared ──► Applying ──► Applied
                 │
                 ├──► RollingBack ──► RolledBack
                 └──► RecoveryRequired（无法安全自动处理）
```

- 事务与快照在 `Prepared` 阶段写入磁盘之后才允许修改文件。
- `RecoveryRequired` 表示存在外部变化或自动回滚失败，必须人工确认，绝不盲目覆盖。

## 6. 快照内容

| 字段 | 用途 |
| --- | --- |
| `FolderPath` / `Identity` | 路径 + 卷序列号/文件索引，防止扫描后路径被替换 |
| `DesktopIniExisted` | 判断恢复时是“还原”还是“删除” |
| `OriginalDesktopIniBytes` / `OriginalDesktopIniHash` | 原始字节与哈希（.bin + JSON） |
| `DesktopIniAttributes` / `FolderAttributes` | 精确还原文件与文件夹属性 |
| `OriginalIconPath` / `OriginalIconIndex` | 历史展示与冲突判断 |
| `PlannedDesktopIniHash` / `PlannedRemoveDesktopIni` | 写入前即可确定“程序结果状态”，用于崩溃后被外部修改的区分 |
| `CapturedAtUtc` | 审计 |

## 7. 存储布局

```
%LOCALAPPDATA%\WoollyDesk\
  Data\woollydesk.db            SQLite 可查询镜像（可重建）
  Data\custom-categories.json   用户自定义分类（最多 32 个）
  Snapshots\<id>.json/.bin      原始状态快照（独立恢复数据）
  Journal\<txId>.json           每事务完整状态（权威日志）
  Themes\<themeId>\<version>\   不可变主题资产
  CreatorDrafts\<draftId>\      创作草稿（Sources/Processed/draft.json）
  IconLibrary\<iconId>\         个人图标库独立副本（icon.json/png/ico）
  RemovedIconLibrary\           已移除图标库条目归档
  RemovedThemes\                已移除主题归档（不删除）
  Secrets\                      DPAPI 加密的 AI API Key
  Staging\                      导入暂存（导入结束清理）
  Logs\                         运行日志
```

SQLite 中的业务表：

| 表 | 用途 |
| --- | --- |
| `icon_transactions` / `icon_transaction_items` | 事务与逐项状态 |
| `folders` | 桌面文件夹记录（FolderId、路径、身份、扫描时间） |
| `folder_category_mappings` | 人工/规则/AI 分类映射与确认状态 |
| `app_settings` | 当前主题、上次扫描时间等 |
| `themes` / `theme_icons` / `season_rules` / `ai_provider_configs` | 后续阶段预留 |

- 快照与日志均使用“临时文件 + 替换”写入，避免半截 JSON。
- 图标资源只存在于 `Themes` 持久化目录，不依赖可清理缓存。
- 数据库、快照、日志、主题资源分开管理。

## 8. 安全不变量

1. 不移动、不删除、不重命名用户文件夹。
2. 不写入、不删除、不修改文件夹内的用户文件。
3. 不递归删除（恢复只删除单个 `desktop.ini`；暂存清理仅限应用私有目录）。
4. 不修改 ACL、不接管权限。
5. 不覆盖外部修改：哈希不匹配即冲突终止。
6. 不操作重解析点、UNC、范围外路径。
7. 不执行全局图标缓存清理。

## 9. 扩展点（后续阶段）

| 能力 | 接入点 | 现状 |
| --- | --- | --- |
| 本地规则 + AI 匹配 | `LocalCategoryRuleEngine` + `AiMatchingService` + 四种服务商配置 | ✅ 已实现 |
| 季节/节日主题 | `SeasonThemeService` + 设置 UI + 启动/定时检查 | ✅ 已实现 |
| 托盘 / 开机启动 | `RuntimeController` + HKCU Run | ✅ 已实现 |
| 主题导入增强 | 复用 `IThemeInstaller`，增加进度与撤销导入 | 基础导入已可用 |
| 安装包 | Inno Setup，只安装程序与资源，不触碰用户桌面 | ✅ 已构建（未签名） |

## 10. 设计取舍

- **为什么日志独立于 SQLite**：需求要求数据库损坏不影响恢复。日志是权威来源，SQLite 只是索引。
- **为什么在引擎内编排事务**：避免任何上层遗漏“先记录后修改”的顺序。
- **为什么快照记录计划哈希**：崩溃窗口内无法再计算“程序结果”，必须在写入前确定，才能区分外部修改。
- **为什么拒绝未知编码而非猜测**：错误猜测会破坏用户的 `desktop.ini` 其他配置；拒绝修改是安全行为。
- **为什么设置文件夹 ReadOnly**：Windows Explorer 仅在文件夹带 ReadOnly 属性时可靠应用自定义图标；该属性被快照记录并可精确恢复。