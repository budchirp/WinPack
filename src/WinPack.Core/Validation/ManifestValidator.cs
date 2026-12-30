using System.Text.RegularExpressions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;

namespace WinPack.Core.Validation;

public static partial class ManifestValidator
{
    public const int MaxNameLength = 128;

    public const int MaxDescriptionLength = 2000;

    public const int MaxVersionLength = 64;

    public const int MaxArgumentsLength = 1024;

    private static readonly HashSet<string> SupportedArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "x64", "x86", "arm64",
    };

    public static IReadOnlyList<ManifestValidationError> Validate(ApplicationManifest? manifest)
    {
        var errors = new List<ManifestValidationError>();
        if (manifest is null)
        {
            errors.Add(new ManifestValidationError("Manifest", "The manifest is required."));
            return errors;
        }

        if (!ApplicationIdValidator.IsValid(manifest.Id))
        {
            errors.Add(new ManifestValidationError(
                nameof(ApplicationManifest.Id),
                "The identifier must be 1-100 characters of lowercase letters, digits, '.', '-' or '_', start and end with a letter or digit, and must not contain '..' or be a reserved device name."));
        }

        ValidateDisplayName(manifest.Name, errors);
        ValidateVersion(manifest.Version, errors);
        ValidateOptionalText(manifest.Publisher, nameof(ApplicationManifest.Publisher), MaxNameLength, errors);
        ValidateOptionalText(manifest.Description, nameof(ApplicationManifest.Description), MaxDescriptionLength, errors);
        ValidateArchitecture(manifest.Architecture, errors);
        ValidateDownloadUrl(manifest.DownloadUrl, errors);
        ValidateChecksum(manifest.Checksum, errors);
        ValidateExecutable(manifest.Executable, errors);
        ValidateDataDirectory(manifest.DataDirectory, errors);
        ValidateInstallationConfiguration(manifest.InstallationConfiguration, errors);

        return errors;
    }

    public static void EnsureValid(ApplicationManifest? manifest)
    {
        var errors = Validate(manifest);
        if (errors.Count > 0)
        {
            throw new ManifestValidationException(errors);
        }
    }

    private static void ValidateDisplayName(string? name, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.Name), "The name is required."));
        }
        else if (name.Trim().Length > MaxNameLength)
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.Name), $"The name must not exceed {MaxNameLength} characters."));
        }
    }

    private static void ValidateVersion(string? version, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.Version), "The version is required."));
        }
        else if (version.Length > MaxVersionLength || !SemanticVersionPattern().IsMatch(version))
        {
            errors.Add(new ManifestValidationError(
                nameof(ApplicationManifest.Version),
                $"The version must be a semantic version such as 1.2.0, no longer than {MaxVersionLength} characters."));
        }
    }

    private static void ValidateOptionalText(string? value, string field, int maxLength, List<ManifestValidationError> errors)
    {
        if (value is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new ManifestValidationError(field, "The value must not be blank when it is provided."));
        }
        else if (value.Trim().Length > maxLength)
        {
            errors.Add(new ManifestValidationError(field, $"The value must not exceed {maxLength} characters."));
        }
    }

    private static void ValidateArchitecture(string? architecture, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(architecture) || !SupportedArchitectures.Contains(architecture))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.Architecture), "The architecture must be x64, x86 or arm64."));
        }
    }

    private static void ValidateDownloadUrl(string? downloadUrl, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.DownloadUrl), "The download URL is required."));
            return;
        }

        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.DownloadUrl), "The download URL must be an absolute HTTP or HTTPS URL."));
        }
    }

    private static void ValidateChecksum(string? checksum, List<ManifestValidationError> errors)
    {
        if (checksum is null)
        {
            return;
        }

        if (!ChecksumPattern().IsMatch(checksum))
        {
            errors.Add(new ManifestValidationError(
                nameof(ApplicationManifest.Checksum),
                "The checksum must be a SHA-256 digest of 64 hexadecimal characters, optionally prefixed with 'sha256:'."));
        }
    }

    private static void ValidateExecutable(string? executable, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.Executable), "The executable is required."));
            return;
        }

        if (!WindowsPathRules.IsValidRelativePath(executable))
        {
            errors.Add(new ManifestValidationError(
                nameof(ApplicationManifest.Executable),
                "The executable must be a relative path inside the installation directory without '.', '..' or invalid file name characters."));
        }
        else if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new ManifestValidationError(nameof(ApplicationManifest.Executable), "The executable must be a .exe file."));
        }
    }

    private static void ValidateDataDirectory(string? dataDirectory, List<ManifestValidationError> errors)
    {
        if (dataDirectory is not null && !WindowsPathRules.IsValidRelativePath(dataDirectory))
        {
            errors.Add(new ManifestValidationError(
                nameof(ApplicationManifest.DataDirectory),
                "The data directory must be a relative path without '.', '..' or invalid file name characters."));
        }
    }

    private static void ValidateInstallationConfiguration(InstallationConfiguration? configuration, List<ManifestValidationError> errors)
    {
        const string field = nameof(ApplicationManifest.InstallationConfiguration);

        if (configuration is null)
        {
            errors.Add(new ManifestValidationError(field, "The installation configuration is required."));
            return;
        }

        if (configuration.Type is not (InstallationType.Archive or InstallationType.Portable))
        {
            errors.Add(new ManifestValidationError(
                $"{field}.{nameof(InstallationConfiguration.Type)}",
                $"The installation type '{configuration.Type}' is not supported yet. Use Archive or Portable."));
        }

        if (configuration.LaunchArguments is not null && configuration.LaunchArguments.Length > MaxArgumentsLength)
        {
            errors.Add(new ManifestValidationError(
                $"{field}.{nameof(InstallationConfiguration.LaunchArguments)}",
                $"Launch arguments must not exceed {MaxArgumentsLength} characters."));
        }

        if (configuration.ShortcutName is not null && !WindowsPathRules.IsValidSegment(configuration.ShortcutName))
        {
            errors.Add(new ManifestValidationError(
                $"{field}.{nameof(InstallationConfiguration.ShortcutName)}",
                "The shortcut name must be a valid Windows file name without path separators."));
        }
    }

    [GeneratedRegex(
        "^(0|[1-9]\\d*)\\.(0|[1-9]\\d*)\\.(0|[1-9]\\d*)(?:-(?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*)(?:\\.(?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*))*)?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SemanticVersionPattern();

    [GeneratedRegex("^(?:[sS][hH][aA]256:)?[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ChecksumPattern();
}
