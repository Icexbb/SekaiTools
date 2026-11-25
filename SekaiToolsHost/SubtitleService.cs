using SekaiToolsCore;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsInfrastructure.Persistence;
using SekaiToolsInfrastructure.Resources;

namespace SekaiToolsHost;

public sealed record SubtitleArgs(string Video, string Script, string Translation, string Output, bool Resume = false);

public sealed record TimingRow(
    string Kind,
    int Index,
    string Content,
    int StartFrame,
    int EndFrame,
    string Start,
    string End);

public static class SubtitleService
{
    public static async Task<object> Run(SubtitleArgs args, Action<object> progress, CancellationToken token)
    {
        Protocol.RejectInputOverwrite(args.Output, args.Video, args.Script, args.Translation);
        NativeRuntime.Configure();
        progress(new { stage = "正在准备识别模板", value = 0.0 });
        await ResourceManager.Instance.EnsureResource(ResourceType.VideoProcess, token);
        token.ThrowIfCancellationRequested();
        var config = new Config(args.Video, args.Script, args.Translation,
            new StyleFontConfig(), new ExportStyleConfig(), new TypewriterSetting());
        var callbacks = new VideoProcessCallbacks
        {
            IsPreviewEnabled = () => false,
            OnProgress = value => progress(new { stage = "正在识别", value }),
            OnFps = (fps, eta) => progress(new { fps, etaSeconds = eta.TotalSeconds }),
            OnException = error => progress(new { warning = error.Message })
        };
        using var session = new SubtitleRecognitionSession(config, callbacks, ResourceManager.Instance,
            SubtitleQueueProcessingStatePersistence.Instance);
        var processor = session.Processor;
        var key = ProgressStore.GetSaveKey(args.Video, args.Script, args.Translation);
        ProcessingState? resumeState = null;
        if (args.Resume)
        {
            var saved = SubtitleQueueProgressStore.EnumerateProgressFiles()
                .FirstOrDefault(entry => entry.SaveKey == key);
            if (saved.State == null) throw new InvalidDataException("未找到匹配的未完成进度");
            resumeState = saved.State;
        }

        token.ThrowIfCancellationRequested();
        session.Start(key, resumeState);
        await session.WaitAsync(token);
        if (token.IsCancellationRequested)
            return new { canceled = true, stopReason = processor.StopReason.ToString(), saveKey = key };
        var result = session.CollectResult();
        if (!result.Report.CanExport) throw new InvalidDataException($"没有可导出的结果：{result.StopReason}");
        var rows = new List<TimingRow>();

        void Add(BaseFrameSet set, string kind, int index, string content)
        {
            rows.Add(new TimingRow(kind, index,
                content, set.StartIndex(), set.EndIndex(), set.StartTime(), set.EndTime()));
        }

        foreach (var set in result.Dialogs) Add(set, "Dialog", set.Data.Index, set.Data.FinalContent);
        foreach (var set in result.Banners) Add(set, "Banner", set.Data.Index, set.Data.FinalContent);
        foreach (var set in result.Markers) Add(set, "Marker", set.Data.Index, set.Data.FinalContent);
        Protocol.AtomicWrite(args.Output,
            processor.GenerateSubtitle(result.Banners, result.Dialogs, result.Markers).ToString());
        return new
        {
            canceled = false,
            stopReason = result.StopReason.ToString(),
            summary = result.Report.Summary,
            output = args.Output,
            rows
        };
    }
}
