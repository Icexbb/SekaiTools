using System.Text.Json;
using SekaiToolsCore;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;

namespace SekaiTools.Tests;

public class ProcessingStateCompatibilityTests
{
    [Theory]
    [InlineData(null, "periodic:runtime-a:plugin-a:16:12", false)]
    [InlineData("periodic:runtime-a:plugin-a:16:12", null, false)]
    [InlineData("periodic:runtime-a:plugin-a:16:12", "periodic:runtime-b:plugin-a:16:12", false)]
    [InlineData("periodic:runtime-a:plugin-a:16:12", "periodic:runtime-a:plugin-a:16:10", false)]
    [InlineData("periodic:runtime-a:plugin-a:16:12", "periodic:runtime-a:plugin-a:16:12", true)]
    [InlineData(null, null, true)]
    public void ValidateAndMigrate_RequiresMatchingCaptureIdentity(string? saved, string? current, bool compatible)
    {
        WithInputs((config, metadata) =>
        {
            var state = CreateState(config, metadata with { CaptureIdentity = saved });
            state = JsonSerializer.Deserialize<ProcessingState>(
                JsonSerializer.Serialize(state))!;
            Assert.Equal(saved, state.Metadata!.CaptureIdentity);
            var result = ProcessingStateCompatibility.ValidateAndMigrate(state, config,
                metadata with { CaptureIdentity = current });
            Assert.Equal(compatible, result.CanRestore);
        });
    }

    [Fact]
    public void ValidateAndMigrate_RejectsLegacyAlternateCaptureWithoutMutatingState()
    {
        WithInputs((config, metadata) =>
        {
            var state = CreateState(config, metadata);
            state.Version = "1.0";
            state.Metadata = null;
            var result = ProcessingStateCompatibility.ValidateAndMigrate(state, config,
                metadata with { CaptureIdentity = "periodic:runtime-a:plugin-a:16:12" });
            Assert.False(result.CanRestore);
            Assert.Equal("1.0", state.Version);
            Assert.Null(state.Metadata);
        });
    }

    [Fact]
    public void ValidateAndMigrate_AllowsScriptFormattingChangesButRejectsStructuralChanges()
    {
        WithInputs((config, metadata) =>
        {
            var state = CreateState(config, metadata);
            File.AppendAllText(config.ScriptFilePath, "\n");
            Assert.True(ProcessingStateCompatibility.ValidateAndMigrate(state, config,
                ProcessingStateMetadata.Create(config, metadata.VideoInfo)).CanRestore);

            File.WriteAllText(config.ScriptFilePath, """{"Snippets":[{"Action":1}],"TalkData":[{"WindowDisplayName":"B"}]}""");
            var changedMetadata = ProcessingStateMetadata.Create(config, metadata.VideoInfo);
            var result = ProcessingStateCompatibility.ValidateAndMigrate(state, config, changedMetadata);

            Assert.Contains("第 1 个识别事件", result.Message);
            Assert.False(result.CanRestore);
        });
    }

    [Theory]
    [InlineData(ProcessStopReason.Completed)]
    [InlineData(ProcessStopReason.Canceled)]
    public void ValidateAndMigrate_IgnoresThresholdChangesAndLegacyConfigHash(ProcessStopReason stopReason)
    {
        WithInputs((config, metadata) =>
        {
            var state = CreateState(config, metadata with { ConfigHash = "old-combined-hash" }, stopReason);
            var changedConfig = new Config(config.VideoFilePath, config.ScriptFilePath, "",
                matchingThreshold: new MatchingThreshold { BannerNormal = 0.6 });
            var changedMetadata = ProcessingStateMetadata.Create(changedConfig, metadata.VideoInfo);

            var result = ProcessingStateCompatibility.ValidateAndMigrate(state, changedConfig, changedMetadata);

            Assert.True(result.CanRestore);
            Assert.DoesNotContain("ConfigHash", JsonSerializer.Serialize(changedMetadata));
        });
    }

    [Fact]
    public void ValidateAndMigrate_RejectsLegacyStateWithoutVideoFingerprint()
    {
        WithInputs((config, metadata) =>
        {
            var state = new ProcessingState
            {
                Version = "1.0",
                VideoFilePath = config.VideoFilePath,
                ScriptFilePath = config.ScriptFilePath,
                TranslateFilePath = ""
            };

            var result = ProcessingStateCompatibility.ValidateAndMigrate(state, config, metadata);

            Assert.False(result.CanRestore);
            Assert.Contains("没有视频哈希", result.Message);
        });
    }

    [Fact]
    public void ValidateAndMigrate_ChecksEntireVideoAndIgnoresTimestampAndExportSettings()
    {
        WithInputs((config, _) =>
        {
            var bytes = new byte[200_000];
            File.WriteAllBytes(config.VideoFilePath, bytes);
            var metadata = ProcessingStateMetadata.Create(config, new VideoStateMetadata(1920, 1080, 1000, 30));
            var state = CreateState(config, metadata);
            File.SetLastWriteTimeUtc(config.VideoFilePath, DateTime.UtcNow.AddDays(-1));
            var current = ProcessingStateMetadata.Create(config, metadata.VideoInfo) with { ConfigHash = "changed" };
            Assert.True(ProcessingStateCompatibility.ValidateAndMigrate(state, config, current).CanRestore);

            bytes[100_000] = 1;
            File.WriteAllBytes(config.VideoFilePath, bytes);
            current = ProcessingStateMetadata.Create(config, metadata.VideoInfo);
            Assert.Equal(metadata.Video.SampleHash, current.Video.SampleHash);
            var result = ProcessingStateCompatibility.ValidateAndMigrate(state, config, current);
            Assert.False(result.CanRestore);
            Assert.Contains("视频文件内容", result.Message);
        });
    }

    [Fact]
    public void ValidateAndMigrate_UsesUpdatedTranslationWhenItStillMatchesScript()
    {
        WithInputs((config, metadata) =>
        {
            var translationPath = Path.GetTempFileName();
            try
            {
                var currentConfig = new Config(config.VideoFilePath, config.ScriptFilePath, translationPath);
                File.WriteAllText(translationPath, "A：新的翻译");
                var current = ProcessingStateMetadata.Create(currentConfig, metadata.VideoInfo);
                Assert.True(ProcessingStateCompatibility.ValidateAndMigrate(CreateState(config, metadata),
                    currentConfig, current).CanRestore);

                File.WriteAllText(translationPath, "A：第一条\nA：多余的一条");
                var error = Assert.Throws<InvalidDataException>(() =>
                    ProcessingStateMetadata.Create(currentConfig, metadata.VideoInfo));
                Assert.Contains("对话数量不匹配", error.Message);
            }
            finally
            {
                File.Delete(translationPath);
            }
        });
    }

    [Fact]
    public void CompletedHistoryRestoresEditableTrackWithoutOpeningVideoCapture()
    {
        WithInputs((config, metadata) =>
        {
            var state = new ProcessingState
            {
                StopReason = ProcessStopReason.Completed,
                Metadata = metadata with { CaptureIdentity = "previous-capture-plugin" },
                Dialog = new DialogMatcherStateDto
                {
                    // Recognition internals are unnecessary when restoring completed output.
                    PendingResumeStatus = -1,
                    FrameSets =
                    [
                        new DialogFrameSetDto
                        {
                            Finished = true,
                            Frames = [new FrameResultDto(10, 120, 240), new FrameResultDto(11, 121, 240)]
                        }
                    ]
                }
            };

            var history = CompletedSubtitleHistory.Load(config, state);
            var dialog = Assert.Single(history.Result.Dialogs);
            Assert.True(history.Result.Report.CanExport);
            Assert.Equal(1000, history.Video.FrameCount);
            Assert.Equal(10, dialog.StartIndex());
            Assert.Equal(121, dialog.End().Point.X);
            dialog.SetFrameRange(8, 13);
            Assert.Equal(8, history.Result.Dialogs[0].StartIndex());

            File.AppendAllText(config.VideoFilePath, "changed");
            Assert.Contains("视频文件内容", Assert.Throws<InvalidDataException>(
                () => CompletedSubtitleHistory.Load(config, state)).Message);
        });
    }

    private static ProcessingState CreateState(Config config, ProcessingStateMetadata metadata,
        ProcessStopReason stopReason = ProcessStopReason.Canceled)
    {
        return new ProcessingState
        {
            VideoFilePath = config.VideoFilePath,
            ScriptFilePath = config.ScriptFilePath,
            TranslateFilePath = "",
            Metadata = metadata,
            StopReason = stopReason
        };
    }

    private static void WithInputs(Action<Config, ProcessingStateMetadata> test)
    {
        var videoPath = Path.GetTempFileName();
        var scriptPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(videoPath, "video");
            File.WriteAllText(scriptPath, """{"Snippets":[{"Action":1}],"TalkData":[{"WindowDisplayName":"A"}]}""");
            var config = new Config(videoPath, scriptPath, "");
            var metadata = ProcessingStateMetadata.Create(config,
                new VideoStateMetadata(1920, 1080, 1000, 30));
            test(config, metadata);
        }
        finally
        {
            File.Delete(videoPath);
            File.Delete(scriptPath);
        }
    }
}
