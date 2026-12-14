using SekaiToolsBase.DataList;

namespace SekaiToolsFetch.Item;

public class EventStorySet(EventStory es, GameEvent ge, int index, int[]? bannerGameCharacterIds = null) : ICloneable
{
    public readonly int[] BannerGameCharacterIds = bannerGameCharacterIds ?? [];
    public readonly EventStory EventStory = es;
    public readonly GameEvent GameEvent = ge;
    public readonly int Index = index;
    public const int GroupSize = 50;
    public int GroupStart => Index > 0 ? (Index - 1) / GroupSize * GroupSize + 1 : 0;

    public object Clone()
    {
        return new EventStorySet((EventStory)EventStory.Clone(), (GameEvent)GameEvent.Clone(), Index,
            BannerGameCharacterIds.ToArray());
    }
}