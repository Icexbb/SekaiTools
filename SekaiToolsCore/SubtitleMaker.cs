using System.Drawing;
using SekaiToolsBase;
using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsSubtitles.SubStationAlpha;
using SekaiToolsSubtitles.SubStationAlpha.AssDraw;
using SekaiToolsSubtitles.SubStationAlpha.Tag;
using SekaiToolsSubtitles.SubStationAlpha.Tag.Modded;
using SekaiToolsBase.Utils;
using SekaiToolsCore.Match.TemplateMatcher;
using SekaiToolsCore.Process.Config;
using SekaiToolsCore.Process.FrameSet;
using SekaiToolsCore.Process.Model;
using SekaiToolsCore.Utils;
using SubtitleEvent = SekaiToolsSubtitles.SubStationAlpha.Event;

namespace SekaiToolsCore;

public class SubtitleMaker(VideoInfo videoInfo, TemplateManager templateManager, Config config,
    IDialogTextEffect? textEffect = null, SubtitleGenerationProfile? profile = null)
{
    private readonly List<Style> _styles = [];

    private Point _nameTagPosition = new(0, 0);
    private ExportStyleConfig _outputOptions;
    private StyleFontConfig StyleFontConfig { get; } = config.StyleFontConfig;
    private IDialogTextEffect TextEffect { get; } = textEffect ?? new TypewriterEffect(config.TyperSetting);

    public Subtitle Make(
        List<DialogBaseFrameSet> dialogList,
        List<BannerBaseFrameSet> bannerList,
        List<MarkerBaseFrameSet> markerList,
        SubtitleExportInfo exportInfo, ExportStyleConfig? exportStyleConfig = null,
        SubtitleStaffCredit? staffCredit = null)
    {
        Logger.Log($"开始生成字幕: 对话={dialogList.Count}, 横幅={bannerList.Count}, 标记={markerList.Count}");
        _styles.Clear();
        _nameTagPosition = Point.Empty;
        var events = new List<SubtitleEvent>();
        var document = (profile?.Document ?? new SubtitleDocumentContent())
            .Generate(videoInfo, StyleFontConfig, exportInfo, staffCredit);
        _outputOptions = exportStyleConfig ?? config.ExportStyleConfig;

        if (dialogList.Count != 0)
        {
            if (profile?.Dialog is { } dialogGenerator)
                AddTrack(dialogGenerator.Generate(dialogList, videoInfo, StyleFontConfig, _outputOptions));
            else
            {
                // 优先使用未抖动的真实名字栏；无名台词的正文匹配仅用于时序和相对位移。
                var namedReferences = dialogList.Where(set =>
                    !set.IsEmpty() && !string.IsNullOrWhiteSpace(set.Data.CharacterOriginal)).ToList();
                var layoutReference = namedReferences.FirstOrDefault(set => !set.IsJitter)
                                      ?? namedReferences.FirstOrDefault() ?? dialogList[0];
                _nameTagPosition = layoutReference.Start().Point;
                _styles.AddRange(MakeDialogStyles());
                events.AddRange(MakeDialogEvents(dialogList));
            }
        }

        _styles.AddRange(document.Styles);

        if (bannerList.Count != 0)
        {
            if (profile?.Banner is { } bannerGenerator)
                AddTrack(bannerGenerator.Generate(bannerList, videoInfo, StyleFontConfig, _outputOptions));
            else
            {
                _styles.AddRange(MakeBannerStyles());
                events.AddRange(MakeBannerEvents(bannerList));
            }
        }

        if (markerList.Count != 0)
        {
            if (profile?.Marker is { } markerGenerator)
                AddTrack(markerGenerator.Generate(markerList, videoInfo, StyleFontConfig, _outputOptions));
            else
            {
                _styles.AddRange(MakeMarkerStyles());
                events.AddRange(MakeMarkerEvents(markerList));
            }
        }

        var outputOptions = exportStyleConfig ?? config.ExportStyleConfig;
        if (!outputOptions.ExportLine1) events.RemoveAll(e => e.Style == "Line1");
        if (!outputOptions.ExportLine2) events.RemoveAll(e => e.Style == "Line2");
        if (!outputOptions.ExportLine3) events.RemoveAll(e => e.Style == "Line3");
        if (!outputOptions.ExportBannerMask) events.RemoveAll(e => e.Style == "BannerMask");
        if (!outputOptions.ExportBannerText) events.RemoveAll(e => e.Style == "BannerText");
        if (!outputOptions.ExportMarkerMask) events.RemoveAll(e => e.Style == "MarkerMask");
        if (!outputOptions.ExportMarkerText) events.RemoveAll(e => e.Style == "MarkerText");
        if (!outputOptions.ExportScreenComment) events.RemoveAll(e => e.Style == "Screen");

        events.InsertRange(0, document.Events);
        if (profile != null)
        {
            var definedStyles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var style in _styles)
                if (!definedStyles.Add(style.Name))
                    throw new InvalidOperationException($"字幕样式重复：{style.Name}");
            foreach (var subtitleEvent in events)
                if (!definedStyles.Contains(subtitleEvent.Style))
                    throw new InvalidOperationException($"字幕事件引用了未定义样式：{subtitleEvent.Style}");
        }
        Logger.Log($"字幕生成完成: 样式={_styles.Count}, 事件={events.Count}");

        return new Subtitle(
            document.ScriptInfo,
            document.Garbage,
            new Styles(_styles.ToArray()),
            new Events(events.ToArray())
        );

        void AddTrack(SubtitleTrackOutput output)
        {
            _styles.AddRange(output.Styles);
            events.AddRange(output.Events);
        }
    }

    #region Dialog

    private int GetNameTagWidth(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        return templateManager.GetMatchTemplate(TemplateUsage.DialogNameTag, name).Size.Width;
    }

    private Point GetCharacterAnchor(DialogBaseFrameSet set, Point point)
    {
        return string.IsNullOrWhiteSpace(set.Data.CharacterOriginal)
            ? _nameTagPosition + new Size(point.X - set.Start().Point.X, point.Y - set.Start().Point.Y)
            : point;
    }

    private List<Style> MakeDialogStyles()
    {
        var fontsize = SubtitleDocumentContent.GetDialogFontSize(videoInfo.Resolution);

        var outlineSize = (int)Math.Ceiling(fontsize / 15.0);
        var marginV = _nameTagPosition.Y + (int)(fontsize * 2.3);
        var marginH = _nameTagPosition.X + (int)(fontsize * 0.4);

        var charaFontsize = (int)(fontsize * 0.9);
        var charaOutlineSize = (int)Math.Ceiling(charaFontsize / 15.0);


        var white = new AlphaColor(0, 255, 255, 255);
        var outlineColor = new AlphaColor(50, 73, 71, 102);
        var result = new List<Style>
        {
            new("Line1", StyleFontConfig.DialogFontFamily, fontsize,
                white, outlineColour: outlineColor,
                outline: outlineSize, shadow: 0, alignment: 7, marginL: marginH, marginR: marginH, marginV: marginV),

            new("Line2", StyleFontConfig.DialogFontFamily, fontsize,
                white, outlineColour: outlineColor,
                outline: outlineSize, shadow: 0, alignment: 7, marginL: marginH, marginR: marginH,
                marginV: marginV + (int)(fontsize * 1.01)),

            new("Line3", StyleFontConfig.DialogFontFamily, fontsize,
                white, outlineColour: outlineColor,
                outline: outlineSize, shadow: 0, alignment: 7, marginL: marginH, marginR: marginH,
                marginV: marginV + (int)(fontsize * 1.01 * 2)),

            new("Character", StyleFontConfig.DialogFontFamily, charaFontsize,
                white, outlineColour: outlineColor,
                outline: charaOutlineSize, shadow: 0, alignment: 7)
        };

        return result;
    }

    private List<SubtitleEvent> MakeDialogEvents(List<DialogBaseFrameSet> dialogList)
    {
        var result = new List<SubtitleEvent>();

        var dialogIndex = 0;
        foreach (var set in dialogList)
        {
            dialogIndex++;
            var dialogEvents = new List<SubtitleEvent>();
            var dialogMarker = $"-----  {dialogIndex:000}  -----";
            var timingIssues = DialogTimingCheck.GetIssues(set, TextEffect.CharacterTime);
            var eventTimingWarning = set.SeparatorEnabled || timingIssues.Count == 0
                ? string.Empty
                : $"  [问题：{timingIssues[0].Warning}，请手动排查]";
            dialogEvents.Add(SubtitleEvent.Comment($"{dialogMarker}  Start{eventTimingWarning}",
                set.StartTime(), set.EndTime(), "Screen"));

            if (set.SeparatorEnabled)
            {
                var items = SeparateDialogSet(set);
                dialogEvents.Add(SubtitleEvent.Comment($"{dialogMarker}  Line 1 ↓{GetLineTimingWarning("第一行")}",
                    set.StartTime(), set.EndTime(), "Screen"));

                dialogEvents.AddRange(GenerateDialogEvent(items[0]));

                dialogEvents.Add(SubtitleEvent.Comment($"{dialogMarker}  Line 2 ↓{GetLineTimingWarning("第二行")}",
                    set.StartTime(), set.EndTime(), "Screen"));

                dialogEvents.AddRange(GenerateDialogEvent(items[1]));
            }
            else
            {
                if (set.Data.BodyTranslated.LineCount() == 3)
                    set.Data.SetTranslationContent(set.Data.BodyTranslated.TrimAll());
                dialogEvents.AddRange(GenerateDialogEvent(set));
            }

            if (dialogEvents.Count > 3)
            {
                dialogEvents.Add(SubtitleEvent.Comment($"{dialogMarker}  Debug ↓",
                    set.StartTime(), set.EndTime(), "Screen"));
                var t = GenerateNoneJitterDialogEvents(set)
                    .Select(item => item.ToComment()).ToList();
                dialogEvents.AddRange(t);
            }

            dialogEvents.Add(SubtitleEvent.Comment($"{dialogMarker}  End",
                set.StartTime(), set.EndTime(), "Screen"));

            var sameCharacter = string.Equals(set.Data.FinalCharacter, set.Data.CharacterOriginal,
                StringComparison.Ordinal);
            var exportCharacter =
                sameCharacter ? _outputOptions.ExportUnchangedCharacter : _outputOptions.ExportCharacter;
            if (!exportCharacter) dialogEvents.RemoveAll(item => item.Style == "Character");
            result.AddRange(dialogEvents);

            string GetLineTimingWarning(string lineName)
            {
                var issue = timingIssues.FirstOrDefault(x => x.LineName == lineName);
                return issue == null ? string.Empty : $"  [问题：{issue.Warning}，请手动排查]";
            }
        }

        return result;


        List<DialogBaseFrameSet> SeparateDialogSet(DialogBaseFrameSet dialogBaseFrameSet)
        {
            var frameCount = dialogBaseFrameSet.Frames.Count;
            var sepCount = dialogBaseFrameSet.Separate.SeparateFrame - dialogBaseFrameSet.StartIndex();
            if (sepCount <= 0 || sepCount >= frameCount)
                sepCount = frameCount / 2;

            var sepSet1 = new DialogBaseFrameSet((DialogStoryEvent)dialogBaseFrameSet.Data.Clone(), videoInfo.Fps);
            var sepSet2 = new DialogBaseFrameSet((DialogStoryEvent)dialogBaseFrameSet.Data.Clone(), videoInfo.Fps);

            sepSet1.Frames.AddRange(dialogBaseFrameSet.Frames[..sepCount]);
            sepSet2.Frames.AddRange(dialogBaseFrameSet.Frames[sepCount..]);

            var content = dialogBaseFrameSet.Data.FinalContent.TrimAll();
            var contentIdx = dialogBaseFrameSet.Separate.SeparatorContentIndex;
            if (contentIdx <= 0 || contentIdx >= content.Length)
                contentIdx = content.Length / 2;
            sepSet1.Data.BodyTranslated = content[..contentIdx];
            sepSet2.Data.BodyTranslated = content[contentIdx..];

            return [sepSet1, sepSet2];
        }

        IEnumerable<SubtitleEvent> GenerateDialogEvent(DialogBaseFrameSet set)
        {
            var subtitleEventItems = new List<SubtitleEvent>();
            subtitleEventItems.AddRange(set.IsJitter
                ? GenerateJitterDialogEvents(set)
                : GenerateNoneJitterDialogEvents(set));
            return subtitleEventItems;
        }

        IEnumerable<SubtitleEvent> GenerateNoneJitterDialogEvents(DialogBaseFrameSet dialogBaseFrameSet)
        {
            var content = dialogBaseFrameSet.Data.FinalContent;
            var characterName = dialogBaseFrameSet.Data.FinalCharacter;
            var originLineCount = dialogBaseFrameSet.Data.BodyOriginal.Split("\n").Length;
            var styleName = "Line" + originLineCount;

            var startTime = dialogBaseFrameSet.StartTime();
            var endTime = dialogBaseFrameSet.EndTime();

            var body = TextEffect.Render(content);

            var dialogItem = SubtitleEvent.Dialog(body, startTime, endTime, styleName);

            if (string.IsNullOrWhiteSpace(characterName)) return [dialogItem];

            var characterItemPosition =
                GetCharacterAnchor(dialogBaseFrameSet, dialogBaseFrameSet.Start().Point) +
                new Size(GetNameTagWidth(dialogBaseFrameSet.Data.CharacterOriginal) + 10, 0);
            var characterItemPositionTag = $@"{{\pos({characterItemPosition.X},{characterItemPosition.Y})}}";
            var characterItem = SubtitleEvent.Dialog(
                characterItemPositionTag + characterName, startTime, endTime, "Character");
            // if (characterName == "") characterItem = characterItem.ToComment();

            return [characterItem, dialogItem];
        }

        IEnumerable<SubtitleEvent> GenerateJitterDialogEvents(DialogBaseFrameSet dialogBaseFrameSet)
        {
            var content = dialogBaseFrameSet.Data.FinalContent;
            var characterName = dialogBaseFrameSet.Data.FinalCharacter;
            var originLineCount = dialogBaseFrameSet.Data.BodyOriginal.Split("\n").Length;

            var styleName = "Line" + originLineCount;
            var style = _styles.Find(s => s.Name == styleName) ?? _styles[0];

            var constPosition = dialogBaseFrameSet.Start().Point;
            var lastPosition = new Point(0, 0);
            var dialogEvents = new List<SubtitleEvent>();
            var characterEvents = new List<SubtitleEvent>();
            foreach (var frame in dialogBaseFrameSet.Frames)
            {
                var x = style.MarginL;
                var y = style.MarginV;
                x += frame.Point.X - constPosition.X;
                y += frame.Point.Y - constPosition.Y;
                var body = @$"{{\pos({x},{y})}}"
                           + TextEffect.RenderAt(content,
                               (int)(1000 / videoInfo.Fps.Fps() * (frame.Index - dialogBaseFrameSet.StartIndex())));

                if (dialogEvents.Count > 0 && lastPosition.X == x && lastPosition.Y == y &&
                    body == dialogEvents[^1].Text)
                    dialogEvents[^1].End = frame.EndTime();
                else
                    dialogEvents.Add(SubtitleEvent.Dialog(body, frame.StartTime(), frame.EndTime(), styleName));

                if (string.IsNullOrWhiteSpace(characterName))
                {
                    lastPosition = new Point(x, y);
                    continue;
                }

                if (characterEvents.Count > 0 && lastPosition.X == x && lastPosition.Y == y &&
                    body == characterEvents[^1].Text)
                {
                    characterEvents[^1].End = frame.EndTime();
                }
                else
                {
                    var offset = GetNameTagWidth(dialogBaseFrameSet.Data.CharacterOriginal);
                    var position = GetCharacterAnchor(dialogBaseFrameSet, frame.Point) + new Size(offset + 10, 0);
                    var tag = $@"{{\pos({position.X},{position.Y})}}";

                    var characterItem = SubtitleEvent.Dialog(
                        tag + characterName, frame.StartTime(), frame.EndTime(), "Character");
                    // if (characterName == "") characterItem = characterItem.ToComment();
                    characterEvents.Add(characterItem);
                }

                lastPosition = new Point(x, y);
            }

            var returnVal = new List<SubtitleEvent>();
            returnVal.AddRange(dialogEvents);
            returnVal.AddRange(characterEvents);
            return returnVal;
        }
    }

    #endregion

    #region Banner

    private List<SubtitleEvent> MakeBannerEvents(List<BannerBaseFrameSet> bannerList)
    {
        var result = new List<SubtitleEvent>();
        var count = 0;
        foreach (var set in bannerList)
        {
            count++;

            var events = new List<SubtitleEvent>();
            var markerString = $"-----  {count:000}  -----";
            events.Add(SubtitleEvent.Comment($"{markerString}  Start", set.StartTime(), set.EndTime(), "Screen"));
            events.AddRange(GenerateBannerEvent(set));
            events.Add(SubtitleEvent.Comment($"{markerString}  End", set.StartTime(), set.EndTime(), "Screen"));
            result.AddRange(events);
        }

        return result;

        IEnumerable<SubtitleEvent> GenerateBannerEvent(BannerBaseFrameSet set)
        {
            var offset = TemplateManager.GetFontSize(videoInfo.Resolution);
            var center = videoInfo.Resolution.Center();
            center.Y += (int)(offset * 2.5);
            center.Y = center.Y / 20 * 20;
            var content = set.Data.FinalContent;
            var startTime = set.StartTime();
            var endTime = set.EndTime();

            var maskFade = Tags.Fade(set.Data.TotalIndex == 0 ? 300 : 100, 200);
            var maskBlur = maskFade + Tags.Blur(30) + Tags.Anchor(7) + Tags.Paint(1);

            var body = maskFade + Tags.Anchor(5) + Tags.FontSize(offset) +
                       Tags.Move(center.X - offset / 3, center.Y, center.X, center.Y, 0, 200) + content;

            var contentItem = SubtitleEvent.Dialog(body, set.TextStartTime(), set.TextEndTime(), "BannerText");

            var cRec = UtilFunc.FromCenter(center,
                new Size(offset * 12 / 20 * 20, (int)(offset * 1.4) / 20 * 20));
            var mRec = UtilFunc.FromCenter(center,
                new Size(offset * 12 / 20 * 20, (int)(offset * 2.0) / 20 * 20));
            var mask = AssDraw.Rectangle(mRec).ToString();
            var clipLeft = (
                    Tags.Clip(0, cRec.Y, cRec.X, cRec.Y + cRec.Height) +
                    Tags.Transformation(
                        0, 200, Tags.Clip(0, cRec.Y, cRec.X + cRec.Width, cRec.Y + cRec.Height)))
                .ToString();

            var clipRight = (
                    Tags.Clip(cRec.X, cRec.Y, videoInfo.Resolution.Width, cRec.Y + cRec.Height) +
                    Tags.Transformation(0, 200,
                        Tags.Clip(cRec.X + cRec.Width, cRec.Y,
                            videoInfo.Resolution.Width, cRec.Y + cRec.Height)))
                .ToString();


            var shift = ModdedTags.LeadingHorizontal(offset * 5) +
                        Tags.Transformation(0, 200, ModdedTags.LeadingHorizontal(0));


            var maskItem1 =
                SubtitleEvent.Dialog(maskBlur + clipLeft + mask, startTime, endTime, "BannerMask");
            var maskItem2 =
                SubtitleEvent.Dialog(maskBlur + clipRight + shift + mask, startTime, endTime, "BannerMask");

            return [maskItem1, maskItem2, contentItem];
        }
    }

    private List<Style> MakeBannerStyles()
    {
        var result = new List<Style>();
        var fontsize = SubtitleDocumentContent.GetDialogFontSize(videoInfo.Resolution);


        var whiteColor = new AlphaColor(0, 255, 255, 255);
        var outlineColor = new AlphaColor(30, 95, 92, 123);
        result.Add(new Style("BannerMask", StyleFontConfig.BannerFontFamily, fontsize, outlineColor,
            outlineColour: outlineColor,
            outline: 0, shadow: 0, alignment: 7));
        result.Add(new Style("BannerText", StyleFontConfig.BannerFontFamily, fontsize, whiteColor,
            outlineColour: outlineColor,
            outline: 0, shadow: 0, alignment: 7));
        return result;
    }

    #endregion

    #region Marker

    private List<SubtitleEvent> MakeMarkerEvents(List<MarkerBaseFrameSet> markerList)
    {
        List<SubtitleEvent> result = [];
        var count = 0;
        foreach (var set in markerList)
        {
            count++;

            var events = new List<SubtitleEvent>();
            var markerString = $"-----  {count:000}  -----";
            events.Add(SubtitleEvent.Comment($"{markerString}  Start", set.StartTime(), set.EndTime(), "Screen"));
            events.AddRange(GenerateMarkerEvent(set));
            events.Add(SubtitleEvent.Comment($"{markerString}  End", set.StartTime(), set.EndTime(), "Screen"));
            result.AddRange(events);
        }

        return result;

        List<SubtitleEvent> GenerateMarkerEvent(MarkerBaseFrameSet baseFrameSet)
        {
            List<SubtitleEvent> markerEventText = [];
            List<SubtitleEvent> markerEventMask = [];
            var content = baseFrameSet.Data.FinalContent;
            var contentLength = (content.Length + content.Count(c => c > 127)) / 2;

            foreach (var frame in baseFrameSet.Frames)
            {
                var startTime = frame.StartTime();
                var endTime = frame.EndTime();
                var position = frame.Point;
                var fs = _styles.First(style => style.Name == "MarkerText").Fontsize;
                var tagText = new Tags(Tags.Position(position.X, position.Y + (int)(fs * 1.6)));

                var tagMaskTl = new Point(0, position.Y + (int)(fs * 1.6));
                var tagMask = new Tags(
                    Tags.Bord(0), Tags.Blur(50), Tags.Clip(
                        tagMaskTl, tagMaskTl + new Size((int)(fs * contentLength * 2.0), (int)(fs * 1.05))),
                    Tags.Paint(1)
                );
                var mask = AssDraw.Rectangle(
                    new Rectangle(new Point(-50, 0), new Size(100 + fs * contentLength + position.X, fs * 4))
                ).ToString();


                var maskText = tagMask + mask;
                var bodyText = tagText + content;
                if (markerEventMask.Count > 0 && markerEventText.Count > 0)
                    if (markerEventMask[^1].Text == maskText && markerEventText[^1].Text == bodyText)
                    {
                        markerEventMask[^1].End = endTime;
                        markerEventText[^1].End = endTime;
                        continue;
                    }

                markerEventMask.Add(
                    SubtitleEvent.Dialog(maskText, startTime, endTime, "MarkerMask"));
                markerEventText.Add(
                    SubtitleEvent.Dialog(bodyText, startTime, endTime, "MarkerText"));
            }

            return [.. markerEventMask, .. markerEventText];
        }
    }

    private List<Style> MakeMarkerStyles()
    {
        var result = new List<Style>();
        var fontsize = SubtitleDocumentContent.GetDialogFontSize(videoInfo.Resolution);

        var whiteColor = new AlphaColor(0, 255, 255, 255);
        var outlineColor = new AlphaColor(30, 95, 92, 123);
        result.Add(new Style("MarkerMask", StyleFontConfig.MarkerFontFamily, fontsize, outlineColor,
            outlineColour: outlineColor,
            outline: 0, shadow: 0, alignment: 7));
        result.Add(new Style("MarkerText", StyleFontConfig.MarkerFontFamily, fontsize, whiteColor,
            outlineColour: outlineColor,
            outline: 0, shadow: 0, alignment: 7));
        return result;
    }

    #endregion
}
