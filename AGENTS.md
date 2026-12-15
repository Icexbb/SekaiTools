# SekaiTools 项目工作约定

本文件是仓库级工作入口，适用于自动化代理。开始改动前查看工作区状态，按任务范围阅读下方引用的项目文档和目标目录内的约定。保留用户已有的改动。

## 完成后自动提交

完成一项相对独立的修复、功能或文档变更，并通过与改动相应的验证后，在结束任务前自动创建本地 Git 提交，无需等待用户另行要求。每个提交只包含对应改动，提交前检查暂存区，提交后确认提交结果。提交标题遵循 Conventional Commits，描述使用中文。

提交和发布的完整规则见 [SekaiTools Git 提交与版本发布规范](docs/sekaitools-release-conventions.md)。版本准备和发布使用项目技能 [sekai-release](.agents/skills/sekai-release/SKILL.md)。推送、打标签和发布按用户授权的范围执行。

## 按任务查阅

- 查阅字幕处理管线、WPF 实现约定、运行时配置和调试环境变量时，阅读 [开发指南](docs/development-guide.md)。
- 调整项目职责、依赖、命名空间或新增代码时，阅读 [架构与项目边界](ARCHITECTURE.md)。产品项目使用 `SekaiTools<职责>` 命名，根命名空间与项目名一致。
- 涉及 WPF 交互或界面验证时，阅读 [Windows UI 自动化测试](docs/ui-automation.md)。使用独立应用数据目录，保护正式实例。汇报时注明已运行的桌面测试以及按配置跳过的用例。

## 构建与验证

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

解决方案目标框架为 .NET 11，由 `global.json` 选择 SDK。所有 C# 项目通过 `Directory.Build.props` 使用 C# 15 并启用可空引用类型。

## 自动构建产物保留规则

自动实验和验证输出统一放在 `.codex-build/`，优先复用任务输出目录。需要长期保留的实验在对应目录中放置 `.keep-build`，并在任务结束后及时解除不再需要的保护。

使用 `pwsh -NoProfile -File Tools/CleanBuildArtifacts.ps1` 预览，增加 `-Apply` 执行。默认清理超过 7 天的白名单二进制；总占用超过 20 GiB 时优先清理更旧候选。最近 24 小时有文件更新的目录组、`.keep-build`、`native` 与 `native-dependencies-pinned` 受保护，容量上限不覆盖保护。报告、日志、素材、源码以及 `.codex-build` 之外的目录不自动删除。检测到活动构建或实验时跳过；无法读取进程时停止，不绕过检查。不要把 Git 忽略视为可以删除任意文件的依据。完整规则见 [构建产物清理](docs/build-artifact-cleanup.md)。

## 代码格式

统一使用 .NET SDK 自带的 `dotnet format` 格式化 C# 代码，遵循根目录 `.editorconfig`（四个空格缩进），不要以 IDE 的个人格式设置覆盖仓库规范。

修改 C# 文件后、提交前，运行 `dotnet format SekaiTools.sln --no-restore`；首次使用或依赖变化时先执行 `dotnet restore SekaiTools.sln`。`Tools/` 下未加入主解决方案的工具项目，须对相应 `.csproj` 单独执行 `dotnet format <项目路径> --no-restore`，必要时先还原该项目。

格式验证使用同一命令附加 `--verify-no-changes`，必须成功退出。日常改动可用 `--include <文件或目录>` 限定本次修改范围；全仓库格式整理不使用范围限制，不包含生成文件。`dotnet format` 不负责格式化 XAML、MSBuild XML（`.csproj` / `.props` / `.targets`）或 Markdown，不能据此宣称这些文件也已格式化。

全仓库格式整理应独立提交，并完成解决方案构建及测试；日常格式化随对应功能提交，避免夹带无关文件改动。
