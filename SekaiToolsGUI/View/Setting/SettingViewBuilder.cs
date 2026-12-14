using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Microsoft.Win32;
using SekaiToolsGUI.View.Setting.Components;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace SekaiToolsGUI.View.Setting;

/// <summary>Generic editor construction; setting-specific choices live in settings-ui.json.</summary>
public sealed class SettingViewBuilder(
    Func<string, Task<string>> selectFont,
    Func<string, FrameworkElement> customContent)
{
    public bool ShowResetButtons { get; init; } = true;

    public FrameworkElement Build(SettingSection section, bool nested = false)
    {
        // Older external catalogs may still contain the former inline log section.
        if (section.Custom == "logs") return new Border { Visibility = Visibility.Collapsed };
        if (section.Custom is { } custom) return customContent(custom);
        var header = Header(section);
        var icon = new SymbolIcon(Enum.Parse<SymbolRegular>(section.Icon)) { FontSize = 24 };
        if (section.Children.Length > 0)
        {
            var children = new StackPanel();
            foreach (var child in section.Children) children.Children.Add(Build(child, true));
            var group = new CardExpander
            {
                Header = header,
                Icon = icon,
                Content = children,
                ContentPadding = new Thickness(0),
                IsExpanded = section.IsExpanded,
                Margin = new Thickness(0, 0, 0, nested ? 0 : 8)
            };
            if (section.Properties.FirstOrDefault() is { } key)
                AutomationProperties.SetAutomationId(group, $"Settings.Section.{key}");
            return group;
        }

        var editors = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(40, 8, 0, 0) };
        var columns = section.Columns > 0 ? section.Columns : section.Fields.Length;
        for (var i = 0; i < columns; i++)
            editors.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < section.Fields.Length; i++)
        {
            if (i % columns == 0) editors.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var editor = Editor(section.Fields[i], section.Title);
            editor.Margin = new Thickness(i % columns == 0 ? 0 : 8, i < columns ? 0 : 8, 0, 0);
            Grid.SetColumn(editor, i % columns);
            Grid.SetRow(editor, i / columns);
            editors.Children.Add(editor);
        }

        var heading = new Grid();
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(header, 1);
        heading.Children.Add(icon);
        heading.Children.Add(header);
        return new Card
        {
            Padding = new Thickness(16, 12, 16, 12),
            Content = new StackPanel { Children = { heading, editors } },
            Margin = new Thickness(0, 0, 0, nested ? 0 : 8)
        };
    }

    private StackPanel Header(SettingSection section)
    {
        var heading = new DockPanel();
        var title = new TextBlock { Text = section.Title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (ShowResetButtons)
        {
            var reset = new SettingResetButton { Properties = string.Join(',', section.Properties) };
            AutomationProperties.SetName(reset, $"还原{section.Title}默认设置");
            if (section.Properties.FirstOrDefault() is { } key)
                AutomationProperties.SetAutomationId(reset, section.Children.Length == 0
                    ? $"Settings.Reset.{key}"
                    : $"Settings.ResetSection.{key}");
            DockPanel.SetDock(reset, Dock.Right);
            heading.Children.Add(reset);
        }
        heading.Children.Add(title);

        var panel = new StackPanel();
        panel.Children.Add(heading);
        if (!string.IsNullOrEmpty(section.Description)) panel.Children.Add(Description(section.Description));
        // Older external catalogs may still request the former multiline developer status.
        // Connection details now have their own full-width panel in Developer settings.
        if (section.StatusProperty is { } status && status != "DeveloperApiStatus")
        {
            var text = Description("");
            text.Margin = new Thickness(0, 4, 0, 0);
            text.SetBinding(TextBlock.TextProperty, new Binding(status));
            var style = new Style(typeof(TextBlock));
            var trigger = new DataTrigger { Binding = new Binding(status), Value = "" };
            trigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(trigger);
            text.Style = style;
            panel.Children.Add(text);
        }

        return panel;
    }

    private static TextBlock Description(string content)
    {
        var text = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return text;
    }

    private FrameworkElement Editor(SettingField field, string title)
    {
        FrameworkElement editor;
        FrameworkElement input;
        switch (field.Kind)
        {
            case "choice":
                var combo = new ComboBox();
                for (var index = 0; index < field.Options.Length; index++)
                    combo.Items.Add(new ComboBoxItem { Content = field.Options[index], Tag = field.OptionValues?[index] });
                if (field.OptionValues != null)
                {
                    combo.SelectedValuePath = nameof(ComboBoxItem.Tag);
                    combo.SetBinding(Selector.SelectedValueProperty, Value(field.Property));
                }
                else
                    combo.SetBinding(Selector.SelectedIndexProperty, Value(field.Property));
                input = editor = combo;
                break;
            case "number":
                var number = new NumberBox
                {
                    Minimum = field.Minimum,
                    Maximum = field.Maximum,
                    SmallChange = field.SmallChange,
                    LargeChange = field.LargeChange,
                    ClearButtonEnabled = false
                };
                number.SetBinding(NumberBox.ValueProperty, Value(field.Property));
                number.ValueChanged += (_, _) => number.GetBindingExpression(NumberBox.ValueProperty)?.UpdateSource();
                input = editor = number;
                break;
            case "text":
            case "font":
            case "directory":
                var text = new TextBox
                {
                    AcceptsReturn = false,
                    AcceptsTab = false,
                    TextWrapping = TextWrapping.NoWrap,
                    ClearButtonEnabled = false,
                    Width = field.Width
                };
                text.SetBinding(System.Windows.Controls.TextBox.TextProperty, Value(field.Property));
                input = editor = text;
                if (field.Kind is "font" or "directory")
                {
                    var choose = new Button { Content = "选择", Margin = new Thickness(5, 0, 0, 0) };
                    AutomationProperties.SetAutomationId(choose, $"Settings.Choose.{field.Property}");
                    AutomationProperties.SetName(choose, $"选择{title}");
                    choose.Click += async (_, args) =>
                    {
                        args.Handled = true;
                        string selected;
                        if (field.Kind == "directory")
                        {
                            var dialog = new OpenFolderDialog { Title = "选择下载文件存储目录" };
                            if (Directory.Exists(text.Text)) dialog.InitialDirectory = text.Text;
                            selected = dialog.ShowDialog(Window.GetWindow(text)) == true ? dialog.FolderName : "";
                        }
                        else
                        {
                            selected = await selectFont(text.Text);
                        }

                        if (!string.IsNullOrEmpty(selected))
                            text.SetCurrentValue(System.Windows.Controls.TextBox.TextProperty, selected);
                    };
                    var fonts = new StackPanel { Orientation = Orientation.Horizontal };
                    fonts.Children.Add(text);
                    fonts.Children.Add(choose);
                    editor = fonts;
                }

                break;
            case "toggle":
                var toggle = new ToggleSwitch { VerticalAlignment = VerticalAlignment.Center };
                toggle.SetBinding(ToggleButton.IsCheckedProperty, Value(field.Property));
                var labeled = new StackPanel { Orientation = Orientation.Horizontal };
                labeled.Children.Add(new TextBlock
                {
                    Text = field.Label,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0)
                });
                labeled.Children.Add(toggle);
                input = toggle;
                editor = labeled;
                break;
            case "check":
                var check = new CheckBox { Content = field.Label, VerticalAlignment = VerticalAlignment.Center };
                check.SetBinding(ToggleButton.IsCheckedProperty, Value(field.Property));
                input = editor = check;
                break;
            default: throw new InvalidOperationException($"未知设置控件：{field.Kind}");
        }

        if (field.Kind is not ("font" or "directory")) editor.Width = field.Width;
        if (field.Kind is not ("toggle" or "check") && !string.IsNullOrEmpty(field.Label))
        {
            var label = Description(field.Label);
            label.Margin = new Thickness(0, 0, 0, 4);
            editor = new StackPanel { Children = { label, editor } };
        }
        if (field.VisibilityProperty is { } visibility)
            editor.SetBinding(UIElement.VisibilityProperty, new Binding(visibility));
        if (field.EnabledProperty is { } enabled) editor.SetBinding(UIElement.IsEnabledProperty, new Binding(enabled));
        AutomationProperties.SetAutomationId(input, $"Settings.Field.{field.Property}");
        AutomationProperties.SetName(input, string.IsNullOrEmpty(field.Label) ? title : $"{title}：{field.Label}");
        return editor;
    }

    private static Binding Value(string property)
    {
        return new Binding(property)
        { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
    }
}
