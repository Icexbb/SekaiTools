using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Emgu.CV;
using Microsoft.Extensions.Logging;
using SekaiToolsBase;
using SekaiToolsGUI.Service;
using SekaiToolsGUI.View.General;
using SekaiToolsGUI.ViewModel.Download;
using SekaiToolsWorkbench.ViewModel.Download;
using SekaiToolsGUI.ViewModel.Setting;
using SekaiToolsUpdater;

namespace SekaiToolsGUI;

/// <summary>负责 Windows 应用启动、实例管理和桌面生命周期。</summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\SekaiToolsGUI-1D56E931-7BB9-4E91-B960-76A04EC83C45";
    private int _isShowingErrorDialog;
    private bool _ownsSingleInstanceMutex;
    private Mutex? _singleInstanceMutex;

    public App()
    {
        var paths = SekaiToolsConfiguration.ApplicationPaths.Current;
        if (paths.TestRoot is { } root)
        {
            if (!SekaiToolsConfiguration.ApplicationPaths.ContainsPath(root, Path.GetTempPath()))
                throw new InvalidDataException("隔离测试的临时目录必须位于测试数据根中。");
            _ = SekaiToolsConfiguration.NetworkEndpoints.Current;
        }
        Console.OutputEncoding = new UTF8Encoding(false);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        InitializeComponent();
        Logger.Log("SekaiToolsGUI 启动");
        AssemblyResolver.FlushDiagnostics();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (DeferStartupForUpdate())
        {
            Shutdown();
            return;
        }

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);
        _ownsSingleInstanceMutex = createdNew;
        if (!createdNew)
        {
            Logger.Log("检测到已运行的实例，结束本次启动");
            MessageBox.Show("SekaiTools 已在运行中。", "SekaiTools",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Probe once before any window or file selection; settings instances reuse the result.
        SettingPageModel.InitializePeriodicColorAvailability();
        // OpenCV threads are process-wide. Apply only once, before starting any video task.
        var threadChoice = SettingPageModel.Instance.RecognitionThreadChoice;
        var threads = threadChoice switch { 1 => 4, 2 => 8, 3 => 16, _ => 0 };
        if (threads > 0)
        {
            CvInvoke.NumThreads = threads;
            Logger.Log($"OpenCV 计算线程数: {threads}");
        }

        DeveloperModeService.Instance.Initialize();
        _ = PrefetchDownloadSourcesAsync();
        if (SekaiToolsConfiguration.ApplicationPaths.Current.TestRoot is { } testRoot)
        {
            var paths = SekaiToolsConfiguration.ApplicationPaths.Current;
            File.WriteAllText(Path.Combine(testRoot, "resolved-paths.json"), System.Text.Json.JsonSerializer.Serialize(new
            {
                ResourceData = ResourceManager.DataBaseDir,
                DownloadData = SekaiToolsFetch.List.BaseListStory.DataBaseDir,
                paths.VoiceCache,
                Temporary = Path.GetTempPath(),
                Install = AppContext.BaseDirectory
            }));
        }
        if (!SekaiToolsConfiguration.ApplicationPaths.Current.IsIsolated)
            WindowsNotificationService.Initialize();
        base.OnStartup(e);
        AssemblyResolver.FlushDiagnostics();
    }

    private static async Task PrefetchDownloadSourcesAsync()
    {
        try
        {
            var settings = SettingPageModel.Instance;
            await DownloadPageModel.Instance.UpdateSourcesAsync(settings.DownloadSourceMode == 1, settings.GetProxy());
        }
        catch (Exception exception)
        {
            Logger.Log($"启动时预取下载源失败: {exception.Message}", LogLevel.Debug);
        }
    }

    private static bool DeferStartupForUpdate()
    {
        if (SekaiToolsConfiguration.ApplicationPaths.Current.IsIsolated ||
            Environment.GetEnvironmentVariable(UpdatePaths.SkipUpdate) is not null) return false;
        var install = AppContext.BaseDirectory;
        var work = UpdatePaths.WorkDirectory(install);
        if (!Directory.Exists(work)) return false;

        try
        {
            using (UpdatePaths.AcquireLock(work))
            {
                if (!File.Exists(Path.Combine(work, UpdatePaths.Journal))) return false;
            }

            using var parent = Process.GetCurrentProcess();
            using var recovery = UpdatePaths.Start(Path.Combine(work, "Updater.exe"), work, "--recover", install,
                parent.Id.ToString(CultureInfo.InvariantCulture),
                parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
        {
            MessageBox.Show("SekaiTools 正在应用更新，请稍候。", "SekaiTools");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法恢复上次更新：{ex.Message}", "SekaiTools");
        }

        return true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DeveloperModeService.Instance.Dispose();
        WindowsNotificationService.Shutdown();
        AssemblyResolver.FlushDiagnostics();
        Logger.Log($"SekaiToolsGUI 退出 (exitCode={e.ApplicationExitCode})");
        if (_ownsSingleInstanceMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
            _ownsSingleInstanceMutex = false;
        }

        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender,
        DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Log($"UI线程未处理异常: {e.Exception}", LogLevel.Critical);
        ShowErrorDialog(e.Exception, "UI 线程", true);
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Logger.Log($"未处理异常(IsTerminating={e.IsTerminating}): {ex}", LogLevel.Critical);
            ShowErrorDialog(ex, "后台线程", e.IsTerminating);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Logger.Log($"未观察任务异常: {e.Exception}", LogLevel.Error);
        e.SetObserved();
        ShowErrorDialog(e.Exception, "异步任务", false);
    }

    private void ShowErrorDialog(Exception exception, string source, bool isTerminating)
    {
        if (Interlocked.Exchange(ref _isShowingErrorDialog, 1) != 0) return;

        try
        {
            void Show()
            {
                var dialog = new ErrorDialog(exception, source, isTerminating);
                if (Current.MainWindow is { IsLoaded: true } mainWindow && mainWindow != dialog)
                    dialog.Owner = mainWindow;
                dialog.ShowDialog();
                if (isTerminating) Shutdown(-1);
            }

            if (Dispatcher.CheckAccess())
                Show();
            else if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                Dispatcher.Invoke(Show);
        }
        catch (Exception dialogException)
        {
            Logger.Log($"显示错误详情窗口失败: {dialogException}", LogLevel.Error);
            try
            {
                MessageBox.Show($"Sekai Tools 遇到了问题：\n\n{exception.Message}\n\n{exception}",
                    "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // 应用可能正在终止，无法再安全地显示 UI。
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isShowingErrorDialog, 0);
        }
    }
}
