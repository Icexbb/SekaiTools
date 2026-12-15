using System.Xml.Linq;

namespace SekaiTools.Tests;

/// <summary>用项目引用白名单核对产品层之间的直接依赖。</summary>
public class ProjectDependencyTests
{
    public static TheoryData<string, string[]> AllowedDependencies => new()
    {
        { "SekaiToolsBase", [] },
        { "SekaiToolsConfiguration", [] },
        { "SekaiToolsSubtitles", [] },
        { "SekaiToolsMedia", ["SekaiToolsBase"] },
        { "SekaiToolsFetch", ["SekaiToolsBase", "SekaiToolsConfiguration"] },
        { "SekaiToolsCore", ["SekaiToolsBase", "SekaiToolsSubtitles"] },
        {
            "SekaiToolsInfrastructure",
            ["SekaiToolsBase", "SekaiToolsConfiguration", "SekaiToolsCore", "SekaiToolsMedia"]
        },
        {
            "SekaiToolsGUI",
            [
                "SekaiToolsFetch", "SekaiToolsConfiguration", "SekaiToolsCore", "SekaiToolsInfrastructure",
                "SekaiToolsMedia", "SekaiToolsSubtitles", "SekaiToolsWorkbench"
            ]
        },
        {
            "SekaiToolsWorkbench",
            ["SekaiToolsFetch", "SekaiToolsBase", "SekaiToolsConfiguration", "SekaiToolsCore"]
        },
        { "SekaiToolsUpdater", ["SekaiToolsConfiguration"] }
    };

    [Theory]
    [MemberData(nameof(AllowedDependencies))]
    public void 产品项目只引用允许的直接依赖(string projectName, string[] expectedDependencies)
    {
        var root = FindRepositoryRoot();
        var projectPath = Path.Combine(root, projectName, $"{projectName}.csproj");
        var document = XDocument.Load(projectPath);
        var actualDependencies = document.Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFileNameWithoutExtension(path!))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.Equal(expectedDependencies.Order(StringComparer.OrdinalIgnoreCase), actualDependencies);
    }

    [Fact]
    public void GUI发布目标会显式还原并发布Updater()
    {
        var root = FindRepositoryRoot();
        var projectPath = Path.Combine(root, "SekaiToolsGUI", "SekaiToolsGUI.csproj");
        var document = XDocument.Load(projectPath);
        var buildUpdater = document.Descendants("Target")
            .Single(element => element.Attribute("Name")?.Value == "BuildUpdater");
        var updaterBuild = buildUpdater.Descendants("MSBuild")
            .Single(element => string.Equals(element.Attribute("Projects")?.Value,
                @"..\SekaiToolsUpdater\SekaiToolsUpdater.csproj", StringComparison.OrdinalIgnoreCase));
        var targets = updaterBuild.Attribute("Targets")?.Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

        Assert.Contains("Restore", targets);
        Assert.Contains("Publish", targets);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SekaiTools.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("无法从测试输出目录定位 SekaiTools.sln");
    }
}
