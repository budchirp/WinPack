using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Interfaces;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Installation;

namespace WinPack.Infrastructure.Services;

public sealed class WinPackInitializer : IWinPackInitializer
{
    private readonly WinPackDirectoryInitializer _directoryInitializer;
    private readonly IDatabaseInitializer _databaseInitializer;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly InstalledManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ICommandShimService _commandShimService;
    private readonly IWinPackPaths _paths;
    private readonly ILogger<WinPackInitializer> _logger;

    public WinPackInitializer(
        WinPackDirectoryInitializer directoryInitializer,
        IDatabaseInitializer databaseInitializer,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        InstalledManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ICommandShimService commandShimService,
        IWinPackPaths paths,
        ILogger<WinPackInitializer> logger)
    {
        _directoryInitializer = directoryInitializer;
        _databaseInitializer = databaseInitializer;
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _commandShimService = commandShimService;
        _paths = paths;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Initializing WinPack environment at {RootDirectory}", _paths.RootDirectory);

        await _directoryInitializer.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _databaseInitializer.InitializeAsync(cancellationToken).ConfigureAwait(false);
        await RefreshInstalledApplicationsAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("WinPack environment is ready");
    }

    private async Task RefreshInstalledApplicationsAsync(CancellationToken cancellationToken)
    {
        var applications = await _applicationRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _sandboxEnvironment.EnsureApplicationDirectories(application.Id);

                var activeVersion = await _versionRepository.GetActiveAsync(application.Id, cancellationToken).ConfigureAwait(false);
                if (activeVersion is null)
                {
                    continue;
                }

                var manifest = await _manifestStore.ReadAsync(application.Id, activeVersion.Version, cancellationToken).ConfigureAwait(false);
                if (manifest is null || manifest.Commands.Count == 0)
                {
                    continue;
                }

                await _commandShimService.SyncAsync(
                    application.Id,
                    manifest,
                    manifest,
                    activeVersion.Directory,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not refresh the sandbox environment for application {ApplicationId}", application.Id);
            }
        }
    }
}
