using WinPack.Core.Validation;

namespace WinPack.Core.Exceptions;

public sealed class ManifestValidationException : WinPackException
{
    public ManifestValidationException(IReadOnlyList<ManifestValidationError> errors)
        : base(BuildMessage(errors))
    {
        Errors = errors;
    }

    public IReadOnlyList<ManifestValidationError> Errors { get; }

    private static string BuildMessage(IReadOnlyList<ManifestValidationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        var details = string.Join(" ", errors.Select(error => $"{error.Field}: {error.Message}"));
        return $"The application manifest is invalid. {details}";
    }
}
