using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface ICommandShimService
{
    Task ValidateCommandsAsync(
        string applicationId,
        PackageManifest manifest,
        CancellationToken cancellationToken = default);

    Task SynchronizeAsync(
        string applicationId,
        PackageManifest? previousManifest,
        PackageManifest manifest,
        string installDirectory,
        CancellationToken cancellationToken = default);

    Task RemoveAsync(
        string applicationId,
        PackageManifest? manifest,
        CancellationToken cancellationToken = default);

    Task ReconcileAsync(CancellationToken cancellationToken = default);
}
