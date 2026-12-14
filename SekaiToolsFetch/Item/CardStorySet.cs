using SekaiToolsBase.DataList;

namespace SekaiToolsFetch.Item;

public class CardStorySet(Card card, CardEpisode firstPart, CardEpisode secondPart) : ICloneable
{
    public Card Card { get; } = card;
    public DateTimeOffset? ReleaseTime => StoryCatalogTime.LocalTime(Card.ReleaseAt);
    public string ReleaseYearLabel => ReleaseTime is { } release ? $"{release.Year} 年" : "年份未知";
    public CardEpisode FirstPart { get; } = firstPart;
    public CardEpisode SecondPart { get; } = secondPart;

    public object Clone()
    {
        return new CardStorySet((Card)Card.Clone(), (CardEpisode)FirstPart.Clone(), (CardEpisode)SecondPart.Clone());
    }
}