using System.Text.RegularExpressions;

namespace WinPack.Core.Validation;

public static class CommandNameValidator
{
    public const int MaxLength = 64;

    private static readonly Regex CommandNamePattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._+-]*$",
        RegexOptions.CultureInvariant);

    public static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name) &&
        name.Length <= MaxLength &&
        CommandNamePattern.IsMatch(name) &&
        WindowsPathRules.IsValidSegment(name);
}
