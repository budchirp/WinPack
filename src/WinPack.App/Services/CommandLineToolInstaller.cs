using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;

namespace WinPack.App.Services;

public sealed class CommandLineToolInstaller
{
    private const string ToolDirectoryName = "Cli";
    private const string ToolFileName = "winpack.exe";

    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<CommandLineToolInstaller> _logger;

    public CommandLineToolInstaller(
        IWinPackStoragePaths storagePaths,
        ILogger<CommandLineToolInstaller> logger)
    {
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public void EnsureInstalled()
    {
        var sourcePath = Path.Combine(AppContext.BaseDirectory, ToolDirectoryName, ToolFileName);
        if (!File.Exists(sourcePath))
        {
            _logger.LogWarning("The bundled WinPack CLI was not found at {SourcePath}", sourcePath);
            return;
        }

        var destinationDirectory = _storagePaths.CommandShimDirectory;
        var destinationPath = Path.Combine(destinationDirectory, ToolFileName);
        var sourceInfo = new FileInfo(sourcePath);
        var destinationInfo = new FileInfo(destinationPath);
        if (destinationInfo.Exists &&
            destinationInfo.Length == sourceInfo.Length &&
            destinationInfo.LastWriteTimeUtc >= sourceInfo.LastWriteTimeUtc)
        {
            return;
        }

        Directory.CreateDirectory(destinationDirectory);
        var temporaryPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(sourcePath, temporaryPath, overwrite: true);
            File.Move(temporaryPath, destinationPath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(exception, "Could not install the WinPack CLI to {DestinationPath}", destinationPath);
            return;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        _logger.LogInformation("Installed WinPack CLI at {DestinationPath}", destinationPath);
    }
}
