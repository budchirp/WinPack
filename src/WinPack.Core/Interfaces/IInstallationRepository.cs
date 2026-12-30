using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IInstallationRepository
{
    Task<InstallationRecord?> GetByApplicationIdAsync(string applicationId, CancellationToken cancellationToken = default);

    Task SaveAsync(InstallationRecord record, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string applicationId, CancellationToken cancellationToken = default);
}
