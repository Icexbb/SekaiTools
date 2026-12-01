# SekaiTools Git 提交与版本发布规范

本仓库采用 [Git 提交与版本发布通用规范](git-and-version-conventions.md)。本文规定 SekaiTools 的提交语言、版本字段、发布验证和交付方式。准备或发布版本时，可使用 [`sekai-release`](../.agents/skills/sekai-release/SKILL.md) 执行流程。

## Git 提交

提交标题的变更描述使用中文。完成相对独立的修复或功能并通过相应验证后，自动创建本地提交。每次提交只包含该修复或功能相关的改动。C# 格式化和验证命令见 [CLAUDE.md 的代码格式约定](../CLAUDE.md#代码格式)。

## 版本、发布说明与标签

- 主程序使用四段式 `MAJOR.MINOR.PATCH.MMdd`，例如 `1.5.0.0911`。前三段按通用规则递增，末段取 Asia/Hong_Kong 时区发布日的两位月份和两位日期。四段式是程序集版本约定，有别于标准 SemVer。以完整版本比较新旧，同日再次发布也须递增前三段。
- 在 [`SekaiToolsGUI/AssemblyInfo.cs`](../SekaiToolsGUI/AssemblyInfo.cs) 同步更新 `AssemblyVersion` 和 `AssemblyFileVersion`。核对 [`build.bat`](../build.bat) 的 `VERSION` 及本次打包、上传使用的其他版本字段。Updater 的独立程序集版本按自身需要维护。
- 在 [`release-notes/`](../release-notes/) 为每个新版本创建 `<完整版本号>.md`。以“主要更新”为标题，按实际内容选用“新增、优化、修复、工程、测试”，省略空分类。
- 发布提交使用 `chore(release): 提升版本至 <完整版本号>`。标签使用完整版本号，省略 `v` 前缀，并指向同时包含版本更新和发布说明的提交。发现已有同名说明或标签时，先核对其归属和指向，使用新的可用版本号发布。

## 本地发布验证

在仓库根目录执行以下命令。

```powershell
dotnet build SekaiTools.sln -c Release
dotnet test SekaiTools.sln -c Release
dotnet publish SekaiToolsGUI/SekaiToolsGUI.csproj -c Release -o Build/
```

优先使用上述命令。`build.bat` 会清理 Build 目录。指定其他发布目录时，将输出保留在当前工作区。

核对发布主程序及其版本、`libs/`、`Updater.exe`、`7zr.exe`、`network-endpoints.json` 和其他运行所需文件。`BuildUpdater` 负责生成并复制更新组件，`OrganizeOutput` 负责整理依赖。构建、测试和发布均通过后才创建标签。测试宿主连接超时与测试断言失败应分别记录，未执行的测试如实说明。确需启动程序验证时，保护用户数据并避免触发真实更新。

## 发布范围

仅整理发布说明时，交付对应的 Markdown 文件。准备版本时按任务范围完成版本同步、发布说明和验证。完整本地发布还应创建发布提交和标签。远程发布按用户授权的目标执行。

推送发布标签后，[GitHub Actions 发布工作流](../.github/workflows/release.yml) 在 Windows 上运行测试、发布 GUI，并创建 GitHub Release。远程交付完成前，核对工作流状态、Release 标签与说明、`SekaiTools-<完整版本号>.7z` 和配套 `.7z.sha256`，并验证归档的 SHA-256 与校验文件一致。
