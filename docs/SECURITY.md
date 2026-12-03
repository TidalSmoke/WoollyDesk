# 安全机制与 P0 约束对照（V0.10）

文件安全优先于任何业务需求。本文件逐条对应任务书第 5 节的 20 条 P0 约束，说明实现位置与验证方式。

## 0. 信任边界

| 输入 | 信任级别 | 处理 |
| --- | --- | --- |
| 文件夹名称 | 不可信 | 仅作为数据展示；不参与命令拼接 |
| `desktop.ini` 内容 | 不可信 | 只解析 INI 键值；不支持编码时拒绝修改 |
| 主题 ZIP | 不可信 | 路径穿越/绝对路径/符号链接/超大文件整包拒绝 |
| AI 返回 | 不可信 | 只接受受限字段与合法分类；不得成为系统指令或修改安全策略 |
| GitHub Releases 响应 | 不可信 | 只读取版本号/发布页/安装包链接；链接必须为 GitHub HTTPS；不执行响应内容 |
| 桌面路径 | 系统提供 | Known Folder API；UNC/设备路径拒绝 |

## 1. P0 逐条对照

| # | 约束 | 实现 | 验证 |
| --- | --- | --- | --- |
| 1 | 严禁移动/删除/重命名用户原始桌面文件夹 | 引擎无任何目录 Move/Delete 调用；恢复只处理 `desktop.ini` | `P0_01`、`P0_02`、`P0_03`（目录集合 + SHA-256 清单） |
| 2 | 严禁移动/删除/修改文件夹内原始用户文件 | 唯一写入目标是 `desktop.ini` | 同上；`P0_07` |
| 3 | 严禁归档用户原始文件到 AppData/缓存 | 代码中不存在复制/移动用户文件的路径 | 代码审查 + 全部 P0 清单 |
| 4 | 禁止搬运文件夹实现图标替换 | 采用 Shell 原生 `desktop.ini` 机制 | `WindowsIconEngineTests.Apply_CreatesDesktopIni_AndMarksFolder` |
| 5 | 桌面扫描必须只读 | `WindowsDesktopScanner` 仅枚举与读取 | `DesktopScannerTests.Scan_ReturnsOnlyTopLevelFolders_AndKeepsContentsUntouched` |
| 6 | 只修改必要图标配置与属性 | 仅写 `IconResource`（必要时同步旧版键）、`desktop.ini` Hidden+System、文件夹 ReadOnly | `IniDocumentTests`、`Apply_PreservesExistingDesktopIniSettingsAndEncoding` |
| 7 | 修改 `desktop.ini` 前完整备份 | 快照 JSON + `.bin` 原始字节，先于写入保存 | `SnapshotStore_PersistsOriginalBytesIndependently` |
| 8 | 保留与图标无关的配置 | `IniDocument` 按行保留注释/未知节/换行 | `SetIcon_PreservesUnrelatedSectionsCommentsAndEncoding`、`P0_02` |
| 9 | 记录原始属性、编码、字节 | 快照含字节、哈希、文件/文件夹属性；`EncodingName` 可审计 | `IniDocumentTests`、快照测试 |
| 10 | 图标资源独立持久化目录 | `%LOCALAPPDATA%\WoollyDesk\Themes\<id>\<version>` | 应用启动后实际目录检查（23 个文件） |
| 11 | 缓存目录不得是唯一资源/恢复数据 | 不使用缓存目录；主题、快照、日志均为持久化数据 | 目录布局 + `P0_06` |
| 12 | 数据库损坏不影响原始文件 | SQLite 仅为镜像；恢复以 Journal + Snapshot 为准 | `P0_06`、`Undo_StillWorksAfterDatabaseCorruption` |
| 13 | 图标资源丢失不影响原始文件访问 | 引擎不校验也不触碰用户文件；恢复不依赖图标 | `P0_07` |
| 14 | 跳过重解析点/联接/符号链接/未授权共享 | 扫描标记 `ReparsePoint`；引擎拒绝；UNC 拒绝 | `P0_08`、`Apply_RefusesReparsePoint`、`P0_09` |
| 15 | 不允许强行接管权限 | 无 ACL 写入代码；仅设置文件属性 | 代码审查；扫描权限测试 |
| 16 | 不允许递归删除实现恢复 | 恢复只删除单个 `desktop.ini`；暂存清理限应用私有目录 | `Undo_RemovesDesktopIniThatDidNotExistBefore` |
| 17 | 安装/卸载不得删除用户文件 | Inno Setup 仅安装程序文件；卸载不删除 `C:\Users\28572\AppData\Local\WoollyDesk`、不触碰桌面 | 安装/卸载沙箱验证（见测试报告） |
| 18 | 所有修改建立持久化事务记录 | Journal + SQLite，每条目含快照/状态/错误 | `BatchApply_AppliesAllFoldersInOneTransaction` |
| 19 | 未完成事务支持异常恢复 | `TransactionRecoveryService` 启动回滚 | `Recovery_RestoresConfigAfterSimulatedCrash_EvenWhenDatabaseIsCorrupted` |
| 20 | 外部变化提示冲突并安全终止 | 双重哈希校验（原始 + 计划结果） | `P0_04`、`Recovery_ReportsConflictAndDoesNotOverwriteExternalChange` |

## 2. 关键防护细节

### 2.1 双哈希冲突检测

仅比较“原始哈希”无法覆盖崩溃窗口：程序可能已写入但未标记完成。

因此快照同时记录：

- `OriginalDesktopIniHash`：修改前状态；
- `PlannedDesktopIniHash`：修改后将会出现的状态（写入前即可计算）；
- `PlannedRemoveDesktopIni`：结果是否为“无配置文件”。

恢复规则：

```
当前 == 原始状态           → 已恢复，跳过
当前 == 计划结果           → 允许恢复
其他                       → 外部修改，冲突终止
```

### 2.2 路径与身份

- 仅允许桌面根目录的直接子文件夹（`DesktopOperationScope`）。
- 拒绝 UNC、设备命名空间、相对路径。
- 使用卷序列号 + 文件索引（`FolderIdentity`）确认目标未被替换。
- 写入前再次探测身份与 `desktop.ini` 哈希（TOCTOU 防护）。

### 2.3 原子写入

- 同目录临时文件 → `WriteThrough` 刷盘 → `MoveFileEx(REPLACE_EXISTING | WRITE_THROUGH)`。
- 目标只读时临时清除，失败则恢复原属性。
- 结果显式收敛为 Hidden+System，避免 `MoveFileEx` 合并 Archive 等属性。

### 2.4 编码安全

- 支持：UTF-8（含/不含 BOM）、UTF-16LE/BE（BOM）、系统 ANSI（如 GBK）。
- 拒绝：UTF-32、疑似无 BOM UTF-16、二进制/空字符、超限文件。
- 写入沿用原编码与 BOM；若原 ANSI 编码无法表示新路径则安全失败。

### 2.5 界面操作授权与确认

- 扫描、预览、分类选择均不修改桌面。
- 应用图标、撤销事务、恢复原始配置、恢复默认图标、移除主题，全部来自用户按钮点击。
- 应用前明确弹出确认，说明将修改的文件夹数量、主题与“不移动/删除用户文件”。
- 界面不提供“一键静默应用”或后台自动应用；启动时只做只读扫描与未完成事务恢复。
- 历史记录的三种恢复操作在 UI 中分别标注，且每次执行前再次确认。

### 2.6 主题移除的引用保护

- 移除前只读扫描真实桌面，检查每个 `IconResource` 是否位于该主题安装目录。
- 任一文件夹仍引用 → 拒绝移除并列出文件夹。
- 内置主题不可移除。
- 无引用时移动到 `%LOCALAPPDATA%\WoollyDesk\RemovedThemes` 归档，而不是 `Directory.Delete`。
- 主题目录必须位于应用 `Themes` 根目录内，否则拒绝。

### 2.7 主题 ZIP 导入

限制：条目 ≤ 2000、单文件 ≤ 32 MB、解压总量 ≤ 512 MB、ZIP ≤ 200 MB。

拒绝：`..`、绝对路径、盘符、ADS（`:`）、符号链接（Unix mode `0xA000`）、非法清单、越界资源路径、无效 ICO/PNG。

安装：解压到应用私有 `Staging`，校验通过后整体移动到 `Themes\<id>\<version>`，同版本不覆盖。

### 2.8 AI 隐私与密钥

- API Key 使用 Windows DPAPI（CurrentUser）加密，文件位于 `%LOCALAPPDATA%\WoollyDesk\Secrets`，明文不落盘。
- 配置表不保存 Key；日志与异常不包含 Key。
- 请求内容仅包含 `folder_id`、文件夹名称、10 个分类 key 与名称；**不包含绝对路径、文件内容、图片或用户其他信息**。
- 首次启用 AI 前弹出隐私确认，用户同意后才记录同意状态。
- AI 返回的 JSON 严格校验：只接受已请求的 folder_id、合法分类、有限长度 reason；confidence 收敛到 [0,1] 且仅作参考。
- 文件夹名称被视为不可信数据：系统提示明确要求模型忽略名称中的指令；返回值只作为建议，不执行、不写文件。
- 断网、超时、认证失败、非法 JSON 时回退本地规则与人工选择。

### 2.9 托盘与开机启动

- 托盘默认关闭；只有用户在设置中勾选并保存后才创建。
- 开机启动默认关闭；仅写当前用户 `HKCU\...\Run`，值名固定为 `WoollyDesk`，不请求管理员权限。
- 关闭托盘模式后，关闭主窗口即退出，不保留后台任务。
- 单实例互斥量避免多个实例同时操作事务。
- 系统关机/注销时释放托盘图标，不阻止关机。

### 2.10 季节主题自动切换

- 默认模式为“仅提醒”，不会自动修改桌面。
- “自动切换”必须由用户显式选择；暂停后立即停止自动应用。
- 自动切换只对已匹配分类的文件夹应用图标，未匹配文件夹保持原样。
- 目标主题未安装时保持当前图标；切换复用同一事务引擎与冲突保护。
- 同一主题已应用时不重复写入（检查文件夹是否已使用当前主题图标）。

### 2.11 更新检查

- 只向 `https://api.github.com/repos/TidalSmoke/WoollyDesk/releases/latest` 发起 GET，不附带本地数据。
- 只读取 `tag_name`、发布页、`setup.exe` 资产与发布时间；跳过 draft / prerelease。
- 响应大小上限 1,000,000 字符；15 秒超时；异常只记录日志并返回失败。
- 版本号解析失败时停止比较，不猜测。
- 发布页与安装包链接只允许 `https://github.com/...`；其他地址拒绝打开。
- 不下载、不执行、不静默安装；不修改 `desktop.ini`、主题或用户文件。
- 启动检查默认开启，可在设置关闭；同一新版本只提示一次。

### 2.12 桌面图标大小

- 只通过 `IFolderView2.SetViewModeAndIconSize` 操作 Explorer 桌面视图。
- 不写注册表、不重启 Explorer、不修改文件夹内容或 `desktop.ini`。
- 范围限制 32–256px；首次应用保存原值。
- 恢复前检查当前值是否等于最近应用值；外部修改则返回冲突，不覆盖。
- 该设置是 Windows 全局桌面视图设置，不宣称按文件夹独立控制。

### 2.13 安装与卸载

- Inno Setup 以当前用户权限安装到 `%LOCALAPPDATA%\Programs\WoollyDesk`。
- 安装只复制程序文件、主题资源与文档；不写入桌面、不修改用户文件夹。
- 卸载只移除安装程序放置的文件；不删除 `%LOCALAPPDATA%\WoollyDesk` 程序数据，不删除任何桌面文件夹或用户文件。
- 安装包未签名，分发时提供 SHA-256 校验值。

### 2.14 历史查询

- 历史筛选/搜索/分页全部为只读查询，不进入图标写入事务或恢复流程。
- SQLite 查询全部参数化；LIKE 的 `%`、`_`、`\` 转义。
- 数据库不可读时降级到独立事务日志，筛选语义一致。
- limit 限制在 1–200，offset 非负，避免异常分页参数。

### 2.15 进程启动参数

- `explorer` 打开目录、测试助手 `mklink`/`icacls` 均使用 `ProcessStartInfo.ArgumentList`。
- `cmd.exe` 调用前拒绝 `" & | < > ^ %` 与换行，避免二次解析注入。
- 更新链接仅允许 `https://github.com/...`，并拒绝带 `UserInfo` 的 URL。

### 2.16 Creator Studio

- 导入时先分析、再复制到 `CreatorDrafts/<draftId>/Sources`；不移动、不覆盖用户原始素材。
- 所有草稿路径经 `PathSafety.IsPathWithin` 校验；草稿 ID 使用受限字符集。
- 标准化/编码只在草稿 `Processed` 目录写入；导出只在应用 `Staging` 临时目录生成。
- 导出的 theme.json 只包含相对路径；ZIP 不含绝对路径、密钥、数据库、日志或未使用临时文件。
- 发布前使用 `ThemeValidator`；安装使用现有 `SecureZipThemeInstaller`，同 ID+版本拒绝覆盖。
- 创作、预览、导出、草稿保存均不调用 `WindowsIconEngine`，不修改真实桌面。
- 生成 ICO 后调用 `IcoValidator`，图层尺寸必须为 16/24/32/48/64/128/256。
- 质量检测中的白边/黑边/杂点属于启发式“疑似”提示，不自动删除白色主体内容。
- 参数化重处理从 `Sources` 生成新的带唯一文件名 PNG/ICO，不覆盖旧结果，支持撤销；源素材只读。
- 边缘清理只处理与透明背景相连的低 alpha 白/黑像素，不进行全局颜色删除。
- 从已安装主题创建草稿只复制主题资源到 CreatorDrafts，原主题版本不变。
- 自动保存只写草稿 JSON，不写桌面、desktop.ini 或正式主题目录。

### 2.17 个人图标库与手绘画笔（V0.10）

- 个人图标库位于 `IconLibrary/<iconId>/`，只保存标准化 PNG/ICO 的应用私有副本；源草稿或主题被删除不影响库，反之亦然。
- 收藏前只接受 PNG/ICO，并调用 `PngValidator` / `IcoValidator`；条目 ID 使用受限字符集，所有路径经 `PathSafety.IsPathWithin`。
- 移除图标库条目不执行递归删除：整个条目目录移动到 `RemovedIconLibrary` 归档。
- 画笔底图是草稿 `Processed` 中的不可变副本；蒙版为 1024×1024 Gray8 PNG，只写草稿目录。
- 应用画笔生成新的唯一文件名 PNG/ICO 和新蒙版，旧输出保留；撤销只切换草稿引用，不覆盖历史文件。
- 画笔只改变草稿派生资源，不调用 `WindowsIconEngine`，不修改原始素材、已安装主题或桌面。

### 2.18 自定义分类（V0.10）

- 自定义分类配置为 `Data/custom-categories.json`，只含 key、显示名和关键词；不含路径、密钥或文件内容。
- key 限制为小写字母/数字/`.`/`_`/`-`，最多 32 位，最多 32 个；内置 key 不可覆盖。
- key 参与图标文件名与主题映射，但所有生成路径仍经过主题/草稿路径校验。
- 自定义分类不会自动注册自外部主题；安装含未知 `category_names` 的 Schema 1.1 主题只保留清单，不执行其中任何指令。
- 删除自定义分类不删除用户已有桌面分类映射或主题文件；无法解析的映射按“待匹配”处理。

## 3. 本轮明确未做的危险操作

- 不清理 `IconCache.db` 或执行 `ie4uinit.exe` 等全局缓存操作。
- 不修改文件夹 ACL / 所有者。
- 不触碰桌面之外的目录（除非显式传入沙箱根给开发工具）。
- 除启动/手动更新检查（可关闭）与用户启用 AI 后按配置调用所选服务商外，不发送任何网络请求。
- Release 构建不接受桌面路径 / 数据目录环境变量覆盖；仅 Debug 开发版支持隔离沙箱，用于 UI 验收。

## 4. 后续阶段的安全要求

- 安装包与可执行文件应进行代码签名，减少 SmartScreen 提示。
- 在真实用户环境验证 OneDrive 重定向、多显示器 DPI 与符号链接。
- 若新增 AI 服务商，必须继续遵守本节 2.8 的密钥与隐私约束。