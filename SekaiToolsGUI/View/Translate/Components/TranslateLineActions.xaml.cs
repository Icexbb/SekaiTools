using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SekaiToolsWorkbench.ViewModel.Translate;

namespace SekaiToolsGUI.View.Translate.Components;

public partial class TranslateLineActions : UserControl
{
    public static readonly RoutedEvent VoiceRequestedEvent = EventManager.RegisterRoutedEvent(
        "VoiceRequested", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(TranslateLineActions));

    public TranslateLineActions()
    {
        InitializeComponent();
    }

    private void PlayVoice(object sender, RoutedEventArgs e)
    {
        if (DataContext is LineDialogModel { HasVoice: true } line)
            RaiseEvent(new RoutedEventArgs(VoiceRequestedEvent, line));
    }

    private void OpenActions(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.DataContext = DataContext;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void ApplyAction(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string action, DataContext: LineModel line }) line.RequestAction(action);
    }

    private void AdoptReference(object sender, RoutedEventArgs e)
    {
        if (DataContext is LineModel line) line.RequestAction("reference");
    }
}
