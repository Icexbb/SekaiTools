using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using SekaiToolsBase.GameScript;
using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;

namespace SekaiTools.Tests;

public class VideoProcessorLifecycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoringFinishedDialogsExcludesMissingEvents(bool hasRecognizedDialog)
    {
        using var fixture = new Fixture(script: new GameScript
        {
            TalkData = [new Talk("", "缺失对白", 0), new Talk("", "后续对白", 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }],
            SpecialEffectData = []
        });
        using var session = new SubtitleRecognitionSession(fixture.CreateConfig(), new VideoProcessCallbacks(),
            fixture, fixture);
        var state = session.Processor.CaptureState();
        var frameSets = Assert.IsType<DialogMatcherStateDto>(state.Dialog).FrameSets;
        frameSets[0] = new DialogFrameSetDto { Finished = true };
        frameSets[1] = new DialogFrameSetDto
        {
            Finished = true,
            Frames = hasRecognizedDialog ? [new FrameResultDto(1, 10, 10)] : []
        };
        session.Processor.ApplyState(state);

        List<int> replayed = [];
        session.Processor.ReplayFinishedCallbacks(dialog => replayed.Add(dialog.Data.Index), _ => { }, _ => { });
        var result = session.CollectResult();

        Assert.Equal(hasRecognizedDialog, result.Report.CanExport);
        Assert.Equal(result.Dialogs.Select(dialog => dialog.Data.Index), replayed);
        Assert.Equal(hasRecognizedDialog ? 1 : 0, replayed.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiskCheckpointRestoresRealDecoderStateWithoutChangingResult(bool forceChunks)
    {
        using var fixture = new Fixture();
        using var original = fixture.Create(new VideoProcessCallbacks { IsPreviewEnabled = () => false },
            persistence: new ChunkedSink());
        original.StartProcess();
        await original.WaitForCompletionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var expected = original.CaptureState();
        var directory = Path.Combine(Path.GetTempPath(), "SekaiTools-disk-resume-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "checkpoint.json");
        try
        {
            var checkpoint =
                (ProcessingState)typeof(VideoProcessor).GetMethod("CaptureState",
                        BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(original, [true])!;
            Assert.Empty(checkpoint.Timecodes);
            Assert.NotNull(checkpoint.CheckpointTimecodeBlocks);
            if (forceChunks) IncrementalProgressStore.SaveChunked(path, checkpoint);
            else IncrementalProgressStore.Save(path, checkpoint);
            var loaded = IncrementalProgressStore.Load(path);
            using var resumed = new SubtitleRecognitionSession(fixture.CreateConfig(),
                new VideoProcessCallbacks { IsPreviewEnabled = () => false }, fixture, fixture);
            resumed.Start("resume-test", loaded);
            await resumed.WaitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(JsonSerializer.Serialize(expected),
                JsonSerializer.Serialize(resumed.Processor.CaptureState()));
            var result = resumed.CollectResult();
            Assert.Equal(expected.StopReason, result.StopReason);
            Assert.False(result.Report.CanExport);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task RegisteredTracksCancelAndResumeAtTheSameParallelFrameBoundary()
    {
        using var fixture = new Fixture();
        var config = fixture.CreateConfig();
        var callbacks = new VideoProcessCallbacks { IsPreviewEnabled = () => false };
        var processors = CreateProfile("tracks/1");
        var serialConfig = fixture.CreateConfig(new RecognitionPerformanceOptions
        { EnableParallelTrackRecognition = false });
        using var uninterrupted = new SubtitleRecognitionSession(serialConfig, callbacks, fixture, fixture,
            recognitionProfile: processors);
        uninterrupted.Start("uninterrupted");
        await uninterrupted.WaitAsync().WaitAsync(TimeSpan.FromSeconds(10));

        using var rendezvous = new Barrier(3);
        Action cancel = () => { };
        using var interrupted = new SubtitleRecognitionSession(config, callbacks, fixture, fixture,
            recognitionProfile: CreateProfile("tracks/1", () => cancel(), index =>
            {
                if (index == 2) Assert.True(rendezvous.SignalAndWait(TimeSpan.FromSeconds(8)));
            }));
        cancel = interrupted.Stop;
        interrupted.Start("interrupted");
        await interrupted.WaitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var saved = interrupted.Processor.CaptureState();
        Assert.Equal(ProcessStopReason.Canceled, saved.StopReason);
        Assert.Equal(4, saved.FrameIndex);
        Assert.Equal("tracks/1", saved.Metadata!.RecognitionIdentity);
        Assert.Equal(1, saved.ContentState!.Value.GetInt32());
        Assert.Equal(4, Assert.Single(saved.Dialog!.FrameSets).Frames[^1].Index);
        Assert.Equal(4, Assert.Single(saved.Banner!.FrameSets).End);
        Assert.Equal(4, Assert.Single(saved.Marker!.FrameSets).Frames[^1].Index);
        Assert.Equal(3, interrupted.Processor.ParallelRecognitionFrames);
        Assert.Equal(3, interrupted.Processor.AllTracksParallelRecognitionFrames);

        var restored = JsonSerializer.Deserialize<ProcessingState>(JsonSerializer.Serialize(saved))!;
        using var mismatched = new SubtitleRecognitionSession(config, callbacks, fixture, fixture,
            recognitionProfile: CreateProfile("tracks/2"));
        Assert.Contains("识别处理器", Assert.Throws<InvalidDataException>(
            () => mismatched.Processor.ApplyState(restored)).Message);

        using var resumed = new SubtitleRecognitionSession(config, callbacks, fixture, fixture,
            recognitionProfile: processors);
        resumed.Start("resume", restored);
        await resumed.WaitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ProcessStopReason.Completed, resumed.Processor.StopReason);
        Assert.Equal(0, uninterrupted.Processor.ParallelRecognitionFrames);
        Assert.Equal(4, resumed.Processor.ParallelRecognitionFrames);
        Assert.Equal(4, resumed.Processor.AllTracksParallelRecognitionFrames);
        Assert.Equal(JsonSerializer.Serialize(uninterrupted.Processor.CaptureState()),
            JsonSerializer.Serialize(resumed.Processor.CaptureState()));
        Assert.Equal(2, Assert.Single(resumed.CollectResult().Banners).StartIndex());
        Assert.Equal(2, Assert.Single(resumed.CollectResult().Markers).StartIndex());
    }

    private static RecognitionProcessorProfile CreateProfile(string identity, Action? cancel = null,
        Action<int>? frameStarted = null) => new(identity,
        Content: _ => new TestContentRecognizer(),
        Dialog: context => new TestDialogRecognizer(context, frameStarted),
        Banner: context =>
        {
            var track = new BannerBaseFrameSet(new BannerStoryEvent("Location", 0), context.Video.Fps);
            return new TestVisualRecognizer<BannerBaseFrameSet, BannerMatcherStateDto>(track,
                index =>
                {
                    frameStarted?.Invoke(index);
                    track.Add(index);
                    if (index == 4) cancel?.Invoke();
                },
                () => new BannerMatcherStateDto
                {
                    FrameSets = [new BannerFrameSetDto
                    {
                        Start = track.StartIndex(), End = track.EndIndex(), Finished = track.Finished
                    }]
                },
                state => TimelineFrameSetState.Apply(track, Assert.Single(state.FrameSets)));
        },
        Marker: context =>
        {
            var track = new MarkerBaseFrameSet(new MarkerStoryEvent("Marker", 0), context.Video.Fps);
            return new TestVisualRecognizer<MarkerBaseFrameSet, MarkerMatcherStateDto>(track,
                index =>
                {
                    frameStarted?.Invoke(index);
                    track.Frames.Add(new MarkerFrameResult(index, context.Video.Fps, new Point(10, 10)));
                },
                () => new MarkerMatcherStateDto
                {
                    FrameSets = [new MarkerFrameSetDto
                    {
                        Finished = track.Finished,
                        Frames = track.Frames.Select(frame => new FrameResultDto(frame.Index, frame.Point.X,
                            frame.Point.Y)).ToList()
                    }]
                },
                state => TimelineFrameSetState.Apply(track, Assert.Single(state.FrameSets)));
        });

    private sealed class TestContentRecognizer : IContentRecognizer
    {
        private int _processedFrames;
        public bool Finished { get; private set; }

        public void Process(FrameMatchContext frame)
        {
            _processedFrames++;
            Finished = true;
        }

        public void ForceFinish() => Finished = true;
        public JsonElement? SaveState() => JsonSerializer.SerializeToElement(_processedFrames);
        public void RestoreState(JsonElement state) => _processedFrames = state.GetInt32();
        public void Dispose() { }
    }

    private sealed class TestDialogRecognizer(RecognitionProcessorContext context, Action<int>? frameStarted)
        : IDialogRecognizer
    {
        public List<DialogBaseFrameSet> Set { get; } =
            [new DialogBaseFrameSet(new DialogStoryEvent(0, "Dialogue", 0, "", false, false), context.Video.Fps)];
        public List<MatcherDiagnostic> Diagnostics { get; } = [];
        public bool Finished => Set[0].Finished;
        public int LastNotProcessedIndex() => Finished ? -1 : 0;

        public bool Process(FrameMatchContext frame, int frameIndex, FrameMatchContext? previous, int previousIndex)
        {
            frameStarted?.Invoke(frameIndex);
            Set[0].Frames.Add(new DialogFrameResult(frameIndex, context.Video.Fps, Point.Empty));
            Set[0].Finished = frameIndex == 8;
            // Both visual tracks are tracking and must continue even while dialogue matches.
            return true;
        }

        public DialogMatcherStateDto SaveState(bool checkpoint) => new()
        {
            FrameSets = [new DialogFrameSetDto
            {
                Finished = Finished,
                Frames = Set[0].Frames.Select(frame => new FrameResultDto(frame.Index, frame.Point.X,
                    frame.Point.Y)).ToList()
            }]
        };

        public void RestoreState(DialogMatcherStateDto state) =>
            TimelineFrameSetState.Apply(Set[0], Assert.Single(state.FrameSets));

        public void Dispose() { }
    }

    private sealed class TestVisualRecognizer<TTrack, TState>(
        TTrack track, Action<int> recognize, Func<TState> save, Action<TState> restore)
        : IVisualTrackRecognizer<TTrack, TState> where TTrack : BaseFrameSet
    {
        public List<TTrack> Set { get; } = [track];
        public List<MatcherDiagnostic> Diagnostics { get; } = [];
        public bool Finished => track.Finished;
        public bool IsTracking => !Finished;
        public int LastNotProcessedIndex() => Finished ? -1 : 0;
        public bool Probe(FrameMatchContext frame) => true;

        public void Process(FrameMatchContext frame, int frameIndex, FrameMatchContext? previous, int previousIndex)
        {
            recognize(frameIndex);
            track.Finished = frameIndex == 8;
        }

        public TState SaveState(bool checkpoint) => save();
        public void RestoreState(TState state) => restore(state);
        public void Dispose() { }
    }

    [Fact]
    public async Task FactorySessionSurvivesWorkerUntilProcessorDisposal()
    {
        using var fixture = new Fixture();
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new TrackingFactory("qualified-test", false);
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            OnTaskStarted = () =>
            {
                started.SetResult();
                gate.Wait(TimeSpan.FromSeconds(10));
            }
        }, factory);
        Assert.Equal("qualified-test", processor.CaptureState().Metadata!.CaptureIdentity);
        processor.StartProcess();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.Throws<InvalidOperationException>(processor.Dispose);
            Assert.Equal(0, factory.Session!.DisposeCount);
        }
        finally
        {
            gate.Set();
        }

        await processor.StopProcessAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(IntPtr.Zero, factory.Session!.Capture.Ptr);
        Assert.Equal(0, factory.Session.DisposeCount);
        processor.Dispose();
        processor.Dispose();
        Assert.Equal(1, factory.Session.DisposeCount);
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("qualified-test", true, true)]
    public void RejectedFactorySessionIsDisposedDuringConstruction(string identity, bool mixed, bool prepareGray)
    {
        using var fixture = new Fixture();
        var factory = new TrackingFactory(identity, mixed);
        Assert.Throws<InvalidOperationException>(() => fixture.Create(new VideoProcessCallbacks(), factory,
            new RecognitionPerformanceOptions { PrepareGrayFrames = prepareGray }));
        Assert.Equal(1, factory.Session!.DisposeCount);
        Assert.Equal(IntPtr.Zero, factory.Session.Capture.Ptr);
    }

    [Fact]
    public async Task WaitingForCompletionDoesNotCancelProcessing()
    {
        using var fixture = new Fixture();
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            OnTaskStarted = () =>
            {
                started.SetResult();
                gate.Wait(TimeSpan.FromSeconds(10));
            },
            OnTaskFinished = () => finished = true
        });
        processor.StartProcess();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var completion = processor.WaitForCompletionAsync();
        try
        {
            Assert.False(completion.IsCompleted);
        }
        finally
        {
            gate.Set();
        }

        await completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(finished);
        Assert.Equal(ProcessStopReason.EndOfStream, processor.StopReason);
        Assert.Equal(12, processor.Performance.FrameCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisabledPreviewSkipsFrameDelivery(bool enabled)
    {
        using var fixture = new Fixture();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previews = 0;
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            IsPreviewEnabled = () => enabled,
            OnFramePreviewImage = _ => Interlocked.Increment(ref previews),
            OnTaskFinished = () => done.TrySetResult()
        });
        processor.StartProcess();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await processor.StopProcessAsync();
        Assert.Equal(12, processor.Performance.FrameCount);
        if (enabled) Assert.InRange(previews, 1, 2);
        else Assert.Equal(0, previews);
    }

    [Fact]
    public async Task PreviewMetadataMatchesDeliveredImage()
    {
        using var fixture = new Fixture(true);
        var delivered = new List<(int Index, double Blue)>();
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            OnFramePreview = (image, index) => delivered.Add((index, CvInvoke.Mean(image).V0))
        });
        processor.StartProcess();
        await processor.WaitForCompletionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await processor.StopProcessAsync();
        Assert.NotEmpty(delivered);
        foreach (var frame in delivered)
        {
            Assert.InRange(frame.Index, 0, 11);
            Assert.InRange(frame.Blue, frame.Index * 10 - 5, frame.Index * 10 + 5);
        }
    }

    [Fact]
    public async Task CancellationSavesConsumedFrameInsteadOfPrefetchedPosition()
    {
        using var fixture = new Fixture();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reachedFrame = 0;
        Exception? error = null;
        VideoProcessor? current = null;
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            OnProgress = _ =>
            {
                if (reachedFrame != 0) return;
                reachedFrame = current!.CaptureState().FrameIndex;
                current.StopProcess();
            },
            OnTaskFinished = () => done.TrySetResult(),
            OnException = e => error = e
        });
        current = processor;
        processor.StartProcess();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await processor.StopProcessAsync();
        Assert.Null(error);
        Assert.Equal(1, reachedFrame);
        Assert.Equal(1, processor.CaptureState().FrameIndex);
        Assert.Single(processor.CaptureState().Timecodes);
        Assert.Equal(ProcessStopReason.Canceled, processor.StopReason);
    }

    [Fact]
    public async Task StopWaitsForWorkerAndFinishedCallbackBeforeDisposal()
    {
        using var fixture = new Fixture();
        using var gate = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            OnTaskStarted = () =>
            {
                started.SetResult();
                gate.Wait(TimeSpan.FromSeconds(10));
            },
            OnTaskFinished = () => finished = true
        });
        processor.StartProcess();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var stop = processor.StopProcessAsync();
        try
        {
            Assert.False(stop.IsCompleted);
        }
        finally
        {
            gate.Set();
        }

        await stop.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(finished);
        Assert.Equal(ProcessStopReason.Canceled, processor.StopReason);
        processor.Dispose();
    }

    [Fact]
    public async Task CallbackFailureStillReleasesDecoder()
    {
        using var fixture = new Fixture();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? reported = null;
        using var processor = fixture.Create(new VideoProcessCallbacks
        {
            OnProgress = _ => throw new InvalidOperationException("Injected callback failure"),
            OnException = e => reported = e,
            OnTaskFinished = () => finished.SetResult()
        });
        var captureProperty =
            typeof(VideoProcessor).GetProperty("Capture", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var decoder = (VideoCapture)captureProperty.GetValue(processor)!;
        processor.StartProcess();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await processor.StopProcessAsync();
        Assert.IsType<InvalidOperationException>(reported);
        Assert.Equal(ProcessStopReason.UnexpectedError, processor.StopReason);
        Assert.Equal(IntPtr.Zero, decoder.Ptr);
        Assert.Null(captureProperty.GetValue(processor));
    }

    [Fact]
    public async Task ResumeBackcheckWarmupDoesNotConsumeCheckpointFrameTwice()
    {
        using var fixture = new Fixture();
        VideoProcessor? active = null;
        using var initial = fixture.Create(new VideoProcessCallbacks
        {
            IsPreviewEnabled = () =>
            {
                if (active!.CaptureState().FrameIndex == 2) active.StopProcess();
                return false;
            }
        });
        active = initial;
        initial.StartProcess();
        await initial.WaitForCompletionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var state = initial.CaptureState();
        Assert.Equal(2, state.FrameIndex);
        // The synthetic clip has no targets. Inject only a pending backcheck to
        // exercise decoder warmup independently of template resource matching.
        var json = JsonNode.Parse(JsonSerializer.Serialize(state))!;
        json["Dialog"]!["SearchState"] = JsonSerializer.SerializeToNode(new AdaptiveSearchStateDto(1, 2));
        var checkpoint = json.Deserialize<ProcessingState>()!;
        Exception? error = null;
        using var resumed = fixture.Create(new VideoProcessCallbacks
        {
            IsPreviewEnabled = () => false,
            OnException = e => error = e
        });
        resumed.ApplyState(checkpoint);
        resumed.StartProcess();
        await resumed.WaitForCompletionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(error);
        Assert.Equal(ProcessStopReason.EndOfStream, resumed.StopReason);
        Assert.Equal(10, resumed.Performance.FrameCount);
        Assert.Equal(12, resumed.CaptureState().FrameIndex);
        Assert.Equal(12, resumed.CaptureState().Timecodes.Count);
        Assert.Equal(state.Timecodes, resumed.CaptureState().Timecodes.Take(2));
    }

    private sealed class ChunkedSink : IIncrementalCheckpointPersistence
    {
        public void SaveProgress(string key, ProcessingState state)
        {
        }

        public void DeleteProgress(string key)
        {
        }

        public void AddHistory(ProcessingState state)
        {
        }
    }

    private sealed class TrackingFactory(string identity, bool mixed) : IVideoCaptureFactory
    {
        public TrackingSession? Session { get; private set; }

        public IVideoCaptureSession Open(string videoPath, int previewInterval)
        {
            return Session = new TrackingSession(new VideoCapture(videoPath), identity, mixed);
        }
    }

    private sealed class TrackingSession(VideoCapture capture, string identity, bool mixed) : IVideoCaptureSession
    {
        public int DisposeCount { get; private set; }
        public VideoCapture Capture => capture;
        public string Identity => identity;
        public bool HasMixedFrameChannels => mixed;

        public void Dispose()
        {
            DisposeCount++;
            capture.Dispose();
        }
    }

    private sealed class Fixture : ITemplateResourceProvider, IProcessingStatePersistence, IDisposable
    {
        private readonly string _directory =
            Path.Combine(Path.GetTempPath(), "SekaiTools-lifecycle-" + Guid.NewGuid().ToString("N"));

        public Fixture(bool encodeFrameIndex = false, GameScript? script = null)
        {
            Directory.CreateDirectory(_directory);
            using (var frame = new Mat(90, 160, DepthType.Cv8U, 3))
            using (var writer = new VideoWriter(VideoPath, VideoWriter.Fourcc('M', 'J', 'P', 'G'), 30,
                       new Size(160, 90), true))
            {
                Assert.True(writer.IsOpened);
                frame.SetTo(new MCvScalar(20, 40, 60));
                for (var i = 0; i < 12; i++)
                {
                    if (encodeFrameIndex) frame.SetTo(new MCvScalar(i * 10, 40, 60));
                    writer.Write(frame);
                }
            }

            using (var menu = new Mat(32, 32, DepthType.Cv8U, 4))
            {
                menu.SetTo(new MCvScalar(20, 20, 20, 255));
                CvInvoke.Rectangle(menu, new Rectangle(8, 5, 12, 10), new MCvScalar(255, 255, 255, 255), -1);
                CvInvoke.Imwrite(MenuPath, menu);
            }

            File.WriteAllText(ScriptPath,
                JsonSerializer.Serialize(script ?? new GameScript
                { Snippets = [], TalkData = [], SpecialEffectData = [] }));
        }

        private string VideoPath => Path.Combine(_directory, "input.avi");
        private string ScriptPath => Path.Combine(_directory, "story.json");
        private string MenuPath => Path.Combine(_directory, "menu.png");

        public void Dispose()
        {
            File.Delete(VideoPath);
            File.Delete(ScriptPath);
            File.Delete(MenuPath);
            Directory.Delete(_directory);
        }

        public void SaveProgress(string key, ProcessingState state)
        {
        }

        public void DeleteProgress(string key)
        {
        }

        public void AddHistory(ProcessingState state)
        {
        }

        public string GetVideoProcessResourcePath(string fileName)
        {
            return MenuPath;
        }

        public VideoProcessor Create(VideoProcessCallbacks callbacks, IVideoCaptureFactory? factory = null,
            RecognitionPerformanceOptions? options = null, IProcessingStatePersistence? persistence = null)
        {
            return new VideoProcessor(CreateConfig(options), callbacks,
                this,
                persistence ?? this, factory);
        }

        public Config CreateConfig(RecognitionPerformanceOptions? options = null) =>
            new(VideoPath, ScriptPath, "", performanceOptions: options);
    }
}
