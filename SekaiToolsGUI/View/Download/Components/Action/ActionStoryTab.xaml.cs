using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SekaiToolsFetch;
using SekaiToolsFetch.Item;
using SekaiToolsFetch.List;
using SekaiToolsFetch.Source;
using SekaiToolsGUI.Interface;
using SekaiToolsGUI.ViewModel.Download;
using SekaiToolsGUI.ViewModel.Setting;
using SekaiToolsWorkbench.ViewModel.Download;

namespace SekaiToolsGUI.View.Download.Components.Action;

public partial class ActionStoryTab : UserControl, IRefreshable
{
    private int _currentDirection = 1;
    private bool _updatingFilterValues;

    public ActionStoryTab()
    {
        DataContext ??= new ActionStoryTabModel();
        InitializeComponent();
        InitializeCharacterComboBox();
    }

    private ActionStoryTabModel ViewModel => (ActionStoryTabModel)DataContext;
    private ListActionStory ActionStory => ListActionStory.Instance;

    private ActionStoryFilterMode FilterMode => ModeBox == null
        ? ActionStoryFilterMode.All
        : ModeBox.SelectedIndex switch
        {
            1 => ActionStoryFilterMode.ReleaseActivity,
            2 => ActionStoryFilterMode.AdditionActivity,
            3 => ActionStoryFilterMode.Type,
            4 => ActionStoryFilterMode.Batch,
            5 => ActionStoryFilterMode.ArchiveDate,
            6 => ActionStoryFilterMode.ArchiveYear,
            _ => ActionStoryFilterMode.All
        };


    public async Task Refresh(IProgress<ListRefreshProgress>? progress = null)
    {
        ActionStory.SetSource(GetSourceType());
        ActionStory.SetProxy(SettingPageModel.Instance.GetProxy());
        await ActionStory.Refresh(progress);
        InitializeAreas();
        InitializeFilterValues();
        RefreshItems();
    }

    private SourceData GetSourceType()
    {
        var parent = Parent;
        while (parent != null && parent is not DownloadPage) parent = VisualTreeHelper.GetParent(parent);

        return (parent as DownloadPage)?.GetSourceType() ?? throw new NullReferenceException();
    }


    private void ActionStoryTab_OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeAreas();
        InitializeFilterValues();
        if (CharacterComboBox.SelectedIndex < 0) CharacterComboBox.SelectedIndex = 0;
        RefreshItems();
    }

    public void InitializeAreas()
    {
        var selectedId = (BoxType.SelectedItem as AreaFilterOption)?.Id;
        ViewModel.Areas =
        [
            new AreaFilterOption(null, "全部地点"),
            .. ActionStory.Areas.Select(area => new AreaFilterOption(area.Id, area.AreaName))
        ];
        BoxType.SelectedItem = ViewModel.Areas.FirstOrDefault(area => area.Id == selectedId) ?? ViewModel.Areas[0];
        RefreshItems();
    }

    private void InitializeCharacterComboBox()
    {
        var characters = CharacterFilterOptions.CreateItems();
        ViewModel.Characters = characters;
        var groupedView = CollectionViewSource.GetDefaultView(characters);
        groupedView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CharacterComboBoxItem.GroupName)));
        CharacterComboBox.ItemsSource = groupedView;
        CharacterComboBox.SelectedIndex = 0;
    }

    private void CharacterComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshItems();
    }

    private void Filter_OnSelected(object sender, SelectionChangedEventArgs e)
    {
        RefreshItems();
    }

    private void ButtonSort_OnClick(object sender, RoutedEventArgs e)
    {
        ButtonSort.RenderTransform = new ScaleTransform(-1, _currentDirection);
        _currentDirection *= -1;
        RefreshItems();
    }

    private void Mode_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        InitializeFilterValues(false);
        RefreshItems();
    }

    private void Value_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingFilterValues) RefreshItems();
    }

    private void InitializeFilterValues(bool preserveSelection = true)
    {
        if (ValueBox == null || FilterHint == null) return;
        var previous = preserveSelection ? (ValueBox.SelectedItem as ActionFilterOption)?.Value : null;
        var data = ActionStory.Data;
        var values = FilterMode switch
        {
            ActionStoryFilterMode.ReleaseActivity => data.Select(story => story.ReleaseActivity)
                .OfType<ActionStoryActivity>()
                .DistinctBy(activity => activity.Id).OrderByDescending(activity => activity.Number)
                .Select(activity => new ActionFilterOption(activity.Id.ToString(), activity.DisplayName))
                .Append(new ActionFilterOption("unknown", "无活动关联／未归类")),
            ActionStoryFilterMode.AdditionActivity => data.Select(story => story.AdditionActivity)
                .OfType<ActionStoryActivity>()
                .DistinctBy(activity => activity.Id).OrderByDescending(activity => activity.Number)
                .Select(activity => new ActionFilterOption(activity.Id.ToString(), activity.DisplayName + " · 推断"))
                .Append(new ActionFilterOption("unknown", "初始／特殊批次／未归类")),
            ActionStoryFilterMode.Type => data.DistinctBy(story => story.ActionSet.ActionSetType)
                .OrderBy(story => story.ActionSet.ActionSetType)
                .Select(story => new ActionFilterOption(story.ActionSet.ActionSetType, story.TypeName)),
            ActionStoryFilterMode.Batch => data.DistinctBy(story => story.BatchKey)
                .OrderByDescending(story => story.BatchKey)
                .Select(story => new ActionFilterOption(story.BatchKey, story.BatchName)),
            ActionStoryFilterMode.ArchiveYear => data.Select(story => story.ArchiveYear).OfType<string>()
                .Distinct().OrderDescending().Select(year => new ActionFilterOption(year, year + " 年"))
                .Append(new ActionFilterOption("unknown", "年份未知")),
            ActionStoryFilterMode.ArchiveDate => data.Select(story => story.ArchiveDate).OfType<string>()
                .Distinct().OrderDescending().Select(date => new ActionFilterOption(date, date))
                .Append(new ActionFilterOption("unknown", "未设置归档日期")),
            _ => []
        };
        var options = new[] { new ActionFilterOption(null, "全部") }.Concat(values).ToArray();
        _updatingFilterValues = true;
        try
        {
            ValueBox.ItemsSource = options;
            ValueBox.SelectedItem = options.FirstOrDefault(option => option.Value == previous) ?? options[0];
            ValueBox.Visibility = FilterMode == ActionStoryFilterMode.All ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _updatingFilterValues = false;
        }

        FilterHint.Text = FilterMode switch
        {
            ActionStoryFilterMode.AdditionActivity => "追加活动按对话 ID 和已知解锁活动推断，可能与实际追加批次不同；特殊批次请使用“更新批次”。",
            ActionStoryFilterMode.ReleaseActivity => "按剧情章节解锁条件关联活动；期数按有剧情的活动顺序排列。",
            ActionStoryFilterMode.Batch => "每月、愚人节及周年按剧本命名归类，未知命名保留在“其他更新／未归类”。",
            ActionStoryFilterMode.ArchiveYear or ActionStoryFilterMode.ArchiveDate => "归档日期按 UTC+9 显示，不代表首次追加日期；原始数据可能含默认占位日期。",
            _ => "所有筛选条件取交集；ID 范围留空表示不限。"
        };
        if (!ActionStory.ActivityMetadataAvailable)
            FilterHint.Text += " 活动数据未就绪或不可用，可刷新列表重试；基础筛选仍可使用。";
    }
}

partial class ActionStoryTab
{
    private ActionStoryIdIndex IdIndex => IdIndexBox?.SelectedIndex == 1
        ? ActionStoryIdIndex.TalkId
        : ActionStoryIdIndex.Id;

    private void RefreshItems()
    {
        if (MinimumIdBox == null || MaximumIdBox == null || ResultText == null || AddFilteredButton == null) return;
        if (AdvancedSummary != null)
            AdvancedSummary.Text = FilterMode != ActionStoryFilterMode.All || MinimumIdBox.Text.Length > 0 ||
                                   MaximumIdBox.Text.Length > 0
                ? "更多筛选（已启用）"
                : "更多筛选：活动、批次与编号";
        var validMinimum = TryReadId(MinimumIdBox.Text, out var minimum, out var minimumSpecial);
        var validMaximum = TryReadId(MaximumIdBox.Text, out var maximum, out var maximumSpecial);
        var valid = validMinimum && validMaximum;
        valid = valid && (!minimum.HasValue || !maximum.HasValue || minimumSpecial == maximumSpecial);
        valid = valid && (!minimum.HasValue || !maximum.HasValue || minimum <= maximum);
        if (!valid)
        {
            ViewModel.EventStories = [];
            ResultText.Text = IdIndex == ActionStoryIdIndex.TalkId
                ? "请输入正整数 TalkId（可带 S 前缀），范围两端须同类且起始编号不大于结束编号"
                : "请输入正整数 ID，且起始 ID 不大于结束 ID";
            AddFilteredButton.IsEnabled = false;
            ResultsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var filter = new ActionStoryFilter((BoxType.SelectedItem as AreaFilterOption)?.Id,
            (CharacterComboBox.SelectedItem as CharacterComboBoxItem)?.Value ?? 0, minimum, maximum,
            FilterMode, (ValueBox?.SelectedItem as ActionFilterOption)?.Value, IdIndex,
            minimum.HasValue ? minimumSpecial : maximumSpecial);
        var data = ActionStory.Data.Where(filter.Matches)
            .Where(story =>
                StoryDownloadCandidates.Action(story, DownloadPageModel.Instance.CurrentSource).Matches(_query));
        ViewModel.EventStories = (_currentDirection == 1
            ? data.OrderBy(filter.GetSortKey).ThenBy(item => item.ActionSet.Id)
            : data.OrderByDescending(filter.GetSortKey).ThenByDescending(item => item.ActionSet.Id)).ToArray();
        ResultText.Text = $"符合条件：{ViewModel.EventStories.Length} 条 · 按 {IdIndex} 索引";
        AddFilteredButton.IsEnabled = ViewModel.EventStories.Length > 0;
        ResultsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool TryReadId(string text, out int? value, out bool special)
    {
        value = null;
        special = false;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!ActionStoryFilter.TryParseTalkId(text, out var id, out special) ||
            (IdIndex == ActionStoryIdIndex.Id && special)) return false;
        value = id;
        return true;
    }

    private void IdIndex_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshItems();
    }

    private void IdRange_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshItems();
    }

    private void AddFiltered_OnClick(object sender, RoutedEventArgs e)
    {
        DependencyObject? parent = this;
        while (parent != null && parent is not DownloadPage) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not DownloadPage page) return;
        var source = page.GetSourceType();
        page.AddTasks(ViewModel.EventStories.Select(story => StoryDownloadCandidates.Action(story, source)));
    }
}
