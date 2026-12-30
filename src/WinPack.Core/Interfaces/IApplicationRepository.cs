using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IApplicationRepository
{
    Task<IReadOnlyList<Application>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Application?> GetByIdAsync(string applicationId, CancellationToken cancellationToken = default);

    Task AddAsync(Application application, CancellationToken cancellationToken = default);

    Task UpdateAsync(Application application, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string applicationId, CancellationToken cancellationToken = default);
}
