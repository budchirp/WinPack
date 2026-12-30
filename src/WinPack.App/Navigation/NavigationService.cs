using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinPack.App.Views;

namespace WinPack.App.Navigation;

public sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _services;
    private readonly Stack<PageKey> _backStack = new();

    private Frame? _frame;
    private PageKey? _currentPage;

    public NavigationService(IServiceProvider services)
    {
        _services = services;
    }

    public bool CanGoBack => _backStack.Count > 0;

    public event EventHandler<PageNavigatedEventArgs>? Navigated;

    public void Initialize(Frame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        _frame = frame;
    }

    public bool NavigateTo(PageKey pageKey, bool clearBackStack = false)
    {
        if (_frame is null)
        {
            throw new InvalidOperationException("The navigation service has not been initialized with a frame.");
        }

        if (_currentPage == pageKey && !clearBackStack)
        {
            return false;
        }

        var page = CreatePage(pageKey);

        if (clearBackStack)
        {
            _backStack.Clear();
        }
        else if (_currentPage is { } currentPage && currentPage != pageKey)
        {
            _backStack.Push(currentPage);
        }

        ShowPage(pageKey, page);
        return true;
    }

    public bool GoBack()
    {
        if (_frame is null || _backStack.Count == 0)
        {
            return false;
        }

        var pageKey = _backStack.Pop();
        ShowPage(pageKey, CreatePage(pageKey));
        return true;
    }

    private void ShowPage(PageKey pageKey, Page page)
    {
        _frame!.Content = page;
        _currentPage = pageKey;

        if (page is INavigationAware navigationAware)
        {
            navigationAware.OnNavigatedTo();
        }

        Navigated?.Invoke(this, new PageNavigatedEventArgs(pageKey, CanGoBack));
    }

    private Page CreatePage(PageKey pageKey) => pageKey switch
    {
        PageKey.Home => _services.GetRequiredService<HomePage>(),
        PageKey.InstalledApplications => _services.GetRequiredService<InstalledApplicationsPage>(),
        PageKey.Storage => _services.GetRequiredService<StoragePage>(),
        PageKey.Settings => _services.GetRequiredService<SettingsPage>(),
        _ => throw new ArgumentOutOfRangeException(nameof(pageKey), pageKey, "Unknown page key."),
    };
}
