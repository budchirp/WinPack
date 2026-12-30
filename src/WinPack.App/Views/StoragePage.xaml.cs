using Microsoft.UI.Xaml.Controls;
using WinPack.App.Navigation;
using WinPack.App.ViewModels;

namespace WinPack.App.Views;

public sealed partial class StoragePage : Page, INavigationAware
{
    public StoragePage(StorageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public StorageViewModel ViewModel { get; }

    public void OnNavigatedTo()
    {
        ViewModel.LoadCommand.Execute(null);
    }
}
