using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsBase.Story.Translation;

namespace SekaiToolsBase.Story;

/// <summary>按剧本顺序合并原始事件与翻译，供编辑和字幕生成共享。</summary>
public class Story
{
    [Flags]
    public enum StoryEventType
    {
        Dialog = 0b001,
        Banner = 0b010,
        Marker = 0b100
    }

    public readonly BaseStoryEvent[] Events;
    public string ScenarioId { get; } = "";

    public Story()
    {
        Events = [];
    }

    public Story(GameScript.GameScript gameScript, TranslationData translationData)
    {
        ScenarioId = gameScript.ScenarioId;
        List<BaseStoryEvent> events = [];
        if (!gameScript.Empty())
        {
            int dialogCount = 0, effectCount = 0;
            int bannerCount = 0, markerCount = 0;
            foreach (var snippet in gameScript.Snippets)
                switch (snippet.Action)
                {
                    case 1:
                        {
                            if (dialogCount < gameScript.TalkData.Length)
                            {
                                var talkData = gameScript.TalkData[dialogCount];
                                var storyDialogEvent = new DialogStoryEvent(
                                    dialogCount,
                                    talkData.Body, talkData.GetCharacterId(),
                                    talkData.WindowDisplayName,
                                    talkData.WhenFinishCloseWindow == 1,
                                    talkData.Shake,
                                    events.Count
                                );
                                events.Add(storyDialogEvent);
                            }

                            dialogCount += 1;
                            break;
                        }
                    case 6:
                        {
                            if (effectCount >= gameScript.SpecialEffectData.Length)
                                break;

                            var seData = gameScript.SpecialEffectData[effectCount];
                            switch (seData.EffectType)
                            {
                                case 8:
                                    events.Add(new BannerStoryEvent(seData.StringVal, bannerCount, events.Count));
                                    bannerCount++;
                                    break;
                                case 18:
                                    events.Add(new MarkerStoryEvent(seData.StringVal, markerCount, events.Count));
                                    markerCount++;
                                    break;
                            }

                            effectCount += 1;
                            break;
                        }
                }
        }

        Events = events.ToArray();
        if (translationData.IsEmpty() && !translationData.IsV2) return;
        if (!translationData.IsApplicable(gameScript))
            throw new InvalidDataException($"翻译不适用于当前剧本：{translationData.GetMismatchReason(gameScript)}");
        var translations = translationData.ForScript(gameScript);
        var translationCount = translations.Count;
        for (var i = 0; i < Events.Length; i++)
        {
            Events[i].HasExplicitTranslation = translationData.IsV2;
            if (i >= translationCount)
            {
                // Translations exhausted, leave remaining events untranslated
            }
            else if (Events[i] is not DialogStoryEvent)
            {
                Events[i].BodyTranslated = translations[i].Body;
            }
            else
            {
                var dialog = (DialogStoryEvent)Events[i];
                var dt = translations[i] as DialogTranslate;
                if (dt != null)
                    dialog.SetTranslation(dt.Chara, dt.Body);
            }
        }
    }

    public static Story FromFile(string gameStoryDataPath, string translationDataPath = "")
    {
        GameScript.GameScript jsonData;
        try
        {
            jsonData = new GameScript.GameScript(gameStoryDataPath);
            if (jsonData.Snippets.Count(item => item.Action == 1) != jsonData.TalkData.Length ||
                jsonData.Snippets.Count(item => item.Action == 6) != jsonData.SpecialEffectData.Length)
                throw new InvalidDataException("事件顺序与对话或特效数量不一致");
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"无法读取剧本：{exception.Message}", exception);
        }

        TranslationData textData;
        try
        {
            textData = new TranslationData(string.IsNullOrEmpty(translationDataPath) ? null : translationDataPath);
            if (!string.IsNullOrEmpty(translationDataPath) && textData.IsEmpty())
                throw new InvalidDataException("翻译文件没有任何条目");
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"无法读取翻译：{exception.Message}", exception);
        }
        return new Story(jsonData, textData);
    }

    private int IndexInType(StoryEventType types, int index)
    {
        var i = 0;
        foreach (var e in Events)
        {
            if (types.HasFlag(StoryEventType.Dialog) && e.Type == "Dialog")
            {
                if (i == index) return i;
            }
            else if (types.HasFlag(StoryEventType.Banner) && e.Type == "Banner")
            {
                if (i == index) return i;
            }
            else if (types.HasFlag(StoryEventType.Marker) && e.Type == "Marker")
            {
                if (i == index) return i;
            }

            i += 1;
        }

        return -1;
    }

    public BaseStoryEvent[] GetTypes(StoryEventType types)
    {
        var result = new List<BaseStoryEvent>();
        foreach (var @event in Events)
            if (types.HasFlag(StoryEventType.Dialog) && @event.Type == "Dialog") result.Add(@event);
            else if (types.HasFlag(StoryEventType.Banner) && @event.Type == "Banner") result.Add(@event);
            else if (types.HasFlag(StoryEventType.Marker) && @event.Type == "Marker") result.Add(@event);

        return result.ToArray();
    }

    public DialogStoryEvent[] Dialogs()
    {
        var result = new List<DialogStoryEvent>();
        foreach (var v in Events)
            if (v is DialogStoryEvent @event)
                result.Add(@event);

        return result.ToArray();
    }

    public BannerStoryEvent[] Banners()
    {
        var result = new List<BannerStoryEvent>();
        foreach (var v in Events)
            if (v is BannerStoryEvent @event)
                result.Add(@event);

        return result.ToArray();
    }

    public MarkerStoryEvent[] Markers()
    {
        var result = new List<MarkerStoryEvent>();
        foreach (var v in Events)
            if (v is MarkerStoryEvent @event)
                result.Add(@event);

        return result.ToArray();
    }

    public BaseStoryEvent[] Effects()
    {
        var result = new List<BaseStoryEvent>();
        foreach (var v in Events)
            switch (v)
            {
                case BannerStoryEvent banner:
                    result.Add(banner);
                    break;
                case MarkerStoryEvent marker:
                    result.Add(marker);
                    break;
            }

        return result.ToArray();
    }

    public static Story Empty()
    {
        return new Story();
    }
}
