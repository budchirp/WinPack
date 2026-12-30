using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IApplicationVersionRepository
{
    Task<IReadOnlyList<ApplicationVersion>> GetByApplicationIdAsync(string applicationId, CancellationToken cancellationToken = default);

    Task<ApplicationVersion?> GetActiveAsync(string applicationId, CancellationToken cancellationToken = default);
}
