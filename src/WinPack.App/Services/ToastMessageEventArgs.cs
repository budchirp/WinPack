namespace WinPack.App.Services;

public sealed class ToastMessageEventArgs : EventArgs
{
    public ToastMessageEventArgs(string title, string message)
    {
        Title = title;
        Message = message;
    }

    public string Title { get; }

    public string Message { get; }
}
