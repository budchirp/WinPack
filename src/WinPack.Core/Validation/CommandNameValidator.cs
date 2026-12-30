using System.Text.RegularExpressions;

namespace WinPack.Core.Validation;

public static partial class CommandNameValidator
{
    public const int MaxLength = 64;

    public static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name) &&
        name.Length <= MaxLength &&
        CommandNamePattern().IsMatch(name) &&
        WindowsPathRules.IsValidSegment(name);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CommandNamePattern();
}
