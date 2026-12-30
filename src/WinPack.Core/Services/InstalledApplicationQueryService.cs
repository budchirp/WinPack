using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;

namespace WinPack.Core.Services;

public sealed class InstalledApplicationQueryService : IInstalledApplicationQueryService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly IStorageUsageService _storageUsageService;
    private readonly IPackageManifestStore _manifestStore;

    public InstalledApplicationQueryService(
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IStorageUsageService storageUsageService,
        IPackageManifestStore manifestStore)
    {
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _storageUsageService = storageUsageService;
        _manifestStore = manifestStore;
    }

    public async Task<IReadOnlyList<InstalledApplicationSnapshot>> GetInstalledApplicationsAsync(
        CancellationToken cancellationToken = default)
    {
        var applications = await _applicationRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var storageReport = await _storageUsageService.GetStorageReportAsync(cancellationToken).ConfigureAwait(false);
        var sizeByApplicationId = storageReport.Applications.ToDictionary(
            usage => usage.ApplicationId,
            usage => usage.TotalBytes,
            StringComparer.OrdinalIgnoreCase);

        var snapshots = new List<InstalledApplicationSnapshot>(applications.Count);
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var versions = await _versionRepository.GetByApplicationIdAsync(application.Id, cancellationToken).ConfigureAwait(false);
            PackageManifest? manifest = null;
            Exception? manifestReadError = null;
            try
            {
                manifest = await _manifestStore.ReadAsync(application.Id, application.CurrentVersion, cancellationToken).ConfigureAwait(false);
            }
            catch (WinPackException exception)
            {
                manifestReadError = exception;
            }

            snapshots.Add(new InstalledApplicationSnapshot(
                application,
                versions,
                manifest,
                sizeByApplicationId.GetValueOrDefault(application.Id),
                manifestReadError));
        }

        return snapshots;
    }
}
