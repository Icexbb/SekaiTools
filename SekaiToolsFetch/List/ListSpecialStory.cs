using Microsoft.Extensions.Logging;
using SekaiToolsFetch.Item;
using SekaiToolsBase;
using SekaiToolsBase.DataList;

namespace SekaiToolsFetch.List;

public class ListSpecialStory : BaseListStory
{
    public readonly Dictionary<string, SpecialStorySet> Data = new();

    private ListSpecialStory(Proxy? proxy = null)
    {
        SetProxy(proxy ?? Proxy.None);
        Load();
    }

    [CachePath("specialStories")]
    private static string CachePathSpecialStories =>
        Path.Combine(CacheDirectory, "specialStories.json");

    [SourcePath("specialStories")] private static string SourceSpecialStories => Fetcher.SourceList.SpecialStories;

    public static ListSpecialStory Instance { get; } = new();


    protected sealed override void Load()
    {
        Data.Clear();

        Directory.CreateDirectory(Path.GetDirectoryName(CachePathSpecialStories)!);
        if (!File.Exists(CachePathSpecialStories)) return;

        var stringSpecialStories = File.ReadAllText(CachePathSpecialStories);

        try
        {
            var specialStories = Utils.Deserialize<SpecialStory[]>(stringSpecialStories);
            if (specialStories == null) throw new Exception("Json parse error");
            GetData(specialStories);
        }
        catch (Exception e)
        {
            Logger.Log(
                $"{GetType().Name} Failed to load data. Clearing cache and retrying. Error: {e.Message}", LogLevel.Error
            );
            ClearCache();
        }
    }

    private void GetData(ICollection<SpecialStory> specialStory)
    {
        foreach (var special in specialStory)
        {
            var data = new SpecialStorySet(special);
            Data.Set(special.Title, data);
        }
    }
}