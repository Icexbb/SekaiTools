using System.Diagnostics;
using SekaiToolsBase;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Process.Model;
using ExtLogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace SekaiToolsCore.Process;

/// <summary>根据帧进度和事件完成状态安排检查点；实际持久化由调用方提供的实现负责。</summary>
internal sealed class ProcessingCheckpointSession(IProcessingStatePersistence persistence,
    Func<ProcessingState> captureCheckpoint)
{
    private readonly CoalescingProgressWriter _writer = new(persistence.SaveProgress,
        exception => Logger.Log($"保存处理进度失败: {exception.Message}", ExtLogLevel.Error));
    private string? _key;
    private bool _eventCompleted;
    private int _lastSavedFrame;
    private int _nextSaveFrame;
    private long _lastSnapshotTimestamp;

    public bool SupportsIncrementalCheckpoints => persistence is IIncrementalCheckpointPersistence;

    public void Enable(string key) => _key = key;

    public void Start()
    {
        _lastSavedFrame = 0;
        _lastSnapshotTimestamp = Stopwatch.GetTimestamp();
        _nextSaveFrame = ProgressSavePolicy.InitialInterval;
        _eventCompleted = false;
    }

    public void OnEventCompleted() => _eventCompleted = true;

    public void OnFrameProcessed(int frame)
    {
        var key = _key;
        if (key == null)
            return;

        var shouldSave = ProgressSavePolicy.ShouldSave(frame, _nextSaveFrame, _lastSavedFrame, _eventCompleted,
            Stopwatch.GetElapsedTime(_lastSnapshotTimestamp));
        _eventCompleted = false;
        if (!shouldSave)
            return;

        _lastSavedFrame = frame;
        _nextSaveFrame = ProgressSavePolicy.GetNextFrame(frame);
        _lastSnapshotTimestamp = Stopwatch.GetTimestamp();
        _writer.Enqueue(key, captureCheckpoint());
    }

    public void FinalizeProgress(ProcessingState state)
    {
        // A pending write must never recreate a checkpoint after completion deletes it.
        DrainAsync().GetAwaiter().GetResult();
        if (_key is not { } key)
            return;

        if (state.StopReason == ProcessStopReason.Completed)
            persistence.DeleteProgress(key);
        else
        {
            _writer.Enqueue(key, state);
            DrainAsync().GetAwaiter().GetResult();
        }
    }

    public void RecordHistory(ProcessingState state, ProcessingResultReport report)
    {
        if (state.StopReason == ProcessStopReason.Completed && report.CanExport)
            persistence.AddHistory(state);
    }

    public async Task DrainAsync()
    {
        try
        {
            await _writer.Completion.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Logger.Log($"保存最终处理进度失败: {exception.Message}", ExtLogLevel.Error);
        }
    }
}
