namespace WinPack.App.Navigation;

public sealed class PageNavigatedEventArgs : EventArgs
{
    public PageNavigatedEventArgs(PageKey pageKey, bool canGoBack)
    {
        PageKey = pageKey;
        CanGoBack = canGoBack;
    }

    public PageKey PageKey { get; }

    public bool CanGoBack { get; }
}
