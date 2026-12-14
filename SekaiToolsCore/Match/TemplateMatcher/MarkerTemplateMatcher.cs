using System.Drawing;
using Emgu.CV.CvEnum;
using SekaiToolsBase;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;
using SekaiToolsCore.Process.Performance;
using SekaiToolsCore.Utils;
using ExtLogLevel = Microsoft.Extensions.Logging.LogLevel;
using SekaiStory = SekaiToolsBase.Story.Story;

namespace SekaiToolsCore.Match.TemplateMatcher;

public class MarkerTemplateMatcher(
    VideoInfo videoInfo,
    SekaiStory storyData,
    TemplateManager templateManager,
    TemplateMatchCachePool cachePool,
    Config config
) : MatcherStateMachine<MarkerBaseFrameSet>(
    storyData.Markers().Select(d => new MarkerBaseFrameSet(d, videoInfo.Fps)).ToList(),
    (int)Math.Ceiling(videoInfo.Fps.Fps() * 0.5)
), IVisualTrackRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto>
{
    private const int MaxLookaheadTargets = 3;
    private readonly CompletedFrameSnapshotCache<MarkerBaseFrameSet, MarkerFrameSetDto> _checkpointFrames = new();
    private readonly FiniteLookaheadTracker _lookaheadTracker = new();
    private readonly int _lookaheadTriggerFrames = (int)Math.Ceiling(videoInfo.Fps.Fps() * 3);
    private readonly AdaptiveSearchScheduler _searchScheduler = new();
    private readonly TrackingLossWindow _trackingLoss = new(videoInfo.Fps.Fps());
    private MatchStatus _status;
    bool IVisualTrackRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto>.IsTracking => IsTracking;

    bool IVisualTrackRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto>.Probe(FrameMatchContext frame) => Probe(frame);

    internal bool IsTracking => _status == MatchStatus.Matched;

    public void Dispose()
    {
        _searchScheduler.Dispose();
        _checkpointFrames.Clear();
    }

    internal bool Probe(FrameMatchContext frame)
    {
        var index = LastNotProcessedIndex();
        if (index < 0) return false;
        var text = Set[index].Data.BodyOriginal;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var template = GetTemplate(text);
        var region = new Rectangle(Point.Empty,
            new Size((int)(template.Size.Width * 1.5), template.Size.Height * 3));
        return IndependentEventProbe.Confirm(frame, template, region, cachePool.Metrics,
            config.MatchingThreshold.MarkerNormal);
    }

    public int LastNotProcessedIndex()
    {
        return NextUnfinishedIndex();
    }

    private GaMat GetTemplate(string content)
    {
        return templateManager.GetMarkerMatchTemplate(content);
    }

    private MatchResult MarkerMatch(FrameMatchContext frame, string text, int frameIndex = -1)
    {
        using var measurement = cachePool.Metrics.Enter(
            cachePool.Metrics.CurrentState == TemplateMatchingState.Lookahead
                ? TemplateMatchingState.Lookahead
                : IsUsingFallback
                    ? TemplateMatchingState.Recovering
                    : _status == MatchStatus.Matched
                        ? TemplateMatchingState.Tracking
                        : TemplateMatchingState.Searching);
        if (string.IsNullOrWhiteSpace(text))
            return new MatchResult(Point.Empty, MatchStatus.NotMatched);

        var templateAll = GetTemplate(text);
        var sText = text[^1].ToString();
        var template = GetTemplate(sText);
        var matchedPoint = LocalMatch(frame, template, TemplateMatchingType.CcoeffNormed);

        return _status switch
        {
            MatchStatus.Matched => new MatchResult(matchedPoint,
                matchedPoint.IsEmpty ? MatchStatus.Dropped : MatchStatus.Matched),
            MatchStatus.NotMatched or MatchStatus.Dropped => new MatchResult(matchedPoint,
                matchedPoint.IsEmpty ? MatchStatus.NotMatched : MatchStatus.Matched),
            _ => throw new ArgumentOutOfRangeException(nameof(_status), _status, null)
        };

        Point LocalMatch(FrameMatchContext src, GaMat tmp, TemplateMatchingType matchingType)
        {
            var cropArea = new Rectangle(Point.Empty,
                new Size((int)(templateAll.Size.Width * 1.5), (int)(tmp.Size.Height * 3.0)));
            if (cropArea.Width < tmp.Size.Width || cropArea.Height < tmp.Size.Height)
                return Point.Empty;

            if (_status == MatchStatus.Matched)
                cropArea.Width = Math.Min(cropArea.Width * 2, src.Size.Width - cropArea.X);

            cropArea.Limit(new Rectangle(Point.Empty, src.Size));
            if (cropArea.IsEmpty)
                return Point.Empty;

            if (cropArea.Width < tmp.Size.Width || cropArea.Height < tmp.Size.Height)
                return Point.Empty;

            var matchResult =
                TemplateMatcher.Match(src, cropArea, tmp, cachePool,
                    TemplateMatchCachePool.MatchUsage.Marker, matchingType);

            if (frameIndex != -1)
                Logger.Log(
                    $"{nameof(DialogTemplateMatcher)} Frame {frameIndex} Match Marker {LastNotProcessedIndex()} Result: {matchResult.MaxVal}",
                    ExtLogLevel.Debug);

            var effectiveThreshold = EffectiveThreshold(config.MatchingThreshold.MarkerNormal,
                _status == MatchStatus.Matched);
            var matched = matchResult.IsMatch(effectiveThreshold);

            if (!matched) return Point.Empty;

            var result = matchResult.MaxLoc + new Size(cropArea.X, cropArea.Y) - templateAll.Size + tmp.Size;
            return result;
        }
    }

    public void Process(FrameMatchContext frame, int frameIndex,
        FrameMatchContext? previousFrame = null, int previousFrameIndex = -1)
    {
        while (!Finished)
        {
            var index = NextUnfinishedIndex();
            if (index < 0) return;

            ResetForNewTarget(index);

            var useAdaptiveSearch = _status != MatchStatus.Matched && Set[index].IsEmpty();
            if (useAdaptiveSearch && !_searchScheduler.ShouldSample(frameIndex))
            {
                _searchScheduler.RememberSkipped(frameIndex);
                return;
            }

            var matchResult = MarkerMatch(frame, Set[index].Data.BodyOriginal, frameIndex);
            var currentMatchPoint = matchResult.Point;
            var matchedFrameIndex = frameIndex;
            FrameMatchContext? backcheckFrame = null;
            var backcheckFrameIndex = -1;
            if (useAdaptiveSearch && matchResult.Status == MatchStatus.Matched &&
                _searchScheduler.TryGetPrevious(previousFrame, previousFrameIndex,
                    out backcheckFrame, out backcheckFrameIndex))
            {
                var previousResult = MarkerMatch(backcheckFrame!, Set[index].Data.BodyOriginal,
                    backcheckFrameIndex);
                if (previousResult.Status == MatchStatus.Matched)
                {
                    matchResult = previousResult;
                    matchedFrameIndex = backcheckFrameIndex;
                }
            }

            if (useAdaptiveSearch)
                _searchScheduler.CompleteSample(frameIndex);

            if (matchResult.Status == MatchStatus.NotMatched &&
                _lookaheadTracker.ShouldProbe(index, frameIndex, _lookaheadTriggerFrames,
                    VisualChangeEvidence.Sample(frame, EvidenceRegion.Marker)))
            {
                using var measurement = cachePool.Metrics.Enter(TemplateMatchingState.Lookahead);
                var originalStatus = _status;
                var lookaheadEnd = Math.Min(Set.Count, index + MaxLookaheadTargets + 1);
                var foundIndex = -1;
                for (var candidateIndex = index + 1; candidateIndex < lookaheadEnd; candidateIndex++)
                {
                    if (Set[candidateIndex].Finished) continue;
                    _status = MatchStatus.NotMatched;
                    var candidateResult = MarkerMatch(frame, Set[candidateIndex].Data.BodyOriginal, frameIndex);
                    if (candidateResult.Status != MatchStatus.Matched) continue;

                    foundIndex = candidateIndex;
                    matchResult = candidateResult;
                    currentMatchPoint = candidateResult.Point;
                    matchedFrameIndex = frameIndex;
                    if (backcheckFrame != null)
                    {
                        _status = MatchStatus.NotMatched;
                        var previousResult = MarkerMatch(backcheckFrame,
                            Set[candidateIndex].Data.BodyOriginal, backcheckFrameIndex);
                        if (previousResult.Status == MatchStatus.Matched)
                        {
                            matchResult = previousResult;
                            matchedFrameIndex = backcheckFrameIndex;
                        }
                    }

                    break;
                }

                if (foundIndex >= 0)
                {
                    for (var missingIndex = index; missingIndex < foundIndex; missingIndex++)
                        if (!Set[missingIndex].Finished)
                            MarkMissing(missingIndex, frameIndex,
                                $"有限前瞻命中标记索引 {foundIndex}，当前目标疑似未出现在视频中");
                    index = foundIndex;
                    _searchScheduler.Reset();
                    _lookaheadTracker.Reset();
                }
                else
                {
                    _status = originalStatus;
                    _lookaheadTracker.Postpone(frameIndex);
                }
            }

            if (matchResult.Status == MatchStatus.Dropped && _trackingLoss.ShouldWait(frameIndex))
                return;
            if (matchResult.Status is MatchStatus.Matched or MatchStatus.Dropped)
                _trackingLoss.Clear();

            _status = matchResult.Status;

            switch (matchResult.Status)
            {
                case MatchStatus.Dropped:
                    MarkDropped(index);
                    _searchScheduler.Reset();
                    _lookaheadTracker.Reset();
                    continue;
                case MatchStatus.NotMatched:
                    if (TryEnterFallback(frameIndex)) continue;
                    return;
                case MatchStatus.Matched:
                default:
                    MatchedFrameRecorder.Record(Set[index], matchedFrameIndex, matchResult.Point,
                        frameIndex, currentMatchPoint);
                    MarkSucceeded();
                    _lookaheadTracker.Reset();
                    return;
            }
        }
    }

    public MarkerMatcherStateDto SaveState()
    {
        return SaveState(false);
    }

    MarkerMatcherStateDto ITrackRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto>.SaveState(bool checkpoint) =>
        SaveState(checkpoint);

    internal MarkerMatcherStateDto SaveState(bool checkpoint)
    {
        if (!checkpoint) _checkpointFrames.Clear();
        var (cf, lfi, uft) = SaveFallbackState();
        return new MarkerMatcherStateDto
        {
            SearchState = _searchScheduler.CaptureState(),
            LookaheadState = _lookaheadTracker.CaptureState(),
            Status = (int)_status,
            PendingLossFrame = _trackingLoss.FirstMissingFrame,
            ConsecutiveFailures = cf,
            LastFailureFrame = LastFailureFrame,
            LastFailedIndex = lfi,
            UseFallbackThreshold = uft,
            Diagnostics = SaveDiagnostics(),
            FrameSets = Set.Select(m => _checkpointFrames.Capture(m, m.Finished, checkpoint, m => new MarkerFrameSetDto
            {
                Finished = m.Finished,
                Frames = m.Frames.Select(f => new FrameResultDto(f.Index, f.Point.X, f.Point.Y)).ToList()
            })).ToList()
        };
    }

    public void RestoreState(MarkerMatcherStateDto state)
    {
        _checkpointFrames.Clear();
        _searchScheduler.RestoreState(state.SearchState);
        _lookaheadTracker.RestoreState(state.LookaheadState);
        _status = (MatchStatus)state.Status;
        _trackingLoss.Restore(state.PendingLossFrame);
        RestoreFallbackState(state.ConsecutiveFailures, state.LastFailedIndex, state.UseFallbackThreshold,
            state.LastFailureFrame);
        RestoreDiagnostics(state.Diagnostics);

        for (var i = 0; i < state.FrameSets.Count && i < Set.Count; i++)
        {
            TimelineFrameSetState.Apply(Set[i], state.FrameSets[i]);
        }

        NextUnfinishedIndex();
    }

    private enum MatchStatus
    {
        NotMatched,
        Dropped,
        Matched
    }

    private struct MatchResult(Point point, MatchStatus status)
    {
        public readonly Point Point = point;
        public readonly MatchStatus Status = status;
    }
}