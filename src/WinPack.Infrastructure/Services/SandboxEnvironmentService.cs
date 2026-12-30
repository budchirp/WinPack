using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Services;

public sealed class SandboxEnvironmentService
{
    private static readonly Guid DownloadsFolderIdentifier = new("374DE290-123F-4565-9164-39C4925E467B");

    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<SandboxEnvironmentService> _logger;

    public SandboxEnvironmentService(
        IWinPackStoragePaths storagePaths,
        ILogger<SandboxEnvironmentService> logger)
    {
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public string GetHomeDirectory(string applicationId) =>
        Path.Combine(_storagePaths.GetApplicationDataDirectory(applicationId), "home");

    public string GetCurrentUserDirectory()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            userProfile = Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty;
        }

        return userProfile;
    }

    public async Task EnsureApplicationDirectoriesAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        var dataDirectory = _storagePaths.GetApplicationDataDirectory(applicationId);
        var homeDirectory = GetHomeDirectory(applicationId);
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(homeDirectory);
        Directory.CreateDirectory(Path.Combine(homeDirectory, "AppData", "Roaming"));
        Directory.CreateDirectory(Path.Combine(homeDirectory, "AppData", "Local"));
        Directory.CreateDirectory(_storagePaths.GetApplicationTemporaryDirectory(applicationId));

        foreach (var userFolder in GetUserFolderLinks())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await EnsureUserFolderLinkAsync(homeDirectory, userFolder.Name, userFolder.Path, cancellationToken).ConfigureAwait(false);
        }
    }

    public string ExpandVariables(string applicationId, string installDirectory, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(value);

        var dataDirectory = _storagePaths.GetApplicationDataDirectory(applicationId);
        var cacheDirectory = _storagePaths.GetApplicationCacheDirectory(applicationId);
        return ExpandValue(value, installDirectory, dataDirectory, cacheDirectory);
    }

    public IReadOnlyDictionary<string, string> Build(
        string applicationId,
        string installDirectory,
        PackageManifest? manifest,
        bool preserveUserProfile = false)
    {
        var dataDirectory = _storagePaths.GetApplicationDataDirectory(applicationId);
        var cacheDirectory = _storagePaths.GetApplicationCacheDirectory(applicationId);
        var tempDirectory = _storagePaths.GetApplicationTemporaryDirectory(applicationId);
        var sandboxHomeDirectory = GetHomeDirectory(applicationId);
        var userDirectory = preserveUserProfile ? GetCurrentUserDirectory() : sandboxHomeDirectory;
        if (string.IsNullOrWhiteSpace(userDirectory))
        {
            userDirectory = sandboxHomeDirectory;
        }

        var roamingDirectory = Path.Combine(sandboxHomeDirectory, "AppData", "Roaming");
        var localDirectory = Path.Combine(sandboxHomeDirectory, "AppData", "Local");
        var userRoot = Path.GetPathRoot(userDirectory) ?? string.Empty;
        var userDrive = userRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var userPath = userDirectory.StartsWith(userRoot, StringComparison.OrdinalIgnoreCase)
            ? userDirectory[userRoot.Length..]
            : userDirectory;
        if (!userPath.StartsWith(Path.DirectorySeparatorChar))
        {
            userPath = $"{Path.DirectorySeparatorChar}{userPath}";
        }

        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = PrependPath(installDirectory),
            ["WINPACK_APP_ID"] = applicationId,
            ["WINPACK_APP_DIR"] = installDirectory,
            ["WINPACK_APP_DATA"] = dataDirectory,
            ["WINPACK_APP_CACHE"] = cacheDirectory,
            ["USERPROFILE"] = userDirectory,
            ["HOME"] = userDirectory,
            ["HOMEDRIVE"] = userDrive,
            ["HOMEPATH"] = userPath,
            ["APPDATA"] = roamingDirectory,
            ["LOCALAPPDATA"] = localDirectory,
            ["XDG_DATA_HOME"] = dataDirectory,
            ["XDG_CONFIG_HOME"] = dataDirectory,
            ["XDG_CACHE_HOME"] = cacheDirectory,
            ["TMP"] = tempDirectory,
            ["TEMP"] = tempDirectory,
            ["TMPDIR"] = tempDirectory,
        };

        if (manifest?.EnvironmentVariables is not null)
        {
            foreach (var environmentVariable in manifest.EnvironmentVariables)
            {
                environment[environmentVariable.Key] = ExpandValue(environmentVariable.Value, installDirectory, dataDirectory, cacheDirectory);
            }
        }

        return environment;
    }

    private async Task EnsureUserFolderLinkAsync(
        string homeDirectory,
        string folderName,
        string targetDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(targetDirectory) || !Path.IsPathFullyQualified(targetDirectory))
            {
                _logger.LogWarning(
                    "Skipped linking the {FolderName} folder into the sandbox home because its target could not be determined",
                    folderName);
                return;
            }

            Directory.CreateDirectory(targetDirectory);
            var linkPath = Path.Combine(homeDirectory, folderName);
            if (TryGetAttributes(linkPath, out var attributes) && (attributes & FileAttributes.ReparsePoint) == 0)
            {
                if ((attributes & FileAttributes.Directory) == 0)
                {
                    _logger.LogWarning(
                        "Skipped linking the {FolderName} folder because a file already exists at {LinkPath}",
                        folderName,
                        linkPath);
                    return;
                }

                if (Directory.EnumerateFileSystemEntries(linkPath).Any())
                {
                    _logger.LogWarning(
                        "Skipped linking the {FolderName} folder because the existing sandbox folder {LinkPath} is not empty",
                        folderName,
                        linkPath);
                    return;
                }

                Directory.Delete(linkPath, recursive: false);
            }

            await DirectoryLink.SynchronizeAsync(
                linkPath,
                targetDirectory,
                $"The {folderName} folder link for the sandbox home",
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or WinPackException)
        {
            _logger.LogWarning(exception, "Could not link the {FolderName} user folder into the sandbox home", folderName);
        }
    }

    private IReadOnlyList<UserFolderLink> GetUserFolderLinks()
    {
        var userProfile = GetCurrentUserDirectory();
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            return [];
        }

        return
        [
            new UserFolderLink("Desktop", GetSpecialFolderDirectory(Environment.SpecialFolder.DesktopDirectory, userProfile, "Desktop")),
            new UserFolderLink("Documents", GetSpecialFolderDirectory(Environment.SpecialFolder.MyDocuments, userProfile, "Documents")),
            new UserFolderLink("Downloads", GetDownloadsDirectory(userProfile)),
            new UserFolderLink("Pictures", GetSpecialFolderDirectory(Environment.SpecialFolder.MyPictures, userProfile, "Pictures")),
            new UserFolderLink("Videos", GetSpecialFolderDirectory(Environment.SpecialFolder.MyVideos, userProfile, "Videos")),
        ];
    }

    private static string GetSpecialFolderDirectory(
        Environment.SpecialFolder specialFolder,
        string userProfile,
        string fallbackName)
    {
        var directory = Environment.GetFolderPath(specialFolder);
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
        {
            directory = Path.Combine(userProfile, fallbackName);
        }

        return directory;
    }

    private static string GetDownloadsDirectory(string userProfile)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var folderIdentifier = DownloadsFolderIdentifier;
                var result = SHGetKnownFolderPath(ref folderIdentifier, 0, IntPtr.Zero, out var pathPointer);
                if (result == 0 && pathPointer != IntPtr.Zero)
                {
                    try
                    {
                        var path = Marshal.PtrToStringUni(pathPointer);
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            return path;
                        }
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(pathPointer);
                    }
                }
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
            }
        }

        return Path.Combine(userProfile, "Downloads");
    }

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            attributes = default;
            return false;
        }
    }

    private static string PrependPath(string installDirectory)
    {
        var currentPath = Environment.GetEnvironmentVariable("PATH");
        return string.IsNullOrEmpty(currentPath)
            ? installDirectory
            : $"{installDirectory}{Path.PathSeparator}{currentPath}";
    }

    private static string ExpandValue(string value, string installDirectory, string dataDirectory, string cacheDirectory) =>
        value
            .Replace(PackageEnvironmentTokens.AppDirectory, installDirectory, StringComparison.OrdinalIgnoreCase)
            .Replace(PackageEnvironmentTokens.AppData, dataDirectory, StringComparison.OrdinalIgnoreCase)
            .Replace(PackageEnvironmentTokens.AppCache, cacheDirectory, StringComparison.OrdinalIgnoreCase);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHGetKnownFolderPath(
        ref Guid folderIdentifier,
        uint flags,
        IntPtr token,
        out IntPtr path);

    private sealed record UserFolderLink(string Name, string Path);
}
