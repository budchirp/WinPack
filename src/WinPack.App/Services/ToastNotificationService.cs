using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace WinPack.App.Services;

public sealed class ToastNotificationService : IToastNotificationService
{
    private readonly ILogger<ToastNotificationService> _logger;

    public ToastNotificationService(ILogger<ToastNotificationService> logger)
    {
        _logger = logger;
    }

    public event EventHandler<ToastMessageEventArgs>? InAppToastRequested;

    public void Show(string title, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not show a Windows toast notification");
            InAppToastRequested?.Invoke(this, new ToastMessageEventArgs(title, message));
        }
    }
}
