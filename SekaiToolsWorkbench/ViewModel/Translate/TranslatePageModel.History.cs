using System.IO;
using SekaiToolsBase.GameScript;
using SekaiToolsBase.Story;
using SekaiToolsBase.Story.StoryEvent;
using SekaiToolsBase.Story.Translation;
using Change = SekaiToolsBase.Story.Translation.TranslationEditHistory<SekaiToolsWorkbench.ViewModel.Translate.TranslatePageModel.EditValue>.Change;

namespace SekaiToolsWorkbench.ViewModel.Translate;

public partial class TranslatePageModel
{
    private readonly TranslationEditHistory<EditValue> _history = new();
    private TranslateItemModel? _editingItem;
    private bool _restoringHistory;
    private EditValue[] _savedValues = [];

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    public GameScript? DraftScript => _loadedScript;

    public EditValue[] SavedValues => _savedValues.ToArray();

    public bool HasLoadedTranslation => EditableItems().Any(item => item.LoadedText != null);

    public string[]? LoadedTranslationValues => HasLoadedTranslation
        ? EditableItems().Select(item => item.LoadedText ?? string.Empty).ToArray()
        : null;

    private void SetLoadedTranslation(string[]? values)
    {
        var items = EditableItems().ToArray();
        if (values != null && values.Length != items.Length)
            throw new InvalidDataException("载入译文基准条目数量与剧本不匹配。");
        for (var index = 0; index < items.Length; index++) items[index].LoadedText = values?[index];
        OnPropertyChanged(nameof(HasLoadedTranslation));
    }


    public void BeginTextEdit(TranslateItemModel item)
    {
        if (!ReferenceEquals(_editingItem, item)) BreakEditGroup();
        _editingItem = item;
    }

    public void EndTextEdit()
    {
        BreakEditGroup();
        _editingItem = null;
    }

    public void BreakEditGroup()
    {
        _history.BreakGroup();
    }

    public event EventHandler? ContentChanged;

    private IEnumerable<TranslateItemModel> EditableItems()
    {
        return Events.SelectMany(line => line switch
        {
            LineDialogModel dialog => new[] { dialog.Character, dialog.Content },
            LineEffectModel effect => new[] { effect.Content },
            _ => Array.Empty<TranslateItemModel>()
        });
    }

    public EditValue[] ReadValues()
    {
        return EditableItems().Select(item => new EditValue(item.Translated, item.PreserveEmpty)).ToArray();
    }

    private void ResetHistory()
    {
        EndTextEdit();
        _history.Reset(ReadValues());
        NotifyHistory();
    }

    private void OnDialogContentChanged(object? sender, EventArgs e)
    {
        RecordEdit();
    }

    private void RecordEdit()
    {
        if (_restoringHistory || !_history.Record(ReadValues(), _editingItem != null, Environment.TickCount64))
            return;
        FinishEdit();
        LastEditFeedback = string.Empty;
    }

    public void Undo()
    {
        if (!_history.Undo(changes => ApplyChanges(changes, false))) return;
        FinishEdit();
        LastEditFeedback = "已撤销上一步修改。";
    }

    public void Redo()
    {
        if (!_history.Redo(changes => ApplyChanges(changes, true))) return;
        FinishEdit();
        LastEditFeedback = "已重做上一步修改。";
    }

    private EditValue[] ApplyChanges(Change[] changes, bool forward)
    {
        var items = EditableItems().ToArray();
        _restoringHistory = true;
        foreach (var line in Events.OfType<LineDialogModel>()) line.RestoringText = true;
        try
        {
            foreach (var change in changes)
            {
                var value = forward ? change.After : change.Before;
                items[change.Index].PreserveEmpty = value.PreserveEmpty;
                items[change.Index].Translated = value.Text;
            }
        }
        finally
        {
            foreach (var line in Events.OfType<LineDialogModel>()) line.RestoringText = false;
            _restoringHistory = false;
        }

        return ReadValues();
    }

    private void FinishEdit()
    {
        IsDirty = !ReadValues().SequenceEqual(_savedValues);
        MarkDraftPending();
        NotifyProgress();
        NotifyHistory();
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void RestoreDraft(GameScript script, string scriptPath, string translationPath, EditValue[] values,
        EditValue[] savedValues, bool useV2 = true,
        bool autoFormat = true, int activeSequenceNumber = 0, bool syncMatchingContent = true,
        bool syncMatchingSpeakers = true, string[]? loadedTranslationValues = null)
    {
        var expectedCount = new Story(script, new TranslationData(null))
            .Events.Sum(item => item is DialogStoryEvent ? 2 : 1);
        if (values.Length != expectedCount || savedValues.Length != expectedCount ||
            (loadedTranslationValues is { Length: > 0 } && loadedTranslationValues.Length != expectedCount))
            throw new InvalidDataException("翻译草稿条目数量与剧本不匹配。");
        AutoFormat = autoFormat;
        LoadScript(script, scriptPath);
        SyncMatchingContent = syncMatchingContent;
        SyncMatchingSpeakers = syncMatchingSpeakers;
        var before = ReadValues();
        ApplyChanges(values.Select((value, index) => new Change(index, before[index], value)).ToArray(), true);
        TranslationPath = translationPath;
        ExportUsesV2 = useV2;
        ActiveSequenceNumber = Math.Clamp(activeSequenceNumber, 0, Events.Length);
        _savedValues = savedValues;
        SetLoadedTranslation(loadedTranslationValues is { Length: 0 } ? null : loadedTranslationValues ??
            (string.IsNullOrEmpty(translationPath) ? null : savedValues.Select(value => value.Text).ToArray()));
        ResetHistory();
        FinishEdit();
    }

    public sealed record EditValue(string Text, bool PreserveEmpty);
}