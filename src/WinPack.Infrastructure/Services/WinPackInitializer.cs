using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Services;

public sealed class WinPackInitializer : IWinPackInitializer
{
    private readonly WinPackDirectoryInitializer _directoryInitializer;
    private readonly IDatabaseInitializer _databaseInitializer;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly IPackageManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ICommandShimService _commandShimService;
    private readonly ApplicationCurrentDirectoryService _currentDirectoryService;
    private readonly StartMenuShortcutService _shortcutService;
    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<WinPackInitializer> _logger;

    public WinPackInitializer(
        WinPackDirectoryInitializer directoryInitializer,
        IDatabaseInitializer databaseInitializer,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IPackageManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ICommandShimService commandShimService,
        ApplicationCurrentDirectoryService currentDirectoryService,
        StartMenuShortcutService shortcutService,
        IWinPackStoragePaths storagePaths,
        ILogger<WinPackInitializer> logger)
    {
        _directoryInitializer = directoryInitializer;
        _databaseInitializer = databaseInitializer;
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _commandShimService = commandShimService;
        _currentDirectoryService = currentDirectoryService;
        _shortcutService = shortcutService;
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Initializing WinPack environment at {RootDirectory}", _storagePaths.RootDirectory);

        await _directoryInitializer.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _databaseInitializer.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await RefreshInstalledApplicationsAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("WinPack environment is ready");
    }

    private async Task RefreshInstalledApplicationsAsync(CancellationToken cancellationToken)
    {
        var installedStates = new List<InstalledApplicationState>();
        var applications = await _applicationRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _sandboxEnvironment.EnsureApplicationDirectoriesAsync(application.Id, cancellationToken).ConfigureAwait(false);

                var activeVersion = await _versionRepository.GetActiveAsync(application.Id, cancellationToken).ConfigureAwait(false);
                if (activeVersion is null)
                {
                    continue;
                }

                await _currentDirectoryService.SynchronizeAsync(application.Id, activeVersion.Directory, cancellationToken).ConfigureAwait(false);
                var manifest = await _manifestStore.ReadAsync(application.Id, activeVersion.Version, cancellationToken).ConfigureAwait(false);
                installedStates.Add(new InstalledApplicationState(application, manifest));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Could not refresh the environment for application {ApplicationId}", application.Id);
            }
        }

        await _commandShimService.ReconcileAsync(cancellationToken).ConfigureAwait(false);

        foreach (var installedState in installedStates)
        {
            if (installedState.Manifest is null)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _shortcutService.SynchronizeAsync(
                    installedState.Application,
                    installedState.Manifest,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    exception,
                    "Could not refresh the Start Menu shortcut for application {ApplicationId}",
                    installedState.Application.Id);
            }
        }
    }

    private sealed record InstalledApplicationState(Application Application, PackageManifest? Manifest);
}
