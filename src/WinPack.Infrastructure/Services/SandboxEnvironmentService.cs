using WinPack.Core.Abstractions;
using WinPack.Core.Models;
using WinPack.Core.Packages;

namespace WinPack.Infrastructure.Services;

public sealed class SandboxEnvironmentService
{
    private readonly IWinPackStoragePaths _storagePaths;

    public SandboxEnvironmentService(IWinPackStoragePaths storagePaths)
    {
        _storagePaths = storagePaths;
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

    public void EnsureApplicationDirectories(string applicationId)
    {
        var dataDirectory = _storagePaths.GetApplicationDataDirectory(applicationId);
        var homeDirectory = GetHomeDirectory(applicationId);
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(homeDirectory);
        Directory.CreateDirectory(Path.Combine(homeDirectory, "AppData", "Roaming"));
        Directory.CreateDirectory(Path.Combine(homeDirectory, "AppData", "Local"));
        Directory.CreateDirectory(_storagePaths.GetApplicationTemporaryDirectory(applicationId));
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
}
