using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SekaiToolsFetch.List;
using SekaiToolsFetch.Source;
using SekaiToolsGUI.Interface;
using SekaiToolsGUI.ViewModel.Download;
using SekaiToolsGUI.ViewModel.Setting;

namespace SekaiToolsGUI.View.Download.Components.Special;

public partial class SpecialStoryTab : UserControl, IRefreshable
{
    public SpecialStoryTab()
    {
        InitializeComponent();
    }

    private ListSpecialStory ListSpecialStory => ListSpecialStory.Instance;

    public async Task Refresh(IProgress<ListRefreshProgress>? progress = null)
    {
        SpecialStoryTypeSelector.IsEnabled = StartYearSelector.IsEnabled = false;
        try
        {
            ListSpecialStory.SetSource(GetSourceType());
            ListSpecialStory.SetProxy(SettingPageModel.Instance.GetProxy());
            await ListSpecialStory.Refresh(progress);
            RefreshCombo();
        }
        finally
        {
            SpecialStoryTypeSelector.IsEnabled = StartYearSelector.IsEnabled = true;
        }
    }


    private sealed record StoryOption(string Title, DateTimeOffset? Start)
    {
        public int? Year => Start?.Year;
        public string StartLabel => Start is { } time
            ? "开始 " + time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "开始时间未知";
    }

    private sealed record YearOption(int? Year, string Label)
    {
        public override string ToString() => Label;
    }

    private StoryOption[] _stories = [];
    private static readonly YearOption AllYears = new(null, "全部年份");

    private void RefreshCombo()
    {
        var previousYear = StartYearSelector.SelectedItem as YearOption;
        var previousStory = SpecialStoryTypeSelector.SelectedValue as string;
        _stories = ListSpecialStory.Data.Keys
            .Select(title => new StoryOption(title,
                SekaiToolsFetch.Item.StoryCatalogTime.LocalTime(ListSpecialStory.Data[title].SpecialStory.StartAt)))
            .OrderByDescending(option => option.Start)
            .ToArray();
        var years = new[] { AllYears }.Concat(_stories.Select(story => story.Year).Distinct()
            .Select(year => year.HasValue ? new YearOption(year, $"{year} 年") : new YearOption(null, "年份未知")))
            .ToArray();
        StartYearSelector.ItemsSource = years;
        StartYearSelector.SelectedItem = years.Contains(previousYear) ? previousYear : AllYears;
        UpdateStoryOptions(previousStory);
    }

    private void UpdateStoryOptions(string? preferred)
    {
        if (StartYearSelector.SelectedItem is not YearOption year) return;
        var options = year == AllYears ? _stories : _stories.Where(story => story.Year == year.Year).ToArray();
        SpecialStoryTypeSelector.ItemsSource = options;
        if (preferred != null && options.Any(story => story.Title == preferred))
            SpecialStoryTypeSelector.SelectedValue = preferred;
        else
            SpecialStoryTypeSelector.SelectedIndex = options.Length > 0 ? 0 : -1;
    }

    private void StartYearSelector_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateStoryOptions(SpecialStoryTypeSelector.SelectedValue as string);
    }

    private void ClearItems()
    {
        foreach (var item in CardContents.Children.OfType<DownloadItem>().ToArray()) item.Recycle();
        StoryInformation.Visibility = Visibility.Collapsed;
        StartTimeText.Text = EndTimeText.Text = string.Empty;
    }

    private void RefreshSelection()
    {
        ClearItems();
        ResultsChanged?.Invoke(this, EventArgs.Empty);
        if (SpecialStoryTypeSelector.SelectedValue is not string selected ||
            !ListSpecialStory.Data.TryGetValue(selected, out var set)) return;
        StartTimeText.Text = FormatTime(set.SpecialStory.StartAt);
        EndTimeText.Text = FormatTime(set.SpecialStory.EndAt);
        StoryInformation.Visibility = Visibility.Visible;

        foreach (var episode in set.Episodes)
        {
            var item = DownloadItem.GetItem(
                source => new SourceList(source).SpecialStory(episode),
                episode.Title,
                episode.ScenarioId,
                $"SpecialStory|{set.SpecialStory.AssetBundleName}-{set.SpecialStory.Title}|{episode.ScenarioId}-{episode.Title}"
            );
            item.Margin = new Thickness(0, 0, 0, 5);
            CardContents.Children.Add(item);
        }

        ResultsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string FormatTime(long timestamp)
    {
        if (timestamp <= 0) return "未提供";
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return "时间无效";
        }
    }

    private void SpecialStoryTab_OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshCombo();
    }

    private SourceData GetSourceType()
    {
        var parent = Parent;
        while (parent != null && parent is not DownloadPage) parent = VisualTreeHelper.GetParent(parent);

        return (parent as DownloadPage)?.GetSourceType() ?? throw new NullReferenceException();
    }

    private void SpecialStoryTypeSelector_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshSelection();
    }
}