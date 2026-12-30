using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.Persistence;

internal static class DatabaseValue
{
    private const int SqliteConstraintError = 19;
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintUnique = 2067;
    private const int SqliteConstraintForeignKey = 787;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string ToDbString(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseDateTimeOffset(object value, string columnName)
    {
        if (value is string text &&
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedValue))
        {
            return parsedValue;
        }

        throw new DatabaseException($"Column '{columnName}' does not contain a valid timestamp.");
    }

    public static TEnum ParseEnum<TEnum>(object value, string columnName)
        where TEnum : struct, Enum
    {
        if (value is string text &&
            !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) &&
            Enum.TryParse<TEnum>(text, ignoreCase: false, out var parsedValue) &&
            Enum.IsDefined(parsedValue))
        {
            return parsedValue;
        }

        throw new DatabaseException($"Column '{columnName}' contains the unknown {typeof(TEnum).Name} value '{value}'.");
    }

    public static string? GetNullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static string SerializeJson<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static T DeserializeJson<T>(object value, string columnName)
    {
        if (value is string text)
        {
            try
            {
                var deserializedValue = JsonSerializer.Deserialize<T>(text, JsonOptions);
                if (deserializedValue is not null)
                {
                    return deserializedValue;
                }
            }
            catch (JsonException exception)
            {
                throw new DatabaseException($"Column '{columnName}' does not contain valid JSON.", exception);
            }
        }

        throw new DatabaseException($"Column '{columnName}' does not contain valid JSON.");
    }

    public static bool IsUniqueConstraintViolation(SqliteException exception) =>
        exception.SqliteErrorCode == SqliteConstraintError &&
        exception.SqliteExtendedErrorCode is SqliteConstraintPrimaryKey or SqliteConstraintUnique;

    public static bool IsForeignKeyViolation(SqliteException exception) =>
        exception.SqliteErrorCode == SqliteConstraintError &&
        exception.SqliteExtendedErrorCode == SqliteConstraintForeignKey;
}
