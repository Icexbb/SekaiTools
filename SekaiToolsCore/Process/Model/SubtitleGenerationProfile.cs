using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;

namespace SekaiToolsCore.Process.Model;

public sealed record SubtitleTrackOutput(IReadOnlyList<Style> Styles, IReadOnlyList<Event> Events);

public interface ISubtitleTrackGenerator<TFrameSet> where TFrameSet : BaseFrameSet
{
    SubtitleTrackOutput Generate(IReadOnlyList<TFrameSet> track, VideoInfo video,
        StyleFontConfig fonts, ExportStyleConfig options);
}

public sealed record SubtitleDocumentOutput(ScriptInfo ScriptInfo, Garbage Garbage,
    IReadOnlyList<Style> Styles, IReadOnlyList<Event> Events);

public interface ISubtitleDocumentGenerator
{
    SubtitleDocumentOutput Generate(VideoInfo video, StyleFontConfig fonts,
        SubtitleExportInfo info, SubtitleStaffCredit? staffCredit);
}

public sealed record SubtitleGenerationProfile(
    ISubtitleTrackGenerator<DialogBaseFrameSet>? Dialog = null,
    ISubtitleTrackGenerator<BannerBaseFrameSet>? Banner = null,
    ISubtitleTrackGenerator<MarkerBaseFrameSet>? Marker = null,
    ISubtitleDocumentGenerator? Document = null);
