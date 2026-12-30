namespace WinPack.Core.Interfaces;

public interface IApplicationLifecycleService
{
    Task LaunchAsync(string applicationId, CancellationToken cancellationToken = default);

    Task UninstallAsync(string applicationId, bool deleteUserData, CancellationToken cancellationToken = default);

    Task ActivateVersionAsync(string applicationId, string version, CancellationToken cancellationToken = default);
}
