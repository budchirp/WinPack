namespace WinPack.Core.Exceptions;

public sealed class WinPackInitializationException : WinPackException
{
    public WinPackInitializationException(string message)
        : base(message)
    {
    }

    public WinPackInitializationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
