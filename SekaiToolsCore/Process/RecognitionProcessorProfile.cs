using System.Text.Json;
using SekaiToolsBase.Story;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;
using ProcessConfig = SekaiToolsCore.Process.Config.Config;

namespace SekaiToolsCore.Process;

public sealed record RecognitionProcessorContext(VideoInfo Video, Story Story, ProcessConfig Config,
    ITemplateResourceProvider Resources);

/// <summary>Creates task-owned recognizers. Change the checkpoint identity when restore semantics change.</summary>
public sealed record RecognitionProcessorProfile(string CheckpointIdentity,
    Func<RecognitionProcessorContext, IContentRecognizer>? Content = null,
    Func<RecognitionProcessorContext, IDialogRecognizer>? Dialog = null,
    Func<RecognitionProcessorContext, IVisualTrackRecognizer<BannerBaseFrameSet, BannerMatcherStateDto>>? Banner = null,
    Func<RecognitionProcessorContext, IVisualTrackRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto>>? Marker = null);

/// <summary>Frame pixels are read-only and valid only for the duration of the call.</summary>
public interface IContentRecognizer : IDisposable
{
    bool Finished { get; }

    void Process(FrameMatchContext frame);

    void ForceFinish();

    JsonElement? SaveState() => null;

    void RestoreState(JsonElement state) =>
        throw new InvalidDataException("剧情探测处理器不能恢复此断点状态");
}

/// <summary>Checkpoint snapshots must own their state and use the matching track DTO schema.</summary>
public interface ITrackRecognizer<TTrack, TState> : IDisposable where TTrack : BaseFrameSet
{
    List<TTrack> Set { get; }
    List<MatcherDiagnostic> Diagnostics { get; }
    bool Finished { get; }

    int LastNotProcessedIndex();

    TState SaveState(bool checkpoint);

    void RestoreState(TState state);
}

public interface IDialogRecognizer : ITrackRecognizer<DialogBaseFrameSet, DialogMatcherStateDto>
{
    /// <returns>Whether dialogue was matched on this frame, used by the banner dispatch rule.</returns>
    bool Process(FrameMatchContext frame, int frameIndex, FrameMatchContext? previous, int previousIndex);
}

/// <summary>Calls are sequential per track. Different tracks may process the same read-only pixels concurrently.</summary>
public interface IVisualTrackRecognizer<TTrack, TState> : ITrackRecognizer<TTrack, TState>
    where TTrack : BaseFrameSet
{
    bool IsTracking { get; }

    bool Probe(FrameMatchContext frame);

    void Process(FrameMatchContext frame, int frameIndex, FrameMatchContext? previous, int previousIndex);
}
