using System.Drawing;
using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;

namespace SekaiToolsCore.Timing;

public static class TimingSubtitleExporter
{
    public static Subtitle Make(Size resolution, string videoPath, IEnumerable<DialogBaseFrameSet> dialogs,
        StyleFontConfig fonts, ExportStyleConfig options, SubtitleStaffCredit? staffCredit = null)
    {
        var style = new Style("Line1", fonts.DialogFontFamily,
            Math.Max(12, (int)(resolution.Height * .043)), shadow: 0,
            marginL: resolution.Width / 10, marginR: resolution.Width / 10, marginV: resolution.Height / 12);
        var events = dialogs.Where(set => !set.IsEmpty() && !string.IsNullOrWhiteSpace(set.Data.BodyTranslated))
            .Select(set => Event.Dialog(set.Data.BodyTranslated.Replace("\r\n", "\n").Replace("\n", "\\N"),
                set.StartTime(), set.EndTime(), "Line1")).ToArray();
        if (!options.ExportLine1) events = [];
        var documentEvents = SubtitleDocumentContent.MakeEvents(null, staffCredit);
        Style[] styles = documentEvents.Count == 0
            ? [style]
            : [style, SubtitleDocumentContent.MakeStyles(resolution, fonts)[1]];
        return new Subtitle(new ScriptInfo(resolution.Width, resolution.Height),
            new Garbage(Path.GetFileName(videoPath), Path.GetFileName(videoPath)),
            new Styles(styles), new Events(documentEvents.Concat(events)));
    }
}
