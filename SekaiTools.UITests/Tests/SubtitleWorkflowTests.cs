using System.Text.RegularExpressions;
using System.Globalization;
using System.Security.Cryptography;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using SekaiToolsBase.GameScript;
using SekaiToolsCore;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;
using SekaiTools.UITests.Fixtures;
using SekaiTools.UITests.Helpers;
using Xunit;

namespace SekaiTools.UITests.Tests;

[Collection("Desktop")]
public sealed class SubtitleWorkflowTests
{
    [DesktopFact]
    [Trait("Category", "Functional")]
    public void UI_SUBTITLE_006_横幅和角标历史复核后导出()
    {
        using var server = new LoopbackHttpFixture();
        using var app = new ApplicationFixture("UI-SUBTITLE-006", "Functional");
        app.Step("准备历史", "构造包含地点横幅和角标的已完成历史", () =>
        {
            ResourcePackFixture.Serve(app, server, "videoProcess", "video-resources.lock.json");
            var video = RecognitionVideoFixture.Create(app.Data.Root);
            var script = Path.ChangeExtension(video, ".json");
            File.WriteAllText(script, System.Text.Json.JsonSerializer.Serialize(new GameScript
            {
                ScenarioId = "ui-review-locations",
                Snippets = [new() { Action = 6 }, new() { Action = 6 }],
                SpecialEffectData =
                [
                    new() { EffectType = 8, StringVal = "复核横幅" },
                    new() { EffectType = 18, StringVal = "复核角标" }
                ]
            }));
            var translation = Path.ChangeExtension(video, ".txt");
            File.WriteAllText(translation, "复核横幅\n复核角标");
            var state = new ProcessingState
            {
                Metadata = ProcessingStateMetadata.Create(new Config(video, script, translation),
                    new VideoStateMetadata(1280, 720, 72, 24)),
                StopReason = ProcessStopReason.Completed,
                FrameIndex = 60,
                ContentFinished = true,
                VideoFilePath = video,
                ScriptFilePath = script,
                TranslateFilePath = translation,
                Banner = new() { FrameSets = [new() { Finished = true, Start = 12, End = 23 }] },
                Marker = new()
                {
                    FrameSets = [new() { Finished = true, Frames = Enumerable.Range(36, 12).Select(frame => new FrameResultDto(frame, 960, 500)).ToList() }]
                }
            };
            var history = Directory.CreateDirectory(Path.Combine(app.Data.Paths.DataRoot, "History"));
            File.WriteAllText(Path.Combine(history.FullName, "fixture.json"),
                System.Text.Json.JsonSerializer.Serialize(new { Timestamp = "2026-01-01 00:00:00", State = state }));
        });
        app.Step("复核并导出", "横幅和角标分别定位，编辑与撤销正确写入 ASS", () =>
        {
            app.Start();
            app.Navigate("MainWindow.Navigation.Subtitle", "Subtitle.Root");
            var window = app.Window!;
            var history = app.Finder.ById(window, "Subtitle.HistoryButton");
            WaitHelper.Until(() => history.IsEnabled, "历史入口可用");
            history.AsButton().Invoke();
            var dialog = app.Finder.ById(window, "Subtitle.HistoryDialog");
            WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("加载 recognition.mp4").And(cf.ByControlType(ControlType.Button))), "加载横幅和角标历史").AsButton().Invoke();

            var results = app.Finder.ById(window, "Subtitle.ResultList");
            app.Finder.ById(results, "Subtitle.Banner.EditTiming").AsButton().Invoke();
            var startTime = app.Finder.ById(window, "Subtitle.Timeline.StartTime").AsTextBox();
            var startMinus = app.Finder.ById(window, "Subtitle.Timeline.StartMinus").AsButton();
            WaitHelper.Until(() => startMinus.IsEnabled, "横幅区间可编辑");
            var bannerStart = startTime.Text;
            startMinus.Invoke();
            WaitHelper.Until(() => startTime.Text != bannerStart, "横幅起始时间提前");

            app.Finder.ById(results, "Subtitle.Marker.EditTiming").AsButton().Invoke();
            WaitHelper.Until(() => TimeSpan.TryParse(startTime.Text, CultureInfo.InvariantCulture, out var start) &&
                start.TotalSeconds >= 1.45, "已定位到角标区间");
            var markerStart = startTime.Text;
            startMinus.Invoke();
            WaitHelper.Until(() => startTime.Text != markerStart, "角标起始时间提前");
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("撤销时间轴调整")
                .And(cf.ByControlType(ControlType.Button))), "撤销角标调整").AsButton().Invoke();
            WaitHelper.Until(() => startTime.Text == markerStart, "撤销恢复角标起始时间");

            app.Finder.ById(window, "Subtitle.ExportButton").AsButton().Invoke();
            var options = app.Finder.ById(window, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "保存复核ASS").AsButton().Invoke();
            var output = Path.Combine(app.Data.Root, "[STGenerated] recognition.ass");
            WaitHelper.Until(() => File.Exists(output) && new FileInfo(output).Length > 0, "复核ASS写入完成");
            var lines = File.ReadAllLines(output);
            var banner = Assert.Single(lines, line => line.StartsWith("Dialogue:", StringComparison.Ordinal) && line.Contains(",BannerText,", StringComparison.Ordinal));
            var marker = Assert.Single(lines, line => line.StartsWith("Dialogue:", StringComparison.Ordinal) && line.Contains(",MarkerText,", StringComparison.Ordinal));
            Assert.Contains("复核横幅", banner);
            Assert.Contains("复核角标", marker);
            Assert.InRange(TimeSpan.Parse(banner.Split(',')[1], CultureInfo.InvariantCulture).TotalSeconds, 0.43, 0.5);
            Assert.InRange(TimeSpan.Parse(marker.Split(',')[1], CultureInfo.InvariantCulture).TotalSeconds, 1.45, 1.55);
        });
        app.Step("退出", "历史复核正常退出", app.Close);
    }

    [DesktopFact]
    [Trait("Category", "Functional")]
    public void UI_SUBTITLE_005_等待任务拖动换序后按新顺序推进()
    {
        using var server = new LoopbackHttpFixture();
        using var app = new ApplicationFixture("UI-SUBTITLE-005", "Functional");
        app.Step("等待任务换序", "两个等待任务可拖动交换位置", () =>
        {
            ResourcePackFixture.Serve(app, server, "videoProcess", "video-resources.lock.json");
            var sample = RecognitionVideoFixture.Create(app.Data.Root, 240);
            var ffmpeg = Path.Combine(ResourcePackFixture.DirectoryFor("vapourSynth"), "ffmpeg.exe");
            var segment = Path.Combine(app.Data.Root, "blank-segment.mp4");
            var activeVideo = Path.Combine(app.Data.Root, "active.mp4");
            // 空画面持续占用队列，也用于验证取消时没有识别结果的导出状态。
            FfmpegFixture.Run(ffmpeg, Path.Combine(app.Data.Root, "encode-queue-segment.log"), "-y", "-loop", "1",
                "-framerate", "24", "-i", Path.Combine(app.Data.Root, "blank.png"), "-t", "2",
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", segment);
            FfmpegFixture.Run(ffmpeg, Path.Combine(app.Data.Root, "loop-queue-segment.log"), "-y", "-stream_loop", "1199",
                "-i", segment, "-c", "copy", "-fs", "16M", activeVideo);
            File.Copy(Path.ChangeExtension(sample, ".json"), Path.ChangeExtension(activeVideo, ".json"));
            File.Copy(Path.ChangeExtension(sample, ".txt"), Path.ChangeExtension(activeVideo, ".txt"));
            var firstVideo = CopyMaterials("first");
            var secondVideo = CopyMaterials("second");
            app.Start();
            app.Navigate("MainWindow.Navigation.Subtitle", "Subtitle.Root");
            var window = app.Window!;

            AddVideo(activeVideo);
            var stop = app.Finder.ById(window, "Subtitle.StopButton");
            WaitHelper.Until(() => stop.IsEnabled, "首个任务正在识别");
            AddVideo(firstVideo);
            AddVideo(secondVideo);
            var first = TaskButton("first.mp4");
            var second = TaskButton("second.mp4");
            Assert.NotNull(first.FindFirstDescendant(cf => cf.ByName("未开始")));
            Assert.NotNull(second.FindFirstDescendant(cf => cf.ByName("未开始")));
            Assert.True(first.BoundingRectangle.Top < second.BoundingRectangle.Top);
            var grips = window.FindAllDescendants(cf => cf.ByAutomationId("Subtitle.Queue.ReorderGrip"))
                .OrderBy(grip => grip.BoundingRectangle.Top).ToArray();
            Assert.Equal(2, grips.Length);
            var source = grips[1].BoundingRectangle;
            var target = first.BoundingRectangle;
            Mouse.Drag(new System.Drawing.Point(source.Left + source.Width / 2, source.Top + source.Height / 2),
                new System.Drawing.Point(target.Left + target.Width / 2, target.Top + target.Height / 4), MouseButton.Left);
            WaitHelper.Until(() => TaskButton("second.mp4").BoundingRectangle.Top < TaskButton("first.mp4").BoundingRectangle.Top,
                "等待任务交换位置");
            Assert.NotNull(TaskButton("first.mp4").FindFirstDescendant(cf => cf.ByName("未开始")));
            Assert.NotNull(TaskButton("second.mp4").FindFirstDescendant(cf => cf.ByName("未开始")));

            TaskButton("active.mp4").Invoke();
            stop = app.Finder.ById(window, "Subtitle.StopButton");
            WaitHelper.Until(() => stop.IsEnabled, "切回原先正在识别的任务");
            stop.AsButton().Invoke();
            WaitHelper.Until(() => TaskButton("active.mp4").FindFirstDescendant(cf => cf.ByName("已取消")), "空结果任务已取消");
            Assert.False(app.Finder.ById(window, "Subtitle.ExportButton").IsEnabled);
            WaitHelper.Until(() => TaskButton("second.mp4").FindFirstDescendant(cf => cf.ByName("处理中")), "换到队首的任务先开始处理");
            Assert.NotNull(TaskButton("first.mp4").FindFirstDescendant(cf => cf.ByName("未开始")));

            string CopyMaterials(string name)
            {
                var copy = Path.Combine(app.Data.Root, name + ".mp4");
                foreach (var extension in new[] { ".mp4", ".json", ".txt" })
                    File.Copy(Path.ChangeExtension(sample, extension), Path.ChangeExtension(copy, extension));
                return copy;
            }

            Button TaskButton(string name) => WaitHelper.Until(() =>
                window.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.Button))),
                $"任务卡片 {name}").AsButton();

            void AddVideo(string path)
            {
                var add = app.Finder.ById(window, "Subtitle.AddTaskButton");
                WaitHelper.Until(() => add.IsEnabled, "允许添加字幕任务");
                add.AsButton().Invoke();
                var dialog = app.Finder.ById(window, "Subtitle.AddTaskDialog");
                app.Finder.ById(dialog, "Subtitle.VideoBrowseButton").AsButton().Invoke();
                var picker = app.OwnedFileDialog();
                WaitHelper.Until(() => picker.FindFirstDescendant(cf => cf.ByAutomationId("1148").And(cf.ByControlType(ControlType.Edit))), "文件名框").AsTextBox().Text = path;
                Keyboard.Type(VirtualKeyShort.RETURN);
                var submit = WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("加入队列").And(cf.ByControlType(ControlType.Button))), "加入队列按钮");
                WaitHelper.Until(() => submit.IsEnabled, "素材校验通过");
                submit.AsButton().Invoke();
                TaskButton(Path.GetFileName(path));
            }
        });
        app.Step("退出", "保存当前任务进度并保留已取消任务的检查点，等待任务不启动", () =>
        {
            var progressDirectory = Path.Combine(app.Data.Paths.DataRoot, "SubtitleQueueProgress");
            var previousCheckpoint = Assert.Single(Directory.GetFiles(progressDirectory, "*.json"),
                path => ReadCheckpointVideo(path) == "active.mp4");
            var previousBytes = File.ReadAllBytes(previousCheckpoint);

            app.Close();

            var currentCheckpoint = Assert.Single(Directory.GetFiles(progressDirectory, "*.json"),
                path => !string.Equals(path, previousCheckpoint, StringComparison.OrdinalIgnoreCase));
            Assert.Equal("second.mp4", ReadCheckpointVideo(currentCheckpoint));
            Assert.Equal(previousBytes, File.ReadAllBytes(previousCheckpoint));
            var historyDirectory = Path.Combine(app.Data.Paths.DataRoot, "History");
            if (Directory.Exists(historyDirectory))
                Assert.Empty(Directory.GetFiles(historyDirectory, "*.json"));

            static string ReadCheckpointVideo(string path)
            {
                using var state = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
                return Path.GetFileName(state.RootElement.GetProperty("VideoFilePath").GetString())!;
            }
        });
    }

    [DesktopFact]
    [Trait("Category", "Functional")]
    public void UI_SUBTITLE_004_纯视频识别手填译文并导出()
    {
        using var server = new LoopbackHttpFixture();
        using var app = new ApplicationFixture("UI-SUBTITLE-004", "Functional");
        var video = "";
        app.Step("准备视频", "生成带有对白框的固定视频，不提供剧本和翻译", () =>
        {
            ResourcePackFixture.Serve(app, server, "videoProcess", "video-resources.lock.json");
            video = RecognitionVideoFixture.Create(app.Data.Root, timingOnly: true);
        });
        app.Step("纯视频识别", "选用实验模式并识别对白区间", () =>
        {
            app.Start();
            app.Navigate("MainWindow.Navigation.Subtitle", "Subtitle.Root");
            var window = app.Window!;
            var add = app.Finder.ById(window, "Subtitle.AddTaskButton");
            WaitHelper.Until(() => add.IsEnabled, "资源准备完成");
            add.AsButton().Invoke();
            var dialog = app.Finder.ById(window, "Subtitle.AddTaskDialog");
            var mode = WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("纯视频时间轴（实验性）")
                .And(cf.ByControlType(ControlType.CheckBox))), "纯视频模式开关").AsCheckBox();
            mode.IsChecked = true;
            app.Finder.ById(dialog, "Subtitle.VideoBrowseButton").AsButton().Invoke();
            var picker = app.OwnedFileDialog();
            WaitHelper.Until(() => picker.FindFirstDescendant(cf => cf.ByAutomationId("1148").And(cf.ByControlType(ControlType.Edit))), "文件名框").AsTextBox().Text = video;
            Keyboard.Type(VirtualKeyShort.RETURN);
            var submit = WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("加入队列").And(cf.ByControlType(ControlType.Button))), "加入队列按钮");
            WaitHelper.Until(() => submit.IsEnabled, "仅视频即可提交");
            submit.AsButton().Invoke();
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("已完成")), "纯视频识别完成");
        });
        app.Step("填写并导出", "手填译文写入已检测区间的 ASS", () =>
        {
            const string translation = "纯视频手填译文";
            var window = app.Window!;
            var results = app.Finder.ById(window, "Subtitle.ResultList");
            WaitHelper.Until(() => results.FindFirstDescendant(cf => cf.ByName("修改").And(cf.ByControlType(ControlType.Button))), "修改译文").AsButton().Invoke();
            app.Finder.ById(window, "TextBoxTranslated").AsTextBox().Text = translation;
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("确认").And(cf.ByControlType(ControlType.Button))), "确认手填译文").AsButton().Invoke();
            WaitHelper.Until(() => results.FindFirstDescendant(cf => cf.ByName(translation)), "结果显示手填译文");
            app.Finder.ById(results, "LineEditBtn").AsButton().Invoke();
            var preview = WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("预览当前事件")
                .And(cf.ByControlType(ControlType.Button))), "预览纯视频对白").AsButton();
            WaitHelper.Until(() => preview.IsEnabled, "纯视频对白可预览");
            preview.Invoke();
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("播放完成")), "纯视频对白预览完成");
            app.Finder.ById(window, "Subtitle.ExportButton").AsButton().Invoke();
            var options = app.Finder.ById(window, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "保存纯视频ASS").AsButton().Invoke();
            var output = Path.Combine(app.Data.Root, "[STGenerated] recognition.ass");
            WaitHelper.Until(() => File.Exists(output) && new FileInfo(output).Length > 0, "纯视频ASS已写入");
            var line = Assert.Single(File.ReadAllLines(output), line => line.StartsWith("Dialogue:", StringComparison.Ordinal));
            var fields = line.Split(',', 10);
            Assert.InRange(TimeSpan.Parse(fields[1], CultureInfo.InvariantCulture).TotalSeconds, 0.4, 0.65);
            Assert.InRange(TimeSpan.Parse(fields[2], CultureInfo.InvariantCulture).TotalSeconds, 2.4, 2.7);
            Assert.Contains(translation, Regex.Replace(fields[9], @"\{[^}]*\}", ""));
        });
        app.Step("退出", "纯视频任务正常退出", app.Close);
    }

    [DesktopFact]
    [Trait("Category", "Functional")]
    public void UI_SUBTITLE_003_取消后重启恢复并完成识别()
    {
        using var server = new LoopbackHttpFixture();
        using var app = new ApplicationFixture("UI-SUBTITLE-003", "Functional");
        string video = "";
        string checkpointPath = "";
        byte[] checkpointBytes = [];
        app.Step("准备长对话", "合成持续120秒的对话供真实取消和恢复", () =>
        {
            ResourcePackFixture.Serve(app, server, "videoProcess", "video-resources.lock.json");
            video = RecognitionVideoFixture.Create(app.Data.Root, 120);
        });
        app.Step("取消识别", "通过终止按钮保存实际未完成进度", () =>
        {
            app.Start();
            app.Navigate("MainWindow.Navigation.Subtitle", "Subtitle.Root");
            var add = app.Finder.ById(app.Window!, "Subtitle.AddTaskButton");
            WaitHelper.Until(() => add.IsEnabled, "资源准备完成");
            add.AsButton().Invoke();
            var dialog = app.Finder.ById(app.Window!, "Subtitle.AddTaskDialog");
            app.Finder.ById(dialog, "Subtitle.VideoBrowseButton").AsButton().Invoke();
            var picker = app.OwnedFileDialog();
            WaitHelper.Until(() => picker.FindFirstDescendant(cf => cf.ByAutomationId("1148").And(cf.ByControlType(ControlType.Edit))), "文件名框").AsTextBox().Text = video;
            Keyboard.Type(VirtualKeyShort.RETURN);
            var submit = WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("加入队列").And(cf.ByControlType(ControlType.Button))), "加入队列按钮");
            WaitHelper.Until(() => submit.IsEnabled, "素材校验通过");
            submit.AsButton().Invoke();
            var stop = app.Finder.ById(app.Window!, "Subtitle.StopButton");
            WaitHelper.Until(() => stop.IsEnabled, "处理已开始");
            var window = app.Window!;
            app.Finder.ById(window, "Subtitle.ExpandTimeline").AsButton().Invoke();
            var readOnlyBadge = WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("处理中 · 只读")),
                "处理中可展开时间轴并看到只读提示");
            Assert.False(readOnlyBadge.IsOffscreen);
            Assert.False(app.Finder.ById(window, "Subtitle.Timeline.StartMinus").IsEnabled);
            Assert.False(app.Finder.ById(window, "Subtitle.ExportButton").IsEnabled);
            stop.AsButton().Invoke();
            WaitHelper.Until(() => app.Window!.FindFirstDescendant(cf => cf.ByName("已取消")), "取消已完成");
            var progress = Assert.Single(Directory.GetFiles(Path.Combine(app.Data.Paths.DataRoot, "SubtitleQueueProgress"), "*.json"));
            checkpointPath = progress;
            checkpointBytes = File.ReadAllBytes(progress);
            using var state = System.Text.Json.JsonDocument.Parse(checkpointBytes);
            var frame = state.RootElement.GetProperty("FrameIndex").GetInt32();
            Assert.InRange(frame, 1, 2899);
            var results = app.Finder.ById(window, "Subtitle.ResultList");
            Assert.NotNull(results.FindFirstDescendant(cf => cf.ByName("识别译文。")));
            Assert.True(app.Finder.ById(window, "Subtitle.ExportButton").IsEnabled);
            app.Data.WriteJson("canceled-frame", new { frame });
            ScreenshotHelper.CaptureStable(app.Window!, Path.Combine(app.Data.Directory, "Screenshots"), "Subtitle.Canceled");
        });
        app.Step("恢复处理", "重启时接受一次恢复机会并完成真实识别", () =>
        {
            app.Restart("Subtitle.Root");
            WaitHelper.Until(() => app.Window!.FindFirstDescendant(cf => cf.ByName("恢复未完成任务")), "恢复提示");
            Assert.False(File.Exists(checkpointPath));
            WaitHelper.Until(() => app.Window!.FindFirstDescendant(cf => cf.ByName("加入队列").And(cf.ByControlType(ControlType.Button))), "恢复加入队列").AsButton().Invoke();
            WaitHelper.Until(() => app.Window!.FindFirstDescendant(cf => cf.ByName("已完成")), "恢复识别完成", TimeSpan.FromSeconds(60));
            Assert.Empty(Directory.GetFiles(Path.Combine(app.Data.Paths.DataRoot, "SubtitleQueueProgress"), "*.json"));
            app.Finder.ById(app.Window!, "Subtitle.ExportButton").AsButton().Invoke();
            var options = app.Finder.ById(app.Window!, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "保存恢复ASS").AsButton().Invoke();
            var output = Path.Combine(app.Data.Root, "[STGenerated] recognition.ass");
            WaitHelper.Until(() => File.Exists(output) && new FileInfo(output).Length > 0, "恢复ASS写入完成");
            var line = Assert.Single(File.ReadAllLines(output), line => line.StartsWith("Dialogue:", StringComparison.Ordinal));
            Assert.Contains("识别译文", Regex.Replace(line, @"\{[^}]*\}", ""));
            var fields = line.Split(',', 10);
            Assert.InRange(TimeSpan.Parse(fields[1], CultureInfo.InvariantCulture).TotalSeconds, 0.45, 0.6);
            Assert.InRange(TimeSpan.Parse(fields[2], CultureInfo.InvariantCulture).TotalSeconds, 120.45, 120.6);
            ScreenshotHelper.CaptureStable(app.Window!, Path.Combine(app.Data.Directory, "Screenshots"), "Subtitle.Resumed");
        });
        app.Step("关闭正在恢复的任务", "关闭会停止恢复中的任务，重启不再提示恢复", () =>
        {
            var historyDirectory = Path.Combine(app.Data.Paths.DataRoot, "History");
            var history = Assert.Single(Directory.GetFiles(historyDirectory, "*.json"));
            var originalHistory = File.ReadAllBytes(history);
            File.WriteAllBytes(checkpointPath, checkpointBytes);
            app.Restart("Subtitle.Root");
            var window = app.Window!;
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("恢复未完成任务")), "独立检查点副本触发恢复提示");
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("加入队列").And(cf.ByControlType(ControlType.Button))), "恢复加入队列").AsButton().Invoke();
            var stop = app.Finder.ById(window, "Subtitle.StopButton");
            WaitHelper.Until(() => stop.IsEnabled, "恢复任务已开始处理");
            app.Close();

            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(checkpointPath)!, "*.json"));
            Assert.Equal(history, Assert.Single(Directory.GetFiles(historyDirectory, "*.json")));
            Assert.Equal(originalHistory, File.ReadAllBytes(history));
            app.Restart("Subtitle.Root");
            window = app.Window!;
            var add = app.Finder.ById(window, "Subtitle.AddTaskButton");
            WaitHelper.Until(() => add.IsEnabled, "恢复中关闭后的字幕页可添加任务");
            Assert.Null(window.FindFirstDescendant(cf => cf.ByName("恢复未完成任务")));
        });
        app.Step("放弃恢复", "放弃独立副本后重启不再提示，已完成历史保持原样", () =>
        {
            var historyDirectory = Path.Combine(app.Data.Paths.DataRoot, "History");
            var history = Assert.Single(Directory.GetFiles(historyDirectory, "*.json"));
            var originalHistory = File.ReadAllBytes(history);
            File.WriteAllBytes(checkpointPath, checkpointBytes);
            app.Restart("Subtitle.Root");
            var window = app.Window!;
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("恢复未完成任务")), "独立检查点副本触发恢复提示");
            Assert.False(File.Exists(checkpointPath));
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("放弃恢复").And(cf.ByControlType(ControlType.Button))), "放弃恢复入口").AsButton().Invoke();
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("恢复未完成任务")) is null, "恢复提示关闭");
            app.Restart("Subtitle.Root");
            window = app.Window!;
            var add = app.Finder.ById(window, "Subtitle.AddTaskButton");
            WaitHelper.Until(() => add.IsEnabled, "放弃后的字幕页可添加任务");
            Assert.Null(window.FindFirstDescendant(cf => cf.ByName("恢复未完成任务")));
            Assert.False(File.Exists(checkpointPath));
            Assert.Equal(history, Assert.Single(Directory.GetFiles(historyDirectory, "*.json")));
            Assert.Equal(originalHistory, File.ReadAllBytes(history));
        });
        app.Step("退出", "恢复验证后正常退出", app.Close);
    }

    [DesktopFact]
    [Trait("Category", "Functional")]
    public void UI_SUBTITLE_002_常规识别队列完成并导出真实ASS()
    {
        using var server = new LoopbackHttpFixture();
        using var app = new ApplicationFixture("UI-SUBTITLE-002", "Functional");
        string video = "";
        string sourceHash = "";
        app.Step("准备素材", "固定资源及三秒合成常规对话视频就绪", () =>
        {
            ResourcePackFixture.Serve(app, server, "videoProcess", "video-resources.lock.json");
            video = RecognitionVideoFixture.Create(app.Data.Root);
            sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(video)));
        });
        app.Step("创建识别任务", "真实文件选择器载入视频和同名剧本译文", () =>
        {
            app.Start();
            app.Navigate("MainWindow.Navigation.Subtitle", "Subtitle.Root");
            var add = app.Finder.ById(app.Window!, "Subtitle.AddTaskButton");
            WaitHelper.Until(() => add.IsEnabled, "资源准备完成");
            add.AsButton().Invoke();
            var dialog = app.Finder.ById(app.Window!, "Subtitle.AddTaskDialog");
            app.Finder.ById(dialog, "Subtitle.VideoBrowseButton").AsButton().Invoke();
            var picker = app.OwnedFileDialog();
            WaitHelper.Until(() => picker.FindFirstDescendant(cf => cf.ByAutomationId("1148").And(cf.ByControlType(ControlType.Edit))), "文件名框").AsTextBox().Text = video;
            Keyboard.Type(VirtualKeyShort.RETURN);
            var submit = WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("加入队列").And(cf.ByControlType(ControlType.Button))), "加入队列按钮");
            WaitHelper.Until(() => submit.IsEnabled, "素材校验通过");
            submit.AsButton().Invoke();
        });
        app.Step("识别与导出", "常规识别完成，ASS包含已识别译文事件", () =>
        {
            WaitHelper.Until(() => app.Window!.FindFirstDescendant(cf => cf.ByName("已完成")), "常规识别完成", TimeSpan.FromSeconds(60));
            var window = app.Window!;
            var transform = window.Patterns.Transform.Pattern;
            var originalBounds = window.BoundingRectangle;
            var results = app.Finder.ById(window, "Subtitle.ResultList");
            var viewport = app.Finder.ById(window, "Subtitle.TimelineViewport");
            var expand = app.Finder.ById(window, "Subtitle.ExpandTimeline");
            var collapsedHeight = results.BoundingRectangle.Height;
            expand.AsButton().Invoke();
            var collapse = app.Finder.ById(window, "Subtitle.CollapseTimeline");
            WaitHelper.Until(() => results.BoundingRectangle.Height < collapsedHeight, "展开器为时间轴分配空间");
            var grip = app.Finder.ById(window, "Subtitle.TimelineSplitter");
            var initialHeight = viewport.BoundingRectangle.Height;
            grip.Focus();
            FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.UP);
            WaitHelper.Until(() => viewport.BoundingRectangle.Height > initialHeight, "方向键拉高时间轴");
            var gripBounds = grip.BoundingRectangle;
            var center = new System.Drawing.Point(gripBounds.Left + gripBounds.Width / 2, gripBounds.Top + gripBounds.Height / 2);
            WaitHelper.Until(() => window.Automation.FromPoint(center).AutomationId == "Subtitle.TimelineSplitter", "完成提示消失后可命中把手");
            var beforeDrag = viewport.BoundingRectangle.Height;
            FlaUI.Core.Input.Mouse.Drag(center, new System.Drawing.Point(center.X, center.Y - 72), FlaUI.Core.Input.MouseButton.Left);
            WaitHelper.Until(() => viewport.BoundingRectangle.Height > beforeDrag, "拖动拉高时间轴");
            var resizedHeight = viewport.BoundingRectangle.Height;
            Assert.InRange(window.BoundingRectangle.Bottom - viewport.BoundingRectangle.Bottom, 0, 24);
            WaitHelper.Until(() => collapse.BoundingRectangle.Top - viewport.BoundingRectangle.Top is >= 0 and <= 24,
                "拉高后工具栏仍贴近时间轴顶部");
            ScreenshotHelper.CaptureStable(window, Path.Combine(app.Data.Directory, "Screenshots"), "Subtitle.TimelineExpanded");
            collapse.AsButton().Invoke();
            WaitHelper.Until(() => results.BoundingRectangle.Height == collapsedHeight, "折叠后结果列表恢复高度");
            app.Finder.ById(window, "Subtitle.ExpandTimeline").AsButton().Invoke();
            WaitHelper.Until(() => viewport.BoundingRectangle.Height == resizedHeight, "展开后恢复调整高度");
            transform.Resize(originalBounds.Width, 600);
            WaitHelper.Until(() => window.BoundingRectangle.Height <= 602 && results.BoundingRectangle.Height >= 120, "短窗口保留结果列表空间");
            app.Finder.ById(window, "Subtitle.ExpandTimeline");
            transform.Resize(originalBounds.Width, originalBounds.Height);
            var edit = app.Finder.ById(results, "LineEditBtn");
            edit.AsButton().Invoke();
            var startTime = app.Finder.ById(window, "Subtitle.Timeline.StartTime").AsTextBox();
            var startMinus = app.Finder.ById(window, "Subtitle.Timeline.StartMinus").AsButton();
            WaitHelper.Until(() => startMinus.IsEnabled, "从对话结果定位可编辑的时间轴事件");
            var originalStart = startTime.Text;
            var undo = WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("撤销时间轴调整")
                .And(cf.ByControlType(ControlType.Button))), "撤销时间轴调整按钮").AsButton();
            Assert.False(undo.IsEnabled);
            startMinus.Invoke();
            WaitHelper.Until(() => undo.IsEnabled && startTime.Text != originalStart, "起始时间提前一帧并可撤销");
            var earlier = TimeSpan.Parse(startTime.Text, CultureInfo.InvariantCulture);
            var original = TimeSpan.Parse(originalStart, CultureInfo.InvariantCulture);
            Assert.InRange((original - earlier).TotalMilliseconds, 30, 50);
            var adjustedStart = startTime.Text;
            var restoreTiming = app.Finder.ById(window, "RestoreTimingButton").AsButton();
            WaitHelper.Until(() => restoreTiming.IsEnabled, "微调后可以还原识别时长");
            restoreTiming.Invoke();
            WaitHelper.Until(() => startTime.Text == originalStart && !restoreTiming.IsEnabled, "还原识别时长恢复起始时间");
            undo.Invoke();
            WaitHelper.Until(() => startTime.Text == adjustedStart && restoreTiming.IsEnabled, "撤销还原后回到微调时序");
            undo.Invoke();
            WaitHelper.Until(() => startTime.Text == originalStart && !undo.IsEnabled, "撤销恢复识别时序");
            var endTime = app.Finder.ById(window, "EndTimeBox").AsTextBox();
            var originalEnd = endTime.Text;
            var preview = WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("预览当前事件")
                .And(cf.ByControlType(ControlType.Button))), "预览当前事件").AsButton();
            WaitHelper.Until(() => preview.IsEnabled, "当前事件可以预览");
            preview.Invoke();
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("播放完成")), "当前事件预览完成");
            var playhead = app.Finder.ById(window, "Subtitle.Timeline.Playhead");
            var playheadBounds = playhead.BoundingRectangle;
            var playheadCenter = new System.Drawing.Point(playheadBounds.Left + playheadBounds.Width / 2, playheadBounds.Top + playheadBounds.Height / 2);
            Mouse.Drag(playheadCenter, new System.Drawing.Point(playheadCenter.X - 50, playheadCenter.Y), MouseButton.Left);
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByName("已定位")), "拖动播放光标完成定位");
            Assert.True(playhead.BoundingRectangle.Left < playheadBounds.Left);
            Assert.Equal(originalStart, startTime.Text);
            Assert.Equal(originalEnd, endTime.Text);
            Assert.False(undo.IsEnabled);
            var export = app.Finder.ById(app.Window!, "Subtitle.ExportButton");
            Assert.True(export.IsEnabled);
            var output = Path.Combine(app.Data.Root, "[STGenerated] recognition.ass");
            File.WriteAllText(output, "Existing ASS");
            var existingOutput = File.ReadAllBytes(output);
            var historyDirectory = Path.Combine(app.Data.Paths.DataRoot, "History");
            WaitHelper.Until(() => Directory.Exists(historyDirectory) && Directory.GetFiles(historyDirectory, "*.json").Length == 1,
                "已完成历史已保存");
            var completedHistory = Assert.Single(Directory.GetFiles(historyDirectory, "*.json"));
            var checkpointDirectory = Directory.CreateDirectory(Path.Combine(app.Data.Paths.DataRoot, "SubtitleQueueProgress"));
            var saveKey = Path.GetFileName(completedHistory).Split('_')[^1];
            var checkpoint = Path.Combine(checkpointDirectory.FullName, saveKey);
            // 正常完成会清理检查点。用已保存的状态模拟同一任务残留的检查点。
            using var history = System.Text.Json.JsonDocument.Parse(File.ReadAllText(completedHistory));
            File.WriteAllText(checkpoint, history.RootElement.GetProperty("State").GetRawText());
            var checkpointBeforeCancel = File.ReadAllBytes(checkpoint);
            export.AsButton().Invoke();
            var options = app.Finder.ById(app.Window!, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "保存ASS").AsButton().Invoke();
            var confirmation = app.Finder.ById(window, "Export.OverwriteConfirmation");
            WaitHelper.Until(() => confirmation.FindFirstDescendant(cf => cf.ByName("取消").And(cf.ByControlType(ControlType.Button))), "取消覆盖").AsButton().Invoke();
            WaitHelper.Until(() => window.FindFirstDescendant(cf => cf.ByAutomationId("Export.OverwriteConfirmation")) is null, "覆盖确认关闭");
            Assert.Equal(existingOutput, File.ReadAllBytes(output));
            Assert.Equal(checkpointBeforeCancel, File.ReadAllBytes(checkpoint));

            export.AsButton().Invoke();
            options = app.Finder.ById(window, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "重新保存ASS").AsButton().Invoke();
            confirmation = app.Finder.ById(window, "Export.OverwriteConfirmation");
            WaitHelper.Until(() => confirmation.FindFirstDescendant(cf => cf.ByName("覆盖").And(cf.ByControlType(ControlType.Button))), "确认覆盖").AsButton().Invoke();
            WaitHelper.Until(() => !File.Exists(checkpoint), "保存ASS后清理检查点");
            var ass = File.ReadAllText(output);
            Assert.Contains("[Events]", ass);
            Assert.Contains("Dialogue:", ass);
            Assert.Contains("识别译文", Regex.Replace(ass, @"\{[^}]*\}", ""));
            var dialogue = Assert.Single(ass.Split('\n'), line => line.StartsWith("Dialogue:", StringComparison.Ordinal));
            var fields = dialogue.Split(',', 10);
            var start = TimeSpan.Parse(fields[1], CultureInfo.InvariantCulture).TotalSeconds;
            var end = TimeSpan.Parse(fields[2], CultureInfo.InvariantCulture).TotalSeconds;
            Assert.InRange(start, 0.45, 0.6);
            Assert.InRange(end, 2.45, 2.6);
            File.Move(output, Path.Combine(app.Data.Root, "first-export.ass"));
            startMinus.Invoke();
            WaitHelper.Until(() => startTime.Text == adjustedStart, "重新应用一帧微调");
            export.AsButton().Invoke();
            options = app.Finder.ById(window, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "导出微调后的ASS").AsButton().Invoke();
            WaitHelper.Until(() => File.Exists(output) && new FileInfo(output).Length > 0, "微调后的ASS已写入");
            var adjustedDialogue = Assert.Single(File.ReadAllLines(output), line => line.StartsWith("Dialogue:", StringComparison.Ordinal));
            var adjustedFields = adjustedDialogue.Split(',', 10);
            var exportedStart = TimeSpan.Parse(adjustedFields[1], CultureInfo.InvariantCulture);
            Assert.InRange((TimeSpan.FromSeconds(start) - exportedStart).TotalMilliseconds, 30, 50);
            Assert.InRange(Math.Abs((earlier - exportedStart).TotalMilliseconds), 0, 10);
            Assert.Equal(fields[2], adjustedFields[2]);
            Assert.Contains("识别译文", Regex.Replace(adjustedFields[9], @"\{[^}]*\}", ""));
            File.Move(output, Path.Combine(app.Data.Root, "adjusted-export.ass"));
            Assert.Equal(sourceHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(video))));
            app.Data.WriteJson("recognized-interval", new { start, end, sourceHash });
            ScreenshotHelper.CaptureStable(app.Window!, Path.Combine(app.Data.Directory, "Screenshots"), "Subtitle.Recognized");
            app.Data.WriteJson("fixture-requests", server.Requests.ToArray());
        });
        app.Step("退出", "识别输出后正常退出", app.Close);
        app.Step("重启加载历史", "独立进程从已完成历史加载已有识别结果并再次导出", () =>
        {
            var historyFile = Assert.Single(Directory.GetFiles(Path.Combine(app.Data.Paths.DataRoot, "History"), "*.json"));
            var historyHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(historyFile)));
            var output = Path.Combine(app.Data.Root, "[STGenerated] recognition.ass");
            var originalDialogue = File.ReadAllLines(Path.Combine(app.Data.Root, "first-export.ass"))
                .Where(line => line.StartsWith("Dialogue:", StringComparison.Ordinal)).ToArray();
            app.Restart("Subtitle.Root");
            app.Navigate("MainWindow.Navigation.Subtitle", "Subtitle.Root");
            var historyButton = app.Finder.ById(app.Window!, "Subtitle.HistoryButton");
            WaitHelper.Until(() => historyButton.IsEnabled, "资源准备完成");
            historyButton.AsButton().Invoke();
            var dialog = app.Finder.ById(app.Window!, "Subtitle.HistoryDialog");
            WaitHelper.Until(() => dialog.FindFirstDescendant(cf => cf.ByName("加载 recognition.mp4").And(cf.ByControlType(ControlType.Button))), "已完成历史加载入口").AsButton().Invoke();
            WaitHelper.Until(() => app.Window!.FindFirstDescendant(cf => cf.ByName("历史任务")), "历史任务分组");
            var export = app.Finder.ById(app.Window!, "Subtitle.ExportButton");
            WaitHelper.Until(() => export.IsEnabled, "历史结果允许导出");
            export.AsButton().Invoke();
            var options = app.Finder.ById(app.Window!, "Subtitle.ExportOptions");
            WaitHelper.Until(() => options.FindFirstDescendant(cf => cf.ByName("保存").And(cf.ByControlType(ControlType.Button))), "再次保存ASS").AsButton().Invoke();
            WaitHelper.Until(() => File.Exists(output) && new FileInfo(output).Length > 0, "历史ASS写入完成");
            Assert.Equal(originalDialogue, File.ReadAllLines(output).Where(line => line.StartsWith("Dialogue:", StringComparison.Ordinal)).ToArray());
            Assert.Equal(historyHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(historyFile))));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(historyFile)!, "*.json"));
            ScreenshotHelper.CaptureStable(app.Window!, Path.Combine(app.Data.Directory, "Screenshots"), "Subtitle.HistoryRestored");
        });
        app.Step("历史退出", "加载历史后正常退出", app.Close);
    }
}
