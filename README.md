# Sekai Tools

Sekai Tools 是面向《Project SEKAI》剧情字幕制作的 Windows 桌面工具。它将游戏内录视频、游戏剧本与翻译文本结合，自动识别对话、横幅和地点角标的出现时间，生成带有游戏风格、遮罩和打字机效果的 ASS 字幕。

适用于三周年后剧情界面的录制素材，支持分辨率自适应。自动轴机依赖画面模板与剧本匹配，不会自动听录或翻译；使用前需要准备与视频对应的剧本和翻译。

[下载发布版](https://github.com/Icexbb/SekaiTools/releases/latest) · [版本更新记录](release-notes/) · [反馈问题](https://github.com/Icexbb/SekaiTools/issues)

## 功能

| 页面 | 用途 |
| --- | --- |
| 自动轴机 | 按队列识别剧情时间轴，预览和编辑语句，导出 ASS 字幕，恢复进度或加载历史结果 |
| 脚本翻译 | 载入游戏剧本，编辑角色名、对话和效果文本，载入参考翻译，保存翻译 TXT |
| 数据下载 | 下载主线、活动、特殊、角色剧情与地图对话剧本，按数据源管理缓存 |
| 视频压制 | 将 ASS 字幕压入视频，或仅转码，支持画质、速度和线程设置及任务队列 |
| 设置与关于 | 设置代理、字幕字体、导出样式、识别性能与预览播放方式，查看运行日志 |

## 安装与启动

1. 准备 Windows x64 环境。当前程序目标平台为 Windows 10 版本 2004（Build 19041）及以上。
2. 安装 [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/11.0)，在下载页选择 **Windows x64** 的桌面运行时。普通 .NET Runtime 不包含 WPF 所需组件。
3. 在 [Releases](https://github.com/Icexbb/SekaiTools/releases) 下载 `SekaiTools-<版本号>.7z`，完整解压到一个可写目录。
4. 运行 `SekaiToolsGUI.exe`。保留同目录的 `libs/`、`runtimes/`、`tools/updater/` 及配置文件，不要只复制主程序 EXE。

从使用 .NET 10 的旧版升级时，请先安装 .NET 11 Desktop Runtime x64，再选择「重启并更新」。

发现更新时，程序会先询问是否下载。选择“暂不更新”后，本次启动不会下载更新，下次启动时会重新检查。确认下载后，程序会在后台下载并校验。顶部显示“重启并更新”后，可以选择何时重启。安装或启动失败时，更新助手会尝试恢复旧版。若更新中断后主程序无法启动，可运行同目录下的 `tools/updater/Updater.exe` 恢复。

更新工作目录位于用户目录下的 `SekaiTools/Update/`，与默认脚本目录 `SekaiTools/Scripts/` 并列。每个程序安装目录对应独立的更新工作目录；正常更新完成后会清理下载包、解压文件和旧版备份。

5. 首次使用自动轴机或视频压制时，等待程序下载和校验所需资源。网络访问失败时，在“设置与关于”检查代理，再重试。

## 快速开始：从录制视频到字幕

在数据下载、脚本翻译、自动轴机和视频压制页面，可点击「使用说明」或在页面内按 `F1` 查看操作指引。

```text
数据下载：取得对应的游戏剧本
    ↓
脚本翻译：填写翻译并保存 TXT
    ↓
自动轴机：加入视频、剧本、翻译，等待识别
    ↓
预览与编辑：复核时间和文本，输出 ASS
    ↓
视频压制：选择视频与 ASS，输出带字幕的 MP4（可选）
```

### 1. 准备素材

每个字幕任务需要以下三个文件：

| 文件 | 格式与要求 |
| --- | --- |
| 视频 | 文件选择器支持 `.mp4`、`.avi`、`.mkv`、`.webm`、`.wmv`；实际能否读取取决于编码。使用固定帧率、保留完整剧情画面的录制素材 |
| 剧本 | 对应剧情的游戏脚本 `.json` 或 `.asset`，可通过“数据下载”取得 |
| 翻译 | UTF-8 编码的 `.txt`，对话和效果条目的数量、类型及顺序必须与剧本对应 |

视频中的剧情顺序应与剧本一致。裁切、跳过剧情、界面布局变化或画面被遮挡都可能造成漏识别；变帧率素材建议先转为固定帧率再制作时间轴。

可以把同一剧情的素材放在同一个目录，并使用相同的文件名主体：

```text
素材/
├── story_001.mp4
├── story_001.json
└── story_001.txt
```

添加字幕任务时勾选“自动选择同名剧本、翻译或视频文件”，选择其中一个文件后，程序会查找同目录的配套文件。加入队列前仍需核对三个路径。

### 2. 下载剧本

1. 打开“数据下载”，选择“数据源”。
2. 切换到主线剧情、活动剧情、特殊剧情、角色剧情或地图对话分类。
3. 将需要的剧情加入右侧「下载列表」，再点击「开始下载」。有本地剧本的已完成任务可点击「在翻译中打开」直接载入。
4. 地图对话可组合地点、角色、ID / TalkId 范围及活动等筛选条件。勾选「选择当前结果」后点击「加入已选」可将当前结果加入列表，再点击「开始下载」。

切换数据源会重新加载对应列表，各数据源缓存独立保存。列表过旧时使用「刷新当前列表」。缓存异常时可用「清除列表缓存」后重新加载。活动追加等带“推断”标识的筛选结果不代表官方首次追加时间，详见[地图对话筛选说明](docs/action-story-filtering.md)。

### 3. 编辑翻译

1. 打开“脚本翻译”，点击“载入剧本”，选择刚取得的游戏剧本。
2. 根据原文填写角色名称、对话及横幅等效果文本。
3. 已有翻译可通过「载入译文」继续编辑；「载入参考」可用于对照。
4. 点击“保存”，将翻译保存为 `.txt`，供自动轴机使用。导出格式默认选择 TXT v2，也可切换为旧 TXT；两种格式导入导出时都会逐行去掉正文首尾空白再合并，并兼容 LF 和 CRLF 换行。

建议使用内嵌编辑器生成翻译文件。TXT v2 使用 `@scenario` 对应剧本内部的 `ScenarioId`，使用 `@dialog:001[说话人]`、`@banner:001` 和 `@marker:005` 标记条目；正文支持多行，可以移动完整条目，但请保留标记及编号。以 `#` 开头的行为注释，特殊正文行首需要转义。完整规则见 [翻译 TXT 格式 v2](docs/translation-format-v2.md)，闪回来源与保存标签见 [翻译编辑](docs/translation.md)。

旧 TXT（v1）仍支持加载和导出，完整语法见 [翻译 TXT 格式 v1](docs/translation-format-v1.md)。手动编辑旧格式时注意：

- 对话使用全角冒号 `：` 分隔角色名与正文，例如 `初音未来：大家好！`。
- 效果文本独占一行，不使用角色名与冒号前缀。
- 空行和以 `#` 开头的注释行会被忽略，不计入翻译条目。
- 不要随意增加、删除或重新排列条目；必须保留剧本需要的对话和效果项。

### 4. 添加并识别字幕任务

1. 打开“自动轴机”，点击左侧“添加”。
2. 在“添加字幕任务”窗口选择视频、剧本和翻译文件，也可将文件拖入素材选择区域。
3. 核对路径后点击“加入队列”。任务按顺序自动处理，等待任务可拖动排序。
4. 点击左侧任务查看它的识别进度、画面预览，以及对话、横幅和标签结果。

也可以在翻译页点击「创建轴机任务」，带入当前剧本和磁盘上的译文。补选视频并确认素材后再加入队列。先保存想带入的编辑内容。

需要中断时点击“终止任务”。已识别的部分结果可输出，但应人工复核。新建任务独立保存检查点；下次进入字幕页时仅提供一次恢复机会。关闭恢复提示即放弃恢复，恢复后的任务再次关闭也不再保留恢复记录；需要保留结果时请在本次会话内导出。“历史”用于加载之前完成的识别结果，不会自动重新识别。历史任务仍需要原视频才能进行音视频预览。

关闭主窗口时，程序会停止推进队列并等待当前处理器保存和退出。

### 5. 复核、编辑与输出

1. 在识别结果中检查文本、开始和结束时间，尤其留意未完整识别的任务。
2. 使用语句预览在任务内播放对应片段；编辑按钮可展开并定位时间轴，通过帧画面和播放光标检查边界。
3. 根据需要调整时间、文本与分行。分隔语句时可分别预览前后两段；横幅和标签也支持编辑预览。编辑入口按当前任务状态启用。
   原文为三行时，译文加权总长度超过 37 字才默认启用分行；较短译文仍可手动分行。长度按中文等非 ASCII 字符 1 字、其他 ASCII 字符 1/2 字、英文句点 `.` 1/3 字计算，界面保留一位小数（例如 `......` 显示为 `2.0`）。
4. 点击「输出」，选择保存位置，并按需填写制作人员信息，保存 ASS 字幕。保存成功后可打开保存位置，或点击「创建压制任务」带入原视频与刚输出的 ASS。

“设置与关于”中的字体和导出样式会影响生成的字幕。压制或在其他设备播放时，应安装字幕使用的字体，以减少替换字体造成的排版差异。

语句预览默认自动选择播放器：优先使用 WPF 内嵌播放，系统解码失败时回退到 OpenCV + NAudio。可在设置中指定播放方式。预览用于复核片段时间与内容，最终字幕样式应以导出的 ASS 或压制结果为准。

## 视频压制

1. 打开「视频压制」，等待压制环境准备完成，再点击「添加」。从轴机进入时会预填源视频和字幕。
2. 选择源视频及字幕 `.ass`；字幕可留空，留空时仅转码。
3. 选择输出 `.mp4` 路径，设置画质、编码速度和线程数。
4. 点击「添加任务」。确认入队后，任务按列表顺序自动执行。
5. 等待任务结束，查看输出视频。需要停止时取消对应任务。

画质提供高质量（CRF 18）、均衡（CRF 21）、小体积（CRF 25）和自定义选项。CRF 越低画质通常越高、文件越大；较慢的编码速度通常可提高同等画质下的压缩率。编码线程数 `0` 表示自动。详见[视频压制性能说明](docs/video-suppression-performance.md)。

## 常见问题

| 问题 | 检查方法 |
| --- | --- |
| 提示缺少 .NET 或无法启动 | 安装 .NET 11 Desktop Runtime x64，确认完整解压且依赖目录仍在主程序旁 |
| 剧本列表或资源下载失败 | 检查网络、当前数据源和代理；必要时清除缓存、刷新列表，并查看运行日志 |
| 无法加入字幕队列 | 视频、剧本和翻译三个文件都需要存在；核对文件路径及格式 |
| 提示翻译与剧本不适用 | 用“脚本翻译”载入对应剧本，检查条目数量、顺序和全角冒号格式 |
| 识别不完整或时间偏移 | 核对视频与剧本是否对应，检查帧率、裁切和跳过剧情情况，预览并修正识别结果 |
| 语句预览无声音或画面异常 | 在设置中切换预览播放方式，检查素材编码；历史任务需保留原视频 |
| 字幕字体或排版与预期不同 | 检查字幕字体是否已安装、导出样式是否正确，并查看最终 ASS 或压制结果 |
| 内存占用较高 | 使用自动模式，适当降低预读帧数上限，或关闭处理预览 |
| 周期彩色读取选项不可用 | 此项需要通过资格检查的实验运行库，常规发布包可能不可用；保持关闭即可使用普通识别 |

在“设置与关于”页面底部点击“运行日志”，打开独立日志窗口查看诊断。支持按等级筛选、清空日志和自动滚动；关闭窗口不清除日志，再次打开可继续查看。反馈问题时请附版本号、操作步骤、异常信息及必要的日志；分享日志前检查其中的本地路径等个人信息。

## 从源码构建

在 Windows 上安装 .NET 11 SDK，克隆仓库后在根目录运行：

```powershell
dotnet build SekaiTools.sln -c Release
dotnet test SekaiTools.sln -c Release
dotnet publish SekaiToolsGUI/SekaiToolsGUI.csproj -c Release -o Build/
```

发布命令会构建独立 Updater 并整理依赖目录，输出主程序位于 `Build/SekaiToolsGUI.exe`。

完整功能规则、配置说明及开发资料见[文档索引](docs/README.md)。贡献和发布遵循[项目提交与版本发布规范](docs/sekaitools-release-conventions.md)。发布时可使用 [`sekai-release`](.agents/skills/sekai-release/SKILL.md)。

## 项目架构

[查看代码模块架构图](ARCHITECTURE.md#代码模块架构)

箭头从调用或组装方指向被调用模块。Windows 工作台在同一进程运行编辑、识别和压制编排。macOS 客户端经子进程的 JSON Lines 协议调用 Host，共用游戏数据、翻译和识别能力。识别核心通过接口获取模板、写入检查点和记录历史，由 Infrastructure 实现这些接口。下表覆盖全部项目及开发工具。

| 模块 | 架构职责与代码入口 |
| --- | --- |
| [SekaiToolsGUI](SekaiToolsGUI/) | Windows WPF 组合根。负责导航、页面交互、Windows 集成和业务组件组装，入口见 [App](SekaiToolsGUI/App.xaml.cs)。 |
| [SekaiToolsWorkbench](SekaiToolsWorkbench/) | 无 WPF 依赖的工作台模型。包含翻译编辑及撤销、剧情筛选、导出选项和顺序任务队列，入口见 [TranslatePageModel](SekaiToolsWorkbench/ViewModel/Translate/TranslatePageModel.cs) 和 [SequentialTaskQueue](SekaiToolsWorkbench/Service/SequentialTaskQueue.cs)。 |
| [SekaiToolsMac](SekaiToolsMac/) | Apple Silicon SwiftUI 客户端。界面和文件选择在 Swift 侧运行，[HostClient](SekaiToolsMac/Sources/SekaiToolsMac/HostClient.swift) 通过标准输入输出和 Host 子进程通信。 |
| [SekaiToolsHost](SekaiToolsHost/) | 本地命令宿主。[Program](SekaiToolsHost/Program.cs) 分发翻译、下载和识别请求，输出进度与结果，诊断写入标准错误。 |
| [SekaiToolsBase](SekaiToolsBase/) | 游戏 DTO、剧本及翻译领域规则、共享日志和代理配置。[Story](SekaiToolsBase/Story/Story.cs) 将剧本事件与翻译合并。 |
| [SekaiToolsConfiguration](SekaiToolsConfiguration/) | 加载和校验[网络端点](SekaiToolsConfiguration/NetworkEndpoints.cs)、翻译规则，并解析[正式与测试数据根](SekaiToolsConfiguration/ApplicationPaths.cs)。 |
| [SekaiToolsFetch](SekaiToolsFetch/) | 数据源选择、剧情目录、剧本与语音获取及缓存。[DownloadBatch](SekaiToolsFetch/DownloadBatch.cs) 管理有限并发、文件冲突和任务状态。 |
| [SekaiToolsCore](SekaiToolsCore/) | [识别会话](SekaiToolsCore/Process/SubtitleRecognitionSession.cs) 驱动视频解码和模板匹配，将事件位置与时序写入 FrameSet，再生成字幕。通过接口使用外部资源和存储。 |
| [SekaiToolsSubtitles](SekaiToolsSubtitles/) | ASS 文档、事件、样式、标签与绘图。由 [Subtitle](SekaiToolsSubtitles/SubStationAlpha/Subtitle.cs) 组装文档和写入 UTF-8 字幕文件。 |
| [SekaiToolsInfrastructure](SekaiToolsInfrastructure/) | 提供[模板与压制资源](SekaiToolsInfrastructure/Resources/ResourceManager.cs)，落实识别检查点和历史的文件存储。 |
| [SekaiToolsMedia](SekaiToolsMedia/) | [VideoSuppressor](SekaiToolsMedia/VideoSuppressor.cs) 编排 VSPipe 和 FFmpeg，管理转码、字幕烧录、进度和取消。 |
| [SekaiToolsUpdater](SekaiToolsUpdater/) | 独立 Windows 更新进程。[UpdateInstallation](SekaiToolsUpdater/UpdateInstallation.cs) 等待主程序退出，再应用更新或按日志恢复。由 GUI 发布流程打包到 `tools/updater/`。 |
| [SekaiTools.Tests](SekaiTools.Tests/) | 单元与兼容性回归，覆盖识别辅助逻辑、文件格式、持久化和[项目依赖边界](SekaiTools.Tests/ProjectDependencyTests.cs)。 |
| [SekaiTools.UITests](SekaiTools.UITests/) | 进程外 FlaUI/UIA3 验收。从[隔离测试实例](SekaiTools.UITests/Fixtures/ApplicationFixture.cs)执行真实桌面操作，并采集报告与失败现场。 |
| [Tools](Tools/) | 独立的开发脚本、故障探针与性能基准，包括[桌面测试入口](Tools/RunUITests.ps1)和[识别基准](Tools/RecognitionBenchmark/)。 |

依赖方向和代码放置规则见[架构说明](ARCHITECTURE.md)。字幕管线及 WPF 实现细节见[开发指南](docs/development-guide.md)。

### 功能模块内部架构

- [轴机](ARCHITECTURE.md#轴机)覆盖任务队列、逐帧识别、检查点与 ASS 导出。
- [下载](ARCHITECTURE.md#下载)覆盖数据源选择、浏览筛选、有限并发与文件写入。
- [翻译](ARCHITECTURE.md#翻译)覆盖输入校验、编辑与参考译文、撤销重做和 TXT 导出。
- [压制](ARCHITECTURE.md#压制)覆盖任务参数、VSPipe 帧处理、FFmpeg 编码与输出提交。

## 许可与声明

代码使用 [GNU AGPL v3](LICENSE) 许可。本项目使用的游戏素材版权属于 Colorful Palette 及 SEGA，本项目仅用于学习交流。

## 致谢

感谢 PJS 字幕组成员对本项目的支持和帮助。感谢 JetBrains 为本项目提供开发工具支持。
