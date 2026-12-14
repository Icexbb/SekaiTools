using SekaiToolsFetch;
using SekaiToolsGUI.Interface;
using SekaiToolsGUI.ViewModel.Download;
using SekaiToolsWorkbench.ViewModel.Download;

namespace SekaiToolsGUI.View.Download.Components.Card;

public partial class CardStoryTab : IDownloadStoryBrowser
{
    private string _query = "";

    private IEnumerable<DownloadCandidate> FilteredCandidates => ViewModel.CardStories.SelectMany(story =>
        StoryDownloadCandidates.Card(story, DownloadPageModel.Instance.CurrentSource));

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
        RarityComboBox.SelectedIndex = 0;
        RefreshItems();
    }
}