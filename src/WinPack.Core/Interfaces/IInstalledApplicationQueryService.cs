using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IInstalledApplicationQueryService
{
    Task<IReadOnlyList<InstalledApplicationSnapshot>> GetInstalledApplicationsAsync(CancellationToken cancellationToken = default);
}
