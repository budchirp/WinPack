using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace WinPack.Core.Validation;

public static partial class ApplicationIdValidator
{
    public const int MaxLength = 100;

    public static bool IsValid([NotNullWhen(true)] string? applicationId)
    {
        if (string.IsNullOrEmpty(applicationId) || applicationId.Length > MaxLength)
        {
            return false;
        }

        if (applicationId.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (!IdentifierPattern().IsMatch(applicationId))
        {
            return false;
        }

        return WindowsPathRules.IsValidSegment(applicationId);
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9._-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();
}
