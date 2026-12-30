using System.Diagnostics;
using WinPack.Core.Exceptions;
using WinPack.Infrastructure.Processes;

namespace WinPack.Infrastructure.FileSystem;

internal static class DirectoryLink
{
    public static bool PointsTo(string linkPath, string targetPath)
    {
        try
        {
            var resolvedTarget = Directory.ResolveLinkTarget(linkPath, returnFinalTarget: true);
            return resolvedTarget is not null &&
                string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(resolvedTarget.FullName)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetPath)),
                    StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    public static async Task SynchronizeAsync(
        string linkPath,
        string targetPath,
        string description,
        CancellationToken cancellationToken = default)
    {
        var fullTargetPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetPath));
        if (!Directory.Exists(fullTargetPath))
        {
            throw new WinPackException($"The link target directory '{fullTargetPath}' does not exist.");
        }

        if (PointsTo(linkPath, fullTargetPath))
        {
            return;
        }

        Remove(linkPath);
        var parentDirectory = Path.GetDirectoryName(linkPath);
        if (!string.IsNullOrEmpty(parentDirectory))
        {
            Directory.CreateDirectory(parentDirectory);
        }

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
        processStartInfo.ArgumentList.Add(linkPath);
        processStartInfo.ArgumentList.Add(fullTargetPath);

        var processResult = await ProcessRunner.RunAsync(
            processStartInfo,
            description,
            cancellationToken).ConfigureAwait(false);

        if (processResult.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(processResult.StandardError)
                ? processResult.StandardOutput.Trim()
                : processResult.StandardError.Trim();
            throw new WinPackException(
                $"WinPack could not create the folder link '{linkPath}' to '{fullTargetPath}'. {details}".Trim());
        }
    }

    public static void Remove(string linkPath)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(linkPath);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.Delete(linkPath, recursive: false);
            }
            else
            {
                File.Delete(linkPath);
            }

            return;
        }

        DirectoryDeleter.DeleteRecursively(linkPath);
    }
}
