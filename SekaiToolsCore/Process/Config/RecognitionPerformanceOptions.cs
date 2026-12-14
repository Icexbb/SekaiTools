namespace SekaiToolsCore.Process.Config;

public enum RecognitionPerformanceMode
{
    MemorySaving,
    Automatic,
    HighPerformance
}

public sealed record RecognitionPerformanceOptions
{
    public RecognitionPerformanceMode Mode { get; init; } = RecognitionPerformanceMode.Automatic;
    public int MemoryBudgetMiB { get; init; } = 2048;
    public bool EnableFramePrefetch { get; init; } = true;
    public bool PrepareGrayFrames { get; init; }
    public bool CollectDetailedMetrics { get; init; }
    public bool EnableParallelTrackRecognition { get; init; } = true;

    /// <summary>可选预读帧数上限；仍受性能模式及可用内存预算约束。</summary>
    public int? FrameBufferCapacity { get; init; }

    /// <summary>实验性文本存在探测，默认关闭；弱匹配时恢复完整搜索。</summary>
    public bool UseContentPositionHints { get; init; }

    public int GetFrameCapacity(int width, int height, long availableBytes)
    {
        if (!EnableFramePrefetch || width <= 0 || height <= 0 || availableBytes <= 0) return 0;
        var cap = Mode switch
        {
            RecognitionPerformanceMode.MemorySaving => 128,
            RecognitionPerformanceMode.HighPerformance => Math.Clamp(MemoryBudgetMiB, 128, 4096),
            _ => 512
        };
        // Leave headroom for the existing decoder, matchers, UI and other applications.
        var budget = Math.Min((long)cap * 1024 * 1024, availableBytes / 4);
        var frameBytes = checked((long)width * height * (PrepareGrayFrames ? 4 : 3));
        var reserveMiB = Mode == RecognitionPerformanceMode.MemorySaving ? 64 : 96;
        var count = Math.Max(0, budget - reserveMiB * 1024L * 1024) / frameBytes;
        var maxFrames = Mode switch
        {
            RecognitionPerformanceMode.MemorySaving => 4,
            RecognitionPerformanceMode.HighPerformance => 32,
            _ => 16
        };
        if (FrameBufferCapacity is { } requested)
            maxFrames = Math.Min(maxFrames, Math.Clamp(requested, 0, 32));
        return count < 2 ? 0 : (int)Math.Min(count, maxFrames);
    }
}