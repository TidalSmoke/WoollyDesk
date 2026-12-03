# WoollyDesk（绒绒桌面）

以「桌面文件夹图标自定义」为核心的独立 Windows 美化程序。

**美化桌面，而不是接管桌面。**

当前版本：**V0.10 Creator Studio 本地扩展**（开发中，尚未发布 Release；最新正式版为 v0.8.0）

![概览](docs/screenshots/overview.png)

---

## 下载

- [**GitHub Releases（推荐）**](https://github.com/TidalSmoke/WoollyDesk/releases/latest)
- [安装包 WoollyDesk-0.8.0-setup.exe](https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.8.0/WoollyDesk-0.8.0-setup.exe)（66.3 MB）
- [便携版 portable.zip](https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.8.0/WoollyDesk-0.8.0-win-x64-portable.zip)（89.7 MB）
- [轻量版 win-x64.zip](https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.8.0/WoollyDesk-0.8.0-win-x64.zip)（17.2 MB）
- [完整源码 source.zip](https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.8.0/WoollyDesk-0.8.0-source.zip)（16.7 MB）
- [SHA256SUMS.txt](https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.8.0/SHA256SUMS.txt)

安装包按当前用户安装，无需管理员；卸载只移除程序文件，不删除程序数据，不触碰桌面和用户文件。

---

## 当前阶段状态

| 阶段 | 内容 | 状态 |
| --- | --- | --- |
| V0.1 | 桌面扫描、图标资源校验、安全图标替换、配置快照、事务与恢复 | ✅ |
| V0.2 | 马卡龙 UI、主题资源库、手动匹配、应用、实时预览、历史记录 | ✅ |
| V0.3 | 本地规则 + 多服务商 AI 匹配、隐私控制、人工确认 | ✅ |
| V0.4 | 季节 / 节日主题、可编辑日期、提醒 / 自动切换、暂停与手动锁定 | ✅ |
| V0.5 | 托盘、开机启动、低频季节检查、单实例运行 | ✅ |
| V1.0 | 安装包、卸载、全量回归、正式发布 | ✅ 已发布 GitHub Release v0.5.0 |
| V0.6 | 内置 GitHub Releases 更新检查、启动提示、版本与发布页入口 | ✅ |
| V0.7 | 全局桌面图标大小调整、原值备份与恢复 | ✅ |
| V0.8 | 历史记录类型/状态筛选、关键词搜索、分页；进程启动参数加固 | ✅ |
| V0.9 | Creator Studio：P0 创作闭环 + P1 边缘清理/参数化编辑/撤销/自动保存/编辑已有主题 | 🚧 P0+P1 完成，未发布 |
| V0.10 | Creator Studio 本地扩展：个人图标库、自定义分类（Schema 1.1）、手动画笔擦除/恢复 | 🚧 本地完成，未发布 |

---

## 已实现功能

### 桌面与图标

- 只读扫描桌面第一层文件夹；Known Folder API 兼容 OneDrive 重定向。
- 手动分类 + 本地规则 + AI 建议；人工选择优先。
- 单个 / 批量应用主题图标，失败自动回滚，逐项报告。
- 实时预览：应用前/后/对比、深浅背景、自定义壁纸、尺寸、整套主题。
- 历史记录：修改前后配置、撤销事务、恢复原始配置、恢复 Windows 默认图标。
- 全部写入只涉及 `desktop.ini` 与必要文件夹属性；双哈希冲突检测、原子写入、启动恢复、P0 安全回归。

### AI 智能匹配（V0.3）

- 三级匹配：本地关键词规则 → AI → 人工确认。
- 已确认的同名文件夹映射直接复用。
- 服务商：DeepSeek / OpenAI / Ollama / 自定义（OpenAI 兼容）。
- 独立配置：地址、模型、超时、并发、启用状态、连接测试。
- API Key 使用 **Windows DPAPI（CurrentUser）** 加密存储，不写日志。
- 默认只发送文件夹名称与分类描述；不发送路径、文件内容或图片。
- 严格校验 `folder_id / category_id / confidence / reason`；非法输出丢弃。
- 断网、超时、认证失败、非法 JSON 时回退本地规则；建议不会自动修改桌面。

### 季节与节日主题（V0.4）

- 四季默认日期：春 3/1–5/31、夏 6/1–8/31、秋 9/1–11/30、冬 12/1–次年 2 月底。
- 正确处理跨年、闰年（2/29）与自定义日期。
- 优先级：手动锁定 > 节日覆盖 > 季节规则 > 保持当前。
- 默认「仅提醒」；用户显式启用后才自动切换。
- 支持暂停、手动锁定、节日临时覆盖、恢复默认日期。
- 目标主题缺失时保持当前图标不变；切换复用统一图标事务引擎。

### 运行机制（V0.5）

- 默认按需运行：不常驻托盘、不开机启动。
- 托盘模式：关闭主窗口最小化到托盘；菜单含打开主界面、切换主题、暂停季节主题、退出。
- 开机启动：HKCU Run，仅用户明确开启；失败不影响程序。
- 低频检查：启动 + 30 分钟一次，只做日历判断；需要时复用事务引擎。
- 单实例运行；系统关机/注销时正确退出，不残留托盘图标。

### Creator Studio 主题创作工坊（V0.9 P0 + P1 / V0.10 本地扩展）

- 主导航新增「创作工坊」页面，离线可用，不修改真实桌面。
- 导入 PNG/ICO，按文件名推荐分类；无法识别或冲突时要求手动选择。
- 质量检测：透明/不透明/半透明比例、主体边界、偏移、贴边、低分辨率、疑似白边/黑边、孤立杂点。
- 标准化为 1024×1024 RGBA：保持比例、主体居中、默认 8% 留白、预乘 alpha 缩放。
- 生成 16/24/32/48/64/128/256 七层 PNG 压缩 ICO。
- 支持部分/完整主题；生成 `theme.json`、`png/`、`ico/`、`previews/`、`README.txt`。
- 导出 ZIP 后使用现有 `SecureZipThemeInstaller` 重新导入验证；安装到主题库不自动应用桌面。
- 草稿保存到 `%LOCALAPPDATA%\WoollyDesk\CreatorDrafts`，原始素材复制保存，不移动用户文件。
- P1：保守透明边缘清理（白/黑疑似光圈）、留白/缩放/偏移/边缘强度参数、非破坏性重新处理、撤销/重做、草稿自动保存、批量导入进度、从已安装主题创建草稿。
- V0.10 个人图标库：收藏当前处理后图标到 `%LOCALAPPDATA%\WoollyDesk\IconLibrary`，可跨草稿复用；移除时移动到归档目录，不删除草稿、主题或原始图片。
- V0.10 自定义分类：可新增/移除最多 32 个自定义分类，参与文件名推荐、AI 提示、桌面分类下拉与主题映射；主题 Schema 1.1 通过 `category_names` 携带显示名，1.0 主题继续兼容。
- V0.10 手动画笔：在 1024 画布上擦除/恢复，支持笔刷大小与柔和度；底图不可变，应用时生成新的 PNG/ICO 与蒙版，旧结果保留并可撤销。
- 仍未实现（需要外部决策）：ONNX 本地 AI 背景分离、AI 提示词/图像生成。

![创作工坊](docs/screenshots/creator.png)

### 已合并的主线功能（V0.9 分支集成）

- 文件夹分类「待匹配」重置并持久化。
- 主题 ZIP 导入后台进度与取消。
- 「我的桌面」批量换肤预览。
- AI 匹配前逐项勾选允许发送的文件夹。
- 春节 / 端午 / 中秋农历节日主题。
- 内置主题「小深 · 蓝鲸日常」。
- 可置顶的桌面专注钟。
- 本地自动保存桌面便签。

### 历史记录筛选与分页（V0.8）

- 按事务类型筛选：应用图标 / 恢复配置 / 恢复默认图标 / 季节切换。
- 按事务状态筛选：已完成 / 已回滚 / 需要恢复 / 失败 / 准备中 / 执行中 / 回滚中。
- 关键词搜索文件夹路径与事务备注，大小写不敏感，400ms 防抖。
- 每页 30 条，上一页 / 下一页，显示「第 x / y 页 · 共 n 条」。
- 切换筛选回到第一页；记录减少时自动回退到最后一页。
- 空结果区分「暂无历史记录」和「没有匹配记录」。
- 全程只读查询；SQLite 参数化，LIKE 通配符转义；数据库不可读时降级到独立事务日志。
- 同时完成进程启动参数加固：测试助手 `mklink`/`icacls`、`explorer` 打开目录改用 `ArgumentList`，更新链接拒绝 `UserInfo`。

### 桌面图标大小（V0.7）

- 设置页新增「桌面图标大小」：显示当前大小、应用前原大小与恢复状态。
- 预设 32–256px；通过 Explorer 的 `IFolderView2` 即时调整，不写注册表、不重启 Explorer。
- **这是 Windows 全局桌面视图设置**：所有桌面图标一起变化，不支持按文件夹单独设置。
- 首次应用自动记录原大小；支持「恢复原大小」。
- 外部修改后恢复会检测冲突并停止，避免覆盖用户改动。
- 只操作桌面视图，不移动/删除/重命名文件夹，不修改 `desktop.ini` 或用户文件。

### 内置更新检查（V0.6）

- 设置页新增「软件更新」：显示当前版本、最新正式版本、检查状态与发布说明摘要。
- 手动「立即检查」+ 可选「启动时自动检查更新」；默认开启，可在设置中关闭。
- 只访问 GitHub Releases API，读取公开版本信息；不上传桌面路径、文件夹名称或使用数据。
- 只比较版本并给出发布页/安装包入口，**不会自动下载、静默安装或修改任何文件**。
- 同一新版本只提示一次；网络失败、超时、版本号异常时静默回退，不影响主流程。
- 发布页与安装包链接仅允许 `https://github.com/...`，避免把任意地址交给系统浏览器。

### 界面

原有页面 + **AI 匹配** + **创作工坊**，共同构成八个页面。马卡龙配色、圆角卡片、轻量状态色，支持高 DPI。
应用图标与侧边栏 Logo 使用羊毛毡狐狸文件夹图像。

---

## 界面预览

| AI 匹配 | 桌面管理 |
| --- | --- |
| ![AI 匹配](docs/screenshots/ai-after-analyze.png) | ![桌面管理](docs/screenshots/desktop.png) |

| 季节与运行设置 | 实时预览（整套主题） |
| --- | --- |
| ![季节设置](docs/screenshots/settings-season.png) | ![实时预览](docs/screenshots/preview-whole.png) |

| 桌面图标大小 | 内置更新检查 |
| --- | --- |
| ![桌面图标大小](docs/screenshots/settings-icon-size.png) | ![内置更新检查](docs/screenshots/settings-update.png) |

| 创作工坊 | 历史筛选与分页 |
| --- | --- |
| ![创作工坊](docs/screenshots/creator.png) | ![历史记录](docs/screenshots/history.png) |

> 截图使用隔离沙箱桌面，文件夹与主题为演示数据。

---

## 环境要求

- Windows 10 19041+ / Windows 11，x64
- 构建：.NET SDK 10
- 运行：安装包 / 便携版自带运行时；轻量版需 .NET Desktop Runtime 10

本机验证环境：

- Windows 10.0.26200 x64
- .NET SDK 10.0.404（用户目录）
- .NET Desktop Runtime 10.0.1

## 构建、测试与发布

```bat
dotnet build WoollyDesk.slnx
dotnet test WoollyDesk.slnx

dotnet publish src\WoollyDesk.App\WoollyDesk.App.csproj -c Release -r win-x64 --self-contained true -o publish\portable
```

实际结果：**250 / 250 自动化测试通过**（Domain 64、Windows 89、Application 87、P0 安全 10）。

### 自动发布

`.github/workflows/release.yml` 在推送 `v*` tag 或手动触发时自动执行：

1. 还原依赖并跑完整测试；
2. 生成便携版、轻量版、Inno Setup 安装包与源码包；
3. 生成扁平 `SHA256SUMS.txt`；
4. 用仓库内置 `GITHUB_TOKEN` 创建/更新 GitHub Release。

发布完成后，内置更新检查读取 `/releases/latest` 即可发现新版本。建议使用版本 tag 发布，避免每次提交都产生版本。

安装包（Inno Setup 7）：

```bat
ISCC.exe installer\WoollyDesk.iss
```

产物：`dist\installer\WoollyDesk-0.5.0-setup.exe`。安装到
`%LOCALAPPDATA%\Programs\WoollyDesk`，卸载只移除程序文件，不删除程序数据、不触碰桌面。

## 开发沙箱

Debug 构建支持 `WOLLYDESK_DESKTOP_OVERRIDE` / `WOLLYDESK_DATA_OVERRIDE` 指向隔离目录；Release 忽略这两个变量。

```bat
tools\WoollyDesk.DevHarness\bin\Debug\net10.0-windows\WoollyDesk.DevHarness.exe demo <沙箱桌面> <数据目录>
```

## 数据位置

`%LOCALAPPDATA%\WoollyDesk`：`Data`（SQLite）、`Themes`、`Snapshots`、`Journal`、`RemovedThemes`、`Secrets`（DPAPI 加密的 AI 密钥）、`Logs`。

## 文档

- [架构说明](docs/ARCHITECTURE.md)
- [安全机制与 P0 对照](docs/SECURITY.md)
- [主题资源包开发规范](docs/THEME_SPEC.md)
- [测试报告](docs/TEST_REPORT.md)
- [已知问题清单](docs/KNOWN_ISSUES.md)
- [用户使用手册](docs/USER_MANUAL.md)