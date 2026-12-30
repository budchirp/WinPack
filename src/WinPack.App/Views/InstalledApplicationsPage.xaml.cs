using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinPack.App.Navigation;
using WinPack.App.Services;
using WinPack.App.ViewModels;
using WinPack.Core.Packages;
using Windows.Storage.Pickers;

namespace WinPack.App.Views;

public sealed partial class InstalledApplicationsPage : Page, INavigationAware
{
    private readonly IWindowContext _windowContext;

    public InstalledApplicationsPage(InstalledApplicationsViewModel viewModel, IWindowContext windowContext)
    {
        ViewModel = viewModel;
        _windowContext = windowContext;
        InitializeComponent();
    }

    public InstalledApplicationsViewModel ViewModel { get; }

    public void OnNavigatedTo()
    {
        ViewModel.LoadCommand.Execute(null);
    }

    private async void OnInstallPackageClick(object sender, RoutedEventArgs routedEventArgs)
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        string? packagePath;
        try
        {
            var filePicker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                ViewMode = PickerViewMode.List,
            };
            filePicker.FileTypeFilter.Add(PackageFormat.FileExtension);
            WinRT.Interop.InitializeWithWindow.Initialize(filePicker, _windowContext.WindowHandle);

            var selectedFile = await filePicker.PickSingleFileAsync();
            packagePath = selectedFile?.Path;
        }
        catch (Exception exception)
        {
            ViewModel.ShowError($"WinPack could not open the file picker. {exception.Message}");
            return;
        }

        if (packagePath is null)
        {
            return;
        }

        await ViewModel.InstallPackageAsync(packagePath);
    }

    private async void OnLaunchClick(object sender, RoutedEventArgs routedEventArgs)
    {
        if (ViewModel.IsBusy || (sender as FrameworkElement)?.Tag is not ApplicationListItem applicationItem)
        {
            return;
        }

        await ViewModel.LaunchAsync(applicationItem);
    }

    private async void OnUninstallClick(object sender, RoutedEventArgs routedEventArgs)
    {
        if (ViewModel.IsBusy || (sender as FrameworkElement)?.Tag is not ApplicationListItem applicationItem)
        {
            return;
        }

        var deleteUserDataCheckBox = new CheckBox
        {
            Content = "Delete application data",
            Margin = new Thickness(0, 12, 0, 0),
        };

        var dialogContent = new StackPanel();
        dialogContent.Children.Add(new TextBlock
        {
            Text = $"Remove {applicationItem.Name} and all of its versions?",
            TextWrapping = TextWrapping.Wrap,
        });
        dialogContent.Children.Add(deleteUserDataCheckBox);

        var confirmationDialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Uninstall?",
            Content = dialogContent,
            PrimaryButtonText = "Uninstall",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await confirmationDialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.UninstallAsync(applicationItem, deleteUserDataCheckBox.IsChecked == true);
    }

    private void OnVersionsClick(object sender, RoutedEventArgs routedEventArgs)
    {
        if (ViewModel.IsBusy || sender is not Button button || button.Tag is not ApplicationListItem applicationItem)
        {
            return;
        }

        var versionsFlyout = new MenuFlyout();
        foreach (var version in applicationItem.Versions)
        {
            var versionMenuItem = new ToggleMenuFlyoutItem
            {
                Text = version.IsActive ? $"{version.Version} (active)" : version.Version,
                IsChecked = version.IsActive,
                IsEnabled = !version.IsActive,
            };

            var selectedVersion = version.Version;
            versionMenuItem.Click += async (_, _) => await ViewModel.ActivateVersionAsync(applicationItem, selectedVersion);
            versionsFlyout.Items.Add(versionMenuItem);
        }

        versionsFlyout.ShowAt(button);
    }
}
