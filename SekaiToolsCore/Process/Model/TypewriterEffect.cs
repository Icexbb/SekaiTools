using System.Text;
using SekaiToolsBase.Utils;
using SekaiToolsCore.Process.Config;

namespace SekaiToolsCore.Process.Model;

public interface IDialogTextEffect
{
    int CharacterTime { get; }

    string Render(string body);

    string RenderAt(string body, int elapsedMilliseconds);
}

internal sealed class TypewriterEffect(TypewriterSetting settings) : IDialogTextEffect
{
    public int CharacterTime => settings.CharTime;

    private static Queue<char> FormatDialogBodyArr(string body)
    {
        var bodyCopy = body
            .Replace("…", "...")
            .Replace("... ...", "......")
            .Replace("\\N", "\n").Replace("\\n", "\n");
        var lineCount = bodyCopy.Count(t => t == '\n');
        if (lineCount == 2) bodyCopy = bodyCopy.Replace("\n", "");
        var queue = new Queue<char>();
        foreach (var c in bodyCopy) queue.Enqueue(c);
        return queue;
    }

    public string Render(string body)
    {
        var queue = FormatDialogBodyArr(body);
        var fadeTime = settings.FadeTime;
        var charTime = settings.CharTime;
        if (queue.Count == 0) return string.Empty;
        if (fadeTime <= 0 && charTime <= 0)
            return string.Join("", queue);

        var sb = new StringBuilder();
        sb.Append(queue.Dequeue());

        var nextStart = 0;
        foreach (var s in queue)
        {
            var ft = fadeTime / (char.IsAscii(s) ? 2 : 1);
            var ct = charTime / (char.IsAscii(s) ? 2 : 1);

            var start = nextStart + (s == '\n' ? 300 : 0);
            var alphaTag = $@"{{\alphaFF\t({start},{start + ft},1,\alpha0)}}";
            sb.Append(alphaTag);
            sb.Append(s == '\n' ? "\\N" : s);
            nextStart = start + ct;
        }

        return sb.ToString();
    }

    public string RenderAt(string body, int elapsedMilliseconds)
    {
        var queue = FormatDialogBodyArr(body);
        var fadeTime = settings.FadeTime;
        var charTime = settings.CharTime;
        if (queue.Count == 0) return string.Empty;
        if (fadeTime <= 0 && charTime <= 0)
            return string.Join("", queue);

        var charTimeEnd = 0;
        var sb = new StringBuilder();
        sb.Append(queue.Dequeue());
        while (queue.Count != 0)
        {
            var s = queue.Dequeue();
            var ft = fadeTime / (char.IsAscii(s) ? 2 : 1);
            var ct = charTime / (char.IsAscii(s) ? 2 : 1);

            charTimeEnd += ct;
            charTimeEnd += s == '\n' ? 300 : 0;

            int alphaPercent;
            if (elapsedMilliseconds <= charTimeEnd - ft)
                alphaPercent = 100;
            else if (elapsedMilliseconds < charTimeEnd && ft > 0)
                alphaPercent = (charTimeEnd - elapsedMilliseconds) * 100 / ft;
            else
                alphaPercent = 0;

            var alphaTag = $@"{{\alpha{Convert.ToString((int)(255 * alphaPercent / 100.0), 16).ToUpper()}}}";
            if (alphaPercent != 0) sb.Append(alphaTag);
            sb.Append(s == '\n' ? "\\N" : s);
            if (alphaPercent == 100) break;
        }

        foreach (var s in queue) sb.Append(s == '\n' ? "\\N" : s);

        return sb.ToString();
    }
}
