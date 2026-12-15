using System.Windows;
using System.Windows.Shell;
using SekaiToolsGUI.Service;
using SekaiToolsGUI.ViewModel.Suppress;
using SekaiToolsMedia;

namespace SekaiToolsGUI.View.Suppress;

public partial class SuppressPage
{
    private static bool _shuttingDown;
    internal Func<string, SuppressionStorageCheck> InspectStorage { get; init; } = SuppressionStorageCheck.Inspect;

    // 在界面层持有 Windows 电源请求，压制进程仍由 Media 管理。
    private static readonly VideoSuppressionQueue Queue = new(async (options, report, token) =>
    {
        using var powerRequest = SystemPowerRequest.Acquire("SekaiTools 正在压制视频");
        using var suppressor = new VideoSuppressor(ResourceManager.Instance);
        suppressor.ProgressChanged += report;
        await suppressor.SuppressAsync(options, token);
    });

    private void EnqueueSuppression(VideoSuppressionOptions options, SuppressionJobModel? original = null)
    {
        var job = new VideoSuppressionJob(options);
        var model = new SuppressionJobModel(job);
        job.ProgressChanged += progress =>
        {
            var dispatcher = Application.Current.Dispatcher;
            if (dispatcher.HasShutdownStarted) return;
            dispatcher.BeginInvoke(() =>
            {
                var wasRunning = ReferenceEquals(ViewModel.RunningJob, model);
                model.Progress = progress;
                ApplyTaskbarProgress(progress);
                if (wasRunning && model.IsFinished) StartNextQueuedJob();
            });
        };
        ViewModel.CommitPending(model, original);
        ViewModel.SelectedJob = model;
        StartNextQueuedJob();
    }

    internal async void StartJob(SuppressionJobModel model)
    {
        if (!ViewModel.TryStart(model)) return;

        try
        {
            var storage = await Task.Run(() => InspectStorage(model.Job.Options.SourceVideo));
            if (storage.NeedsWarning && !_shuttingDown && model.Progress.State == VideoSuppressionState.Preparing)
            {
                var confirmation = new Wpf.Ui.Controls.MessageBox
                {
                    Owner = Application.Current.MainWindow,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Title = "压制临时目录空间风险",
                    Width = 520,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    Content = storage.WarningMessage,
                    PrimaryButtonText = "仍然压制",
                    CloseButtonText = "暂不压制"
                };
                if (await confirmation.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary)
                {
                    model.Progress = model.Progress with { State = VideoSuppressionState.Idle };
                    ViewModel.RestorePending(model);
                    return;
                }
            }

            if (_shuttingDown) return;
            _queue.Enqueue(model.Job);
        }
        catch (Exception ex)
        {
            model.Progress = model.Progress with
            {
                State = VideoSuppressionState.Failed,
                Log = $"压制失败：{ex.Message}"
            };
        }
    }

    private void StartJob_OnRequested(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SuppressionJobModel model }) StartJob(model);
    }

    private void StartNextQueuedJob()
    {
        if (_shuttingDown || ViewModel.HasRunningJob) return;
        var next = ViewModel.PendingJobs.FirstOrDefault();
        if (next != null && !next.IsEditing) StartJob(next);
    }

    private static void ApplyTaskbarProgress(VideoSuppressionProgress progress)
    {
        if (Application.Current.MainWindow is not MainWindow mainWindow) return;
        switch (progress.State)
        {
            case VideoSuppressionState.Preparing:
                mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.Indeterminate, 0);
                break;
            case VideoSuppressionState.Running:
                mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.Normal, progress.Fraction);
                break;
            case VideoSuppressionState.Cancelling:
                mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.Paused, progress.Fraction);
                break;
            case VideoSuppressionState.Completed:
                mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.Normal, 1);
                break;
            case VideoSuppressionState.Failed:
                mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.Error, progress.Fraction);
                break;
            default:
                mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.None, 0);
                break;
        }
    }

    private static void ClearTaskbarProgress()
    {
        if (Application.Current.MainWindow is MainWindow mainWindow)
            mainWindow.SetTaskbarProgressState(TaskbarItemProgressState.None, 0);
    }

    internal static Task DisposeSuppressorAsync()
    {
        _shuttingDown = true;
        return Queue.DisposeAsync(TimeSpan.FromSeconds(8));
    }
}
