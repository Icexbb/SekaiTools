using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;

namespace SekaiToolsCore.Process;

public sealed record SubtitleRecognitionResult(
    ProcessStopReason StopReason,
    ProcessingResultReport Report,
    List<DialogBaseFrameSet> Dialogs,
    List<BannerBaseFrameSet> Banners,
    List<MarkerBaseFrameSet> Markers);

/// <summary>统一桌面界面与命令宿主的识别生命周期，并通过传入的契约访问资源和检查点。</summary>
public sealed class SubtitleRecognitionSession(
    Config.Config config,
    VideoProcessCallbacks callbacks,
    ITemplateResourceProvider resourceProvider,
    IProcessingStatePersistence persistence,
    IVideoCaptureFactory? captureFactory = null,
    SubtitleGenerationProfile? generationProfile = null, IDialogTextEffect? textEffect = null,
    RecognitionProcessorProfile? recognitionProfile = null) : IDisposable
{
    public VideoProcessor Processor { get; } = new(config, callbacks, resourceProvider, persistence, captureFactory, recognitionProfile);

    public void Start(string saveKey, ProcessingState? resumeState = null, Action? onRestored = null)
    {
        if (resumeState != null)
        {
            Processor.ApplyState(resumeState);
            onRestored?.Invoke();
        }

        Processor.EnableProgressSaving(saveKey);
        Processor.StartProcess();
    }

    public async Task WaitAsync(CancellationToken token = default)
    {
        using var cancellation = token.Register(Stop);
        await Processor.WaitForCompletionAsync().ConfigureAwait(false);
    }

    public void Stop() => Processor.StopProcess();

    public Task StopAsync() => Processor.StopProcessAsync();

    public void Dispose() => Processor.Dispose();

    public Subtitle Export(SubtitleRecognitionResult result, ExportStyleConfig? options = null,
        SubtitleStaffCredit? staffCredit = null)
    {
        return SubtitleExporter.Make(Processor.VideoInfo, config, resourceProvider,
            Processor.CaptureExportInfo() with { ResultReport = result.Report },
            result.Dialogs, result.Banners, result.Markers, options, staffCredit, textEffect, generationProfile);
    }

    public SubtitleRecognitionResult CollectResult()
    {
        List<DialogBaseFrameSet> dialogs = [];
        List<BannerBaseFrameSet> banners = [];
        List<MarkerBaseFrameSet> markers = [];
        Processor.ReplayExportableCallbacks(dialogs.Add, banners.Add, markers.Add);
        return new SubtitleRecognitionResult(Processor.StopReason, Processor.ResultReport, dialogs, banners, markers);
    }
}
