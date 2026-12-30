namespace WinPack.Core.Exceptions;

public sealed class DatabaseException : WinPackException
{
    public DatabaseException(string message)
        : base(message)
    {
    }

    public DatabaseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
