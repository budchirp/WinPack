namespace WinPack.Core.Exceptions;

public sealed class WinPackPathException : WinPackException
{
    public WinPackPathException(string message)
        : base(message)
    {
    }

    public WinPackPathException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
