using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SekaiToolsGUI.Control;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using TextBlock = System.Windows.Controls.TextBlock;

namespace SekaiToolsGUI.View.General;

internal static class ModuleGuide
{
    internal static void RegisterShortcut(FrameworkElement page, Func<Task> showGuide)
    {
        page.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.F1 || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (!e.IsRepeat) await showGuide();
        };
    }

    internal static async Task ShowAsync(FrameworkElement source, string title,
        params (string Heading, string Body)[] sections)
    {
        if (Window.GetWindow(source) is not MainWindow window ||
            window.WindowContentDialogService.GetDialogHostEx() is not { Content: null } host) return;

        var content = new StackPanel();
        foreach (var (heading, body) in sections)
        {
            content.Children.Add(new TextBlock
            {
                Text = heading,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            content.Children.Add(new TextBlock
            {
                Text = body,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22,
                Margin = new Thickness(0, 0, 0, 12)
            });
        }

        var dialog = new ContentDialog(host)
        {
            Title = title,
            Content = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            },
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close
        };
        AdaptiveLayout.SetDialogPurpose(dialog, DialogPurpose.CompactEditor);

        var previousFocus = Keyboard.FocusedElement;
        try
        {
            await window.WindowContentDialogService.ShowAsync(dialog, CancellationToken.None);
        }
        finally
        {
            if (source.IsVisible && previousFocus is UIElement { IsVisible: true } element) element.Focus();
        }
    }
}
