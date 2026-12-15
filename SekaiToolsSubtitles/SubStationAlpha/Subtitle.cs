using System.Text;

namespace SekaiToolsSubtitles.SubStationAlpha;

/// <summary>组合 ASS 各文档段，并将完整字幕序列化为 UTF-8 文本。</summary>
public class Subtitle(
    ScriptInfo scriptInfo,
    Garbage garbage,
    Styles styles,
    Events events)
{
    public Events Events => events;

    public override string ToString()
    {
        return $"{scriptInfo}\n\n{garbage}\n\n{styles}\n\n{events}\n";
    }

    public void Save(string path)
    {
        using var stream = File.Create(path);
        stream.Write(Encoding.UTF8.GetBytes(ToString()));
    }
}