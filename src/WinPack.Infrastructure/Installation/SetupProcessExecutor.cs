using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Infrastructure.Processes;

namespace WinPack.Infrastructure.Installation;

internal static class SetupProcessExecutor
{
    public static async Task ExecuteAsync(
        PackageManifest manifest,
        string setupPath,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var processStartInfo = new ProcessStartInfo
        {
            FileName = setupPath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var environmentVariable in environment)
        {
            processStartInfo.Environment[environmentVariable.Key] = environmentVariable.Value;
        }

        logger.LogInformation(
            "Running setup program for application {ApplicationId} version {Version}",
            manifest.Id,
            manifest.Version);

        var processResult = await ProcessRunner.RunAsync(
            processStartInfo,
            $"The setup program for {manifest.Name}",
            cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(processResult.StandardOutput))
        {
            logger.LogDebug("Setup output for {ApplicationId}: {Output}", manifest.Id, processResult.StandardOutput);
        }

        if (!string.IsNullOrWhiteSpace(processResult.StandardError))
        {
            logger.LogWarning("Setup error output for {ApplicationId}: {Error}", manifest.Id, processResult.StandardError);
        }

        if (processResult.ExitCode != 0)
        {
            throw new WinPackException(
                $"The setup program for {manifest.Name} failed with exit code {processResult.ExitCode}.");
        }
    }
}
