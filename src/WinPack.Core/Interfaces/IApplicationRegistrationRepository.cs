using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IApplicationRegistrationRepository
{
    Task RegisterAsync(
        Application application,
        ApplicationVersion version,
        InstallationRecord installationRecord,
        bool isNewApplication,
        CancellationToken cancellationToken = default);

    Task ActivateVersionAsync(
        Application application,
        string activeVersion,
        CancellationToken cancellationToken = default);

    Task RevertRegistrationAsync(
        string applicationId,
        string version,
        string? previousActiveVersion,
        Application? previousApplication,
        CancellationToken cancellationToken = default);
}
