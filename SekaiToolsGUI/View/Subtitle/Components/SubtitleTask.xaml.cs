using System.ComponentModel;
using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Emgu.CV;
using Microsoft.Extensions.Logging;
using SekaiToolsBase;
using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsCore;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;
using SekaiToolsCore.Utils;
using SekaiToolsCore.Timing;
using SekaiToolsGUI.Service;
using SekaiToolsGUI.View.General;
using SekaiToolsGUI.ViewModel.Setting;
using SekaiToolsGUI.ViewModel.Subtitle;
using SekaiToolsWorkbench.ViewModel.Subtitle;
using SekaiToolsInfrastructure.Video;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace SekaiToolsGUI.View.Subtitle.Components;

public partial class SubtitleTask : UserControl
{
    private readonly IProcessingStatePersistence _persistence;
    private readonly DispatcherBatchQueue _resultQueue;
    private readonly SettingPageModel _settings;
    private bool _disposed;
    private bool _isResetting;
    private bool _previewEnabled;
    private CancellationTokenSource? _recognitionPreparation;

    public SubtitleTask() : this(new SubtitlePageModel())
    {
    }

    public SubtitleTask(SubtitlePageModel state) : this(state, SubtitleQueueProcessingStatePersistence.Instance)
    {
    }

    internal SubtitleTask(SubtitlePageModel state, IProcessingStatePersistence persistence) : this(state, persistence,
        SettingPageModel.Instance)
    {
    }

    internal SubtitleTask(SubtitlePageModel state, IProcessingStatePersistence persistence, SettingPageModel settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        DataContext = state;
        InitializeComponent();
        ProcessView.EventTimelineEditor.ViewModel.PropertyChanged += PlaybackModel_OnPropertyChanged;
        _previewEnabled = ViewModel.ShowPreview;
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SubtitlePageModel.ShowPreview))
                Volatile.Write(ref _previewEnabled, ViewModel.ShowPreview);
        };
        _resultQueue = new DispatcherBatchQueue(Dispatcher, () => ProcessView.EventTimelineEditor.DeferRendering());
        SubscribeFpsChange();
        SubscribeProgressChange();
    }

    internal Func<bool>? CanDeleteSavedProgress { get; set; }


    private static ISnackbarService SnackService =>
        (Application.Current.MainWindow as MainWindow)?.WindowSnackbarService!;

    public SubtitlePageModel ViewModel => (SubtitlePageModel)DataContext;
    public event EventHandler? RemoveRequested;

    internal async Task RunAsync(ProcessingState? savedState)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ViewModel.IsTimingOnly)
        {
            await RunTimingOnlyAsync();
            return;
        }
        ViewModel.HasNotStarted = false;
        ViewModel.IsRunning = true;
        using var preparation = new CancellationTokenSource();
        _recognitionPreparation = preparation;
        try
        {
            var config = CreateConfig(savedState);
            await StartProcessAsync(ProgressStore.GetSaveKey(config.VideoFilePath, config.ScriptFilePath,
                config.TranslateFilePath), savedState, config, preparation.Token);
            if (_recognitionSession != null) await _recognitionSession.WaitAsync();
            await _resultQueue.FlushAsync();
        }
        finally
        {
            _recognitionPreparation = null;
            ViewModel.IsRunning = false;
            ViewModel.IsCanceling = false;
            ReleaseSubtitlePowerRequest();
        }
    }

    internal void RequestStop()
    {
        _recognitionPreparation?.Cancel();
        _timingCancellation?.Cancel();
        _recognitionSession?.Stop();
    }

    internal async Task DisposeAsync()
    {
        if (_disposed) return;
        await ReleaseProcessorAsync();
        _disposed = true;
        ProcessView.EventTimelineEditor.ViewModel.PropertyChanged -= PlaybackModel_OnPropertyChanged;
        ViewModel.IsPreviewPlaying = false;
        _fpsChangedSubscription?.Dispose();
        _progressChangedSubscription?.Dispose();
        _fpsChangedSubject?.Dispose();
        _progressChangedSubject?.Dispose();
        ReleaseSubtitlePowerRequest();
        TokenSource?.Cancel();
        TokenSource?.Dispose();
        ProcessView.EventTimelineEditor.ClearSelection();
        ProcessView.LinePanel.Children.Clear();
    }

    private void SubtitleTask_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ProcessView?.UpdateViewport(e.NewSize.Height);
    }

    internal async Task LoadHistoryStateAsync(ProcessingState state)
    {
        ViewModel.HasExportableResult = false;
        try
        {
            var config = CreateConfig(state);
            _recognitionSession?.Dispose();
            _recognitionSession = null;
            _completedHistory = null;
            ProcessingResultReport resultReport;
            if (state.StopReason == ProcessStopReason.Completed)
            {
                var history = await Task.Run(() => CompletedSubtitleHistory.Load(config, state));
                _completedHistory = history;
                foreach (var dialog in history.Result.Dialogs) LinePanel_AddDialogLine(dialog);
                foreach (var banner in history.Result.Banners) LinePanel_AddBannerLine(banner);
                foreach (var marker in history.Result.Markers) LinePanel_AddMarkerLine(marker);
                resultReport = history.Result.Report;
            }
            else
            {
                var captureFactory = GetCaptureFactoryForSettings(state, _settings);
                var resources = ResourceManager.Instance;
                var processor = await Task.Run(() =>
                {
                    var session = new SubtitleRecognitionSession(config, new VideoProcessCallbacks
                    {
                        OnNewDialog = LinePanel_AddDialogLine,
                        OnNewBanner = LinePanel_AddBannerLine,
                        OnNewMarker = LinePanel_AddMarkerLine
                    }, resources, ProcessingStatePersistence.Instance, captureFactory);
                    _recognitionSession = session;
                    var restored = session.Processor;
                    restored.ApplyState(state);
                    restored.ReplayExportableCallbacks(
                        LinePanel_AddDialogLine,
                        LinePanel_AddBannerLine,
                        LinePanel_AddMarkerLine);
                    return restored;
                });
                resultReport = processor.ResultReport;
            }

            await _resultQueue.FlushAsync();
            SetTimelineVideoDuration();
            ViewModel.DialogTotal = resultReport.TotalDialogs;
            ViewModel.BannerTotal = resultReport.TotalBanners;
            ViewModel.MarkerTotal = resultReport.TotalMarkers;
            ViewModel.HasNotStarted = false;
            ViewModel.HasExportableResult = resultReport.CanExport;
            var isPartial = resultReport.Outcome != ProcessingOutcome.Complete || !resultReport.CanExport;
            ViewModel.IsFinished = !isPartial;
            ViewModel.IsCanceled = state.StopReason == ProcessStopReason.Canceled;
            ViewModel.IsFailed = isPartial && !ViewModel.IsCanceled && !resultReport.CanExport;
            ViewModel.IsPartial = isPartial && !ViewModel.IsCanceled && !ViewModel.IsFailed;
            var frameCount = state.Metadata?.VideoInfo.FrameCount ?? 0;
            ProcessView.ProgressBarProgression.Value = isPartial && frameCount > 0
                ? Math.Clamp((double)state.FrameIndex / frameCount, 0, 1)
                : 1;
            ProcessView.ProgressBarProgression.Maximum = 1;
            ViewModel.Progress = ProcessView.ProgressBarProgression.Value;
            ProcessView.TextBlockProgression.Text = $"{ProcessView.ProgressBarProgression.Value:P}";
        }
        catch (Exception ex)
        {
            ViewModel.IsRunning = false;
            ViewModel.IsCanceling = false;
            ViewModel.IsFinished = false;
            ViewModel.IsCanceled = false;
            ViewModel.IsPartial = false;
            ViewModel.IsFailed = true;
            ViewModel.HasNotStarted = false;
            Logger.Log($"无法重载字幕任务: {ex.Message}", LogLevel.Warning);
            SnackService.Show("错误", $"加载历史记录失败: {ex.Message}", ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.DocumentDismiss24), new TimeSpan(0, 0, 5));
        }
    }

    private async void ResetButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isResetting) return;
        var dialogService = (Application.Current.MainWindow as MainWindow)?.WindowContentDialogService!;
        var result = await dialogService.ShowSimpleDialogAsync(new SimpleContentDialogCreateOptions
        {
            Title = "移除当前任务？",
            Content = "当前处理结果和手动调整将从界面清除。",
            PrimaryButtonText = "移除",
            CloseButtonText = "取消"
        }, CancellationToken.None);
        if (result != ContentDialogResult.Primary) return;

        RemoveRequested?.Invoke(this, EventArgs.Empty);
    }

    internal async Task ResetCurrentTaskAsync()
    {
        if (_isResetting) return;
        _isResetting = true;
        try
        {
            await ReleaseProcessorAsync();
            ViewModel.Reset();
            ProcessView.LinePanel.Children.Clear();
            ProcessView.EventTimelineEditor.ClearSelection();
            ProcessView.TextBlockProgression.Text = "";
            ProcessView.TextBlockFps.Text = "";
            ProcessView.TextBlockEta.Text = "";
            ProcessView.ProgressBarProgression.Value = 0;
            await TaskMemoryCleanup.AfterResetAsync(Dispatcher);
        }
        finally
        {
            _isResetting = false;
        }
    }

    private async Task ReleaseProcessorAsync()
    {
        _timingResult = null;
        _completedHistory = null;
        var session = _recognitionSession;
        if (session == null) return;
        try
        {
            await session.StopAsync();
            await _resultQueue.FlushAsync();
        }
        catch (Exception exception)
        {
            Logger.Log($"重置时处理任务异常结束: {exception}", LogLevel.Error);
        }
        finally
        {
            session.Dispose();
            _recognitionSession = null;
            // Do not retain the disposed task graph across the reset's GC await.
            session = null;
        }
    }

    private void StopButton_OnClick(object sender, RoutedEventArgs e)
    {
        _recognitionPreparation?.Cancel();
        StopProcess();
        ViewModel.IsCanceling = true;
    }

    private void LinePanel_InsertInOriginalOrder(UIElement line, int eventIndex)
    {
        var insertionIndex = 0;
        while (insertionIndex < ProcessView.LinePanel.Children.Count &&
               GetLineEventIndex(ProcessView.LinePanel.Children[insertionIndex]) <= eventIndex)
            insertionIndex++;

        ProcessView.LinePanel.Children.Insert(insertionIndex, line);
    }

    private static int GetLineEventIndex(UIElement line)
    {
        return line switch
        {
            DialogLine dialogLine => dialogLine.ViewModel.EventIndex,
            BannerLine bannerLine => bannerLine.ViewModel.EventIndex,
            MarkerLine markerLine => markerLine.ViewModel.EventIndex,
            _ => int.MaxValue
        };
    }


    private void PlaybackModel_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TimelineEditorModel.IsPlaying))
            ViewModel.IsPreviewPlaying = ProcessView.EventTimelineEditor.ViewModel.IsPlaying;
    }

    private void LinePanel_AddDialogLine(DialogBaseFrameSet set)
    {
        if (set.IsEmpty()) return;
        _resultQueue.Enqueue(() =>
        {
            var needScroll = Math.Abs(ProcessView.LineViewer.ScrollableHeight - ProcessView.LineViewer.VerticalOffset) <
                             1;
            var line = new DialogLine(set)
            {
                Margin = new Thickness(5, 5, 10, 5)
            };
            if (GeneralFunctionSwitch.EventTimeline)
            {
                var timelineEvent = CreateTimelineEvent(line);
                ProcessView.EventTimelineEditor.RegisterEvent(timelineEvent);
                line.TimelineRequested += (_, _) =>
                {
                    if (ViewModel.CanEditLine) ProcessView.OpenTimelineEvent(timelineEvent);
                };
                line.SeparatorChanged += (_, _) => ProcessView.EventTimelineEditor.RefreshEventTiming(timelineEvent);
            }

            async Task PreviewAsync(int part)
            {
                if (_disposed || !ViewModel.CanStartLinePreview) return;
                ViewModel.ShowPreview = true;
                await ProcessView.EventTimelineEditor.PreviewEventVideoAsync(
                    ViewModel.VideoFilePath, CreateTimelineEvent(line), frame => ViewModel.FramePreviewImage = frame,
                    part == 2 ? line.ViewModel.Set.Separate.SeparateFrame : null,
                    part == 1 ? line.ViewModel.Set.Separate.SeparateFrame : null);
            }

            line.PreviewRequested += async (_, _) => await PreviewAsync(0);
            line.PreviewFirstRequested += async (_, _) => await PreviewAsync(1);
            line.PreviewLastRequested += async (_, _) => await PreviewAsync(2);
            LinePanel_InsertInOriginalOrder(line, line.ViewModel.EventIndex);
            ViewModel.DialogCurrent++;
            ProcessView.RefreshContentVisibility();
            if (needScroll) ProcessView.LineViewer.ScrollToEnd();
        });
    }


    private void LinePanel_AddBannerLine(BannerBaseFrameSet set)
    {
        if (set.IsEmpty()) return;
        _resultQueue.Enqueue(() =>
        {
            var needScroll = Math.Abs(ProcessView.LineViewer.ScrollableHeight - ProcessView.LineViewer.VerticalOffset) <
                             1;

            var line = new BannerLine(set)
            {
                Margin = new Thickness(5, 5, 10, 5)
            };
            if (GeneralFunctionSwitch.EventTimeline)
            {
                var timelineEvent = CreateTimelineEvent(line);
                ProcessView.EventTimelineEditor.RegisterEvent(timelineEvent);
                line.TimelineRequested += (_, _) =>
                {
                    if (ViewModel.CanEditLine) ProcessView.OpenTimelineEvent(timelineEvent);
                };
            }

            line.PreviewRequested += async (_, _) =>
            {
                if (_disposed || !ViewModel.CanStartLinePreview) return;
                ViewModel.ShowPreview = true;
                await ProcessView.EventTimelineEditor.PreviewEventVideoAsync(
                    ViewModel.VideoFilePath, CreateTimelineEvent(line), frame => ViewModel.FramePreviewImage = frame);
            };
            LinePanel_InsertInOriginalOrder(line, line.ViewModel.EventIndex);
            ViewModel.BannerCurrent++;
            ProcessView.RefreshContentVisibility();
            if (needScroll) ProcessView.LineViewer.ScrollToEnd();
        });
    }

    private void LinePanel_AddMarkerLine(MarkerBaseFrameSet set)
    {
        if (set.IsEmpty()) return;
        _resultQueue.Enqueue(() =>
        {
            var needScroll = Math.Abs(ProcessView.LineViewer.ScrollableHeight - ProcessView.LineViewer.VerticalOffset) <
                             1;

            var line = new MarkerLine(set)
            {
                Margin = new Thickness(5, 5, 10, 5)
            };
            if (GeneralFunctionSwitch.EventTimeline)
            {
                var timelineEvent = CreateTimelineEvent(line);
                ProcessView.EventTimelineEditor.RegisterEvent(timelineEvent);
                line.TimelineRequested += (_, _) =>
                {
                    if (ViewModel.CanEditLine) ProcessView.OpenTimelineEvent(timelineEvent);
                };
            }

            line.PreviewRequested += async (_, _) =>
            {
                if (_disposed || !ViewModel.CanStartLinePreview) return;
                ViewModel.ShowPreview = true;
                await ProcessView.EventTimelineEditor.PreviewEventVideoAsync(
                    ViewModel.VideoFilePath, CreateTimelineEvent(line), frame => ViewModel.FramePreviewImage = frame);
            };
            LinePanel_InsertInOriginalOrder(line, line.ViewModel.EventIndex);
            ViewModel.MarkerCurrent++;
            ProcessView.RefreshContentVisibility();
            if (needScroll) ProcessView.LineViewer.ScrollToEnd();
        });
    }

    private TimelineEventSelection CreateTimelineEvent(DialogLine line)
    {
        var accent = line.ViewModel.SpeakerBrush
                     ?? TryFindResource("AccentFillColorDefaultBrush") as Brush
                     ?? Brushes.DodgerBlue;
        return new TimelineEventSelection(
            line.ViewModel.Set,
            line.ViewModel.EventNumber,
            "对话",
            TimelineEventTrack.Dialog,
            GetTimelineContent(line.ViewModel.RawContent, line.ViewModel.TranslatedContent),
            accent,
            line.RefreshTiming,
            line.BringIntoView);
    }

    private TimelineEventSelection CreateTimelineEvent(BannerLine line)
    {
        return new TimelineEventSelection(
            line.ViewModel.Set,
            line.ViewModel.EventNumber,
            "横幅",
            TimelineEventTrack.Banner,
            GetTimelineContent(line.ViewModel.RawContent, line.ViewModel.TranslatedContent),
            Brushes.Gray,
            line.ViewModel.RefreshTiming,
            line.BringIntoView);
    }

    private TimelineEventSelection CreateTimelineEvent(MarkerLine line)
    {
        return new TimelineEventSelection(
            line.ViewModel.Set,
            line.ViewModel.EventNumber,
            "标记",
            TimelineEventTrack.Marker,
            GetTimelineContent(line.ViewModel.RawContent, line.ViewModel.TranslatedContent),
            Brushes.Gray,
            line.ViewModel.RefreshTiming,
            line.BringIntoView);
    }

    private static string GetTimelineContent(string original, string translated)
    {
        return string.IsNullOrWhiteSpace(translated) ? original : translated;
    }

    private void SetTimelineVideoDuration()
    {
        var videoInfo = VideoProcessor?.VideoInfo ?? _completedHistory?.Video ?? _timingResult?.Video;
        if (!GeneralFunctionSwitch.EventTimeline || videoInfo == null)
            return;
        var fps = videoInfo.Fps.Fps();
        var durationMilliseconds = fps > 0
            ? (int)Math.Ceiling(videoInfo.FrameCount * 1000d / fps)
            : 0;
        ProcessView.EventTimelineEditor.SetVideoDuration(durationMilliseconds);
        _ = ProcessView.EventTimelineEditor.LoadAudioWaveformAsync(videoInfo.Path);
    }


    private async void OutputButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialogService = (Application.Current.MainWindow as MainWindow)?.WindowContentDialogService!;

        var dialog = new SaveFileDialog(dialogService.GetDialogHostEx() ?? throw new InvalidOperationException(),
            ViewModel.VideoFilePath);
        dialog.ViewModel.LoadExportOptions(_settings.GetExportStyleConfig());
        var token = CancellationToken.None;
        var dialogResult = await dialogService.ShowAsync(dialog, token);
        if (dialogResult != ContentDialogResult.Primary) return;
        var fileName = dialog.ViewModel.FileName;
        var videoPath = ViewModel.VideoFilePath;

        try
        {
            var credit = new SubtitleStaffCredit(BuildStaffLineText(dialog.ViewModel),
                dialog.ViewModel.StaffLineTime, dialog.ViewModel.StaffLinePosition);
            var subtitle = GenerateSubtitle(dialog.ViewModel.GetExportStyleConfig(), credit);

            if (!await ExportOverwriteConfirmation.ConfirmAsync(dialogService, dialog.ViewModel, token))
                return;

            await File.WriteAllTextAsync(fileName, subtitle.ToString(), Encoding.UTF8, token);
            ProcessView.SetExportedSubtitle(videoPath, fileName);

            if (!ViewModel.IsTimingOnly && CanDeleteSavedProgress?.Invoke() == true)
            {
                var saveKey = ProgressStore.GetSaveKey(ViewModel.VideoFilePath, ViewModel.ScriptFilePath,
                    ViewModel.TranslateFilePath);
                SubtitleQueueProgressStore.Delete(saveKey);
                ProgressStore.Delete(saveKey);
            }

            SnackService.Show("成功", "字幕文件已保存", ControlAppearance.Success,
                new SymbolIcon(SymbolRegular.DocumentCheckmark24), new TimeSpan(0, 0, 3));
        }
        catch (Exception ex)
        {
            SnackService.Show("错误", $"保存字幕文件失败: {ex.Message}", ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.DocumentDismiss24), new TimeSpan(0, 0, 5));
        }
    }
}

public partial class SubtitleTask
{
    private Subject<(int Fps, TimeSpan Eta)>? _fpsChangedSubject;
    private IDisposable? _fpsChangedSubscription;
    private Subject<double>? _progressChangedSubject;
    private IDisposable? _progressChangedSubscription;
    private IDisposable? _subtitlePowerRequest;
    private CancellationTokenSource? TokenSource { get; } = new();
    private CancellationToken CancellationToken => TokenSource!.Token;

    private CompletedSubtitleHistory? _completedHistory;
    private SubtitleRecognitionSession? _recognitionSession;
    private VideoProcessor? VideoProcessor => _recognitionSession?.Processor;

    internal static async Task EnsureResourcesAsync()
    {
        if (await ResourceManager.Instance.CheckResource(ResourceType.VideoProcess)) return;

        var dialogService = (Application.Current.MainWindow as MainWindow)?.WindowContentDialogService!;
        var dialog = new RefreshWaitDialog("正在准备字幕识别资源");
        using var source = new CancellationTokenSource();
        var dialogTask = dialogService.ShowAsync(dialog, source.Token);
        try
        {
            await ResourceManager.Instance.EnsureResource(ResourceType.VideoProcess, source.Token);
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
                // 对话框由取消令牌关闭。
            }
        }
    }

    private void StopProcess()
    {
        _timingCancellation?.Cancel();
        _recognitionSession?.Stop();
    }

    private static string BuildStaffLineText(SaveFileDialogModel model)
    {
        if (model.StaffLineTime <= 0) return string.Empty;

        var entries = new List<(string Label, string Value)>();

        AddIfNotEmpty("录制", model.StaffLineRecord);
        AddIfNotEmpty("翻译", model.StaffLineTranslator);
        AddIfNotEmpty("校对", model.StaffLineTranslatorSenior);
        AddIfNotEmpty("时轴", model.StaffLineTimeline);
        AddIfNotEmpty("轴校", model.StaffLineTimelineSenior);
        AddIfNotEmpty("压制", model.StaffLineCompression);


        var parts = entries
            .GroupBy(e => e.Value)
            .Select(g => $"{string.Join("/", g.Select(e => e.Label))}：{g.Key}")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        var prefix = model.StaffLinePrefix;
        var suffix = model.StaffLineSuffix;
        List<string> allParts = [];
        if (!string.IsNullOrWhiteSpace(prefix)) allParts.Add(prefix.Trim());
        allParts.AddRange(parts);
        if (!string.IsNullOrWhiteSpace(suffix)) allParts.Add(suffix.Trim());
        return string.Join("\\N", allParts).Trim();

        void AddIfNotEmpty(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                entries.Add((label, value.Trim()));
        }
    }

    private SekaiToolsSubtitles.SubStationAlpha.Subtitle GenerateSubtitle(ExportStyleConfig exportStyleConfig,
        SubtitleStaffCredit staffCredit)
    {
        if (ViewModel.IsTimingOnly && _timingResult != null)
        {
            var dialogs = _timingResult.Dialogs.OrderBy(set => set.Data.EffectiveStoryIndex).ToList();
            NormalizeDialogText(dialogs);
            return TimingSubtitleExporter.Make(_timingResult.Video.Resolution, ViewModel.VideoFilePath,
                dialogs, _settings.GetStyleFontConfig(), exportStyleConfig, staffCredit);
        }

        var history = _completedHistory;
        var session = _recognitionSession;
        var result = history?.Result ?? session?.CollectResult()
            ?? throw new InvalidOperationException("没有可导出的识别任务");
        if (!result.Report.CanExport)
            throw new InvalidOperationException("没有可导出的字幕事件");

        NormalizeDialogText(result.Dialogs);
        var ordered = result with
        {
            Dialogs = result.Dialogs.OrderBy(set => set.Data.EffectiveStoryIndex).ToList(),
            Banners = result.Banners.OrderBy(set => set.Data.EffectiveStoryIndex).ToList(),
            Markers = result.Markers.OrderBy(set => set.Data.EffectiveStoryIndex).ToList()
        };
        return history != null
            ? history.Export(ordered, ResourceManager.Instance, exportStyleConfig, staffCredit)
            : session!.Export(ordered, exportStyleConfig, staffCredit);
    }

    private static void NormalizeDialogText(IEnumerable<DialogBaseFrameSet> dialogs)
    {
        foreach (var dialog in dialogs)
            dialog.Data.BodyTranslated = dialog.Data.BodyTranslated.Replace("…", "...");
    }

    private MatchingThreshold GetMatchingThreshold()
    {
        if (SettingPageModel.Instance.DeveloperMode &&
            SekaiToolsGUI.Service.DeveloperModeService.Instance.Thresholds is { } overrides) return overrides;
        var thresholdData = ResourceManager.Instance.ResourcePath(ResourceType.VideoProcess, "thresholds.json");
        if (!File.Exists(thresholdData)) return new MatchingThreshold();
        var json = File.ReadAllText(thresholdData);
        return JsonSerializer.Deserialize<MatchingThreshold>(json);
    }

    private Config CreateConfig(ProcessingState? state)
    {
        return new Config(
            ViewModel.VideoFilePath, ViewModel.ScriptFilePath, ViewModel.TranslateFilePath,
            _settings.GetStyleFontConfig(), _settings.GetExportStyleConfig(), _settings.GetTypewriterSetting(),
            state?.StopReason == ProcessStopReason.Completed ? null : GetMatchingThreshold(),
            GetRecognitionOptionsForSettings(state, _settings));
    }

    private static bool UsePeriodicCapture(ProcessingState? savedState, SettingPageModel settings)
    {
        return savedState != null
            ? savedState.Metadata?.CaptureIdentity != null
            : settings.RecognitionPeriodicColor;
    }

    private static RecognitionPerformanceOptions GetRecognitionOptionsForSettings(ProcessingState? savedState,
        SettingPageModel settings)
    {
        var options = settings.GetRecognitionPerformanceOptions();
        return UsePeriodicCapture(savedState, settings) ? options with { PrepareGrayFrames = false } : options;
    }

    private static IVideoCaptureFactory? GetCaptureFactoryForSettings(ProcessingState? savedState,
        SettingPageModel settings)
    {
        if (!UsePeriodicCapture(savedState, settings)) return null;
        if (savedState?.Metadata?.CaptureIdentity is { } identity &&
            !identity.StartsWith("PeriodicColor:", StringComparison.Ordinal))
            throw new InvalidDataException("不支持此进度的捕获模式");
        return PeriodicColorCaptureFactory.ForCurrentRuntime();
    }

    private async Task StartProcessAsync(string saveKey, ProcessingState? resumeState, Config config,
        CancellationToken token)
    {
        ViewModel.HasExportableResult = false;
        ViewModel.DialogCurrent = 0;
        ViewModel.BannerCurrent = 0;
        ViewModel.MarkerCurrent = 0;
        Logger.Log(
            $"开始处理: 视频={ViewModel.VideoFilePath}, 剧本={ViewModel.ScriptFilePath}, 翻译={ViewModel.TranslateFilePath}");
        try
        {
            _recognitionSession?.Dispose();
            ViewModel.IsRunning = true;
            var callbacks = new VideoProcessCallbacks
            {
                OnTaskFinished = () =>
                {
                    _resultQueue.FlushAsync().GetAwaiter().GetResult();
                    ReleaseSubtitlePowerRequest();
                    Dispatcher.Invoke(() =>
                    {
                        ViewModel.IsRunning = false;
                        ViewModel.IsCanceling = false;
                        var stopReason = VideoProcessor?.StopReason;
                        var resultReport = VideoProcessor?.ResultReport;
                        ViewModel.HasExportableResult = resultReport?.CanExport == true;
                        if (stopReason == ProcessStopReason.Canceled)
                        {
                            ViewModel.IsCanceled = true;
                            Logger.Log(ViewModel.CanOutput ? "处理已由用户取消，可输出当前结果" : "处理已由用户取消，未识别到可导出的字幕事件");
                            SnackService.Show("提示", ViewModel.CanOutput
                                    ? "处理已取消，可以输出当前结果进行人工复核"
                                    : "处理已取消，未识别到可导出的字幕事件",
                                ControlAppearance.Info,
                                new SymbolIcon(SymbolRegular.Info24), new TimeSpan(0, 0, 4));
                        }
                        else if (stopReason == ProcessStopReason.Completed &&
                                 resultReport is { Outcome: ProcessingOutcome.Complete, CanExport: true })
                        {
                            ViewModel.IsFinished = true;
                            ProcessView.ProgressBarProgression.Value = 1;
                            ViewModel.Progress = 1;
                            ProcessView.ProgressBarProgression.Maximum = 1;
                            ProcessView.TextBlockProgression.Text = $"{1:P}";
                            Logger.Log("处理成功完成");
                            SnackService.Show("成功", "运行结束", ControlAppearance.Success,
                                new SymbolIcon(SymbolRegular.DocumentCheckmark24), new TimeSpan(0, 0, 3));
                        }
                        else if (resultReport is { CanExport: true })
                        {
                            ViewModel.IsPartial = true;
                            Logger.Log($"处理部分完成: {resultReport.Summary}", LogLevel.Warning);
                            SnackService.Show("警告",
                                $"处理未完整结束，已识别 {resultReport.RecognizedTotal}/{resultReport.Total} 项，可输出当前结果进行人工复核",
                                ControlAppearance.Caution,
                                new SymbolIcon(SymbolRegular.Warning24), new TimeSpan(0, 0, 5));
                        }
                        else
                        {
                            ViewModel.IsFailed = true;
                            var errorMsg = stopReason switch
                            {
                                ProcessStopReason.Completed => "未识别到可导出的字幕事件",
                                ProcessStopReason.ReadFailed => "视频读帧失败",
                                ProcessStopReason.ExceptionThreshold => "异常过多，自动中止",
                                ProcessStopReason.CaptureError => "视频捕获设备出错",
                                ProcessStopReason.UnexpectedError => "视频处理发生未预期错误",
                                _ => "未知错误"
                            };
                            Logger.Log($"处理异常结束: {stopReason}", LogLevel.Warning);
                            SnackService.Show("错误", errorMsg, ControlAppearance.Danger,
                                new SymbolIcon(SymbolRegular.DocumentDismiss24), new TimeSpan(0, 0, 3));
                        }

                        if (ProcessView.EventTimelineEditor.ViewModel.HasPlaybackPreviewInfo)
                            ProcessView.EventTimelineEditor.ViewModel.PlaybackStatus = "识别已结束";
                        ProcessView.TextBlockEta.Text = "";
                    });
                },
                OnTaskStarted = () =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        ViewModel.IsFinished = false;
                        ViewModel.IsCanceled = false;
                        ViewModel.IsFailed = false;
                        ViewModel.IsPartial = false;
                        ViewModel.IsCanceling = false;
                        ViewModel.IsRunning = true;
                        ViewModel.HasNotStarted = false;
                        var contentLength = VideoProcessor?.ContentLength;
                        if (contentLength != null)
                        {
                            ViewModel.DialogTotal = contentLength.Dialog;
                            ViewModel.BannerTotal = contentLength.Banner;
                            ViewModel.MarkerTotal = contentLength.Marker;
                        }
                        else
                        {
                            ViewModel.DialogTotal = 0;
                            ViewModel.BannerTotal = 0;
                            ViewModel.MarkerTotal = 0;
                        }
                    });
                },
                OnProgress = progression => { OnProgressChanged(progression); },
                OnFramePreview = (frame, frameIndex) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (ViewModel.ShowPreview && VideoProcessor != null)
                        {
                            ViewModel.FramePreviewImage = frame.ToBitmapSource();
                            ProcessView.EventTimelineEditor.UpdateRecognitionPreviewInfo(frameIndex,
                                VideoProcessor.VideoInfo, ViewModel.IsRunning);
                        }
                    });
                },
                IsPreviewEnabled = () => Volatile.Read(ref _previewEnabled),
                OnNewDialog = LinePanel_AddDialogLine,
                OnNewBanner = LinePanel_AddBannerLine,
                OnNewMarker = LinePanel_AddMarkerLine,
                OnException = e =>
                {
                    Logger.Log($"视频处理异常: {e.Message}\n{e.StackTrace}", LogLevel.Error);
                    Dispatcher.Invoke(async () =>
                    {
                        var uiMessageBox = new MessageBox
                        {
                            Title = "视频处理出错",
                            Owner = Window.GetWindow(this),
                            WindowStartupLocation = WindowStartupLocation.CenterOwner,
                            Width = 480,
                            SizeToContent = SizeToContent.Height,
                            ResizeMode = ResizeMode.NoResize,
                            Content = e.Message + "\n" + e.StackTrace
                        };

                        await uiMessageBox.ShowDialogAsync(cancellationToken: CancellationToken);
                    });
                },
                OnFps = OnFpsChanged
            };
            var resources = ResourceManager.Instance;
            var captureFactory = GetCaptureFactoryForSettings(resumeState, _settings);
            var session = await Task.Run(() =>
                new SubtitleRecognitionSession(config, callbacks, resources, _persistence, captureFactory));
            if (token.IsCancellationRequested)
            {
                session.Dispose();
                ViewModel.IsCanceled = true;
                return;
            }

            _recognitionSession = session;
            SetTimelineVideoDuration();
            ReleaseSubtitlePowerRequest();
            _subtitlePowerRequest = SystemPowerRequest.Acquire("SekaiTools 正在识别字幕");
            session.Start(saveKey, resumeState, () =>
                session.Processor.ReplayFinishedCallbacks(
                    LinePanel_AddDialogLine,
                    LinePanel_AddBannerLine,
                    LinePanel_AddMarkerLine));
        }
        catch (Exception ex)
        {
            ViewModel.IsRunning = false;
            ReleaseSubtitlePowerRequest();
            ViewModel.IsCanceling = false;
            ViewModel.IsFinished = false;
            ViewModel.IsCanceled = false;
            ViewModel.IsPartial = false;
            ViewModel.IsFailed = true;
            ViewModel.HasNotStarted = false;
            Logger.Log($"初始化视频处理器失败: {ex.Message}", LogLevel.Error);
            SnackService.Show("错误", $"初始化视频处理器失败: {ex.Message}", ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.DocumentDismiss24), new TimeSpan(0, 0, 5));
        }
    }

    private void ReleaseSubtitlePowerRequest()
    {
        Interlocked.Exchange(ref _subtitlePowerRequest, null)?.Dispose();
    }

    private void OnFpsChanged(int fps, TimeSpan eta)
    {
        _fpsChangedSubject?.OnNext((fps, eta));
    }

    private void OnProgressChanged(double progression)
    {
        _progressChangedSubject?.OnNext(progression);
    }

    private void SubscribeFpsChange()
    {
        _fpsChangedSubscription?.Dispose();
        _fpsChangedSubject?.OnCompleted();
        _fpsChangedSubject?.Dispose();
        _fpsChangedSubject = new Subject<(int Fps, TimeSpan Eta)>();
        _fpsChangedSubscription = _fpsChangedSubject
            ?.Sample(TimeSpan.FromMilliseconds(200))
            .Subscribe(x =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_disposed) return;
                    ProcessView.TextBlockFps.Text = $"FPS: {x.Fps}";
                    ProcessView.TextBlockEta.Text = x.Eta.TotalMilliseconds > 1000 ? $"ETA: {x.Eta.Remains()}" : "";
                });
            });
    }

    private void SubscribeProgressChange()
    {
        _progressChangedSubscription?.Dispose();
        _progressChangedSubject?.OnCompleted();
        _progressChangedSubject?.Dispose();
        _progressChangedSubject = new Subject<double>();
        _progressChangedSubscription = _progressChangedSubject
            .Sample(TimeSpan.FromMilliseconds(200))
            .Subscribe(value =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_disposed || !ViewModel.IsRunning) return;

                    ProcessView.ProgressBarProgression.Value = value;
                    ViewModel.Progress = value;
                    ProcessView.ProgressBarProgression.Maximum = 1;
                    ProcessView.TextBlockProgression.Text = $"{value:P}";
                });
            });
    }
}
