using WinPack.Core.Abstractions;
using WinPack.Core.Models;
using WinPack.Core.Packages;

namespace WinPack.Infrastructure.Services;

public sealed class SandboxEnvironmentService
{
    private readonly IWinPackPaths _paths;

    public SandboxEnvironmentService(IWinPackPaths paths)
    {
        _paths = paths;
    }

    public string GetHomeDirectory(string applicationId) =>
        Path.Combine(_paths.GetApplicationDataDirectory(applicationId), "home");

    public void EnsureApplicationDirectories(string applicationId)
    {
        var dataDirectory = _paths.GetApplicationDataDirectory(applicationId);
        var homeDirectory = GetHomeDirectory(applicationId);
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(homeDirectory);
        Directory.CreateDirectory(Path.Combine(homeDirectory, "AppData", "Roaming"));
        Directory.CreateDirectory(Path.Combine(homeDirectory, "AppData", "Local"));
        Directory.CreateDirectory(_paths.GetApplicationTempDirectory(applicationId));
    }

    public string ExpandVariables(string applicationId, string installDirectory, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(value);

        var dataDirectory = _paths.GetApplicationDataDirectory(applicationId);
        var cacheDirectory = _paths.GetApplicationCacheDirectory(applicationId);
        return ExpandValue(value, installDirectory, dataDirectory, cacheDirectory);
    }

    public IReadOnlyDictionary<string, string> Build(
        string applicationId,
        string installDirectory,
        PackageManifest? manifest)
    {
        var dataDirectory = _paths.GetApplicationDataDirectory(applicationId);
        var cacheDirectory = _paths.GetApplicationCacheDirectory(applicationId);
        var tempDirectory = _paths.GetApplicationTempDirectory(applicationId);
        var homeDirectory = GetHomeDirectory(applicationId);
        var roamingDirectory = Path.Combine(homeDirectory, "AppData", "Roaming");
        var localDirectory = Path.Combine(homeDirectory, "AppData", "Local");
        var homeRoot = Path.GetPathRoot(homeDirectory) ?? string.Empty;
        var homeDrive = homeRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var homePath = homeDirectory.StartsWith(homeRoot, StringComparison.OrdinalIgnoreCase)
            ? homeDirectory[homeRoot.Length..]
            : homeDirectory;
        if (!homePath.StartsWith(Path.DirectorySeparatorChar))
        {
            homePath = $"{Path.DirectorySeparatorChar}{homePath}";
        }

        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = PrependPath(installDirectory),
            ["WINPACK_APP_ID"] = applicationId,
            ["WINPACK_APP_DIR"] = installDirectory,
            ["WINPACK_APP_DATA"] = dataDirectory,
            ["WINPACK_APP_CACHE"] = cacheDirectory,
            ["USERPROFILE"] = homeDirectory,
            ["HOME"] = homeDirectory,
            ["HOMEDRIVE"] = homeDrive,
            ["HOMEPATH"] = homePath,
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
            foreach (var pair in manifest.EnvironmentVariables)
            {
                environment[pair.Key] = ExpandValue(pair.Value, installDirectory, dataDirectory, cacheDirectory);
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
