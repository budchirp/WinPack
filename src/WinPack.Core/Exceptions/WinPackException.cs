namespace WinPack.Core.Exceptions;

public class WinPackException : Exception
{
    public WinPackException()
    {
    }

    public WinPackException(string message)
        : base(message)
    {
    }

    public WinPackException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
