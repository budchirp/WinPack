namespace WinPack.Core.Exceptions;

public sealed class InvalidPackageException : WinPackException
{
    public InvalidPackageException(string message)
        : base(message)
    {
    }

    public InvalidPackageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
