using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Services;

public sealed class ApplicationLaunchService : IApplicationLaunchService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IPackageManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ApplicationCurrentDirectoryService _currentDirectoryService;
    private readonly ILogger<ApplicationLaunchService> _logger;

    public ApplicationLaunchService(
        IApplicationRepository applicationRepository,
        IPackageManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ApplicationCurrentDirectoryService currentDirectoryService,
        ILogger<ApplicationLaunchService> logger)
    {
        _applicationRepository = applicationRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _currentDirectoryService = currentDirectoryService;
        _logger = logger;
    }

    public async Task LaunchAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        var application = await GetRequiredApplicationAsync(applicationId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(application.ExecutablePath))
        {
            throw new WinPackException(
                $"The executable for {application.Name} was not found at '{application.ExecutablePath}'. Reinstall the application to repair it.");
        }

        var manifest = await _manifestStore.ReadAsync(application.Id, application.CurrentVersion, cancellationToken).ConfigureAwait(false);
        await _sandboxEnvironment.EnsureApplicationDirectoriesAsync(application.Id, cancellationToken).ConfigureAwait(false);

        try
        {
            await _currentDirectoryService.SynchronizeAsync(application.Id, application.InstallDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Could not prepare the current folder for application {ApplicationId}", application.Id);
        }

        var isCli = manifest?.Kind == PackageKind.Cli;
        var workingDirectory = isCli
            ? _sandboxEnvironment.GetHomeDirectory(application.Id)
            : Path.GetDirectoryName(application.ExecutablePath) ?? application.InstallDirectory;
        var processStartInfo = new ProcessStartInfo
        {
            FileName = application.ExecutablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        if (!string.IsNullOrWhiteSpace(manifest?.LaunchArguments))
        {
            processStartInfo.Arguments = _sandboxEnvironment.ExpandVariables(
                application.Id,
                application.InstallDirectory,
                manifest.LaunchArguments);
        }

        foreach (var environmentVariable in _sandboxEnvironment.Build(
                     application.Id,
                     application.InstallDirectory,
                     manifest,
                     preserveUserProfile: manifest?.Kind == PackageKind.Cli))
        {
            processStartInfo.Environment[environmentVariable.Key] = environmentVariable.Value;
        }

        try
        {
            Process.Start(processStartInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            _logger.LogError(exception, "Could not start application {ApplicationId}", application.Id);
            throw new WinPackException($"{application.Name} could not be started. {exception.Message}", exception);
        }

        _logger.LogInformation("Launched application {ApplicationId} version {Version}", application.Id, application.CurrentVersion);
    }

    private async Task<Application> GetRequiredApplicationAsync(string applicationId, CancellationToken cancellationToken)
    {
        var application = await _applicationRepository.GetByIdAsync(applicationId, cancellationToken).ConfigureAwait(false);
        if (application is null)
        {
            throw new EntityNotFoundException(nameof(Application), applicationId);
        }

        return application;
    }
}
