using SekaiToolsBase.Story;
using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;
using ProcessConfig = SekaiToolsCore.Process.Config.Config;
using SekaiToolsCore.Process.Config;

namespace SekaiToolsCore.Process;

public sealed class CompletedSubtitleHistory
{
    private readonly ProcessConfig _config;
    private readonly SubtitleExportInfo _info;

    private CompletedSubtitleHistory(ProcessConfig config, VideoInfo video, SubtitleRecognitionResult result)
    {
        _config = config;
        Video = video;
        Result = result;
        _info = new SubtitleExportInfo("SekaiTools 自动轴机", VideoProcessor.GetProgramVersion(), "已完成",
            Path.GetFileName(config.VideoFilePath), Path.GetFileName(config.ScriptFilePath),
            Path.GetFileName(config.TranslateFilePath), result.Report);
    }

    public VideoInfo Video { get; }
    public SubtitleRecognitionResult Result { get; }

    public static CompletedSubtitleHistory Load(ProcessConfig config, ProcessingState state)
    {
        if (state.StopReason != ProcessStopReason.Completed || state.Metadata is not { VideoInfo: { } videoMetadata })
            throw new InvalidDataException("历史记录缺少已完成的识别结果或视频信息");

        var story = Story.FromFile(config.ScriptFilePath, config.TranslateFilePath);
        var current = ProcessingStateMetadata.Create(config, videoMetadata, story) with
        {
            // History uses the saved time basis. No capture implementation is opened.
            CaptureIdentity = state.Metadata.CaptureIdentity,
            RecognitionIdentity = state.Metadata.RecognitionIdentity
        };
        var compatibility = ProcessingStateCompatibility.ValidateAndMigrate(state, config, current);
        if (!compatibility.CanRestore)
            throw new InvalidDataException($"无法加载历史记录: {compatibility.Message}");

        var video = new VideoInfo(config.VideoFilePath, videoMetadata);
        if (state.Timecodes.Count > 0) video.Fps.RestoreTimecodes(state.Timecodes);

        var dialogs = story.Dialogs().Select(item => new DialogBaseFrameSet(item, video.Fps)).ToList();
        var banners = story.Banners().Select(item => new BannerBaseFrameSet(item, video.Fps)).ToList();
        var markers = story.Markers().Select(item => new MarkerBaseFrameSet(item, video.Fps)).ToList();
        ApplyTrack(dialogs, state.Dialog?.FrameSets, TimelineFrameSetState.Apply);
        ApplyTrack(banners, state.Banner?.FrameSets, TimelineFrameSetState.Apply);
        ApplyTrack(markers, state.Marker?.FrameSets, TimelineFrameSetState.Apply);
        var diagnostics = (state.Dialog?.Diagnostics ?? [])
            .Concat(state.Banner?.Diagnostics ?? []).Concat(state.Marker?.Diagnostics ?? [])
            .Select(item => new MatcherDiagnostic(item.Matcher, item.TargetIndex, item.FrameIndex, item.Reason))
            .ToArray();
        var report = ProcessingResultReport.Create(state.StopReason, dialogs, banners, markers, diagnostics);
        return new CompletedSubtitleHistory(config, video, new SubtitleRecognitionResult(state.StopReason, report,
            dialogs.Where(item => !item.IsEmpty()).ToList(), banners.Where(item => !item.IsEmpty()).ToList(),
            markers.Where(item => !item.IsEmpty()).ToList()));
    }

    public Subtitle Export(SubtitleRecognitionResult result, ITemplateResourceProvider resources,
        ExportStyleConfig options, SubtitleStaffCredit? staffCredit = null,
        IDialogTextEffect? textEffect = null, SubtitleGenerationProfile? profile = null) =>
        SubtitleExporter.Make(Video, _config, resources, _info with { ResultReport = result.Report },
            result.Dialogs, result.Banners, result.Markers, options, staffCredit, textEffect, profile);

    private static void ApplyTrack<TTrack, TState>(IReadOnlyList<TTrack> track, IReadOnlyList<TState>? saved,
        Action<TTrack, TState> apply)
    {
        if (saved == null) return;
        for (var i = 0; i < Math.Min(track.Count, saved.Count); i++)
            apply(track[i], saved[i]);
    }
}
