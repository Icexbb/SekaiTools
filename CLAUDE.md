# CLAUDE.md

本文件为 Claude Code (claude.ai/code) 在此仓库中工作时提供指导。

## 构建与运行

```bash
# 构建整个解决方案
dotnet build SekaiTools.sln

# 构建单个项目
dotnet build SekaiToolsCore/SekaiToolsCore.csproj

# 发布 WPF GUI（Release 模式，包含 Updater 打包）
dotnet publish SekaiToolsGUI/SekaiToolsGUI.csproj -c Release -o Build/
# 或使用批处理脚本
./build.bat

# 运行测试（桌面用例默认明确跳过，需单独显式启用）
dotnet test SekaiTools.sln

# 交互式 Windows 桌面上的 FlaUI 测试（首次先 restore）
pwsh -NoProfile -File Tools/RunUITests.ps1
```

基于 .NET 10 的解决方案。所有项目通过 `Directory.Build.props` 全局启用可空引用类型。

## 自动构建产物保留规则

自动实验和验证输出统一放在 `.codex-build/`，优先复用任务输出目录，不要无限新建含完整原生运行库的副本。需要长期保留的实验在对应目录中放置 `.keep-build`，并在任务结束后及时解除不再需要的保护。

使用 `pwsh -NoProfile -File Tools/CleanBuildArtifacts.ps1` 预览，增加 `-Apply` 执行。默认清理超过 7 天的白名单二进制；总占用超过 20 GiB 时优先清理更旧候选。最近 24 小时有文件更新的目录组、`.keep-build`、`native` 与 `native-dependencies-pinned` 受保护，容量上限不覆盖保护。报告、日志、素材、源码以及 `.codex-build` 之外的目录不自动删除。检测到活动构建或实验时跳过；无法读取进程时停止，不绕过检查。不要把 Git 忽略视为可以删除任意文件的依据。完整规则见 [构建产物清理](docs/build-artifact-cleanup.md)。

## 代码格式

统一使用 .NET SDK 自带的 `dotnet format` 格式化 C# 代码，遵循根目录 `.editorconfig`（四个空格缩进），不要以 IDE 的个人格式设置覆盖仓库规范。

修改 C# 文件后、提交前，运行 `dotnet format SekaiTools.sln --no-restore`；首次使用或依赖变化时先执行 `dotnet restore SekaiTools.sln`。`Tools/` 下未加入主解决方案的工具项目，须对相应 `.csproj` 单独执行 `dotnet format <项目路径> --no-restore`，必要时先还原该项目。

格式验证使用同一命令附加 `--verify-no-changes`，必须成功退出。日常改动可用 `--include <文件或目录>` 限定本次修改范围；全仓库格式整理不使用范围限制，不包含生成文件。`dotnet format` 不负责格式化 XAML、MSBuild XML（`.csproj` / `.props` / `.targets`）或 Markdown，不能据此宣称这些文件也已格式化。

全仓库格式整理应独立提交，并完成解决方案构建及测试；日常格式化随对应功能提交，避免夹带无关文件改动。

## Git 提交规范

在进行Git 提交和版本发布时必须按照 [Git 提交与版本发布规范（跨项目模板）](docs/git-and-version-conventions.md) 执行。

准备或发布版本时使用项目 skill [`sekai-release`](.agents/skills/sekai-release/SKILL.md)，也可通过 `$sekai-release` 显式调用；该 skill 汇总本项目的版本同步、发布说明、验证、提交与标签流程。

当完成一个相对独立的修复或功能，并通过相应验证后，自动进行 Git 提交，无需再次询问用户。提交应仅包含该修复或功能相关的改动，并遵守上述提交信息规范。

## 架构概览

### 解决方案结构

| 项目 | 目标框架 | 职责 |
|---------|--------|------|
| **SekaiToolsConfiguration** | net10.0 | 统一加载、校验并随发布产物复制网络端点配置 |
| **SekaiToolsBase** | net10.0 | 游戏数据 DTO、剧本解析、翻译合并、共享日志/代理 |
| **SekaiToolsSubtitles** | net10.0 | 独立 ASS 文档、样式、标签与绘图模型 |
| **SekaiToolsCore** | net10.0 | 视频处理引擎与基础设施抽象：模板匹配 → FrameSet → 字幕生成 |
| **SekaiToolsMedia** | net10.0 | VSPipe/FFmpeg 压制管线、编码参数与进度模型 |
| **SekaiDataFetch** | net10.0 | 从远程 API 下载并缓存游戏剧本数据 |
| **SekaiToolsInfrastructure** | net10.0 | 模板资源下载校验、进度与历史文件存储 |
| **SekaiToolsGUI** | net10.0-windows (WPF) | WPF 组合根、导航、ViewModel 与 Windows 集成 |
| **SekaiToolsWorkbench** | net10.0 | 无 WPF 依赖的工作台模型与顺序任务队列 |
| **Updater** | net10.0-windows (WPF) | 独立更新程序，由 GUI 发布目标构建和复制 |
| **SekaiTools.Tests** | net10.0 | 非 UI 项目的单元与兼容性测试 |
| **SekaiTools.UITests** | net10.0-windows (x64) | 进程外 FlaUI/UIA3 测试、隔离桌面运行与失败诊断 |

完整依赖方向和新代码放置规则见 [ARCHITECTURE.md](ARCHITECTURE.md)。

UI 自动化运行、隔离和当前覆盖边界见 [Windows UI 自动化测试](docs/ui-automation.md)。UI 测试不能附加或关闭正式实例；新增页面测试必须使用独立数据根，当前最小闭环不能替代全页面业务及视觉验收。

### 核心数据流（"自动轴机"管线）

```
1. 游戏 JSON (SekaiToolsBase.GameScript.GameScript)
   + 翻译文本 (SekaiToolsBase.Story.Translation.TranslationData)
   → Story 对象（合并后的事件：对话、横幅、标记）

2. Story + 视频文件
   → VideoProcessor（通过 Emgu.CV 逐帧读取）
   → TemplateMatcherCreator 创建 4 个匹配器：
     ContentMatcher  — 先找到视频的"内容区域"
     DialogMatcher — 匹配对话名字模板
     BannerMatcher — 匹配横幅（标题卡）模板
     MarkerMatcher — 匹配标记（歌曲/MV）模板

3. 匹配到的位置 → FrameSet（DialogBaseFrameSet、BannerBaseFrameSet、MarkerBaseFrameSet）
   每个 FrameSet 包含逐帧的 (x,y) 位置和时间数据

4. FrameSet + VideoInfo + Config
   → SubtitleMaker
   → ASS 字幕文件 (SekaiToolsBase.SubStationAlpha.Subtitle)
     包含打字机效果、抖动补偿、横幅转场、遮罩效果
```

### 关键类

- **`SekaiToolsCore.VideoProcessor`** — 主处理循环。逐帧读取视频，按顺序调用模板匹配器（先内容区域，再对话→横幅→标记）。通过 `VideoProcessCallbacks` 委托报告进度。使用 `Channel<Mat>` 实现有界预览帧队列。

- **`SekaiToolsCore.SubtitleMaker`** — 将匹配到的 FrameSet 转换为带有样式的 ASS 字幕事件。处理打字机文字效果、对话抖动（逐帧位置跟踪）、横幅淡入转场和标记遮罩。

- **`SekaiToolsBase.Story.Story`** — 将解析后的游戏 JSON (`GameScript`) 与翻译数据 (`TranslationData`) 合并。翻译 `DialogStoryEvent` 条目的正文和角色名称。

- **`SekaiToolsCore.Match.TemplateMatcher.TemplateMatcher`** — 基于 OpenCV 相关性的静态模板匹配，配合 `TemplateMatchCachePool` 按帧缓存结果以避免重复计算。

- **`SekaiToolsInfrastructure.Persistence.SubtitleQueueProgressStore`** — 字幕队列进度持久化。`ProcessingState` DTO 捕获全部匹配器状态和帧位置，各任务独立存入 `~/SekaiTools/SubtitleQueueProgress/{hash}.json`，推进下一项不会覆盖已取消任务的检查点。字幕页首次导航时询问是否将未完成任务加入队列恢复，并兼容旧 `ProgressStore` 的 `~/SekaiTools/Progress/{hash}.json`。

- **`SekaiToolsInfrastructure.Persistence.HistoryStore`** — 历史记录（最多 100 条）。处理完成后保存完整 `ProcessingState` 到独立文件 `~/SekaiTools/History/{timestamp}_{hash}.json`，同 hash 自动去重保留最新。用户可通过 `HistoryDialog` (ContentDialog) 选择加载历史记录直接导出字幕。

### 进度保存与恢复

每个匹配器 (`DialogTemplateMatcher`, `BannerTemplateMatcher`, `MarkerTemplateMatcher`) 均暴露 `SaveState()` / `RestoreState(Dto)` 方法，序列化内部状态（`_status`、回退阈值、FrameSet 数据）。`VideoProcessor.CaptureState()` 收集全部状态，`ApplyState()` 恢复状态并 seek 视频到断点。保存触发时机：每 300 帧 + 每次 FrameSet 完成时。正常完成后保留进度（仅输出字幕时清除）。

## WPF GUI 架构（SekaiToolsGUI）

### MVVM 模式

`MainWindow`（FluentWindow）使用 WPF-UI 的 `NavigationView`。`MainWindowViewModel` 定义导航项，映射到各页面类型。每个页面位于 `View/<页面名>/`，对应的 ViewModel 位于 `ViewModel/<页面名>/`。

字幕页由 `SubtitleQueuePageModel` 管理选中任务，使用 `SequentialTaskQueue` 顺序推进普通任务；等待、处理中、已结束和历史任务分别显示在 `PassiveScrollViewer` 内的 `ItemsControl` 中，等待任务支持拖动排序。`SubtitleTaskSetup` 在添加任务的模态窗口中选择素材，右侧 `SubtitleTask` 仅承载 `SubtitleTaskProcess`，每个任务保留独立状态和时间轴。历史记录加入历史分组，仅加载已有结果，不自动执行。关闭主窗口时停止队列推进并等待当前处理器保存和退出。

页面实现 `IAppPage<object>` 接口，通过 `OnNavigatedTo()` 进行初始化。自定义的 `ViewModelBase` 将属性值存储在 `Dictionary<string, object>` 中，而非单独的字段。

### 设置项排列规范

新增配置项必须追加到所属类别的末尾，不插入类别开头；保留已有配置项的相对顺序。新增类别追加到类别列表末尾。

### 图标适配规范

新增或调整界面功能时，必须同步适配图标，包括设置卡片（`CardControl`、`CardExpander`）、导航项和需要图标的操作入口。优先从 Microsoft Fluent System Icons 中选择与功能语义一致的图标，并确认当前 WPF-UI 版本支持对应的 `SymbolRegular` 或 `SymbolFilled` 成员。

同层级图标保持统一的线条风格、显示尺寸和间距，使用控件默认或主题资源前景色，以适配明暗主题与系统缩放。通过构建和相应界面验证确认图标能够正确加载、显示。实验性功能分组统一使用 `Beaker24`（烧杯）图标。

### 程序集加载与发布整理

发布时，MSBuild 目标 `OrganizeOutput` 将非核心 DLL（除 `SekaiToolsGUI.dll` 和 `Updater.exe` 外）移至 `libs/` 子目录，并删除 x86/win-arm64/browser 等多余运行时及所有 PDB 文件。

`App.xaml.cs` 中的 `AssemblyResolve` 处理器从 `libs/` 加载被移走的程序集。

`BuildUpdater` 目标将 Updater 以 PublishSingleFile 发布为单个 `Updater.exe`，与 `7zr.exe` 一同复制到 Build 根目录。

### 模板资源管理

`SekaiToolsInfrastructure.Resources.ResourceManager` 从 `network-endpoints.json` 配置的资源服务下载外部模板图像资源到 `~/SekaiTools/Resource/`。根据 JSON 清单校验 MD5 和文件大小。

### 网络端点配置

所有运行时网络服务地址和默认数据源集中在根目录 `network-endpoints.json`。该文件由 `SekaiToolsConfiguration.NetworkEndpoints` 加载并校验，构建和发布时会复制到输出目录；若外部文件缺失，则回退到程序集内嵌的默认配置。

新增或修改远程端点时只编辑该 JSON，不在 C# 或 XAML 中写入完整 HTTPS 地址。代理协议和 XAML 命名空间不属于远程服务端点。

## NuGet 依赖注意事项

- `System.Text.Json` 无需显式 PackageReference — `net10.0` 共享框架已内置
- `Microsoft.Extensions.*` 系列包版本须与目标框架匹配（当前 10.0.8），不可使用 .NET 11 预览版
- `System.Drawing.Common` 版本须与目标框架匹配（当前 10.0.8），其传递依赖 `System.Private.Windows.Core` 会要求匹配版本的 `System.Reflection.Metadata`
- 已移除 `TextCopy`，改用内置剪贴板 API

## 调试环境变量

`VideoProcessor` 读取以下环境变量（仅在 `Debugger.IsAttached` 时生效）：
- `DebugFrameID` — 从指定帧开始处理
- `DebugTargetString` / `DebugTargetSpeaker` — 匹配到指定文本/角色时提前停止 DialogMatcher
- `DebugEarlyTermination` — 提前终止后继续处理的额外帧数
- `DebugIgnoreBannerMarker` — 完全跳过横幅/标记匹配
- `DebugShowImg` — 通过 `CvInvoke.Imshow` 显示中间模板匹配图像
- `DebugImgWait` — 每张调试图像等待按键后继续
