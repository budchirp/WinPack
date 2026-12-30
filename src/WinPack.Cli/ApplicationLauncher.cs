using Microsoft.Extensions.Logging.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Validation;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Installation;
using WinPack.Infrastructure.Persistence;
using WinPack.Infrastructure.Repositories;
using WinPack.Infrastructure.Services;

namespace WinPack.Cli;

internal static class ApplicationLauncher
{
    public static async Task LaunchAsync(string applicationId, CancellationToken cancellationToken)
    {
        if (!ApplicationIdValidator.IsValid(applicationId))
        {
            throw new WinPackException($"'{applicationId}' is not a valid application identifier.");
        }

        var storagePaths = new WinPackStoragePaths(WinPackStoragePaths.GetDefaultRootDirectory());
        var connectionFactory = new SqliteConnectionFactory(storagePaths);
        var applicationRepository = new SqliteApplicationRepository(
            connectionFactory,
            NullLogger<SqliteApplicationRepository>.Instance);
        var manifestStore = new InstalledManifestStore(storagePaths);
        var sandboxEnvironment = new SandboxEnvironmentService(
            storagePaths,
            NullLogger<SandboxEnvironmentService>.Instance);
        var currentDirectoryService = new ApplicationCurrentDirectoryService(
            storagePaths,
            NullLogger<ApplicationCurrentDirectoryService>.Instance);
        var launchService = new ApplicationLaunchService(
            applicationRepository,
            manifestStore,
            sandboxEnvironment,
            currentDirectoryService,
            NullLogger<ApplicationLaunchService>.Instance);

        await launchService.LaunchAsync(applicationId, cancellationToken).ConfigureAwait(false);
    }
}
