namespace WinPack.Core.Exceptions;

public sealed class PackageAlreadyInstalledException : WinPackException
{
    public PackageAlreadyInstalledException(string applicationId, string version)
        : base($"Version {version} of '{applicationId}' is already installed.")
    {
        ApplicationId = applicationId;
        Version = version;
    }

    public string ApplicationId { get; }

    public string Version { get; }
}
