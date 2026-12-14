using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process.FrameSet;

namespace SekaiToolsCore.Process;

internal sealed class ParallelTrackRecognition(
    IVisualTrackRecognizer<BannerBaseFrameSet, BannerMatcherStateDto> banner,
    IVisualTrackRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto> marker,
    bool allowParallel) : IDisposable
{
    private readonly BorrowedFrames _bannerFrames = new();
    private readonly BorrowedFrames _markerFrames = new();

    internal int ParallelFrames { get; private set; }
    internal int AllTracksParallelFrames { get; private set; }

    internal (DialogBaseFrameSet? Dialog, BannerBaseFrameSet? Banner, MarkerBaseFrameSet? Marker) ProcessWithDialog(
        IDialogRecognizer dialog, FrameMatchContext frame, int frameIndex, FrameMatchContext? previous,
        int previousIndex, Func<bool> matchMarkerNow, bool probeDue)
    {
        // Tracking tracks are scheduled regardless of this frame's dialogue result.
        if (allowParallel && !dialog.Finished && !banner.Finished && banner.IsTracking &&
            !marker.Finished && marker.IsTracking)
        {
            _bannerFrames.Borrow(frame, previous);
            _markerFrames.Borrow(frame, previous);
            try
            {
                DialogBaseFrameSet? completedDialog = null;
                BannerBaseFrameSet? completedBanner = null;
                MarkerBaseFrameSet? completedMarker = null;
                Parallel.Invoke(
                    () => completedDialog = ProcessDialog(dialog, frame, frameIndex, previous, previousIndex).Completed,
                    () => completedBanner = ProcessBanner(_bannerFrames.Current, frameIndex,
                        _bannerFrames.Previous, previousIndex),
                    () => completedMarker = ProcessMarker(_markerFrames.Current, frameIndex,
                        _markerFrames.Previous, previousIndex));
                ParallelFrames++;
                AllTracksParallelFrames++;
                return (completedDialog, completedBanner, completedMarker);
            }
            finally
            {
                _bannerFrames.Release();
                _markerFrames.Release();
            }
        }

        var dialogue = dialog.Finished
            ? default
            : ProcessDialog(dialog, frame, frameIndex, previous, previousIndex);
        var visual = Process(frame, frameIndex, previous, previousIndex, !dialogue.Matched,
            !marker.Finished && !marker.IsTracking && matchMarkerNow(), probeDue);
        return (dialogue.Completed, visual.Banner, visual.Marker);
    }

    public (BannerBaseFrameSet? Banner, MarkerBaseFrameSet? Marker) Process(FrameMatchContext frame,
        int frameIndex, FrameMatchContext? previous, int previousIndex,
        bool matchBannerNow, bool matchMarkerNow, bool probeDue)
    {
        var runBanner = !banner.Finished && (matchBannerNow || banner.IsTracking ||
                                            (probeDue && banner.Probe(frame)));
        var runMarker = !marker.Finished && (marker.IsTracking || matchMarkerNow ||
                                            (probeDue && marker.Probe(frame)));
        if (allowParallel && runBanner && runMarker)
        {
            _markerFrames.Borrow(frame, previous);
            try
            {
                BannerBaseFrameSet? completedBanner = null;
                MarkerBaseFrameSet? completedMarker = null;
                Parallel.Invoke(
                    () => completedBanner = ProcessBanner(frame, frameIndex, previous, previousIndex),
                    () => completedMarker = ProcessMarker(_markerFrames.Current, frameIndex,
                        _markerFrames.Previous, previousIndex));
                ParallelFrames++;
                return (completedBanner, completedMarker);
            }
            finally
            {
                _markerFrames.Release();
            }
        }

        return (runBanner ? ProcessBanner(frame, frameIndex, previous, previousIndex) : null,
            runMarker ? ProcessMarker(frame, frameIndex, previous, previousIndex) : null);
    }

    private static (bool Matched, DialogBaseFrameSet? Completed) ProcessDialog(IDialogRecognizer dialog,
        FrameMatchContext frame, int frameIndex, FrameMatchContext? previous, int previousIndex)
    {
        var index = dialog.LastNotProcessedIndex();
        var matched = dialog.Process(frame, frameIndex, previous, previousIndex);
        var result = dialog.Set[index];
        return (matched, result.Finished ? result : null);
    }

    private BannerBaseFrameSet? ProcessBanner(FrameMatchContext frame, int frameIndex,
        FrameMatchContext? previous, int previousIndex)
    {
        var index = banner.LastNotProcessedIndex();
        banner.Process(frame, frameIndex, previous, previousIndex);
        var result = banner.Set[index];
        return result.Finished ? result : null;
    }

    private MarkerBaseFrameSet? ProcessMarker(FrameMatchContext frame, int frameIndex,
        FrameMatchContext? previous, int previousIndex)
    {
        var index = marker.LastNotProcessedIndex();
        marker.Process(frame, frameIndex, previous, previousIndex);
        var result = marker.Set[index];
        return result.Finished ? result : null;
    }

    public void Dispose()
    {
        _bannerFrames.Dispose();
        _markerFrames.Dispose();
    }

    private sealed class BorrowedFrames : IDisposable
    {
        private readonly FrameMatchContext _previous = new();
        public FrameMatchContext Current { get; } = new();
        public FrameMatchContext? Previous { get; private set; }

        public void Borrow(FrameMatchContext current, FrameMatchContext? previous)
        {
            Current.BorrowGray(current);
            _previous.BorrowGray(previous);
            Previous = previous == null ? null : _previous;
        }

        public void Release()
        {
            Current.BorrowGray(null);
            _previous.BorrowGray(null);
            Previous = null;
        }

        public void Dispose()
        {
            Current.Dispose();
            _previous.Dispose();
        }
    }
}
