# 主题资源包开发规范（V1.0）

本规范描述主题 ZIP / 主题目录的结构、清单字段、资产要求与导入安全规则。

## 1. 包结构

ZIP 根目录可直接包含 `theme.json`，也可只有一个顶层文件夹包含它：

```
my-theme.zip
├─ theme.json
├─ icons/
│  ├─ folder_study.ico
│  └─ ...
└─ previews/
   ├─ light.png
   └─ dark.png
```

或：

```
my-theme.zip
└─ my-theme\
   ├─ theme.json
   └─ icons\...
```

其他位置也允许，但整个包中必须**恰好有一个** `theme.json`，否则拒绝导入。

## 2. theme.json

```json
{
  "schema_version": "1.1",
  "id": "woolly-cottage",
  "name": "绒绒小屋",
  "version": "1.0.0",
  "author": "WoollyFolders",
  "description": "十款羊毛毡小动物主题文件夹图标。",
  "categories": {
    "study": "ico/folder_study.ico",
    "project": "ico/folder_project.ico"
  },
  "category_names": {
    "study": "学习 / 课程",
    "project": "工作 / 项目"
  },
  "preview_light": "previews/light.png",
  "preview_dark": "previews/dark.png",
  "seasonal_tags": [],
  "holiday_tags": []
}
```

| 字段 | 必填 | 说明 |
| --- | --- | --- |
| `schema_version` | 是 | `1.0` 或 `1.1`；仅含自定义分类时需要 `1.1` |
| `id` | 是 | 小写字母/数字/`.`/`_`/`-`，1–64 位，全局唯一 |
| `name` | 是 | 展示名称，≤ 80 字符 |
| `version` | 是 | `1.0.0` 形式，可带 `-beta` 等后缀 |
| `author` | 否 | 作者 |
| `description` | 否 | 描述 |
| `categories` | 是 | 分类 key → 包内相对 ICO 路径，至少 1 项 |
| `category_names` | 否 | `1.1` 新增；分类 key → 显示名，用于自定义分类 |
| `preview_light` / `preview_dark` | 否 | 包内相对 PNG 路径 |
| `seasonal_tags` | 否 | `spring` / `summer` / `autumn` / `winter` |
| `holiday_tags` | 否 | 节日标签，供后续阶段使用 |

序列化策略：`snake_case`；读取时大小写不敏感、允许注释与尾逗号。旧的 `1.0` 主题没有 `category_names` 时，继续使用本地分类目录显示名。

## 3. 统一分类 key

| key | 中文显示名 |
| --- | --- |
| `study` | 学习 / 课程 |
| `project` | 工作 / 项目 |
| `games` | 游戏 |
| `tools` | 软件 / 工具 |
| `documents` | 文档 / 资料 |
| `art` | 图片 / 设计素材 |
| `music` | 音乐 |
| `video` | 视频 |
| `collection` | 下载 / 收藏 |
| `temporary` | 临时 / 待整理 |

缺失分类不会导致导入失败，但应用时该分类会被跳过（保持当前图标）。整套主题建议提供全部 10 项。

### 3.1 自定义分类（V0.10）

- 用户可在创作工坊新增最多 32 个自定义分类；key 只允许小写字母、数字、`.`、`_`、`-`，1–32 位。
- key 不得与内置分类或其他自定义分类重复；显示名 1–40 字符。
- 自定义分类与内置分类使用同一套主题映射、桌面分类下拉、本地规则与 AI 提示。
- 自定义分类的图标文件名为 `folder_<key>.ico`。
- 导出时若包含自定义分类，`schema_version` 写为 `1.1`，并在 `category_names` 写入显示名。
- 没有对应本地定义的主题仍可安装：`category_names` 用于展示；要应用到桌面文件夹，需要在本机创建同 key 的自定义分类。

## 4. 图标资产要求

**ICO**

- 扩展名 `.ico`，单文件 ≤ 16 MB。
- 头部：`reserved=0`、`type=1`、图层数 1–256。
- 每个图层必须是 PNG 压缩或 DIB（`biSize` 为 40/52/56/64/108/124）。
- 图层尺寸不得重复；建议包含 16、24、32、48、64、128、256。
- 内置「绒绒小屋」已实测：7 个尺寸，PNG 图层。

**PNG（预览/展示）**

- 必须是有效 PNG（签名 + IHDR）。
- 建议 1024×1024 透明背景；必须含 alpha（colorType 4/6 或 `tRNS`）。
- 单文件 ≤ 32 MB。

## 5. 路径规则

- 所有清单中的路径均为相对路径，`/` 或 `\` 均可。
- 禁止：绝对路径、盘符、`..`、`.` 段、`:`（ADS）、空字符。
- 解析后必须仍位于主题根目录内（`PathSafety.IsPathWithin`）。

## 6. 导入限制

| 项目 | 限制 |
| --- | --- |
| ZIP 大小 | ≤ 200 MB |
| 条目数量 | ≤ 2000 |
| 单文件解压 | ≤ 32 MB |
| 解压总量 | ≤ 512 MB |
| 主题清单 | ≤ 64 KB |

超过任一限制整包拒绝，不部分导入。

## 7. 安装与版本

- 安装路径：`%LOCALAPPDATA%\WoollyDesk\Themes\<id>\<version>\`
- **不可变**：同一 `<id>` + `<version>` 已存在时拒绝导入；升级必须提升版本号。
- 读取已安装主题时，同一主题取最高版本。
- 被文件夹 `IconResource` 引用的 ICO 不会被删除或覆盖。
- 移除主题（后续阶段 UI）必须检查引用；当前阶段无删除接口。

## 8. 兼容旧资源包

若包内没有 `theme.json`，但存在 `icon_manifest.json` 数组，导入器会生成标准清单：

```json
[
  { "category": "学习 / 课程", "png": "PNG/folder_study.png", "ico": "ICO/folder_study.ico", "sizes": [16,32,48,64,128,256] }
]
```

- `category` 支持中文名、别名、`study` 等 key、`folder_study.ico` 文件名。
- 无法识别的分类条目会被忽略；一个都无法识别则拒绝导入。
- 主题 ID 由 ZIP 文件名派生（小写、字母数字与连字符）。
- 生成后的标准清单会写入主题目录，后续按正常主题处理。

## 9. 内置主题「绒绒小屋」

- ID：`woolly-cottage`，版本 `1.0.1`，作者 WoollyFolders。
- 来源：`WoollyFolders.zip`（1024×1024 PNG + 16/24/32/48/64/128/256 ICO + 明暗预览）。
- 首次启动复制到持久化目录，之后不再覆盖。
- 资源同时随程序发布：`Resources\themes\woolly-cottage\`。

## 10. 创作工坊输出（V0.9 / V0.10）

Creator Studio 生成的主题严格使用本规范：

```
MyTheme/
    theme.json
    png/
        folder_study.png
    ico/
        folder_study.ico
    previews/
        light.png
        dark.png
    README.txt
```

- 全部为内置分类时 `schema_version` 为 `"1.0"`；包含自定义分类时为 `"1.1"` 并写入 `category_names`。
- 只输出实际导入的分类；不完整主题允许导入，缺失分类应用时保持原图标。
- 所有 `categories` 路径均为相对路径；ICO 为 16/24/32/48/64/128/256 七层。
- 预览图由导出的 ICO 渲染，不包含绝对路径、密钥、数据库、日志或草稿临时文件。
- 手动画笔的蒙版与底图只保留在草稿，不进入正式主题包；导出使用应用画笔后的 PNG/ICO。
- 导出后使用现有 `SecureZipThemeInstaller` 重新导入测试；导入目标必须使用独立 `AppPaths` 测试目录。
- 正式安装后资源位于 `Themes/<id>/<version>`，不可变；同版本冲突由现有安装器拒绝。

## 11. 打包检查清单

1. `theme.json` 可解析，ID/版本合法。
2. 10 个分类均存在，或明确接受缺省跳过。
3. 每个 ICO 通过结构校验，含 256px 图层。
4. PNG 含透明通道。
5. 无绝对路径、`..`、符号链接、ADS。
6. 总大小与文件数在限制内。
7. ZIP 内只有一个 `theme.json`。