using SekaiToolsFetch;
using SekaiToolsGUI.Interface;
using SekaiToolsGUI.ViewModel.Download;
using SekaiToolsWorkbench.ViewModel.Download;

namespace SekaiToolsGUI.View.Download.Components.Event;

public partial class EventStoryTab : IDownloadStoryBrowser
{
    private string _query = "";

    private IEnumerable<DownloadCandidate> FilteredCandidates => ViewModel.EventStories.SelectMany(story =>
        StoryDownloadCandidates.Event(story, DownloadPageModel.Instance.CurrentSource));

    public event EventHandler? ResultsChanged;

    public IReadOnlyList<DownloadCandidate> VisibleDownloads =>
        FilteredCandidates.Where(candidate => candidate.Matches(_query)).ToArray();

    public void ApplySearch(string query)
    {
        _query = query;
        RefreshItems();
    }

    public void ResetFilters()
    {
        CharacterComboBox.SelectedIndex = 0;
        BoxType.SelectedIndex = 0;
        EventRangeSelector.SelectedIndex = 0;
        RefreshItems();
    }
}