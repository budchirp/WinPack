using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinPack.App.Navigation;
using WinPack.App.Services;
using WinPack.App.ViewModels;
using WinPack.Core.Packages;
using Windows.Storage.Pickers;

namespace WinPack.App.Views;

public sealed partial class InstalledAppsPage : Page, INavigationAware
{
    private readonly IWindowContext _windowContext;

    public InstalledAppsPage(InstalledAppsViewModel viewModel, IWindowContext windowContext)
    {
        ViewModel = viewModel;
        _windowContext = windowContext;
        InitializeComponent();
    }

    public InstalledAppsViewModel ViewModel { get; }

    public void OnNavigatedTo()
    {
        ViewModel.LoadCommand.Execute(null);
    }

    private async void OnInstallPackageClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        string? packagePath;
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                ViewMode = PickerViewMode.List,
            };
            picker.FileTypeFilter.Add(PackageFormat.FileExtension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowContext.WindowHandle);

            var file = await picker.PickSingleFileAsync();
            packagePath = file?.Path;
        }
        catch (Exception ex)
        {
            ViewModel.ShowError($"WinPack could not open the file picker. {ex.Message}");
            return;
        }

        if (packagePath is null)
        {
            return;
        }

        await ViewModel.InstallPackageAsync(packagePath);
    }

    private async void OnLaunchClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || (sender as FrameworkElement)?.Tag is not ApplicationListItem item)
        {
            return;
        }

        await ViewModel.LaunchAsync(item);
    }

    private async void OnUninstallClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || (sender as FrameworkElement)?.Tag is not ApplicationListItem item)
        {
            return;
        }

        var deleteData = new CheckBox
        {
            Content = "Delete application data",
            Margin = new Thickness(0, 12, 0, 0),
        };

        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = $"Remove {item.Name} and all of its versions?",
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(deleteData);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Uninstall?",
            Content = content,
            PrimaryButtonText = "Uninstall",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.UninstallAsync(item, deleteData.IsChecked == true);
    }

    private void OnVersionsClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBusy || sender is not Button button || button.Tag is not ApplicationListItem item)
        {
            return;
        }

        var flyout = new MenuFlyout();
        foreach (var version in item.Versions)
        {
            var menuItem = new ToggleMenuFlyoutItem
            {
                Text = version.IsActive ? $"{version.Version} (active)" : version.Version,
                IsChecked = version.IsActive,
                IsEnabled = !version.IsActive,
            };

            var selectedVersion = version.Version;
            menuItem.Click += async (_, _) => await ViewModel.ActivateVersionAsync(item, selectedVersion);
            flyout.Items.Add(menuItem);
        }

        flyout.ShowAt(button);
    }
}
