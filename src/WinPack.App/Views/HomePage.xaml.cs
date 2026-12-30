using Microsoft.UI.Xaml.Controls;
using WinPack.App.Navigation;
using WinPack.App.ViewModels;

namespace WinPack.App.Views;

public sealed partial class HomePage : Page, INavigationAware
{
    public HomePage(HomeViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public HomeViewModel ViewModel { get; }

    public void OnNavigatedTo()
    {
        ViewModel.LoadCommand.Execute(null);
    }
}
