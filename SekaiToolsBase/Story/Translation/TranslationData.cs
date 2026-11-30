using System.Text;

namespace SekaiToolsBase.Story.Translation;

public class TranslationData
{
    public const string LegacyEmptyEffect = "#@empty-effect";

    public readonly List<Translation> Translations = [];
    private readonly List<TranslationFormatV2.Entry> _entries = [];

    public TranslationData(string? filePath)
    {
        if (filePath is null) return;
        if (!File.Exists(filePath)) throw new Exception("File not found");

        var fileStrings = File.ReadAllLines(filePath, Encoding.UTF8).ToList();
        if (fileStrings.Any(line => new[] { "@version", "@scenario:", "@dialog:", "@banner:", "@marker:" }
                .Any(prefix => line.StartsWith(prefix, StringComparison.Ordinal))))
        {
            IsV2 = true;
            var parsed = TranslationFormatV2.Parse(fileStrings.ToArray());
            ScenarioId = parsed.Scenario;
            _entries = parsed.Entries;
            Translations.AddRange(_entries.Select(entry => entry.Value));
            return;
        }

        fileStrings = fileStrings.Where(l => l.Trim().Length > 0)
            .Where(l => !l.StartsWith('#') || l.TrimEnd() == LegacyEmptyEffect).Select(l => l.Trim())
            .ToList();
        fileStrings.ForEach(line =>
        {
            if (line == LegacyEmptyEffect)
            {
                Translations.Add(new EffectTranslate(string.Empty));
                return;
            }

            if (!line.Contains('：'))
            {
                Translations.Add(new EffectTranslate(line.Replace("\\N", "\n")));
                return;
            }

            var parts = line.Split('：', 2);
            Translations.Add(new DialogTranslate(parts[0], parts[1].Replace("…", "...").Replace("\\N", "\n")));
        });
    }

    public bool IsV2 { get; }
    public string? ScenarioId { get; }

    public bool IsEmpty()
    {
        return Translations.Count == 0;
    }

    private int DialogCount()
    {
        return Translations.Count(translation => translation is DialogTranslate);
    }

    private int EffectCount()
    {
        return Translations.Count(translation => translation is EffectTranslate);
    }

    public bool IsApplicable(GameScript.GameScript gameScript)
    {
        if (IsV2)
        {
            ValidateV2(gameScript);
            return true;
        }

        return GetMismatchReason(gameScript) == null;
    }

    public string? GetMismatchReason(GameScript.GameScript gameScript)
    {
        if (IsV2)
        {
            try
            {
                ValidateV2(gameScript);
            }
            catch (FormatException exception)
            {
                return exception.Message;
            }

            return null;
        }

        if (gameScript.Empty() || IsEmpty()) return null;
        var reasons = new List<string>();
        if (DialogCount() != gameScript.TalkData.Length)
            reasons.Add($"对话数量不匹配：剧本需要 {gameScript.TalkData.Length} 条，翻译包含 {DialogCount()} 条。");
        if (EffectCount() != gameScript.SpecialEffectData.Length)
            reasons.Add($"特效数量不匹配：剧本需要 {gameScript.SpecialEffectData.Length} 条，翻译包含 {EffectCount()} 条。");
        if (reasons.Count > 0) return string.Join("\n", reasons);
        for (var i = 0; i < gameScript.Snippets.Length; i++)
        {
            if (i >= Translations.Count) return $"翻译缺少第 {i + 1} 个条目。";
            switch (gameScript.Snippets[i].Action)
            {
                case 1:
                    if (Translations[i] is not DialogTranslate) return $"第 {i + 1} 个条目类型不匹配：剧本需要对话，翻译为特效。";
                    break;
                case 6:
                    if (Translations[i] is not EffectTranslate) return $"第 {i + 1} 个条目类型不匹配：剧本需要特效，翻译为对话。";
                    break;
            }
        }

        return null;
    }

    public IReadOnlyList<Translation> ForScript(GameScript.GameScript script)
    {
        if (!IsV2) return Translations;
        ValidateV2(script);
        var lookup = _entries.ToDictionary(e => (e.Type, e.Number), e => e.Value);
        return TranslationFormatV2.Keys(script).Select(key => lookup[key]).ToArray();
    }

    private void ValidateV2(GameScript.GameScript script)
    {
        if (string.IsNullOrWhiteSpace(script.ScenarioId) || ScenarioId != script.ScenarioId)
            throw new FormatException($"翻译剧本标识 {ScenarioId} 与剧本 {script.ScenarioId} 不一致或剧本缺少 ScenarioId");
        var expected = TranslationFormatV2.Keys(script).ToHashSet();
        foreach (var entry in _entries)
            if (!expected.Remove((entry.Type, entry.Number)))
                throw new FormatException($"翻译文件第 {entry.Line} 行：未知编号或类型不匹配 {entry.Type}:{entry.Number}");
        if (expected.Count > 0)
            throw new FormatException("翻译缺少条目：" + string.Join("、", expected.Select(k => $"{k.Type}:{k.Number:D3}")));
    }
}
