using System.Drawing;
using System.Text.Json;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using SekaiToolsBase.GameScript;
using SekaiToolsBase.Story;
using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsBase.Story.Translation;
using SekaiToolsCore;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;
using SkiaSharp;

namespace SekaiTools.Tests;

public class UnnamedDialogTests
{
    [Fact]
    public void RefinedBannerTiming_RoundtripsAndExportsIndependentTextRange()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript(), new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        using var matcher = new BannerTemplateMatcher(fixture.Info, story, manager,
            new TemplateMatchCachePool(), fixture.Config);
        var set = new BannerBaseFrameSet(new BannerStoryEvent("Title", 0), fixture.Info.Fps);
        set.SetRefinedTiming(100, 200, 104, 199);
        set.Finished = true;
        matcher.Set.Add(set);
        var state = JsonSerializer.Deserialize<BannerMatcherStateDto>(JsonSerializer.Serialize(matcher.SaveState()))!;
        using var restored = new BannerTemplateMatcher(fixture.Info, story, manager,
            new TemplateMatchCachePool(), fixture.Config);
        restored.Set.Add(new BannerBaseFrameSet(set.Data, fixture.Info.Fps));
        restored.RestoreState(state);
        var actual = restored.Set[0];
        Assert.True(actual.HasRefinedTiming);
        Assert.False(actual.HasTimingEdits);
        Assert.Equal(set.TextStartTime(), actual.TextStartTime());
        Assert.Equal(set.TextEndTime(), actual.TextEndTime());
        var subtitle = new SubtitleMaker(fixture.Info, manager, fixture.Config).Make([], [actual], [],
            new SubtitleExportInfo("test", "1", "done", "", "", ""), new ExportStyleConfig());
        var lines = subtitle.Events.ToString().Split('\n').Where(line => line.StartsWith("Dialogue:")).ToArray();
        Assert.Equal(3, lines.Length);
        Assert.Contains(lines, line => line.Contains($",{actual.TextStartTime()},{actual.TextEndTime()},BannerText,"));
        Assert.Equal(2, lines.Count(line => line.Contains($",{actual.StartTime()},{actual.EndTime()},BannerMask,")));
        restored.RestoreState(new BannerMatcherStateDto
        {
            FrameSets = [new BannerFrameSetDto { Finished = true, Start = 120, End = 220 }]
        });
        Assert.False(actual.HasRefinedTiming);
        Assert.False(actual.HasTimingEdits);
        Assert.Equal(actual.StartTime(), actual.TextStartTime());
        Assert.Equal(actual.EndTime(), actual.TextEndTime());
    }

    [Theory]
    [InlineData(false, "Speaker", false, true, false)]
    [InlineData(true, "Speaker", false, true, false)]
    [InlineData(false, "Speaker", true, false, true)]
    [InlineData(true, "Speaker", true, false, true)]
    [InlineData(false, "Translated", false, true, true)]
    [InlineData(true, "Translated", false, true, true)]
    [InlineData(false, "Translated", true, false, false)]
    [InlineData(true, "Translated", true, false, false)]
    public void SpeakerOutputCategoriesAreIndependent(bool shake, string translated, bool same, bool different,
        bool expected)
    {
        using var fixture = new Fixture();
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var data = new DialogStoryEvent(0, "Hello", 0, "Speaker", false, shake);
        data.SetTranslation(translated, "Hello");
        var set = new DialogBaseFrameSet(data, fixture.Info.Fps);
        set.Frames.Add(new DialogFrameResult(0, fixture.Info.Fps, new Point(150, 500)));
        set.Frames.Add(new DialogFrameResult(1, fixture.Info.Fps, new Point(152, 502)));
        var options = new ExportStyleConfig { ExportUnchangedCharacter = same, ExportCharacter = different };
        var result = new SubtitleMaker(fixture.Info, manager, fixture.Config).Make([set], [], [],
            new SubtitleExportInfo("test", "1", "done", "", "", ""), options);
        var dialogue = result.Events.ToString().Split('\n').Where(line => line.StartsWith("Dialogue:")).ToArray();
        Assert.Equal(expected, dialogue.Any(line => line.Contains(",Character,")));
        Assert.Contains(dialogue, line => line.Contains(",Line1,"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnnamedPositionUsesNonShakingNamedReference(bool shake)
    {
        using var fixture = new Fixture();
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var unnamed = CreateSet("", "Music", shake, 0, new Point(174, 551));
        unnamed.Data.SetTranslation("Supplement", "Music");
        unnamed.Frames.Add(new DialogFrameResult(1, fixture.Info.Fps, new Point(180, 555)));
        var shakingNamed = CreateSet("Speaker", "Shaking", true, 10, new Point(170, 520));
        var stableNamed = CreateSet("Speaker", "Stable", false, 20, new Point(150, 500));
        var info = new SubtitleExportInfo("test", "1", "done", "", "", "");
        var baseline =
            new SubtitleMaker(fixture.Info, manager, fixture.Config).Make([stableNamed], [], [], info,
                new ExportStyleConfig());
        var actual = new SubtitleMaker(fixture.Info, manager, fixture.Config).Make([unnamed, shakingNamed, stableNamed],
            [], [], info, new ExportStyleConfig());
        Assert.Equal(baseline.ToString().Split('\n').Where(line => line.StartsWith("Style: Line")),
            actual.ToString().Split('\n').Where(line => line.StartsWith("Style: Line")));
        Assert.Contains(@"{\pos(160,500)}Supplement", actual.Events.ToString());
        if (shake) Assert.Contains(@"{\pos(166,504)}Supplement", actual.Events.ToString());

        DialogBaseFrameSet CreateSet(string name, string body, bool jitter, int frame, Point point)
        {
            var data = new DialogStoryEvent(frame, body, 0, name, false, jitter);
            var set = new DialogBaseFrameSet(data, fixture.Info.Fps);
            set.Frames.Add(new DialogFrameResult(frame, fixture.Info.Fps, point));
            return set;
        }
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "译者补充的名字")]
    public void UnnamedOpeningDoesNotShiftNamedDialogueLayout(bool shake, string translatedName)
    {
        using var fixture = new Fixture();
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var unnamedData = new DialogStoryEvent(0, "Music", 0, "", false, false);
        unnamedData.SetTranslation(translatedName, "Music");
        var namedData = new DialogStoryEvent(1, "Hello", 0, "Speaker", false, shake);
        var unnamed = new DialogBaseFrameSet(unnamedData, fixture.Info.Fps);
        var named = new DialogBaseFrameSet(namedData, fixture.Info.Fps);
        unnamed.Frames.Add(new DialogFrameResult(0, fixture.Info.Fps, new Point(174, 551)));
        named.Frames.Add(new DialogFrameResult(10, fixture.Info.Fps, new Point(150, 500)));
        named.Frames.Add(new DialogFrameResult(11, fixture.Info.Fps, new Point(152, 502)));
        var info = new SubtitleExportInfo("test", "1", "done", "", "", "");
        var baseline =
            new SubtitleMaker(fixture.Info, manager, fixture.Config).Make([named], [], [], info,
                new ExportStyleConfig());
        var actual =
            new SubtitleMaker(fixture.Info, manager, fixture.Config).Make([unnamed, named], [], [], info,
                new ExportStyleConfig());

        var expectedStyles = baseline.ToString().Split('\n').Where(line => line.StartsWith("Style: Line"));
        var actualStyles = actual.ToString().Split('\n').Where(line => line.StartsWith("Style: Line"));
        Assert.Equal(expectedStyles, actualStyles);
        // 命名台词的正文位置与单独导出时相同，覆盖抖动逐帧定位标签。
        var namedLines = baseline.Events.ToString().Split('\n')
            .Where(line => line.StartsWith("Dialogue:") && line.Contains(",Line1,"));
        foreach (var line in namedLines) Assert.Contains(line, actual.Events.ToString());
    }

    [Theory]
    [InlineData(false, "Hello")]
    [InlineData(true, "Hello")]
    [InlineData(false, "A")]
    [InlineData(false, "Hello\nWorld")]
    public void UnnamedFirstDialogueTracksDropsAndResumes(bool shake, string body)
    {
        using var fixture = new Fixture();
        var script = new GameScript
        {
            TalkData = [new Talk("", body, 0) { Shake = shake }],
            Snippets = [new Snippet { Action = 1 }]
        };
        var story = new Story(script, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var image = fixture.Frame(manager, body[..Math.Min(3, body.Length)], new Point(160, 580));
        using var context = new FrameMatchContext();
        context.Update(image);
        cache.SetFrameIndex(0);
        Assert.True(matcher.Process(context, 0), JsonSerializer.Serialize(matcher.SaveState()));
        Assert.False(matcher.Set[0].IsEmpty());
        var anchor = matcher.Set[0].Start().Point;
        Assert.InRange(anchor.X, 170, 180);
        Assert.InRange(anchor.Y, 540, 560);
        var checkpoint = matcher.SaveState();
        if (shake)
        {
            using var moved = fixture.Frame(manager, body[..Math.Min(3, body.Length)], new Point(162, 582));
            context.Update(moved);
        }

        using var resumed =
            new DialogTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        resumed.RestoreState(checkpoint);
        Assert.True(resumed.Process(context, 1));
        Assert.True(matcher.Process(context, 1));
        Assert.Equal(matcher.Set[0].End().Point, resumed.Set[0].End().Point);
        if (shake) Assert.NotEqual(anchor, matcher.Set[0].End().Point);
        using var blank = new Mat(image.Rows, image.Cols, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        context.Update(blank);
        cache.SetFrameIndex(2);
        matcher.Process(context, 2);
        Assert.False(matcher.Set[0].Finished);
        var reliableEnd = matcher.Set[0].End().Index;
        for (var frame = 3; frame <= 4; frame++)
        {
            cache.SetFrameIndex(frame);
            matcher.Process(context, frame);
        }

        Assert.True(matcher.Set[0].Finished);
        Assert.Equal(reliableEnd, matcher.Set[0].End().Index);
        var maker = new SubtitleMaker(fixture.Info, manager, fixture.Config);
        var result = maker.Make(matcher.Set, [], [], new SubtitleExportInfo("test", "1", "done", "", "", ""),
            new ExportStyleConfig());
        Assert.Contains(body.Contains('\n') ? ",Line2," : ",Line1,", result.Events.ToString());
        Assert.DoesNotContain(",Character,", result.Events.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlankOpeningAcquiresFirstGlyphOnSkippedFrame(bool unnamed)
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk(unnamed ? "" : "A", "World", 0)],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var blank = new Mat(720, 1280, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        using var glyph = unnamed
            ? fixture.Frame(manager, "W", new Point(160, 555))
            : fixture.NamedFrame(manager, "W", 0);
        using var previous = new FrameMatchContext();
        using var current = new FrameMatchContext();
        previous.Update(blank);
        cache.SetFrameIndex(1);
        matcher.Process(previous, 1);
        current.Update(glyph);
        cache.SetFrameIndex(2);
        matcher.Process(current, 2, previous, 1);
        previous.Update(glyph);
        cache.SetFrameIndex(3);
        matcher.Process(previous, 3, current, 2);
        Assert.Equal(1, matcher.Set[0].Start().Index);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void NextFirstGlyphSurvivesLossConfirmationAndDiskResume(bool unnamed, bool recoverPrevious)
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk(unnamed ? "" : "A", "Hello", 0) { Shake = !unnamed }, new Talk(unnamed ? "" : "B", "World", 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        var resumedCache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var resumed = new DialogTemplateMatcher(fixture.Info, story, manager, resumedCache, fixture.Config);
        using var first = MakeFrame("Hel");
        using var next = MakeFrame("W");
        using var context = new FrameMatchContext();
        context.Update(first);
        for (var index = 1; index <= 4; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }
        context.Update(next);
        cache.SetFrameIndex(5);
        matcher.Process(context, 5);
        var checkpoint = DiskRoundtrip(matcher.SaveState());
        Assert.Single(checkpoint.PendingNextDialogFrames);
        Assert.Empty(matcher.Set[1].Frames);
        resumed.RestoreState(checkpoint);
        for (var index = 6; index <= 8; index++)
        {
            context.Update(recoverPrevious ? first : next);
            cache.SetFrameIndex(index);
            resumedCache.SetFrameIndex(index);
            matcher.Process(context, index);
            resumed.Process(context, index);
        }
        if (recoverPrevious)
        {
            Assert.False(matcher.Set[0].Finished);
            Assert.Empty(matcher.Set[1].Frames);
        }
        else
        {
            Assert.True(matcher.Set[0].Finished);
            Assert.Equal(3, matcher.Set[0].End().Index);
            Assert.Equal(4, matcher.Set[1].Start().Index);
            Assert.Equal(Enumerable.Range(4, 4), matcher.Set[1].Frames.Select(frame => frame.Index));
        }
        Assert.Empty(matcher.SaveState().PendingNextDialogFrames);
        Assert.Equal(JsonSerializer.Serialize(matcher.SaveState()), JsonSerializer.Serialize(resumed.SaveState()));

        Mat MakeFrame(string body) => unnamed
            ? fixture.Frame(manager, body, new Point(160, 555))
            : fixture.NamedFrame(manager, body, 0, body == "Hel" ? "A" : "B");
    }

    [Fact]
    public void ConsecutiveUnnamedDialoguesAdvanceWithoutSkipping()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("", "Hello", 0), new Talk("", "World", 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var first = fixture.Frame(manager, "Hel", new Point(160, 580));
        using var second = fixture.Frame(manager, "Wor", new Point(160, 580));
        using var context = new FrameMatchContext();
        for (var i = 0; i < 3; i++)
        {
            context.Update(first);
            cache.SetFrameIndex(i);
            matcher.Process(context, i);
        }

        for (var i = 3; i < 7; i++)
        {
            context.Update(second);
            cache.SetFrameIndex(i);
            matcher.Process(context, i);
        }

        Assert.True(matcher.Set[0].Finished);
        Assert.NotEmpty(matcher.Set[1].Frames);
        Assert.Empty(matcher.Diagnostics);
    }

    [Fact]
    public void TextOutsideDialogueAreaDoesNotAcquireUnnamedDialogue()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        { TalkData = [new Talk("", "Hello", 0)], Snippets = [new Snippet { Action = 1 }] },
            new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        using var matcher =
            new DialogTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        using var image = fixture.Frame(manager, "Hel", new Point(160, 100));
        using var context = new FrameMatchContext();
        context.Update(image);
        Assert.False(matcher.Process(context, 0));
        Assert.Empty(matcher.Set[0].Frames);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NamedTrackingRecoversShortLossAndRestoresPendingCheckpoint(bool shake, bool missingName)
    {
        using var fixture = new Fixture();
        var script = new GameScript
        {
            TalkData = [new Talk("A", "WXYZ", 0) { Shake = shake }],
            Snippets = [new Snippet { Action = 1 }]
        };
        var story = new Story(script, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var full = fixture.NamedFrame(manager, "WXY", 0);
        using var partial = missingName
            ? fixture.Frame(manager, "WXY", new Point(160, 555))
            : fixture.NamedFrame(manager, "WX", 2);
        using var context = new FrameMatchContext();
        context.Update(full);
        for (var frame = 1; frame <= 4; frame++)
        {
            cache.SetFrameIndex(frame);
            matcher.Process(context, frame);
        }

        Assert.Equal(3, matcher.SaveState().Status);
        var count = matcher.Set[0].Frames.Count;
        context.Update(partial);
        cache.SetFrameIndex(5);
        matcher.Process(context, 5);
        var checkpoint = DiskRoundtrip(matcher.SaveState());
        Assert.Equal(4, checkpoint.Status);
        Assert.Single(checkpoint.PendingTrackingFrames);
        Assert.Equal(count, matcher.Set[0].Frames.Count);
        using var resumed =
            new DialogTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        resumed.RestoreState(checkpoint);
        context.Update(full);
        cache.SetFrameIndex(6);
        matcher.Process(context, 6);
        resumed.Process(context, 6);
        Assert.Equal(3, matcher.SaveState().Status);
        Assert.Equal(count + (missingName ? 1 : 2), matcher.Set[0].Frames.Count);
        Assert.Equal(matcher.Set[0].Frames.Select(f => (f.Index, f.Point)),
            resumed.Set[0].Frames.Select(f => (f.Index, f.Point)));
        using var blank = new Mat(720, 1280, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        context.Update(partial);
        cache.SetFrameIndex(7);
        matcher.Process(context, 7);
        var lastReliable = matcher.Set[0].End().Index;
        context.Update(blank);
        cache.SetFrameIndex(8);
        matcher.Process(context, 8);
        if (shake)
        {
            Assert.False(matcher.Finished);
            cache.SetFrameIndex(9);
            matcher.Process(context, 9);
        }

        Assert.True(matcher.Finished);
        Assert.Empty(matcher.SaveState().PendingTrackingFrames);
        Assert.Equal(lastReliable, matcher.Set[0].End().Index);
        var checkpointFrames = matcher.SaveState(true).FrameSets[0].Frames;
        Assert.Same(checkpointFrames, matcher.SaveState(true).FrameSets[0].Frames);
        Assert.NotSame(checkpointFrames, matcher.SaveState().FrameSets[0].Frames);
    }

    [Fact]
    public void SameSpeakerAndPrefixDoNotKeepPreviousDialogueAliveIndefinitely()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", "iiW", 0), new Talk("A", "ii.", 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var first = fixture.NamedFrame(manager, "iiW", 0);
        using var next = fixture.NamedFrame(manager, "ii.", 0);
        using var context = new FrameMatchContext();
        context.Update(first);
        for (var frame = 1; frame <= 4; frame++)
        {
            cache.SetFrameIndex(frame);
            matcher.Process(context, frame);
        }

        Assert.Equal(3, matcher.SaveState().Status);
        context.Update(next);
        for (var frame = 5; frame <= 10; frame++)
        {
            cache.SetFrameIndex(frame);
            matcher.Process(context, frame);
        }

        Assert.True(matcher.Set[0].Finished);
        Assert.Equal(3, matcher.Set[0].End().Index);
        Assert.NotEmpty(matcher.Set[1].Frames);
        Assert.All(matcher.Set[1].Frames, frame => Assert.True(frame.Index >= 6));
        Assert.Equal(3, matcher.SaveState().Status);
        Assert.Empty(matcher.SaveState().PendingTrackingFrames);
    }

    [Theory]
    [InlineData("ABC", false)]
    [InlineData("ABCDEFGHIJKLM", false)]
    [InlineData("ABCDEFGHIJKLM", true)]
    public void SharedPrefixTransitionUsesDistinctiveTextAndSurvivesDiskRestore(string prefix, bool unnamed)
    {
        using var fixture = new Fixture();
        var speaker = unnamed ? "" : "A";
        var oldBody = prefix + "WWWW";
        var nextBody = prefix + "....";
        var story = new Story(new GameScript
        {
            TalkData = [new Talk(speaker, oldBody, 0), new Talk(speaker, nextBody, 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var oldFrame = unnamed
            ? fixture.Frame(manager, oldBody, new Point(160, 555))
            : fixture.NamedFrame(manager, oldBody, 0);
        using var newFrame = unnamed
            ? fixture.Frame(manager, nextBody, new Point(160, 555))
            : fixture.NamedFrame(manager, nextBody, 0);
        using var context = new FrameMatchContext();
        context.Update(oldFrame);
        for (var index = 1; index <= 12; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }

        Assert.False(matcher.Set[0].Finished);
        Assert.Empty(matcher.Set[1].Frames);
        using var restored =
            new DialogTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        restored.RestoreState(DiskRoundtrip(matcher.SaveState()));
        using var partial = unnamed
            ? fixture.Frame(manager, prefix, new Point(160, 555))
            : fixture.NamedFrame(manager, prefix, 0);
        context.Update(partial);
        for (var index = 13; index <= 18; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
            restored.Process(context, index);
        }

        Assert.False(matcher.Set[0].Finished);
        Assert.Empty(matcher.Set[1].Frames);
        context.Update(newFrame);
        for (var index = 19; index <= 30; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
            restored.Process(context, index);
        }

        Assert.True(matcher.Set[0].Finished);
        Assert.NotEmpty(matcher.Set[1].Frames);
        Assert.True(matcher.Set[0].End().Index < matcher.Set[1].Start().Index);
        Assert.Equal(JsonSerializer.Serialize(matcher.SaveState()),
            JsonSerializer.Serialize(restored.SaveState()));
    }

    [Theory]
    [InlineData("ABC", false)]
    [InlineData("ABCDEFGHIJKLM", false)]
    [InlineData("ABCDEFGHIJKLM", true)]
    public void SharedPrefixTypewriterResetAcquiresEachGlyphAndRestoresDuringAcquisition(string prefix, bool unnamed)
    {
        using var fixture = new Fixture();
        var speaker = unnamed ? "" : "A";
        var oldBody = prefix + "WWWW";
        var nextBody = prefix + "....";
        var story = new Story(new GameScript
        {
            TalkData = [new Talk(speaker, oldBody, 0), new Talk(speaker, nextBody, 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        var restoredCache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var restored = new DialogTemplateMatcher(fixture.Info, story, manager, restoredCache, fixture.Config);
        using var context = new FrameMatchContext();
        using var oldFrame = MakeFrame(oldBody);
        context.Update(oldFrame);
        for (var frame = 1; frame <= 12; frame++)
        {
            cache.SetFrameIndex(frame);
            matcher.Process(context, frame);
        }

        var previousEnd = matcher.Set[0].End().Index;
        var frameIndex = 12;
        for (var length = 1; length <= nextBody.Length; length++)
        {
            using var glyphFrame = MakeFrame(nextBody[..length]);
            context.Update(glyphFrame);
            for (var repeat = 0; repeat < 6; repeat++)
            {
                frameIndex++;
                cache.SetFrameIndex(frameIndex);
                matcher.Process(context, frameIndex);
                if (length > 2)
                {
                    restoredCache.SetFrameIndex(frameIndex);
                    restored.Process(context, frameIndex);
                }
            }

            if (length == 2) restored.RestoreState(DiskRoundtrip(matcher.SaveState()));
            if (length >= 3)
            {
                Assert.True(matcher.Set[0].Finished);
                Assert.NotEmpty(matcher.Set[1].Frames);
                Assert.Equal(previousEnd, matcher.Set[0].End().Index);
                // Process frame numbers are stored with FrameIndexOffset = -1.
                Assert.Equal(12, matcher.Set[1].Start().Index);
                Assert.True(matcher.Set[1].Start().Index > previousEnd);
            }
        }

        Assert.Equal(JsonSerializer.Serialize(matcher.SaveState()),
            JsonSerializer.Serialize(restored.SaveState()));

        Mat MakeFrame(string body)
        {
            return unnamed
                ? fixture.Frame(manager, body, new Point(160, 555))
                : fixture.NamedFrame(manager, body, 0);
        }
    }

    [Fact]
    public void LookaheadRejectsLastVisibleSharedPrefixButCanSkipTrulyMissingDialogue()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", "(...Old", 0), new Talk("A", "Missing", 0), new Talk("A", "(...New", 0)],
            Snippets = [new Snippet { Action = 1 }, new Snippet { Action = 1 }, new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        matcher.Set[0].Finished = true;
        var state = matcher.SaveState();
        matcher.RestoreState(state);
        using var oldFrame = fixture.NamedFrame(manager, "(...Old", 0);
        using var newFrame = fixture.NamedFrame(manager, "(...New", 0);
        using var context = new FrameMatchContext();
        context.Update(oldFrame);
        for (var index = 1; index <= 120; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }

        Assert.False(matcher.Set[1].Finished);
        Assert.Empty(matcher.Set[2].Frames);
        Assert.Empty(matcher.Diagnostics);
        CvInvoke.Rectangle(newFrame, new Rectangle(640, 504, 640, 216), new MCvScalar(80, 80, 80), -1);
        context.Update(newFrame);
        for (var index = 121; index <= 135; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }

        Assert.True(matcher.Set[1].Finished);
        Assert.NotEmpty(matcher.Set[2].Frames);
        Assert.All(matcher.Set[2].Frames, frame => Assert.True(frame.Index >= 120));
        Assert.Single(matcher.Diagnostics);
        Assert.Equal(1, matcher.Diagnostics[0].TargetIndex);
    }

    [Fact]
    public void StableUnnamedDialogueRecoversMissingAnchorWithoutInventingFrames()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("", "Hello", 0)],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var visible = fixture.Frame(manager, "Hel", new Point(160, 580));
        using var blank = new Mat(720, 1280, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        using var context = new FrameMatchContext();

        void Process(Mat frame, int index)
        {
            context.Update(frame);
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }

        for (var index = 1; index <= 4; index++) Process(visible, index);
        Assert.Equal(3, matcher.SaveState().Status);
        var count = matcher.Set[0].Frames.Count;
        Process(blank, 5);
        Assert.Equal(4, matcher.SaveState().Status);
        var checkpoint = DiskRoundtrip(matcher.SaveState());
        using var restored =
            new DialogTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        restored.RestoreState(checkpoint);
        Process(visible, 6);
        restored.Process(context, 6);
        Assert.Equal(count + 1, matcher.Set[0].Frames.Count);
        Assert.Equal(matcher.Set[0].Frames.Select(f => (f.Index, f.Point)),
            restored.Set[0].Frames.Select(f => (f.Index, f.Point)));
        var end = matcher.Set[0].End().Index;
        Process(blank, 7);
        Process(blank, 8);
        Process(blank, 9);
        Assert.True(matcher.Finished);
        Assert.Equal(end, matcher.Set[0].End().Index);
    }

    [Fact]
    public void BannerCheckpointReusesOnlyCompletedSnapshotsAndInvalidatesOnPublicCaptureAndRestore()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript(), new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        using var banner =
            new BannerTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        banner.Set.Add(new BannerBaseFrameSet(new BannerStoryEvent("Title", 0), fixture.Info.Fps));
        banner.Set.Add(new BannerBaseFrameSet(new BannerStoryEvent("Active", 1), fixture.Info.Fps));
        banner.RestoreState(new BannerMatcherStateDto
        {
            FrameSets =
            [
                new BannerFrameSetDto { Finished = true, Start = 1, End = 4 },
                new BannerFrameSetDto { Start = 8, End = 9 }
            ]
        });
        var first = banner.SaveState(true);
        banner.Set[1].SetFrameRange(8, 10);
        var next = banner.SaveState(true);
        Assert.Same(first.FrameSets[0], next.FrameSets[0]);
        Assert.NotSame(first.FrameSets[1], next.FrameSets[1]);
        Assert.Equal(9, first.FrameSets[1].End);
        Assert.Equal(10, next.FrameSets[1].End);
        banner.Set[0].SetFrameRange(2, 5);
        var full = banner.SaveState();
        Assert.NotSame(first.FrameSets[0], full.FrameSets[0]);
        Assert.Equal(5, full.FrameSets[0].End);
        var refreshed = banner.SaveState(true);
        Assert.NotSame(first.FrameSets[0], refreshed.FrameSets[0]);
        Assert.Equal(5, refreshed.FrameSets[0].End);
        banner.RestoreState(first);
        var restored = banner.SaveState(true);
        Assert.NotSame(refreshed.FrameSets[0], restored.FrameSets[0]);
        Assert.Equal(4, restored.FrameSets[0].End);
        Assert.Equal(4, first.FrameSets[0].End);
    }

    [Fact]
    public void BannerAndMarkerConfirmDisappearanceWithoutExtendingLastReliableFrame()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript(), new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        using var banner =
            new BannerTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        using var marker =
            new MarkerTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        banner.Set.Add(new BannerBaseFrameSet(new BannerStoryEvent("Title", 0), fixture.Info.Fps));
        marker.Set.Add(new MarkerBaseFrameSet(new MarkerStoryEvent("Place", 0), fixture.Info.Fps));
        banner.RestoreState(new BannerMatcherStateDto
        { Status = 1, FrameSets = [new BannerFrameSetDto { Start = 1, End = 4 }] });
        marker.RestoreState(new MarkerMatcherStateDto
        { Status = 2, FrameSets = [new MarkerFrameSetDto { Frames = [new FrameResultDto(4, 10, 20)] }] });
        using var blank = new Mat(720, 1280, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        using var context = new FrameMatchContext();
        context.Update(blank);
        banner.Process(context, 5);
        marker.Process(context, 5);
        Assert.False(banner.Finished);
        Assert.False(marker.Finished);
        Assert.Equal(5, banner.SaveState().PendingLossFrame);
        Assert.Equal(5, marker.SaveState().PendingLossFrame);
        banner.RestoreState(JsonSerializer.Deserialize<BannerMatcherStateDto>(
            JsonSerializer.Serialize(banner.SaveState()))!);
        marker.RestoreState(JsonSerializer.Deserialize<MarkerMatcherStateDto>(
            JsonSerializer.Serialize(marker.SaveState()))!);
        banner.Process(context, 7);
        marker.Process(context, 7);
        Assert.True(banner.Finished);
        Assert.True(marker.Finished);
        Assert.Equal(4, banner.Set[0].End().Index);
        Assert.Equal(4, marker.Set[0].End().Index);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentProbesConfirmFullTextAndResumeBothTracks(bool parallel)
    {
        Assert.True(IndependentEventProbe.IsDue(15, 30));
        Assert.False(IndependentEventProbe.IsDue(16, 30));
        using var fixture = new Fixture();
        var story = new Story(new GameScript(), new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        cache.Metrics.Enabled = true;
        using var banner = new BannerTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var marker = new MarkerTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var tracks = new ParallelTrackRecognition(banner, marker, parallel);
        banner.Set.Add(new BannerBaseFrameSet(new BannerStoryEvent("Title", 0), fixture.Info.Fps));
        marker.Set.Add(new MarkerBaseFrameSet(new MarkerStoryEvent("Place", 0), fixture.Info.Fps));
        using var image = new Mat(720, 1280, DepthType.Cv8U, 1);
        image.SetTo(new MCvScalar(12));
        var title = manager.GetMatchTemplate(TemplateUsage.BannerContent, "Title").GetScaledLayer(1, 1).Gray;
        var place = manager.GetMarkerMatchTemplate("Place").GetScaledLayer(1, 1).Gray;
        using (var roi = new Mat(image,
                   new Rectangle((1280 - title.Width) / 2, (720 - title.Height) / 2, title.Width, title.Height)))
        {
            title.CopyTo(roi);
        }

        using (var roi = new Mat(image, new Rectangle(10, 10, place.Width, place.Height)))
        {
            place.CopyTo(roi);
        }

        using var context = new FrameMatchContext();
        context.Update(image);
        Assert.True(banner.Probe(context));
        Assert.True(marker.Probe(context));
        Assert.True(banner.Set[0].IsEmpty());
        Assert.True(marker.Set[0].IsEmpty());
        cache.SetFrameIndex(30);
        tracks.Process(context, 30, null, -1, matchBannerNow: true, matchMarkerNow: true, probeDue: false);
        Assert.False(banner.Set[0].IsEmpty());
        Assert.False(marker.Set[0].IsEmpty());
        image.SetTo(new MCvScalar(12));
        context.Update(image);
        Assert.False(banner.Probe(context));
        Assert.False(marker.Probe(context));
        cache.SetFrameIndex(31);
        tracks.Process(context, 31, null, -1, matchBannerNow: true, matchMarkerNow: true, probeDue: false);
        Assert.True(banner.IsTracking);
        Assert.True(marker.IsTracking);
        Assert.Equal(31, banner.SaveState().PendingLossFrame);
        Assert.Equal(31, marker.SaveState().PendingLossFrame);
        banner.RestoreState(JsonSerializer.Deserialize<BannerMatcherStateDto>(
            JsonSerializer.Serialize(banner.SaveState()))!);
        marker.RestoreState(JsonSerializer.Deserialize<MarkerMatcherStateDto>(
            JsonSerializer.Serialize(marker.SaveState()))!);
        using (var roi = new Mat(image,
                   new Rectangle((1280 - title.Width) / 2, (720 - title.Height) / 2, title.Width, title.Height)))
        {
            title.CopyTo(roi);
        }

        using (var roi = new Mat(image, new Rectangle(10, 10, place.Width, place.Height)))
        {
            place.CopyTo(roi);
        }

        context.Update(image);
        cache.SetFrameIndex(32);
        tracks.Process(context, 32, null, -1, matchBannerNow: true, matchMarkerNow: true, probeDue: false);
        Assert.Null(banner.SaveState().PendingLossFrame);
        Assert.Null(marker.SaveState().PendingLossFrame);
        Assert.Equal(32, banner.Set[0].End().Index);
        Assert.Equal(31, marker.Set[0].End().Index);
        Assert.DoesNotContain(marker.Set[0].Frames, f => f.Index == 30);
        Assert.Equal(parallel ? 3 : 0, tracks.ParallelFrames);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AcquisitionLossRestoresOriginalStageInsteadOfRequiringThreeGlyphs(int stage)
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", "WXYZ", 0) { Shake = true }],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var partial = fixture.NamedFrame(manager, "WXYZ"[..stage], 0);
        using var blank = new Mat(720, 1280, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        using var context = new FrameMatchContext();
        context.Update(partial);
        for (var index = 1; index <= stage; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }

        Assert.Equal(stage, matcher.SaveState().Status);
        var count = matcher.Set[0].Frames.Count;
        context.Update(blank);
        cache.SetFrameIndex(stage + 1);
        matcher.Process(context, stage + 1);
        var checkpoint = DiskRoundtrip(matcher.SaveState());
        Assert.Equal(4, checkpoint.Status);
        Assert.Equal(stage, checkpoint.PendingResumeStatus);
        using var restored =
            new DialogTemplateMatcher(fixture.Info, story, manager, new TemplateMatchCachePool(), fixture.Config);
        restored.RestoreState(checkpoint);
        context.Update(partial);
        cache.SetFrameIndex(stage + 2);
        matcher.Process(context, stage + 2);
        restored.Process(context, stage + 2);
        Assert.Equal(stage, matcher.SaveState().Status);
        Assert.Equal(count + 1, matcher.Set[0].Frames.Count);
        Assert.Equal(matcher.Set[0].Frames.Select(f => (f.Index, f.Point)),
            restored.Set[0].Frames.Select(f => (f.Index, f.Point)));
        var end = matcher.Set[0].End().Index;
        context.Update(blank);
        for (var index = stage + 3; index <= stage + 5; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }

        Assert.True(matcher.Finished);
        Assert.Equal(end, matcher.Set[0].End().Index);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void FallbackAcquisitionLoss_RetriesSameDialogueAndRestoresPendingCandidate(int stage)
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", "WXYZ", 0) { Shake = true }],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        var resumedCache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var restored = new DialogTemplateMatcher(fixture.Info, story, manager, resumedCache, fixture.Config);
        matcher.RestoreState(new DialogMatcherStateDto
        {
            Status = 0,
            LastFailedIndex = 0,
            UseFallbackThreshold = true,
            LookaheadState = new LookaheadStateDto(0, 0),
            FrameSets = [new DialogFrameSetDto()]
        });
        using var first = fixture.WeakNamedFrame(manager);
        using var second = fixture.NamedFrame(manager, "WX", 0);
        using var full = fixture.NamedFrame(manager, "WXYZ", 0);
        using var blank = new Mat(720, 1280, DepthType.Cv8U, 3);
        blank.SetTo(new MCvScalar(0));
        using var context = new FrameMatchContext();
        context.Update(first);
        cache.SetFrameIndex(1);
        matcher.Process(context, 1);
        Assert.Equal(1, matcher.SaveState().AcquisitionCandidateStartFrame);
        Assert.True(matcher.Set[0].IsEmpty());
        if (stage == 2)
        {
            context.Update(second);
            cache.SetFrameIndex(2);
            matcher.Process(context, 2);
        }
        context.Update(blank);
        cache.SetFrameIndex(stage + 1);
        matcher.Process(context, stage + 1);
        var checkpoint = DiskRoundtrip(matcher.SaveState());
        Assert.Equal(4, checkpoint.Status);
        Assert.Equal(stage, checkpoint.PendingResumeStatus);
        Assert.Equal(stage - 1, checkpoint.AcquisitionCandidateFrames.Count);
        restored.RestoreState(checkpoint);
        for (var index = stage + 2; index <= stage + 3; index++) ProcessBoth(blank, index);
        Assert.False(matcher.Finished);
        Assert.Equal(0, matcher.LastNotProcessedIndex());
        Assert.True(matcher.Set[0].IsEmpty());
        Assert.Null(matcher.SaveState().AcquisitionCandidateStartFrame);
        Assert.Empty(matcher.SaveState().AcquisitionCandidateFrames);
        Assert.Equal(0, matcher.SaveState().LookaheadState!.FirstFailureFrame);
        for (var index = stage + 4; index <= stage + 6; index++) ProcessBoth(full, index);
        Assert.Equal(3, matcher.Set[0].Frames.Count);
        Assert.Equal(stage + 3, matcher.Set[0].StartIndex());
        for (var index = stage + 7; index <= stage + 9; index++) ProcessBoth(blank, index);
        Assert.True(matcher.Finished);
        Assert.Equal(stage + 5, matcher.Set[0].EndIndex());

        void ProcessBoth(Mat image, int index)
        {
            context.Update(image);
            cache.SetFrameIndex(index);
            resumedCache.SetFrameIndex(index);
            matcher.Process(context, index);
            restored.Process(context, index);
            Assert.Equal(JsonSerializer.Serialize(matcher.SaveState()), JsonSerializer.Serialize(restored.SaveState()));
        }
    }

    [Theory]
    [InlineData("W")]
    [InlineData("WX")]
    [InlineData("WXYZ")]
    public void FallbackCandidate_ConfirmsWithNormalEvidenceAndDoesNotExportWeakOpening(string body)
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", body, 0)],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        var resumedCache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        using var restored = new DialogTemplateMatcher(fixture.Info, story, manager, resumedCache, fixture.Config);
        matcher.RestoreState(new DialogMatcherStateDto
        {
            LastFailedIndex = 0,
            UseFallbackThreshold = true,
            FrameSets = [new DialogFrameSetDto()]
        });
        using var weak = fixture.WeakNamedFrame(manager);
        using var frame = fixture.NamedFrame(manager, body, 0);
        using var context = new FrameMatchContext();
        context.Update(frame);
        for (var index = 1; index <= 2; index++)
        {
            context.Update(index == 1 ? weak : frame);
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
        }
        Assert.True(matcher.Set[0].IsEmpty());
        var checkpoint = DiskRoundtrip(matcher.SaveState());
        Assert.Single(checkpoint.AcquisitionCandidateFrames);
        restored.RestoreState(checkpoint);
        cache.SetFrameIndex(3);
        resumedCache.SetFrameIndex(3);
        matcher.Process(context, 3);
        restored.Process(context, 3);
        Assert.Null(matcher.SaveState().AcquisitionCandidateStartFrame);
        Assert.Equal([1, 2], matcher.Set[0].Frames.Select(item => item.Index));
        Assert.Equal(JsonSerializer.Serialize(matcher.SaveState()), JsonSerializer.Serialize(restored.SaveState()));
    }

    [Fact]
    public void StrongOpeningDuringFallback_PreservesNormalFirstFrame()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", "WXYZ", 0)],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        matcher.RestoreState(new DialogMatcherStateDto
        {
            LastFailedIndex = 0,
            UseFallbackThreshold = true,
            FrameSets = [new DialogFrameSetDto()]
        });
        using var frame = fixture.NamedFrame(manager, "WXYZ", 0);
        using var context = new FrameMatchContext();
        context.Update(frame);
        for (var index = 1; index <= 3; index++)
        {
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
            Assert.Null(matcher.SaveState().AcquisitionCandidateStartFrame);
        }
        Assert.Equal([0, 1, 2], matcher.Set[0].Frames.Select(item => item.Index));
    }

    [Fact]
    public void FallbackCandidate_ExpiresWithoutExportingUnconfirmedFrames()
    {
        using var fixture = new Fixture();
        var story = new Story(new GameScript
        {
            TalkData = [new Talk("A", "WXYZ", 0)],
            Snippets = [new Snippet { Action = 1 }]
        }, new TranslationData(null));
        using var manager = new TemplateManager(fixture.Info.Resolution, fixture);
        var cache = new TemplateMatchCachePool();
        using var matcher = new DialogTemplateMatcher(fixture.Info, story, manager, cache, fixture.Config);
        matcher.RestoreState(new DialogMatcherStateDto
        {
            LastFailedIndex = 0,
            UseFallbackThreshold = true,
            FrameSets = [new DialogFrameSetDto()]
        });
        using var weak = fixture.WeakNamedFrame(manager);
        using var first = fixture.NamedFrame(manager, "W", 0);
        using var context = new FrameMatchContext();
        var limit = (int)Math.Ceiling(fixture.Info.Fps.Fps() * 2) + 1;
        for (var index = 1; index <= limit; index++)
        {
            context.Update(index == 1 ? weak : first);
            cache.SetFrameIndex(index);
            matcher.Process(context, index);
            Assert.True(matcher.Set[0].IsEmpty());
            Assert.False(matcher.Finished);
            Assert.True(matcher.SaveState().AcquisitionCandidateFrames.Count < limit);
        }
        Assert.Null(matcher.SaveState().AcquisitionCandidateStartFrame);
    }

    private static DialogMatcherStateDto DiskRoundtrip(DialogMatcherStateDto state)
    {
        var directory = Path.Combine(Path.GetTempPath(), "SekaiTools-matcher-disk-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "checkpoint.json");
        try
        {
            IncrementalProgressStore.Save(path,
                new ProcessingState { Dialog = state });
            var loaded = IncrementalProgressStore.Load(path).Dialog!;
            Assert.Equal(JsonSerializer.Serialize(state), JsonSerializer.Serialize(loaded));
            return loaded;
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void StandaloneBannerExportIncludesSharedStylesAndKeepsDocumentEvents()
    {
        using var fixture = new Fixture();
        var banner = new BannerBaseFrameSet(new BannerStoryEvent("Location", 0), fixture.Info.Fps);
        banner.SetFrameRange(20, 80);
        var info = new SubtitleExportInfo("test", "1", "done", "video", "script", "translation");
        var subtitle = SubtitleExporter.Make(fixture.Info, fixture.Config, fixture, info,
            [], [banner], [], new ExportStyleConfig { ExportScreenComment = false },
            new SubtitleStaffCredit("credits", 1.5, 1)).ToString();

        Assert.Contains("Style: Screen,", subtitle);
        Assert.Contains("Style: staff,", subtitle);
        Assert.Contains("Style: BannerText,", subtitle);
        Assert.DoesNotContain("Style: Line1,", subtitle);

        var events = subtitle.Split('\n')
            .Where(line => line.StartsWith("Dialogue:") || line.StartsWith("Comment:")).ToArray();
        Assert.Contains(",staff,", events[0]);
        Assert.Contains("credits", events[0]);
        Assert.Contains("程序：test", events[1]);
        Assert.Equal(3, events.Count(line => line.StartsWith("Comment:")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StandaloneExportUsesRegisteredTrackAndChecksStyleReferences(bool declareStyle)
    {
        using var fixture = new Fixture();
        var banner = new BannerBaseFrameSet(new BannerStoryEvent("Location", 0), fixture.Info.Fps);
        banner.SetFrameRange(20, 80);
        var info = new SubtitleExportInfo("test", "1", "done", "video", "script", "translation");
        var profile = new SubtitleGenerationProfile(Banner: new TestBannerGenerator(declareStyle),
            Document: new TestDocumentGenerator());
        string Export() => SubtitleExporter.Make(fixture.Info, fixture.Config, fixture, info,
            [], [banner], [], profile: profile).ToString();

        if (!declareStyle)
        {
            Assert.Contains("CustomBanner", Assert.Throws<InvalidOperationException>(() => Export()).Message);
            return;
        }

        var subtitle = Export();
        Assert.Contains("Style: CustomBanner,", subtitle);
        Assert.Contains("custom banner", subtitle);
        Assert.Contains("custom document", subtitle);
        Assert.DoesNotContain("Style: BannerText,", subtitle);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StandaloneExportAppliesRegisteredEffectToStableAndTrackedDialogue(bool shake)
    {
        using var fixture = new Fixture();
        var data = new DialogStoryEvent(0, "Hello", 0, "", false, shake);
        var dialog = new DialogBaseFrameSet(data, fixture.Info.Fps);
        dialog.Frames.Add(new DialogFrameResult(10, fixture.Info.Fps, new Point(150, 500)));
        dialog.Frames.Add(new DialogFrameResult(11, fixture.Info.Fps, new Point(152, 502)));
        var effect = new TestDialogEffect();
        var info = new SubtitleExportInfo("test", "1", "done", "", "", "");
        var options = new ExportStyleConfig();
        var baseline = SubtitleExporter.Make(fixture.Info, fixture.Config, fixture, info, [dialog], [], [], options);
        var replaced = SubtitleExporter.Make(fixture.Info, fixture.Config, fixture, info, [dialog], [], [], options,
            textEffect: effect);
        var events = replaced.Events.ToString();
        Assert.Contains(shake ? "sample:0:Hello" : "whole:Hello", events);
        Assert.DoesNotContain("sample:0:Hello", baseline.Events.ToString());
        Assert.DoesNotContain("whole:Hello", baseline.Events.ToString());
        Assert.Equal(shake ? 2 : 0, effect.Samples.Count);
        if (shake)
        {
            Assert.Equal(0, effect.Samples[0]);
            Assert.InRange(effect.Samples[1], 1, 1000);
        }
    }

    private sealed class TestDialogEffect : IDialogTextEffect
    {
        public int CharacterTime => 0;
        public List<int> Samples { get; } = [];
        public string Render(string body) => $"whole:{body}";

        public string RenderAt(string body, int elapsedMilliseconds)
        {
            Samples.Add(elapsedMilliseconds);
            return $"sample:{elapsedMilliseconds}:{body}";
        }
    }

    private sealed class TestDocumentGenerator : ISubtitleDocumentGenerator
    {
        public SubtitleDocumentOutput Generate(VideoInfo video, StyleFontConfig fonts,
            SubtitleExportInfo info, SubtitleStaffCredit? staffCredit)
        {
            var result = new SubtitleDocumentContent().Generate(video, fonts, info, staffCredit);
            return result with
            {
                Events = [.. result.Events, SekaiToolsSubtitles.SubStationAlpha.Event.Comment("custom document",
                    "0:00:00.00", "0:00:00.00", "Screen")]
            };
        }
    }

    private sealed class TestBannerGenerator(bool declareStyle) : ISubtitleTrackGenerator<BannerBaseFrameSet>
    {
        public SubtitleTrackOutput Generate(IReadOnlyList<BannerBaseFrameSet> track, VideoInfo video,
            StyleFontConfig fonts, ExportStyleConfig options)
        {
            var banner = Assert.Single(track);
            return new SubtitleTrackOutput(
                declareStyle ? [new SekaiToolsSubtitles.SubStationAlpha.Style("CustomBanner", "Arial", 20)] : [],
                [SekaiToolsSubtitles.SubStationAlpha.Event.Dialog("custom banner", banner.StartTime(),
                    banner.EndTime(), "CustomBanner")]);
        }
    }

    private sealed class Fixture : ITemplateResourceProvider, IDisposable
    {
        private readonly string _font = Path.GetTempFileName();
        private readonly string _video = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".avi");

        public Fixture()
        {
            using var stream = SKTypeface.Default.OpenStream();
            var bytes = new byte[stream.Length];
            stream.Read(bytes, bytes.Length);
            File.WriteAllBytes(_font, bytes);
            using (var writer = new VideoWriter(_video, VideoWriter.Fourcc('M', 'J', 'P', 'G'), 30, new Size(1280, 720),
                       true))
            using (var frame = new Mat(720, 1280, DepthType.Cv8U, 3))
            {
                Assert.True(writer.IsOpened);
                frame.SetTo(new MCvScalar(0));
                writer.Write(frame);
            }

            Info = new VideoInfo(_video);
            Config = new Config(_video, _font, "");
        }

        public VideoInfo Info { get; }
        public Config Config { get; }

        public void Dispose()
        {
            File.Delete(_video);
            File.Delete(_font);
        }

        public string GetVideoProcessResourcePath(string fileName)
        {
            return _font;
        }

        public Mat Frame(TemplateManager manager, string text, Point position)
        {
            var frame = new Mat(720, 1280, DepthType.Cv8U, 3);
            frame.SetTo(new MCvScalar(0));
            using var source = manager.CreateTemplate(TemplateUsage.DialogContent, text);
            using var bgr = new Mat();
            using var resized = new Mat();
            CvInvoke.Resize(source, resized, new Size(source.Width / 5, source.Height / 5));
            CvInvoke.CvtColor(resized, bgr, ColorConversion.Bgra2Bgr);
            using var roi = new Mat(frame, new Rectangle(position, bgr.Size));
            bgr.CopyTo(roi);
            return frame;
        }

        public Mat NamedFrame(TemplateManager manager, string body, int shift, string speaker = "A")
        {
            var frame = Frame(manager, body, new Point(160 + shift, 555 + shift));
            using var name = manager.CreateTemplate(TemplateUsage.DialogNameTag, speaker);
            using var resized = new Mat();
            using var bgr = new Mat();
            CvInvoke.Resize(name, resized, new Size(name.Width / 5, name.Height / 5));
            CvInvoke.CvtColor(resized, bgr, ColorConversion.Bgra2Bgr);
            using var roi = new Mat(frame, new Rectangle(new Point(160 + shift, 520 + shift), bgr.Size));
            bgr.CopyTo(roi);
            return frame;
        }

        public Mat WeakNamedFrame(TemplateManager manager)
        {
            using var original = NamedFrame(manager, "W", 0);
            using var context = new FrameMatchContext();
            var random = new Random(63);
            var noise = Enumerable.Range(0, 210 * 65).Select(_ => random.Next(256)).ToArray();
            var template = manager.GetMatchTemplate(TemplateUsage.DialogContent, "W");
            for (var step = 1; step <= 19; step++)
            {
                var frame = original.Clone();
                var strength = step / 20d;
                var row = new byte[210 * 3];
                for (var y = 0; y < 65; y++)
                {
                    var address = frame.DataPointer + (555 + y) * frame.Step + 140 * 3;
                    System.Runtime.InteropServices.Marshal.Copy(address, row, 0, row.Length);
                    for (var x = 0; x < 210; x++)
                        for (var channel = 0; channel < 3; channel++)
                            row[x * 3 + channel] = (byte)(row[x * 3 + channel] * (1 - strength) +
                                                         noise[y * 210 + x] * strength);
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, address, row.Length);
                }
                context.Update(frame);
                var offset = TemplateManager.GetFontSize(frame.Size);
                var region = new Rectangle(160 + (int)(-0.5f * offset), 520 + (int)offset,
                    (int)(5f * offset), (int)(2f * offset));
                var score = TemplateMatcher.MatchContent(context, region, template, new TemplateMatchCachePool(),
                    TemplateMatchCachePool.MatchUsage.DialogContent1, 0.56).MaxVal;
                if (score is > 0.57 and < 0.70) return frame;
                frame.Dispose();
            }
            throw new InvalidOperationException("Could not create a weak opening glyph");
        }
    }
}
