using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using BrimDeck.Core;
namespace BrimDeck;
internal sealed partial class SettingsWindow
{
    private sealed record SyncDialogShell(Window Window, StackPanel Body);
    private SyncDialogShell SyncDialog(string title, double width = 420, FrameworkElement? heading = null)
    {
        var dialog = new Window { Owner = this, Title = title, Width = width, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary) };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog); dialog.ResizeMode = ResizeMode.NoResize;
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        var body = new StackPanel();
        dialog.Content = SyncDialogFrame(title, body, dialog.Close, heading);
        return new(dialog, body);
    }

    // The window's content: the title with the close button at the top right (Esc closes too), and the body under them.
    private FrameworkElement SyncDialogFrame(string title, StackPanel body, Action close, FrameworkElement? heading = null)
    {
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (heading is null)
        {
            var text = TextLine(title, 16, TextPrimary, FontWeights.SemiBold);
            text.Margin = new Thickness(24, 18, 56, 0); text.TextTrimming = TextTrimming.CharacterEllipsis;
            heading = text;
        }
        // A row of its own is centred on the close button.
        else { heading.Margin = new Thickness(24, 9, 56, 0); heading.MinHeight = 34; heading.VerticalAlignment = VerticalAlignment.Top; }
        layout.Children.Add(heading);
        var button = ActionButton("", close); button.Content = CaptionIcon("close"); button.Style = (Style)FindResource("SettingsCloseButton");
        button.Width = 32; button.Height = 32; button.Padding = new Thickness(0); button.Margin = new Thickness(0, 10, 10, 0);
        button.HorizontalAlignment = HorizontalAlignment.Right; button.VerticalAlignment = VerticalAlignment.Top; button.IsCancel = true;
        WindowChrome.SetIsHitTestVisibleInChrome(button, true); AutomationProperties.SetName(button, Loc.T("关闭", "Close"));
        layout.Children.Add(button);
        body.Margin = new Thickness(24, 16, 24, 24);
        Grid.SetRow(body, 1); layout.Children.Add(body);
        var frame = new Border { BorderThickness = new Thickness(1), Child = layout };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
        return frame;
    }

    // Numbered steps: what to do on the other device, then here.
    private FrameworkElement SyncSteps(params string[] steps)
    {
        var list = new Grid();
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        list.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < steps.Length; i++)
        {
            list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var number = TextLine(i + 1 + ".", 12.5, TextSecondary);
            var text = TextLine(steps[i], 12.5, TextPrimary); text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 19;
            number.Margin = text.Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0); number.LineHeight = 19;
            Grid.SetRow(number, i); Grid.SetRow(text, i); Grid.SetColumn(text, 1);
            list.Children.Add(number); list.Children.Add(text);
        }
        return list;
    }

    private TextBlock SyncStatusLine()
    {
        // One line is kept whether or not there is anything to say, so the window keeps its height.
        var status = TextLine("", 12.5, TextSecondary);
        status.TextWrapping = TextWrapping.Wrap; status.TextAlignment = TextAlignment.Center; status.MinHeight = 18; status.Margin = new Thickness(0, 12, 0, 0);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }
    private static void SetSyncStatus(TextBlock status, string text, bool error = false)
    {
        status.Text = text;
        status.SetResourceReference(TextBlock.ForegroundProperty, error ? "SettingsError" : "SettingsTextSecondary");
    }


}
