using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Emgu.CV;
using SekaiToolsCore;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;
using SekaiToolsInfrastructure.Persistence;
using SekaiToolsInfrastructure.Resources;
using SekaiToolsWorkbench.Service;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length < 5) throw new ArgumentException("Usage: ApplicationBenchmark <output> <threads> <buffer> <cancelFraction=0> <videos...>");
        var output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        CvInvoke.NumThreads = int.Parse(args[1]);
        var buffer = int.Parse(args[2]);
        var cancelFraction = double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
        if (cancelFraction < 0 || cancelFraction >= 1) throw new ArgumentOutOfRangeException(nameof(cancelFraction));
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SEKAI_BENCHMARK_RESUME_STATE"))
            && (args.Length != 5 || cancelFraction != 0))
            throw new ArgumentException("External resume state requires one video and no cancellation");
        var cancelFrame = GetCancelFrame();
        if (cancelFrame != null && (args.Length != 5 || cancelFraction != 0 ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SEKAI_BENCHMARK_RESUME_STATE"))))
            throw new ArgumentException("Exact frame cancellation requires one video, no fraction and no external resume state");
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var image = new Image { Width = 960, Height = 540 };
        var render = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
        Exception? failure = null;
        var queue = new SequentialTaskQueue<string>(video => RunVideo(video, output, buffer, cancelFraction, dispatcher, image, render));
        queue.TaskFailed += (_, error) => failure ??= error;
        foreach (var video in args.Skip(4)) queue.PendingTasks.Add(Path.GetFullPath(video));
        dispatcher.BeginInvoke(new Action(async () =>
        {
            try { await queue.RunAsync(); }
            catch (Exception error) { failure = error; }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        }));
        Dispatcher.Run();
        if (failure != null) throw new InvalidOperationException("Application benchmark failed", failure);
        if (queue.PendingTasks.Count != 0 || queue.ProcessingTasks.Count != 0 || queue.FinishedTasks.Count != args.Length - 4)
            throw new InvalidOperationException("Queue did not drain correctly");
    }

    private static async Task RunVideo(string video, string output, int buffer, double cancelFraction,
        Dispatcher dispatcher, Image image, RenderTargetBitmap render)
    {
        var directory = Path.Combine(output, Path.GetFileName(video));
        Directory.CreateDirectory(directory);
        var chunked = Environment.GetEnvironmentVariable("SEKAI_BENCHMARK_CHUNKED") == "true";
        var forcePacks = Environment.GetEnvironmentVariable("SEKAI_BENCHMARK_FORCE_PACKS") == "true";
        if (forcePacks && !chunked) throw new ArgumentException("Forced packs require the incremental checkpoint sink");
        ScopedPersistence persistence = chunked
            ? new ChunkedScopedPersistence(Path.Combine(directory, "persistence"), forcePacks)
            : new ScopedPersistence(Path.Combine(directory, "persistence"));
        var config = new Config(video, Path.ChangeExtension(video, ".json"), Path.ChangeExtension(video, ".txt"),
            new StyleFontConfig(), new ExportStyleConfig(), new TypewriterSetting(),
            performanceOptions: new RecognitionPerformanceOptions { FrameBufferCapacity = buffer });
        long previewCount = 0, previewTicks = 0;
        var resumePath = Environment.GetEnvironmentVariable("SEKAI_BENCHMARK_RESUME_STATE");
        if (!string.IsNullOrEmpty(resumePath) && cancelFraction > 0)
            throw new ArgumentException("External resume state cannot be combined with cancellation");
        ProcessingState? resume = string.IsNullOrEmpty(resumePath) ? null
            : JsonSerializer.Deserialize<ProcessingState>(File.ReadAllText(resumePath))
                ?? throw new InvalidDataException("Invalid external resume state");
        var cancelFrame = GetCancelFrame();
        var hasCancellation = cancelFraction > 0 || cancelFrame != null;
        var frameIndexField = cancelFrame == null ? null : typeof(VideoProcessor)
            .GetField("_processedFrameIndex", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException("VideoProcessor._processedFrameIndex");
        var started = Stopwatch.GetTimestamp();
        for (var segment = 0; segment < (hasCancellation ? 2 : 1); segment++)
        {
            Exception? failure = null;
            VideoProcessor? active = null;
            var nextProgress = 10;
            using var processor = new VideoProcessor(config, new VideoProcessCallbacks
            {
                // Called on the processing thread after decode, before matching. StopProcess
                // cancels the next loop; this frame still completes and is persisted.
                IsPreviewEnabled = () =>
                {
                    if (segment == 0 && cancelFrame != null && active != null &&
                        (int)frameIndexField!.GetValue(active)! >= cancelFrame.Value) active.StopProcess();
                    return true;
                },
                OnException = error => failure = error,
                OnProgress = progress =>
                {
                    if (segment == 0 && cancelFraction > 0 && progress >= cancelFraction) active?.StopProcess();
                    var percent = Math.Clamp((int)(progress * 100), 0, 100);
                    if (percent < nextProgress) return;
                    Console.WriteLine($"PROGRESS {Path.GetFileName(video)} segment={segment} percent={percent}");
                    nextProgress = (percent / 10 + 1) * 10;
                },
                OnFramePreviewImage = frame =>
                {
                    var time = Stopwatch.GetTimestamp();
                    dispatcher.Invoke(() =>
                    {
                        image.Source = frame.ToBitmapSource();
                        image.Measure(new Size(960, 540));
                        image.Arrange(new Rect(0, 0, 960, 540));
                        image.UpdateLayout();
                        render.Clear();
                        render.Render(image);
                        if (previewCount == 0)
                        {
                            var pixel = new byte[4];
                            render.CopyPixels(new Int32Rect(480, 270, 1, 1), pixel, 4, 0);
                            if (pixel[3] == 0) throw new InvalidOperationException("WPF preview did not render pixels");
                        }
                    });
                    Interlocked.Increment(ref previewCount);
                    Interlocked.Add(ref previewTicks, Stopwatch.GetTimestamp() - time);
                }
            }, ResourceManager.Instance, persistence);
            active = processor;
            processor.EnableProgressSaving(ProgressStore.GetSaveKey(video, config.ScriptFilePath, config.TranslateFilePath));
            if (resume != null) processor.ApplyState(resume);
            processor.StartProcess();
            await processor.WaitForCompletionAsync();
            if (failure != null) throw new InvalidOperationException("Recognition failed", failure);
            var state = processor.CaptureState();
            if (segment == 0 && hasCancellation)
            {
                if (processor.StopReason != ProcessStopReason.Canceled || state.FrameIndex <= 0)
                    throw new InvalidOperationException("Cancellation was not exercised");
                if (cancelFrame != null && state.FrameIndex != cancelFrame.Value)
                    throw new InvalidOperationException($"Expected exact cancellation at {cancelFrame}, got {state.FrameIndex}");
                persistence.CopyCheckpointManifest(Path.Combine(directory, "canceled-manifest.json"));
                var saved = persistence.LoadCheckpoint();
                if (JsonSerializer.Serialize(saved) != JsonSerializer.Serialize(state))
                    throw new InvalidOperationException("Final disk checkpoint differs from captured state");
                resume = saved;
                File.WriteAllText(Path.Combine(directory, "canceled-state.json"), JsonSerializer.Serialize(state));
                continue;
            }
            if (processor.StopReason is not (ProcessStopReason.Completed or ProcessStopReason.EndOfStream))
                throw new InvalidOperationException($"Unexpected stop: {processor.StopReason}");
            if (previewCount == 0 || persistence.SaveCount == 0)
                throw new InvalidOperationException("Preview or checkpoint writing was not exercised");
            var dialogs = new List<SekaiToolsCore.Process.FrameSet.DialogBaseFrameSet>();
            var banners = new List<SekaiToolsCore.Process.FrameSet.BannerBaseFrameSet>();
            var markers = new List<SekaiToolsCore.Process.FrameSet.MarkerBaseFrameSet>();
            processor.ReplayExportableCallbacks(dialogs.Add, banners.Add, markers.Add);
            var subtitle = processor.GenerateSubtitle(banners, dialogs, markers).ToString();
            var stateJson = JsonSerializer.Serialize(state);
            File.WriteAllText(Path.Combine(directory, "state.json"), stateJson);
            File.WriteAllText(Path.Combine(directory, "subtitle.ass"), subtitle);
            var result = new
            {
                Video = video,
                ChunkedCheckpoint = chunked,
                ForcedChunkedCheckpoint = forcePacks,
                Threads = CvInvoke.NumThreads,
                Buffer = buffer,
                CancelFraction = cancelFraction,
                CancelFrame = cancelFrame,
                ResumeFrame = resume?.FrameIndex,
                StopReason = processor.StopReason.ToString(),
                ElapsedSeconds = Stopwatch.GetElapsedTime(started).TotalSeconds,
                PreviewCount = previewCount,
                PreviewMilliseconds = previewTicks * 1000d / Stopwatch.Frequency,
                persistence.SaveCount,
                persistence.SaveMilliseconds,
                persistence.FullSaveCount,
                persistence.Version1SaveCount,
                persistence.Version2SaveCount,
                persistence.FormatInspectionMilliseconds,
                PeakMiB = Process.GetCurrentProcess().PeakWorkingSet64 / 1048576d,
                StateHash = Hash(stateJson),
                SubtitleHash = Hash(subtitle)
            };
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonSerializer.Serialize(result));
            Console.WriteLine(JsonSerializer.Serialize(result));
        }
    }
    private static int? GetCancelFrame()
    {
        var value = Environment.GetEnvironmentVariable("SEKAI_BENCHMARK_CANCEL_FRAME");
        if (string.IsNullOrEmpty(value)) return null;
        if (!int.TryParse(value, out var frame) || frame <= 0)
            throw new ArgumentException("SEKAI_BENCHMARK_CANCEL_FRAME must be a positive integer");
        return frame;
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

internal class ScopedPersistence(string directory) : IProcessingStatePersistence
{
    // Invoke the actual application's atomic JSON writer with an isolated test path.
    private static readonly Action<string, ProcessingState> Save = typeof(ProgressStore)
        .GetMethod("SaveToPath", BindingFlags.Static | BindingFlags.NonPublic)!
        .CreateDelegate<Action<string, ProcessingState>>();
    protected string DirectoryPath { get; } = directory;
    protected string? Checkpoint;
    public int SaveCount { get; private set; }
    public double SaveMilliseconds { get; private set; }
    public int FullSaveCount { get; private set; }
    public int Version1SaveCount { get; private set; }
    public int Version2SaveCount { get; private set; }
    public double FormatInspectionMilliseconds { get; private set; }
    public void SaveProgress(string key, ProcessingState state)
    {
        Checkpoint = Path.Combine(DirectoryPath, $"{key}.json");
        var start = Stopwatch.GetTimestamp();
        WriteCheckpoint(Checkpoint, state);
        SaveCount++;
        SaveMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var inspection = Stopwatch.GetTimestamp();
        InspectFormat(Checkpoint);
        FormatInspectionMilliseconds += Stopwatch.GetElapsedTime(inspection).TotalMilliseconds;
    }
    private void InspectFormat(string path)
    {
        // Both owned codecs put Version first. Read only the small header;
        // report this diagnostic overhead separately from the save itself.
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[256];
        var count = stream.ReadAtLeast(header, 128, throwOnEndOfStream: false);
        var reader = new Utf8JsonReader(header[..count], isFinalBlock: false, state: default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject ||
            !reader.Read() || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("Version") ||
            !reader.Read() || reader.TokenType != JsonTokenType.String)
            throw new InvalidDataException("Unable to inspect checkpoint version header");
        var version = reader.GetString()!;
        if (version.StartsWith("chunks2:", StringComparison.Ordinal)) Version2SaveCount++;
        else if (version.StartsWith("chunks1:", StringComparison.Ordinal)) Version1SaveCount++;
        else if (version.StartsWith("chunks", StringComparison.Ordinal)) throw new InvalidDataException("Unknown checkpoint storage version prefix");
        else FullSaveCount++;
    }
    protected virtual void WriteCheckpoint(string path, ProcessingState state) => Save(path, state);
    public virtual void DeleteProgress(string key)
    {
        var path = Path.Combine(DirectoryPath, $"{key}.json");
        if (File.Exists(path)) File.Delete(path);
    }
    public void AddHistory(ProcessingState state) => Save(Path.Combine(DirectoryPath, "history-state.json"), state);
    public void CopyCheckpointManifest(string destination) => File.Copy(
        Checkpoint ?? throw new InvalidOperationException("No checkpoint"), destination, overwrite: false);
    public virtual ProcessingState LoadCheckpoint() => JsonSerializer.Deserialize<ProcessingState>(File.ReadAllText(
        Checkpoint ?? throw new InvalidOperationException("No checkpoint"))) ?? throw new InvalidDataException("Invalid checkpoint");
}

internal sealed class ChunkedScopedPersistence(string directory, bool forcePacks = false) : ScopedPersistence(directory), IIncrementalCheckpointPersistence
{
    // Use the production queue codec while keeping all files inside the benchmark output.
    private static readonly Type Store = typeof(SubtitleQueueProgressStore).Assembly.GetType(
        "SekaiToolsInfrastructure.Persistence.IncrementalProgressStore", throwOnError: true)!;
    private static readonly Action<string, ProcessingState> SaveQueue = Store.GetMethod("Save")!
        .CreateDelegate<Action<string, ProcessingState>>();
    private static readonly Func<string, ProcessingState> LoadChunked = Store.GetMethod("Load")!
        .CreateDelegate<Func<string, ProcessingState>>();
    private static readonly Action<string> DeleteChunked = Store.GetMethod("Delete")!
        .CreateDelegate<Action<string>>();
    private static readonly Action<string, ProcessingState>? SavePacked = Store.GetMethod("SaveChunked")?
        .CreateDelegate<Action<string, ProcessingState>>();
    protected override void WriteCheckpoint(string path, ProcessingState state) =>
        (forcePacks ? SavePacked ?? throw new NotSupportedException("Forced pack storage is unavailable") : SaveQueue)(path, state);
    public override ProcessingState LoadCheckpoint()
    {
        var path = Checkpoint ?? throw new InvalidOperationException("No checkpoint");
        if (forcePacks)
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            if (!document.RootElement.TryGetProperty("CheckpointStorage", out var storage) || !storage.TryGetInt32(out var version) || version != 2)
                throw new InvalidDataException("Forced pack recovery did not use storage version 2");
        }
        return LoadChunked(path);
    }
    public override void DeleteProgress(string key) => DeleteChunked(Path.Combine(DirectoryPath, $"{key}.json"));
}
