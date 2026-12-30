using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinPack.App.Navigation;
using WinPack.App.Services;
using Windows.Graphics;

namespace WinPack.App;

public sealed partial class MainWindow : Window
{
    private readonly INavigationService _navigationService;

    public MainWindow(INavigationService navigationService, WindowContext windowContext)
    {
        _navigationService = navigationService;
        InitializeComponent();
        windowContext.WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        _navigationService.Initialize(ContentFrame);
        _navigationService.Navigated += OnNavigated;

        ConfigureWindow();
        NavView.SelectedItem = NavView.MenuItems[0];
    }

    private void ConfigureWindow()
    {
        var windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(windowHandle) / 96d;
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        var width = Math.Min((int)(1240 * scale), workArea.Width);
        var height = Math.Min((int)(820 * scale), workArea.Height);
        var x = workArea.X + ((workArea.Width - width) / 2);
        var y = workArea.Y + ((workArea.Height - height) / 2);

        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private void OnPaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void OnBackRequested(TitleBar sender, object args)
    {
        _navigationService.GoBack();
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        PageKey pageKey;

        if (args.IsSettingsSelected)
        {
            pageKey = PageKey.Settings;
        }
        else if (args.SelectedItem is NavigationViewItem { Tag: string tag } && Enum.TryParse(tag, out pageKey))
        {
        }
        else
        {
            return;
        }

        _navigationService.NavigateTo(pageKey, clearBackStack: true);
    }

    private void OnNavigated(object? sender, PageNavigatedEventArgs e)
    {
        AppTitleBar.IsBackButtonVisible = e.CanGoBack;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr windowHandle);
}
