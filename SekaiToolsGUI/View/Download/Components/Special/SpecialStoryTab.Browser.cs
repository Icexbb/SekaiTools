using SekaiToolsFetch;
using SekaiToolsGUI.Interface;
using SekaiToolsGUI.ViewModel.Download;
using SekaiToolsWorkbench.ViewModel.Download;

namespace SekaiToolsGUI.View.Download.Components.Special;

public partial class SpecialStoryTab : IDownloadStoryBrowser
{
    private string _query = "";

    private IEnumerable<DownloadCandidate> FilteredCandidates =>
        SpecialStoryTypeSelector.SelectedValue is string selected &&
        ListSpecialStory.Data.TryGetValue(selected, out var story)
            ? StoryDownloadCandidates.Special(story, DownloadPageModel.Instance.CurrentSource)
            : Enumerable.Empty<DownloadCandidate>();

    public event EventHandler? ResultsChanged;

    public IReadOnlyList<DownloadCandidate> VisibleDownloads =>
        FilteredCandidates.Where(candidate => candidate.Matches(_query)).ToArray();

    public void ApplySearch(string query)
    {
        _query = query;
        RefreshSelection();
    }

    public void ResetFilters()
    {
        StartYearSelector.SelectedItem = AllYears;
        SpecialStoryTypeSelector.SelectedIndex = SpecialStoryTypeSelector.Items.Count > 0 ? 0 : -1;
        RefreshSelection();
    }
}