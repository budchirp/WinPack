using WinPack.Core.Models;

namespace WinPack.Core.Abstractions;

public interface IPackageManifestStore
{
    Task SaveAsync(PackageManifest manifest, CancellationToken cancellationToken = default);

    Task<PackageManifest?> ReadAsync(string applicationId, string version, CancellationToken cancellationToken = default);

    void Delete(string applicationId, string version);
}
