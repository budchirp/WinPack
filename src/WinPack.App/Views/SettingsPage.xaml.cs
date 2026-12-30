using Microsoft.UI.Xaml.Controls;
using WinPack.App.ViewModels;

namespace WinPack.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }
}
