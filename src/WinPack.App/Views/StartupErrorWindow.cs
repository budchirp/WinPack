using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinPack.App.Services;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.App.Views;

public sealed class StartupErrorWindow : Window
{
    public StartupErrorWindow(string details)
    {
        Title = "WinPack";

        var logHint = "Check the log file in the WinPack logs folder for more details.";
        try
        {
            var storagePaths = new WinPackStoragePaths(WinPackStoragePaths.GetDefaultRootDirectory());
            logHint = $"Details are written to {Path.Combine(storagePaths.LogsDirectory, ApplicationHost.LogFileName)}.";
        }
        catch (Core.Exceptions.WinPackPathException)
        {
        }

        var heading = new TextBlock
        {
            Text = "WinPack couldn't start",
            FontSize = 26,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };

        var summary = new TextBlock
        {
            Text = "WinPack could not prepare its storage folders or database. Check folder permissions and try again.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
        };

        var detailText = new TextBlock
        {
            Text = details,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Opacity = 0.7,
        };

        var hint = new TextBlock
        {
            Text = logHint,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.6,
            FontSize = 12,
        };

        var panel = new StackPanel
        {
            Spacing = 14,
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(heading);
        panel.Children.Add(summary);
        panel.Children.Add(detailText);
        panel.Children.Add(hint);

        Content = new Grid
        {
            Padding = new Thickness(40),
            Children = { panel },
        };

        AppWindow.Resize(new Windows.Graphics.SizeInt32(680, 420));
    }
}
