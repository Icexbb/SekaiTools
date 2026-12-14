namespace SekaiToolsFetch.Item;

public static class StoryCatalogTime
{
    public static DateTimeOffset? LocalTime(long timestamp)
    {
        if (timestamp <= 0) return null;
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
