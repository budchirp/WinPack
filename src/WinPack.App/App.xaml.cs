using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using WinPack.App.Services;
using WinPack.App.Views;
using WinPack.Core.Abstractions;

namespace WinPack.App;

public partial class App : Application
{
    private IHost? _host;
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _host = AppHost.Create();
            await _host.StartAsync();
            await _host.Services.GetRequiredService<IWinPackInitializer>().InitializeAsync();

            _window = _host.Services.GetRequiredService<MainWindow>();
            ShowWindow(_window);
            _host.Services.GetRequiredService<ILogger<App>>().LogInformation("WinPack started");
        }
        catch (Exception ex)
        {
            _host?.Services.GetService<ILogger<App>>()?.LogCritical(ex, "WinPack could not start");
            _window = new StartupErrorWindow(ex.Message);
            ShowWindow(_window);
        }
    }

    private void ShowWindow(Window window)
    {
        window.Closed += OnWindowClosed;
        window.Activate();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (_host is null)
        {
            return;
        }

        var host = _host;
        _host = null;

        try
        {
            host.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            host.Services.GetService<ILogger<App>>()?.LogError(ex, "Stopping the application host failed");
        }
        finally
        {
            host.Dispose();
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        _host?.Services.GetService<ILogger<App>>()?.LogCritical(e.Exception, "Unhandled UI exception");
    }
}
