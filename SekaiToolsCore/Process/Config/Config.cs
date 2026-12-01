namespace SekaiToolsCore.Process.Config;

public class Config
{
    public Config(
        string videoFilePath,
        string scriptFilePath,
        string translateFilePath,
        StyleFontConfig styleFontConfig = default,
        ExportStyleConfig exportStyleConfig = default,
        TypewriterSetting typerSetting = default,
        MatchingThreshold? matchingThreshold = null,
        RecognitionPerformanceOptions? performanceOptions = null
    )
    {
        if (!Path.Exists(videoFilePath))
            throw new FileNotFoundException($"找不到视频文件：{videoFilePath}", videoFilePath);
        if (!Path.Exists(scriptFilePath))
            throw new FileNotFoundException($"找不到剧本文件：{scriptFilePath}", scriptFilePath);
        if (translateFilePath != "" && !Path.Exists(translateFilePath))
            throw new FileNotFoundException($"找不到翻译文件：{translateFilePath}", translateFilePath);

        VideoFilePath = videoFilePath;
        ScriptFilePath = scriptFilePath;
        TranslateFilePath = translateFilePath;

        StyleFontConfig = styleFontConfig;
        ExportStyleConfig = exportStyleConfig;

        TyperSetting = typerSetting;
        MatchingThreshold = matchingThreshold ?? new MatchingThreshold();
        PerformanceOptions = performanceOptions ?? new RecognitionPerformanceOptions();
    }

    public string VideoFilePath { get; }
    public string ScriptFilePath { get; }
    public string TranslateFilePath { get; }

    public TypewriterSetting TyperSetting { get; }

    public MatchingThreshold MatchingThreshold { get; }
    public RecognitionPerformanceOptions PerformanceOptions { get; }

    public StyleFontConfig StyleFontConfig { get; }

    public ExportStyleConfig ExportStyleConfig { get; }
}
