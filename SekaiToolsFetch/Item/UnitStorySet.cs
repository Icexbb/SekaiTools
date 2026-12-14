using SekaiToolsBase.DataList;

namespace SekaiToolsFetch.Item;

public class UnitStorySet
{
    public UnitStorySet(UnitStory unitStory)
    {
        UnitStory = unitStory;
        Chapters = unitStory.Chapters.Select(chapter => new Chapter(chapter)).ToArray();
    }

    public UnitStory UnitStory { get; set; }
    public string Name => Constants.UnitName[UnitStory.Unit];

    public Chapter[] Chapters { get; init; }

    public class Chapter
    {
        public Chapter(UnitChapter chapter)
        {
            Name = chapter.Title;
            AssetBundleName = chapter.AssetBundleName;
            Episodes = chapter.Episodes.Select(episode => new Episode(episode)).ToArray();
        }

        public string Name { get; }

        public string AssetBundleName { get; }

        public Episode[] Episodes { get; }

        public class Episode(UnitEpisode episode)
        {
            public string EpisodeNoLabel { get; } = episode.EpisodeNoLabel;
            public string Title { get; } = episode.Title;
            public string ScenarioId { get; } = episode.ScenarioId;
        }
    }
}