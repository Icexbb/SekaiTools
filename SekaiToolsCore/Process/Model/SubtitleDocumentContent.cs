using System.Drawing;
using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore.Process.Config;

namespace SekaiToolsCore.Process.Model;

public sealed record SubtitleStaffCredit(string Text, double DurationSeconds, int Alignment);

internal sealed class SubtitleDocumentContent : ISubtitleDocumentGenerator
{
    public SubtitleDocumentOutput Generate(VideoInfo video, StyleFontConfig fonts,
        SubtitleExportInfo info, SubtitleStaffCredit? staffCredit)
    {
        var file = Path.GetFileName(video.Path);
        return new SubtitleDocumentOutput(new ScriptInfo(video.Resolution.Width, video.Resolution.Height),
            new Garbage(file, file), MakeStyles(video.Resolution, fonts), MakeEvents(info, staffCredit));
    }

    internal static int GetDialogFontSize(Size resolution) =>
        (int)((resolution.Height > 0 && resolution.Width / (double)resolution.Height > 16.0 / 9
            ? resolution.Height * 0.043
            : resolution.Width * 0.024) * (70 / 61D));

    internal static Style[] MakeStyles(Size resolution, StyleFontConfig fonts)
    {
        var fontSize = GetDialogFontSize(resolution);
        var characterSize = (int)(fontSize * 0.9);
        var outline = (int)Math.Ceiling(fontSize / 15.0);
        var white = new AlphaColor(0, 255, 255, 255);
        var outlineColor = new AlphaColor(50, 73, 71, 102);
        return
        [
            new Style("Screen", fonts.DialogFontFamily, characterSize, white, outlineColour: outlineColor,
                outline: outline, shadow: 0, alignment: 7),
            new Style("staff", fonts.DialogFontFamily, (int)(characterSize * 1.5), outlineColor,
                outlineColour: white, outline: outline, shadow: outline, alignment: 1)
        ];
    }

    internal static List<Event> MakeEvents(SubtitleExportInfo? info, SubtitleStaffCredit? credit)
    {
        List<Event> events = [];
        if (credit is { DurationSeconds: > 0 } && !string.IsNullOrWhiteSpace(credit.Text))
        {
            var duration = credit.DurationSeconds;
            var hours = (int)(duration / 3600);
            var minutes = (int)(duration / 60) % 60;
            var seconds = (int)duration % 60;
            var centiseconds = (int)((duration - (int)duration) * 100);
            events.Add(Event.Dialog($@"{{\an{credit.Alignment}}}{credit.Text}", "0:00:00.00",
                $"{hours}:{minutes:00}:{seconds:00}.{centiseconds:00}", "staff"));
        }

        if (info != null) events.AddRange(info.MakeComments());
        return events;
    }
}
