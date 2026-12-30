using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IPackageInstallationService
{
    Task<PackageInstallationResult> InstallAsync(
        string packagePath,
        IProgress<PackageInstallationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
