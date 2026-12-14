using System.ComponentModel;
using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsBase.Story.Translation;

namespace SekaiToolsWorkbench.ViewModel.Translate;

public class LineEffectModel : LineModel
{
    public LineEffectModel(BaseStoryEvent eBaseStoryEvent)
    {
        Content.Original = eBaseStoryEvent.BodyOriginal;
        Content.PreserveEmpty = eBaseStoryEvent.HasExplicitTranslation;
        Content.Translated = eBaseStoryEvent.BodyTranslated;
        Index = eBaseStoryEvent.Index;

        Content.PropertyChanged += OnContentPropertyChanged;
    }

    public TranslateItemModel Content
    {
        get => GetProperty(new TranslateItemModel());
        set => SetProperty(value);
    }

    public override string Result => string.IsNullOrWhiteSpace(Content.Translated)
        ? TranslationData.LegacyEmptyEffect
        : TranslationText.Normalize(Content.Translated).Replace("\n", "\\N");
    public bool ContentTranslateChangedEnabled { get; set; } = true;

    private void OnContentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 只有当 Translated 变化时才触发
        if (e.PropertyName is not (nameof(TranslateItemModel.Translated)
            or nameof(TranslateItemModel.PreserveEmpty))) return;
        NotifyContentState();
        // 更新父级的 Check, LineCount 等
        if (ContentTranslateChangedEnabled) ContentTranslateChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ContentTranslateChanged;
}
