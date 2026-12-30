using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Infrastructure.Processes;

namespace WinPack.Infrastructure.FileSystem;

public sealed class ApplicationCurrentDirectoryService
{
    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<ApplicationCurrentDirectoryService> _logger;

    public ApplicationCurrentDirectoryService(
        IWinPackStoragePaths storagePaths,
        ILogger<ApplicationCurrentDirectoryService> logger)
    {
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public async Task SynchronizeAsync(string applicationId, string versionDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionDirectory);
        cancellationToken.ThrowIfCancellationRequested();

        var currentDirectory = _storagePaths.GetApplicationCurrentDirectory(applicationId);
        var targetDirectory = Path.GetFullPath(versionDirectory);
        if (!Directory.Exists(targetDirectory))
        {
            throw new WinPackException($"The version directory '{targetDirectory}' for application '{applicationId}' does not exist.");
        }

        if (IsCurrentDirectoryTarget(currentDirectory, targetDirectory))
        {
            return;
        }

        RemoveCurrentDirectory(currentDirectory);
        Directory.CreateDirectory(_storagePaths.GetApplicationDirectory(applicationId));

        var processStartInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        processStartInfo.ArgumentList.Add("/d");
        processStartInfo.ArgumentList.Add("/c");
        processStartInfo.ArgumentList.Add("mklink");
        processStartInfo.ArgumentList.Add("/J");
        processStartInfo.ArgumentList.Add(currentDirectory);
        processStartInfo.ArgumentList.Add(targetDirectory);

        var processResult = await ProcessRunner.RunAsync(
            processStartInfo,
            $"The current folder link for application '{applicationId}'",
            cancellationToken).ConfigureAwait(false);

        if (processResult.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(processResult.StandardError)
                ? processResult.StandardOutput.Trim()
                : processResult.StandardError.Trim();
            throw new WinPackException(
                $"WinPack could not create the current folder link for '{applicationId}'. {details}".Trim());
        }

        _logger.LogInformation(
            "Linked current folder of application {ApplicationId} to version directory {VersionDirectory}",
            applicationId,
            targetDirectory);
    }

    public void Remove(string applicationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        RemoveCurrentDirectory(_storagePaths.GetApplicationCurrentDirectory(applicationId));
    }

    private static bool IsCurrentDirectoryTarget(string currentDirectory, string targetDirectory)
    {
        try
        {
            var resolvedTarget = Directory.ResolveLinkTarget(currentDirectory, returnFinalTarget: true);
            return resolvedTarget is not null &&
                string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(resolvedTarget.FullName)),
                    Path.TrimEndingDirectorySeparator(targetDirectory),
                    StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    private static void RemoveCurrentDirectory(string currentDirectory)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(currentDirectory);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.Delete(currentDirectory, recursive: false);
            }
            else
            {
                File.Delete(currentDirectory);
            }

            return;
        }

        DirectoryDeleter.DeleteRecursively(currentDirectory);
    }
}
