namespace WinPack.App.Services;

public interface IToastNotificationService
{
    event EventHandler<ToastMessageEventArgs>? InAppToastRequested;

    void Show(string title, string message);
}
