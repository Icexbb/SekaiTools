using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GongSolutions.Wpf.DragDrop;
using Microsoft.Extensions.Logging;
using SekaiToolsBase;
using SekaiToolsGUI.Interface;
using SekaiToolsGUI.Service;
using SekaiToolsGUI.View.General;
using SekaiToolsGUI.View.Suppress.Components;
using SekaiToolsGUI.ViewModel.Suppress;
using SekaiToolsMedia;
using Wpf.Ui;
using Wpf.Ui.Controls;
using GongDragDrop = GongSolutions.Wpf.DragDrop.DragDrop;

namespace SekaiToolsGUI.View.Suppress;

public partial class SuppressPage : UserControl, IAppPage<SuppressPageModel>
{
    private readonly System.Windows.Threading.DispatcherTimer _estimateTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly VideoSuppressionQueue _queue;
    private bool _preparingResources;
    private (string Video, string Subtitle)? _subtitleHandoff;

    private async void GuideButton_OnClick(object sender, RoutedEventArgs e) => await ShowGuideAsync();

    private Task ShowGuideAsync() => ModuleGuide.ShowAsync(this, "压制使用说明",
            ("选择输入与输出", "点击「添加」并选择视频。需要把字幕压入画面时再选字幕文件，只选视频时会转码。确认输出路径和编码设置后，点击「添加任务」。"),
            ("查看队列和进度", "任务按顺序自动执行。可拖动未开始的任务调整顺序，也可选中等待中的任务修改设置。选中正在运行的任务可查看进度。"),
            ("查看结果与日志", "在「已结束任务」中查看结果和输出路径。压制失败时，可在任务详情中查看完整任务日志。若压制环境准备失败，可点击「重新准备」。"));

    public SuppressPage() : this(SuppressPageModel.Instance, Queue)
    {
    }

    internal SuppressPage(SuppressPageModel model, VideoSuppressionQueue queue)
    {
        _queue = queue;
        DataContext = model;
        InitializeComponent();
        ModuleGuide.RegisterShortcut(this, ShowGuideAsync);
        _estimateTimer.Tick += (_, _) => ViewModel.RefreshQueueEstimate();
        Loaded += (_, _) => _estimateTimer.Start();
        Unloaded += (_, _) => _estimateTimer.Stop();
        GongDragDrop.SetDropHandler(PendingJobsList, new PendingJobsDropHandler(ViewModel.PendingJobs));
    }

    private static ISnackbarService SnackService =>
        ((MainWindow)Application.Current.MainWindow!).WindowSnackbarService;

    public SuppressPageModel ViewModel => (SuppressPageModel)DataContext;

    public async void OnNavigatedTo()
    {
        if (_preparingResources) return;
        if (ViewModel.ResourcesReady)
        {
            await OpenSubtitleHandoffAsync();
            return;
        }

        _preparingResources = true;
        ViewModel.BeginResourcePreparation();
        try
        {
            await EnsureVapourSynthResourceAsync();
            if (!await ResourceManager.Instance.CheckResource(ResourceType.VapourSynth))
                throw new InvalidDataException("VapourSynth 运行环境校验失败");

            ViewModel.CompleteResourcePreparation();
        }
        catch (OperationCanceledException)
        {
            ViewModel.FailResourcePreparation("已取消环境准备，可点击重新准备继续下载");
        }
        catch (Exception e)
        {
            ViewModel.FailResourcePreparation();
            (Application.Current.MainWindow as MainWindow)?.OnCheckResourceFailed(e, OnNavigatedTo);
        }
        finally
        {
            _preparingResources = false;
        }
        await OpenSubtitleHandoffAsync();
    }

    internal Task CreateTaskFromSubtitleAsync(string video, string subtitle)
    {
        _subtitleHandoff = (video, subtitle);
        return OpenSubtitleHandoffAsync();
    }

    private async Task OpenSubtitleHandoffAsync()
    {
        if (_preparingResources || _subtitleHandoff is null ||
            Application.Current.MainWindow is not MainWindow window || !window.IsCurrentPage(this)) return;
        await ShowTaskDialogAsync();
    }

    private void RetryResources_OnClick(object sender, RoutedEventArgs e) => OnNavigatedTo();

    private static async Task EnsureVapourSynthResourceAsync()
    {
        var dialogService = (Application.Current.MainWindow as MainWindow)?.WindowContentDialogService!;
        var dialog = new RefreshWaitDialog("正在准备 VapourSynth 运行环境，请稍候……");
        using var source = new CancellationTokenSource();
        dialog.IsFooterVisible = true;
        dialog.CloseButtonText = "取消";
        dialog.ButtonClicked += (_, _) => source.Cancel();
        var progress = new Progress<ResourceDownloadProgress>(dialog.UpdateResourceProgress);
        var dialogTask = dialogService.ShowAsync(dialog, source.Token);
        try
        {
            await ResourceManager.Instance.EnsureResource(ResourceType.VapourSynth, source.Token, progress);
        }
        finally
        {
            await source.CancelAsync();
            try
            {
                await dialogTask;
            }
            catch (OperationCanceledException)
            {
                // 下载完成或失败时关闭等待对话框。
            }
        }
    }

    private void EditSelected_OnClick(object sender, RoutedEventArgs e)
    {
        EditJob_OnRequested(sender, EventArgs.Empty);
    }

    private void RemoveSelected_OnClick(object sender, RoutedEventArgs e)
    {
        TaskItem_OnRemoveRequested(sender, EventArgs.Empty);
    }

    private void TaskItem_OnSelected(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SuppressionJobModel job }) ViewModel.SelectedJob = job;
    }

    private void TaskItem_OnRemoveRequested(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SuppressionJobModel job }) ViewModel.RemoveJob(job);
        StartNextQueuedJob();
    }

    private async void EditJob_OnRequested(object? sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SuppressionJobModel job })
            await ShowTaskDialogAsync(job);
    }

    private async void CreateTask_OnClick(object sender, RoutedEventArgs e)
    {
        await ShowTaskDialogAsync();
    }

    private async Task ShowTaskDialogAsync(SuppressionJobModel? original = null)
    {
        if (!ViewModel.ResourcesReady) return;
        if ((Application.Current.MainWindow as MainWindow)?.WindowContentDialogService is not { } dialogService ||
            dialogService.GetDialogHostEx() is not { Content: null } host) return;
        if (original != null && !ViewModel.BeginEdit(original)) return;

        try
        {
            var dialog = new SuppressionTaskDialog(host);
            if (original != null)
            {
                dialog.Title = ViewModel.PendingJobs.Contains(original) ? "编辑压制任务" : "重新执行压制任务";
                dialog.PrimaryButtonText = ViewModel.PendingJobs.Contains(original) ? "保存修改" : "添加任务";
                var options = original.Job.Options;
                dialog.ViewModel.SourceVideo = options.SourceVideo;
                dialog.ViewModel.SourceSubtitle = options.SourceSubtitle;
                dialog.ViewModel.OutputPath = options.OutputPath;
                dialog.ViewModel.QualityPreset = options.EncodingSettings.Quality;
                dialog.ViewModel.SpeedPreset = options.EncodingSettings.Speed;
                dialog.ViewModel.SuppressCrf = options.EncodingSettings.CustomCrf;
                dialog.ViewModel.EncodingThreads = options.EncodingSettings.Threads;
            }
            else if (_subtitleHandoff is { } materials)
            {
                dialog.ViewModel.SourceVideo = materials.Video;
                dialog.ViewModel.SourceSubtitle = materials.Subtitle;
                _subtitleHandoff = null;
            }

            dialog.ValidateSubmission = () => ViewModel.PendingJobs.Any(x => !ReferenceEquals(x, original) &&
                                                                             string.Equals(
                                                                                 Path.GetFullPath(x.OutputPath),
                                                                                 Path.GetFullPath(dialog.ViewModel
                                                                                     .OutputPath),
                                                                                 StringComparison.OrdinalIgnoreCase)) ||
                                              (ViewModel.RunningJob != null &&
                                               string.Equals(Path.GetFullPath(ViewModel.RunningJob.OutputPath),
                                                   Path.GetFullPath(dialog.ViewModel.OutputPath),
                                                   StringComparison.OrdinalIgnoreCase))
                ? "队列中已有任务使用此输出路径，请修改输出路径。"
                : "";
            dialog.CommitSubmission = () =>
            {
                var submission = dialog.ViewModel.ToOptions(dialog.OverwriteAuthorized);
                EnqueueSuppression(submission, original);
                SuppressionPreferences.Save(submission.EncodingSettings);
                return "";
            };
            try
            {
                await dialogService.ShowAsync(dialog, CancellationToken.None);
            }
            finally
            {
                dialog.ViewModel.StopAnalysis();
            }
        }
        catch (Exception exc)
        {
            Logger.Log($"创建压制任务失败: {exc}", LogLevel.Error);
            SnackService.Show("创建任务失败", exc.Message, ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.VideoClipOff24), TimeSpan.FromSeconds(6));
            if (Debugger.IsAttached) throw;
        }
        finally
        {
            if (original != null) ViewModel.EndEdit(original);
            StartNextQueuedJob();
        }
    }

    private void ClearButton_OnClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearCompleted();
        if (!ViewModel.HasRunningJob) ClearTaskbarProgress();
    }

    private sealed class PendingJobsDropHandler : IDropTarget
    {
        private readonly ObservableCollection<SuppressionJobModel> _jobs;

        public PendingJobsDropHandler(
            ObservableCollection<SuppressionJobModel> jobs)
        {
            _jobs = jobs;
        }

        public void DragOver(IDropInfo dropInfo)
        {
            if (dropInfo.Data is SuppressionJobModel { CanReorder: true } job &&
                _jobs.Contains(job) &&
                (dropInfo.TargetItem == null || dropInfo.TargetItem is SuppressionJobModel))
            {
                dropInfo.Effects = DragDropEffects.Move;
                dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
                return;
            }

            dropInfo.Effects = DragDropEffects.None;
            dropInfo.DropTargetAdorner = null;
        }

        public void Drop(IDropInfo dropInfo)
        {
            if (_jobs.Count < 2 || dropInfo.Data is not SuppressionJobModel { CanReorder: true } job) return;

            var sourceIndex = _jobs.IndexOf(job);
            if (sourceIndex < 0) return;

            var targetIndex = Math.Clamp(dropInfo.InsertIndex, 0, _jobs.Count);
            if (sourceIndex < targetIndex) targetIndex--;
            targetIndex = Math.Clamp(targetIndex, 0, _jobs.Count - 1);

            if (sourceIndex != targetIndex)
                _jobs.Move(sourceIndex, targetIndex);
        }
    }
}
