using Microsoft.UI.Xaml.Controls;

namespace WinPack.App.Navigation;

public interface INavigationService
{
    bool CanGoBack { get; }

    event EventHandler<PageNavigatedEventArgs>? Navigated;

    void Initialize(Frame frame);

    bool NavigateTo(PageKey pageKey, bool clearBackStack = false);

    bool GoBack();
}
