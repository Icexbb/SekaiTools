using SekaiToolsWorkbench.ViewModel;
using SekaiToolsFetch.Item;

namespace SekaiToolsGUI.ViewModel.Download;

public class ActionStoryTabModel : ViewModelBase
{
    public CharacterComboBoxItem[] Characters
    {
        get => GetProperty<CharacterComboBoxItem[]>([]);
        set => SetProperty(value);
    }

    public AreaFilterOption[] Areas
    {
        get => GetProperty<AreaFilterOption[]>([]);
        set => SetProperty(value);
    }

    public AreaStorySet[] EventStories
    {
        get => GetProperty<AreaStorySet[]>([]);
        set => SetProperty(value);
    }
}