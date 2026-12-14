using System.Security.Cryptography;
using System.Text.Json.Serialization;
using SekaiToolsBase.Story;
using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsCore.Process.Model;
using ProcessConfig = SekaiToolsCore.Process.Config.Config;

namespace SekaiToolsCore.Process;

public sealed record FileFingerprint(long Length, long LastWriteTimeUtcTicks, string SampleHash)
{
    private const int SampleSize = 64 * 1024;

    public string? ContentHash { get; init; }

    public static FileFingerprint Create(string path, bool hashEntireFile = false)
    {
        var info = new FileInfo(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var firstLength = (int)Math.Min(SampleSize, stream.Length);
        var buffer = new byte[firstLength];
        stream.ReadExactly(buffer);
        hash.AppendData(buffer);

        if (stream.Length > SampleSize)
        {
            stream.Position = stream.Length - SampleSize;
            stream.ReadExactly(buffer);
            hash.AppendData(buffer);
        }

        hash.AppendData(BitConverter.GetBytes(stream.Length));
        var sample = Convert.ToHexString(hash.GetHashAndReset());
        stream.Position = 0;
        return new FileFingerprint(stream.Length, info.LastWriteTimeUtc.Ticks, sample)
        {
            ContentHash = hashEntireFile ? Convert.ToHexString(SHA256.HashData(stream)) : null
        };
    }

    public bool MatchesContent(FileFingerprint current)
    {
        return Length == current.Length && (ContentHash == null
            ? SampleHash == current.SampleHash
            : ContentHash == current.ContentHash);
    }
}

public sealed record VideoStateMetadata(int Width, int Height, int FrameCount, double Fps)
{
    public static VideoStateMetadata From(VideoInfo videoInfo)
    {
        return new VideoStateMetadata(videoInfo.Resolution.Width, videoInfo.Resolution.Height,
            videoInfo.FrameCount, videoInfo.Fps.Fps());
    }
}

public sealed record ScriptEventStructure(string Type, int? CharacterId = null, string? Speaker = null,
    bool CloseWindow = false, bool Shake = false)
{
    internal static ScriptEventStructure From(BaseStoryEvent item)
    {
        return item is DialogStoryEvent dialog
            ? new(item.Type, dialog.CharacterId, dialog.CharacterOriginal, dialog.CloseWindow, dialog.Shake)
            : new(item.Type);
    }
}

public sealed record ProcessingStateMetadata(
    FileFingerprint Video,
    FileFingerprint Script,
    FileFingerprint? Translation,
    VideoStateMetadata VideoInfo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConfigHash)
{
    public string? CaptureIdentity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RecognitionIdentity { get; init; }
    public ScriptEventStructure[]? ScriptStructure { get; init; }
    public string? ScriptScenarioId { get; init; }

    public static ProcessingStateMetadata Create(ProcessConfig config, VideoStateMetadata videoInfo, Story? story = null)
    {
        story ??= Story.FromFile(config.ScriptFilePath, config.TranslateFilePath);
        return new ProcessingStateMetadata(
            FileFingerprint.Create(config.VideoFilePath, hashEntireFile: true),
            FileFingerprint.Create(config.ScriptFilePath),
            null,
            videoInfo,
            null)
        {
            ScriptStructure = story.Events.Select(ScriptEventStructure.From).ToArray(),
            ScriptScenarioId = story.ScenarioId
        };
    }
}

public enum ProcessingStateCompatibilityStatus
{
    Compatible,
    Incompatible
}

public sealed record ProcessingStateCompatibilityResult(
    ProcessingStateCompatibilityStatus Status,
    string Message)
{
    public bool CanRestore => Status == ProcessingStateCompatibilityStatus.Compatible;
}

public static class ProcessingStateCompatibility
{
    public const string CurrentVersion = "2.0";

    public static ProcessingStateCompatibilityResult ValidateAndMigrate(
        ProcessingState state,
        ProcessConfig config,
        ProcessingStateMetadata currentMetadata)
    {
        if (state.Version == "1.0")
            return Incompatible("旧版记录没有视频哈希和剧本结构，无法验证素材是否一致");

        if (state.Version != CurrentVersion)
            return Incompatible($"不支持的任务记录版本：{state.Version}");

        if (state.Metadata is not { } saved)
            return Incompatible("任务记录缺少素材校验信息");

        if (saved.Video == null || !saved.Video.MatchesContent(currentMetadata.Video))
            return Incompatible("视频文件内容与任务记录不一致");

        if (saved.ScriptStructure is { } structure)
        {
            if (saved.ScriptScenarioId != currentMetadata.ScriptScenarioId)
                return Incompatible("剧本结构已改变：剧情 ID 与任务记录不一致");
            var currentStructure = currentMetadata.ScriptStructure;
            if (currentStructure == null || structure.Length != currentStructure.Length)
                return Incompatible("剧本结构已改变：识别事件数量与任务记录不一致");
            for (var index = 0; index < structure.Length; index++)
                if (structure[index] != currentStructure[index])
                    return Incompatible($"剧本结构已改变：第 {index + 1} 个识别事件与任务记录不一致");
        }
        else if (saved.Script == null || !saved.Script.MatchesContent(currentMetadata.Script))
        {
            return Incompatible("旧版记录未保存剧本结构，且当前剧本的文件指纹与记录不一致");
        }

        if (saved.CaptureIdentity != currentMetadata.CaptureIdentity)
            return Incompatible("当前视频捕获模式与任务记录不一致");

        if (!string.Equals(saved.RecognitionIdentity, currentMetadata.RecognitionIdentity, StringComparison.Ordinal))
            return Incompatible("当前识别处理器与断点记录不一致");

        if (state.StopReason != ProcessStopReason.Completed && saved.VideoInfo != currentMetadata.VideoInfo)
            return Incompatible("当前解码得到的视频分辨率、帧数或帧率与断点记录不一致");

        return new ProcessingStateCompatibilityResult(ProcessingStateCompatibilityStatus.Compatible, "任务记录兼容");
    }

    private static ProcessingStateCompatibilityResult Incompatible(string reason)
    {
        return new ProcessingStateCompatibilityResult(ProcessingStateCompatibilityStatus.Incompatible, reason);
    }
}
