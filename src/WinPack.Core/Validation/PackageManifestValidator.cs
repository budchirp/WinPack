using System.Text.RegularExpressions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;

namespace WinPack.Core.Validation;

public static partial class PackageManifestValidator
{
    public const int MaxNameLength = 128;

    public const int MaxDescriptionLength = 2000;

    public const int MaxVersionLength = 64;

    public const int MaxArgumentsLength = 1024;

    public const int MaxCommands = 64;

    public const int MaxEnvironmentVariables = 64;

    public const int MaxEnvironmentValueLength = 4096;

    private const int MaxEnvironmentNameLength = 128;

    private static readonly HashSet<string> SupportedArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "x64", "x86", "arm64",
    };

    private static readonly HashSet<string> SupportedCommandExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".cmd", ".bat",
    };

    private static readonly HashSet<string> ReservedEnvironmentNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "COMSPEC", "WINDIR", "SYSTEMROOT", "SYSTEMDRIVE",
    };

    private static readonly HashSet<string> EnvironmentTokens = new(
        PackageEnvironmentTokens.All,
        StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ManifestValidationError> Validate(PackageManifest? manifest)
    {
        var errors = new List<ManifestValidationError>();
        if (manifest is null)
        {
            errors.Add(new ManifestValidationError("Manifest", "The package manifest is required."));
            return errors;
        }

        if (manifest.FormatVersion != PackageFormat.Version)
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.FormatVersion),
                $"The package format version must be {PackageFormat.Version}."));
        }

        if (!ApplicationIdValidator.IsValid(manifest.Id))
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.Id),
                "The identifier must be 1-100 characters of lowercase letters, digits, '.', '-' or '_', start and end with a letter or digit, and must not contain '..' or be a reserved device name."));
        }

        ValidateDisplayName(manifest.Name, errors);
        ValidateVersion(manifest.Version, errors);
        ValidateOptionalText(manifest.Publisher, nameof(PackageManifest.Publisher), MaxNameLength, errors);
        ValidateOptionalText(manifest.Description, nameof(PackageManifest.Description), MaxDescriptionLength, errors);

        if (string.IsNullOrWhiteSpace(manifest.Architecture) || !SupportedArchitectures.Contains(manifest.Architecture))
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Architecture), "The architecture must be x64, x86 or arm64."));
        }

        if (!Enum.IsDefined(manifest.Kind))
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Kind), "The package kind must be gui or cli."));
        }

        ValidateExecutable(manifest.Executable, errors);
        ValidateCommands(manifest, errors);
        ValidateEnvironment(manifest.EnvironmentVariables, errors);

        if (manifest.LaunchArguments is not null && manifest.LaunchArguments.Length > MaxArgumentsLength)
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.LaunchArguments),
                $"Launch arguments must not exceed {MaxArgumentsLength} characters."));
        }

        return errors;
    }

    public static void EnsureValid(PackageManifest? manifest)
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
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Name), "The name is required."));
        }
        else if (name.Trim().Length > MaxNameLength)
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.Name),
                $"The name must not exceed {MaxNameLength} characters."));
        }
    }

    private static void ValidateVersion(string? version, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Version), "The version is required."));
        }
        else if (version.Length > MaxVersionLength || !SemanticVersionPattern().IsMatch(version))
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.Version),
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

    private static void ValidateExecutable(string? executable, List<ManifestValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Executable), "The executable is required."));
            return;
        }

        if (!WindowsPathRules.IsValidRelativePath(executable))
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.Executable),
                "The executable must be a relative path inside the package payload without '.', '..' or invalid file name characters."));
        }
        else if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Executable), "The executable must be a .exe file."));
        }
    }

    private static void ValidateCommands(PackageManifest manifest, List<ManifestValidationError> errors)
    {
        if (manifest.Commands is null)
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Commands), "Commands must be a list."));
            return;
        }

        if (manifest.Kind == PackageKind.Cli && manifest.Commands.Count == 0)
        {
            errors.Add(new ManifestValidationError(nameof(PackageManifest.Commands), "CLI packages must define at least one command."));
        }

        if (manifest.Commands.Count > MaxCommands)
        {
            errors.Add(new ManifestValidationError(
                nameof(PackageManifest.Commands),
                $"Packages must not define more than {MaxCommands} commands."));
            return;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in manifest.Commands)
        {
            if (command is null)
            {
                errors.Add(new ManifestValidationError(nameof(PackageManifest.Commands), "Each command must have a name and target."));
                continue;
            }

            if (!CommandNameValidator.IsValid(command.Name))
            {
                errors.Add(new ManifestValidationError(
                    nameof(PackageManifest.Commands),
                    $"The command name '{command.Name}' is invalid. Use 1-{CommandNameValidator.MaxLength} letters, digits, '.', '_', '+', or '-', without reserved device names."));
            }
            else if (CommandNameValidator.IsReserved(command.Name))
            {
                errors.Add(new ManifestValidationError(
                    nameof(PackageManifest.Commands),
                    $"The command name '{command.Name}' is reserved for WinPack launcher shims and the WinPack CLI."));
            }
            else if (!names.Add(command.Name))
            {
                errors.Add(new ManifestValidationError(
                    nameof(PackageManifest.Commands),
                    $"The command '{command.Name}' is defined more than once."));
            }

            if (command.Target is null || !WindowsPathRules.IsValidRelativePath(command.Target))
            {
                errors.Add(new ManifestValidationError(
                    nameof(PackageManifest.Commands),
                    $"The target for command '{command.Name}' must be a relative path inside the package payload."));
            }
            else if (!SupportedCommandExtensions.Contains(Path.GetExtension(command.Target)))
            {
                errors.Add(new ManifestValidationError(
                    nameof(PackageManifest.Commands),
                    $"The target for command '{command.Name}' must be an .exe, .cmd or .bat file."));
            }
        }
    }

    private static void ValidateEnvironment(IReadOnlyDictionary<string, string>? environment, List<ManifestValidationError> errors)
    {
        var field = nameof(PackageManifest.EnvironmentVariables);
        if (environment is null)
        {
            errors.Add(new ManifestValidationError(field, "Environment must be an object of variable names and values."));
            return;
        }

        if (environment.Count > MaxEnvironmentVariables)
        {
            errors.Add(new ManifestValidationError(
                field,
                $"Packages must not define more than {MaxEnvironmentVariables} environment variables."));
            return;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var environmentVariable in environment)
        {
            if (!IsValidEnvironmentName(environmentVariable.Key))
            {
                errors.Add(new ManifestValidationError(
                    field,
                    $"The environment variable name '{environmentVariable.Key}' is invalid or reserved."));
            }
            else if (!names.Add(environmentVariable.Key))
            {
                errors.Add(new ManifestValidationError(
                    field,
                    $"The environment variable '{environmentVariable.Key}' is defined more than once."));
            }

            if (environmentVariable.Value is null)
            {
                errors.Add(new ManifestValidationError(field, $"The environment variable '{environmentVariable.Key}' must have a value."));
                continue;
            }

            if (environmentVariable.Value.Length > MaxEnvironmentValueLength)
            {
                errors.Add(new ManifestValidationError(
                    field,
                    $"The value of environment variable '{environmentVariable.Key}' must not exceed {MaxEnvironmentValueLength} characters."));
            }
            else if (environmentVariable.Value.Any(character => character is '\0' or '\r' or '\n' or '"' or '%'))
            {
                errors.Add(new ManifestValidationError(
                    field,
                    $"The value of environment variable '{environmentVariable.Key}' must not contain quotes, percent signs or line breaks."));
            }
            else if (!HasOnlyKnownTokens(environmentVariable.Value))
            {
                errors.Add(new ManifestValidationError(
                    field,
                    $"The value of environment variable '{environmentVariable.Key}' uses an unknown placeholder. Use {string.Join(", ", PackageEnvironmentTokens.All)}."));
            }
        }
    }

    private static bool IsValidEnvironmentName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxEnvironmentNameLength)
        {
            return false;
        }

        if (!(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                return false;
            }
        }

        return !ReservedEnvironmentNames.Contains(name) &&
            !name.StartsWith("WINPACK_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasOnlyKnownTokens(string value)
    {
        var matches = EnvironmentTokenPattern().Matches(value);
        foreach (Match match in matches)
        {
            if (!EnvironmentTokens.Contains(match.Value))
            {
                return false;
            }
        }

        var remainder = EnvironmentTokenPattern().Replace(value, string.Empty);
        return !remainder.Contains("${", StringComparison.Ordinal);
    }

    [GeneratedRegex(
        "^(0|[1-9]\\d*)\\.(0|[1-9]\\d*)\\.(0|[1-9]\\d*)(?:-(?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*)(?:\\.(?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*))*)?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SemanticVersionPattern();

    [GeneratedRegex("\\$\\{[^}]*\\}", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentTokenPattern();
}
