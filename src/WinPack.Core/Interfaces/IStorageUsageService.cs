using WinPack.Core.Models;

namespace WinPack.Core.Interfaces;

public interface IStorageUsageService
{
    Task<StorageReport> GetStorageReportAsync(CancellationToken cancellationToken = default);
}
