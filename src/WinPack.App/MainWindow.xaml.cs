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
    private readonly DispatcherTimer _toastTimer;

    public MainWindow(
        INavigationService navigationService,
        IWindowContext windowContext,
        IToastNotificationService toastNotificationService)
    {
        _navigationService = navigationService;
        InitializeComponent();
        toastNotificationService.InAppToastRequested += OnInAppToastRequested;

        _toastTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(4),
        };
        _toastTimer.Tick += OnToastTimerTick;
        Closed += OnWindowClosed;

        windowContext.WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(ApplicationTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        _navigationService.Initialize(ContentFrame);
        _navigationService.Navigated += OnNavigated;

        ConfigureWindow();
        NavigationViewControl.SelectedItem = NavigationViewControl.MenuItems[0];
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

    private void OnPaneToggleRequested(TitleBar sender, object eventArguments)
    {
        NavigationViewControl.IsPaneOpen = !NavigationViewControl.IsPaneOpen;
    }

    private void OnBackRequested(TitleBar sender, object eventArguments)
    {
        _navigationService.GoBack();
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs eventArguments)
    {
        PageKey pageKey;

        if (eventArguments.IsSettingsSelected)
        {
            pageKey = PageKey.Settings;
        }
        else if (eventArguments.SelectedItem is NavigationViewItem { Tag: string pageTag } && Enum.TryParse(pageTag, out pageKey))
        {
        }
        else
        {
            return;
        }

        _navigationService.NavigateTo(pageKey, clearBackStack: true);
    }

    private void OnNavigated(object? sender, PageNavigatedEventArgs eventArguments)
    {
        ApplicationTitleBar.IsBackButtonVisible = eventArguments.CanGoBack;
    }

    private void OnInAppToastRequested(object? sender, ToastMessageEventArgs eventArguments)
    {
        DispatcherQueue.TryEnqueue(() => ShowInAppToast(eventArguments.Title, eventArguments.Message));
    }

    private void ShowInAppToast(string title, string message)
    {
        InAppToastTitle.Text = title;
        InAppToastMessage.Text = message;
        InAppToast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void OnToastTimerTick(object? sender, object eventArguments)
    {
        _toastTimer.Stop();
        InAppToast.Visibility = Visibility.Collapsed;
    }

    private void OnWindowClosed(object sender, WindowEventArgs eventArguments)
    {
        _toastTimer.Stop();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr windowHandle);
}
