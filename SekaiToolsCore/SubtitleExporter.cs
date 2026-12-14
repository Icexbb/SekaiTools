using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;

namespace SekaiToolsCore;

public static class SubtitleExporter
{
    public static Subtitle Make(VideoInfo videoInfo, Config config, ITemplateResourceProvider resources,
        SubtitleExportInfo info, IEnumerable<DialogBaseFrameSet> dialogs,
        IEnumerable<BannerBaseFrameSet> banners, IEnumerable<MarkerBaseFrameSet> markers,
        ExportStyleConfig? options = null, SubtitleStaffCredit? staffCredit = null,
        IDialogTextEffect? textEffect = null, SubtitleGenerationProfile? profile = null)
    {
        var exportableDialogs = dialogs.Where(item => !item.IsEmpty()).ToList();
        var exportableBanners = banners.Where(item => !item.IsEmpty()).ToList();
        var exportableMarkers = markers.Where(item => !item.IsEmpty()).ToList();
        if (exportableDialogs.Count + exportableBanners.Count + exportableMarkers.Count == 0)
            throw new InvalidOperationException("没有可导出的识别结果");

        using var templates = new TemplateManager(videoInfo.Resolution, resources);
        return new SubtitleMaker(videoInfo, templates, config, textEffect, profile)
            .Make(exportableDialogs, exportableBanners, exportableMarkers, info, options, staffCredit);
    }
}
