# SekaiTools 架构与项目边界

## 目标

解决方案按“稳定领域模型、可复用处理能力、外部基础设施、桌面组合根”划分。项目边界用于限制依赖方向，而不是按文件类型机械拆分。

## 项目职责

| 项目 | 职责 | 不应包含 |
|---|---|---|
| `SekaiToolsBase` | 游戏数据 DTO、剧本解析、翻译合并、共享日志与代理配置 | OpenCV、WPF、资源下载、处理进度存储 |
| `SekaiToolsConfiguration` | 统一加载、校验并发布网络端点和翻译文本规则配置 | 业务模型、网络请求、UI 状态 |
| `SekaiToolsSubtitles` | ASS 文档、样式、事件、标签与绘图模型 | 游戏数据、视频识别、文件下载 |
| `SekaiToolsCore` | 视频读取、模板匹配、FrameSet、字幕生成、处理状态模型与基础设施契约 | HTTP 下载、用户目录、JSON 文件存储、WPF |
| `SekaiToolsMedia` | VSPipe/FFmpeg 压制管线、编码参数和进度模型 | WPF ViewModel、Snackbar、Windows 电源管理 |
| `SekaiToolsFetch` | 远程游戏数据获取、数据源选择、缓存写入 | 页面控件、导航和提示框 |
| `SekaiToolsInfrastructure` | 模板资源下载校验、进度与历史文件存储，以及 Core/Media 契约实现 | 页面状态和业务交互 |
| `SekaiToolsGUI` | WPF 视图、ViewModel、导航、交互编排和 Windows 集成 | 可复用的视频算法、HTTP 实现、FFmpeg 管线 |
| `SekaiToolsWorkbench` | 无 WPF 依赖的编辑和下载页面模型、剧情筛选与排序、导出选项、顺序任务队列 | XAML、控件生命周期、Dispatcher |
| `SekaiToolsHost` | macOS 客户端的本地 JSON Lines 入口、非 UI 流程编排 | WPF、SwiftUI 控件、压制页面 |
| `SekaiToolsMac` | Apple Silicon SwiftUI 客户端，通过子进程调用 Host | 重复实现 C# 识别和翻译规则 |
| `SekaiToolsUpdater` | 独立更新进程，发布文件名为 `Updater.exe` | 除统一配置外的主程序程序集依赖 |
| `SekaiTools.Tests` | 非 UI 项目的单元测试与兼容性测试 | 产品运行时代码 |
| `SekaiTools.UITests` | Windows x64 进程外 FlaUI/UIA3、隔离数据和失败诊断 | 产品运行时代码、替代真实交互的反射调用 |

产品项目使用 `SekaiTools<职责>` 命名，根命名空间与项目名一致。ASS 模型使用 `SekaiToolsSubtitles.SubStationAlpha`，工作台模型使用 `SekaiToolsWorkbench.ViewModel`。

## 代码模块架构

![SekaiTools 代码模块架构](docs/sekaitools-architecture.svg)

箭头从调用或组装方指向被调用模块。图展示主要运行关系，下方依赖清单注明产品项目直接引用。

## 允许的依赖方向

[README 模块索引](README.md#项目架构)列出各项目的职责与入口。下列箭头表示项目直接引用，省略重复的 `SekaiTools` 前缀。

```text
GUI            → Workbench、Fetch、Core、Infrastructure、Media、Subtitles、Configuration
Host           → Base、Core、Infrastructure、Fetch、Configuration
Workbench      → Fetch、Base、Configuration、Core
Infrastructure → Base、Core、Media、Configuration
Core           → Base、Subtitles
Fetch          → Base、Configuration
Media          → Base
Updater        → Configuration
```

SwiftUI 客户端使用 JSON Lines 调用 Host 子进程。GUI 发布目标单独构建 Updater；共享的更新路径、安装包和交接工具采用源码链接。

必须遵守以下规则：

1. `Core` 和 `Media` 不引用 `Infrastructure` 或 `GUI`；外部能力通过各自定义的接口传入。
2. `Infrastructure` 实现下层项目定义的契约，不持有页面或 ViewModel 状态。
3. `GUI` 是组合根，负责把 `ResourceManager`、`ProcessingStatePersistence` 等实现注入处理服务。
4. `Updater` 由 GUI 的发布目标构建和复制，仅引用 `SekaiToolsConfiguration`。
5. 项目若直接使用另一个程序集的公共类型，应声明直接 `ProjectReference`，不依赖偶然的传递引用。
6. `Media` 可引用 `Base` 的共享 Logger，将压制流程诊断接入统一日志。

## 功能模块内部架构

### 轴机

![轴机内部架构](docs/sekaitools-subtitle-architecture.svg)

[字幕队列](SekaiToolsGUI/ViewModel/Subtitle/SubtitleQueuePageModel.cs)把素材和任务状态交给[识别会话](SekaiToolsCore/Process/SubtitleRecognitionSession.cs)。会话启动或恢复 [VideoProcessor](SekaiToolsCore/VideoProcessor.cs)，逐帧匹配对话、横幅和标记，收集可导出的事件区间。处理中按任务写入[检查点](SekaiToolsInfrastructure/Persistence/SubtitleQueueProgressStore.cs)，供未完成任务续跑。识别结果进入 [SubtitleExporter](SekaiToolsCore/SubtitleExporter.cs) 生成 ASS。已完成的历史记录可直接加载已有结果。

### 下载

![下载内部架构](docs/sekaitools-download-architecture.svg)

[下载页](SekaiToolsGUI/View/Download/DownloadPage.xaml.cs)通过[数据源模型](SekaiToolsWorkbench/ViewModel/Download/DownloadPageModel.cs)发现和排序数据源，并按分类、筛选和搜索形成候选列表。用户加入队列后，[DownloadBatch](SekaiToolsFetch/DownloadBatch.cs)最多并行执行三个任务，按任务回报结果。[Fetcher](SekaiToolsFetch/Fetcher.cs)请求实际内容，[文件写入](SekaiToolsFetch/FetcherFileExtensions.cs)先写临时文件，再按覆盖策略移入目标路径。

### 翻译

![翻译内部架构](docs/sekaitools-translation-architecture.svg)

[翻译页](SekaiToolsGUI/View/Translate/TranslatePage.xaml.cs)校验载入的剧本与译文，再由[编辑模型](SekaiToolsWorkbench/ViewModel/Translate/TranslatePageModel.cs)管理当前正文、参考译文与载入快照。[编辑历史](SekaiToolsWorkbench/ViewModel/Translate/TranslatePageModel.History.cs)负责撤销和重做。页面保存时按选择写出 V2 或旧版 TXT，未译正文导出为空，显式采用原文的条目保留原文。

### 压制

![压制内部架构](docs/sekaitools-encoding-architecture.svg)

[压制队列](SekaiToolsGUI/View/Suppress/SuppressPage.Media.cs)将编码参数和输出位置交给 [VideoSuppressor](SekaiToolsMedia/VideoSuppressor.cs)。它先探测音轨，再启动 VSPipe 和 FFmpeg。VSPipe 读取源视频，有 ASS 时在帧上烧录字幕，并经 Y4M 管道将画面送给 FFmpeg。FFmpeg 负责编码和音轨处理，成功后将临时输出提交到目标路径。

## 新代码放置规则

运行时诊断统一使用 `SekaiToolsBase.Logger`；需要结构化参数和异常对象时通过 `Logger.CreateLogger(category)` 获取共享 `ILogger`，保证控制台与应用日志面板接收相同记录。流程开始、完成、取消使用 Information，可恢复的异常使用 Warning，失败使用 Error；逐帧和周期检查点不添加 Information 日志。程序集解析期间先缓存诊断，待应用日志初始化后写入，避免加载 Logger 依赖时递归解析。`Tools` 下探针和基准工具的 Console JSON/结果输出属于命令行输出协议，保留原格式。

- 游戏 JSON、Story 或翻译领域规则：`SekaiToolsBase`
- 网络服务地址及默认数据源端点：根目录 `network-endpoints.json`，由 `SekaiToolsConfiguration` 负责加载与校验
- 正式/隔离测试数据根解析：`SekaiToolsConfiguration.ApplicationPaths`；GUI、Infrastructure 和 Fetch 共用，Media 临时区通过子进程 TEMP/TMP 隔离，不增加反向依赖
- ASS 格式及渲染字符串模型：`SekaiToolsSubtitles`
- 视频识别与字幕生成算法：`SekaiToolsCore`
- FFmpeg/VapourSynth 流程：`SekaiToolsMedia`
- HTTP 游戏数据访问：`SekaiToolsFetch`
- 文件系统、资源服务器、进度历史实现：`SekaiToolsInfrastructure`
- WPF 控件、依赖 WPF 的 ViewModel、通知、电源请求：`SekaiToolsGUI`
- 无 WPF 依赖的工作台模型、剧情筛选与排序和顺序队列：`SekaiToolsWorkbench`。GUI 与非 UI 测试引用同一程序集。
- 字幕识别任务的启动、恢复与结果收集：`SekaiToolsCore.Process.SubtitleRecognitionSession`，由 GUI 和 Host 共用。检查点收尾由 Core 的 `ProcessingCheckpointSession` 根据处理结果决定，文件写入由 Infrastructure 实现。

当一个功能同时涉及 UI 和业务流程时，先在非 UI 项目中设计参数、结果和进度模型，再由 GUI 做绑定与交互编排。

macOS 移植范围、原生依赖门槛和待验收项见 [macOS 首版移植](docs/macos-port.md)。`Host` 依赖 Core、Base、Infrastructure、Fetch 和 Configuration，不引用 WPF GUI。Swift Package 不纳入 .NET 解决方案，由 macOS 开发脚本与 CI 构建。
