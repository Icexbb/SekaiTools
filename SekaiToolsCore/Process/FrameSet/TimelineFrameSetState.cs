using System.Drawing;

namespace SekaiToolsCore.Process.FrameSet;

internal static class TimelineFrameSetState
{
    internal static void Apply(DialogBaseFrameSet dst, DialogFrameSetDto src)
    {
        dst.Finished = src.Finished;
        dst.SeparatorEnabled = src.UseSeparator;
        dst.SetSeparator(src.SeparateFrame, src.SeparatorContentIndex);
        dst.Frames.Clear();
        foreach (var f in src.Frames)
            dst.Frames.Add(new DialogFrameResult(f.Index, dst.Fps, new Point(f.X, f.Y)));
    }

    internal static void Apply(BannerBaseFrameSet dst, BannerFrameSetDto src)
    {
        dst.Finished = src.Finished;
        if (src.Start >= 0 && src.End >= 0)
        {
            dst.RestoreUnrefinedTiming(src.Start, src.End);
            if (src.HasRefinedTiming && src.TextStartOffset >= 0 && src.TextEndOffset >= 0 &&
                (long)src.TextStartOffset + src.TextEndOffset <= src.End - src.Start)
                dst.SetRefinedTiming(src.Start, src.End, src.Start + src.TextStartOffset,
                    src.End - src.TextEndOffset);
        }
    }

    internal static void Apply(MarkerBaseFrameSet dst, MarkerFrameSetDto src)
    {
        dst.Finished = src.Finished;
        dst.Frames.Clear();
        foreach (var f in src.Frames)
            dst.Frames.Add(new MarkerFrameResult(f.Index, dst.Fps, new Point(f.X, f.Y)));
    }
}
