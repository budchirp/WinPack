using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.Persistence;

namespace WinPack.Infrastructure.Repositories;

public sealed class SqliteApplicationVersionRepository : IApplicationVersionRepository
{
    private const string SelectColumns = "application_id, version, directory, installed_at, is_active";

    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SqliteApplicationVersionRepository> _logger;

    public SqliteApplicationVersionRepository(
        ISqliteConnectionFactory connectionFactory,
        ILogger<SqliteApplicationVersionRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ApplicationVersion>> GetByApplicationIdAsync(
        string applicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT {SelectColumns}
                FROM application_versions
                WHERE application_id = $application_id
                ORDER BY installed_at DESC, version DESC;
                """;
            command.Parameters.AddWithValue("$application_id", applicationId);

            var versions = new List<ApplicationVersion>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                versions.Add(Map(reader));
            }

            return versions;
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"read versions of application '{applicationId}'");
        }
    }

    public async Task<ApplicationVersion?> GetActiveAsync(
        string applicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT {SelectColumns}
                FROM application_versions
                WHERE application_id = $application_id AND is_active = 1
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$application_id", applicationId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"read the active version of application '{applicationId}'");
        }
    }

    private static ApplicationVersion Map(SqliteDataReader reader) => new()
    {
        ApplicationId = reader.GetString(0),
        Version = reader.GetString(1),
        Directory = reader.GetString(2),
        InstalledAt = DatabaseValue.ParseDateTimeOffset(reader.GetValue(3), "installed_at"),
        IsActive = reader.GetInt64(4) == 1,
    };

    private DatabaseException Fail(SqliteException exception, string operation)
    {
        _logger.LogError(exception, "SQLite operation failed: {Operation}", operation);
        return new DatabaseException($"Could not {operation} in the WinPack database.", exception);
    }
}
