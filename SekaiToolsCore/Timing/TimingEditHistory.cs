using SekaiToolsCore.Process.FrameSet;

namespace SekaiToolsCore.Timing;

public readonly record struct TimingEditSnapshot(int StartFrame, int EndFrame, int? SeparatorFrame)
{
    public static TimingEditSnapshot Capture(BaseFrameSet frameSet)
    {
        return new TimingEditSnapshot(frameSet.StartIndex(), frameSet.EndIndex(),
            frameSet is DialogBaseFrameSet { SeparatorEnabled: true } dialog
                ? dialog.Separate.SeparateFrame
                : null);
    }

    public static void SetRange(BaseFrameSet frameSet, int start, int end)
    {
        switch (frameSet)
        {
            case DialogBaseFrameSet dialog:
                dialog.SetFrameRange(start, end);
                SetSeparator(dialog, dialog.Separate.SeparateFrame);
                break;
            case BannerBaseFrameSet banner:
                banner.SetFrameRange(start, end);
                break;
            case MarkerBaseFrameSet marker:
                marker.SetFrameRange(start, end);
                break;
            default:
                throw new NotSupportedException($"不支持编辑 {frameSet.GetType().Name} 的时间范围");
        }
    }

    public static bool SetSeparator(BaseFrameSet frameSet, int frame)
    {
        if (frameSet is not DialogBaseFrameSet { SeparatorEnabled: true } dialog)
            return false;

        var minimum = dialog.StartIndex() + 1;
        var maximum = dialog.EndIndex() - 1;
        if (minimum > maximum)
            return false;

        var coerced = Math.Clamp(frame, minimum, maximum);
        if (coerced == dialog.Separate.SeparateFrame)
            return false;

        dialog.SetSeparator(coerced, dialog.Separate.SeparatorContentIndex);
        return true;
    }
}

public sealed class TimingEditHistory
{
    private readonly Stack<(BaseFrameSet FrameSet, TimingEditSnapshot Before)> _undo = new();

    public int Count => _undo.Count;

    public void Clear() => _undo.Clear();

    public bool Record(BaseFrameSet frameSet, TimingEditSnapshot before)
    {
        if (before == TimingEditSnapshot.Capture(frameSet))
            return false;

        _undo.Push((frameSet, before));
        return true;
    }

    public BaseFrameSet? Undo()
    {
        if (!_undo.TryPop(out var edit))
            return null;

        var (frameSet, before) = edit;
        if (frameSet.StartIndex() != before.StartFrame || frameSet.EndIndex() != before.EndFrame)
            TimingEditSnapshot.SetRange(frameSet, before.StartFrame, before.EndFrame);
        if (before.SeparatorFrame is { } separator)
            TimingEditSnapshot.SetSeparator(frameSet, separator);
        return frameSet;
    }
}
