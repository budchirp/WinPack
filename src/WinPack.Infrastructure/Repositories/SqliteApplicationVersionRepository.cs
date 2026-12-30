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
        catch (SqliteException ex)
        {
            throw Fail(ex, $"read versions of application '{applicationId}'");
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
        catch (SqliteException ex)
        {
            throw Fail(ex, $"read the active version of application '{applicationId}'");
        }
    }

    public async Task AddAsync(ApplicationVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var key = $"{version.ApplicationId}@{version.Version}";

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            if (version.IsActive)
            {
                await using var deactivate = connection.CreateCommand();
                deactivate.Transaction = transaction;
                deactivate.CommandText = """
                    UPDATE application_versions
                    SET is_active = 0
                    WHERE application_id = $application_id AND is_active = 1;
                    """;
                deactivate.Parameters.AddWithValue("$application_id", version.ApplicationId);
                await deactivate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = $"""
                    INSERT INTO application_versions ({SelectColumns})
                    VALUES ($application_id, $version, $directory, $installed_at, $is_active);
                    """;
                insert.Parameters.AddWithValue("$application_id", version.ApplicationId);
                insert.Parameters.AddWithValue("$version", version.Version);
                insert.Parameters.AddWithValue("$directory", version.Directory);
                insert.Parameters.AddWithValue("$installed_at", DbValue.ToDbString(version.InstalledAt));
                insert.Parameters.AddWithValue("$is_active", version.IsActive ? 1 : 0);
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Added version {Version} of application {ApplicationId}", version.Version, version.ApplicationId);
        }
        catch (SqliteException ex) when (DbValue.IsUniqueConstraintViolation(ex))
        {
            throw new DuplicateEntityException(nameof(ApplicationVersion), key);
        }
        catch (SqliteException ex) when (DbValue.IsForeignKeyViolation(ex))
        {
            throw new EntityNotFoundException(nameof(Application), version.ApplicationId);
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"add version '{key}'");
        }
    }

    public async Task SetActiveAsync(
        string applicationId,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            await using (var deactivate = connection.CreateCommand())
            {
                deactivate.Transaction = transaction;
                deactivate.CommandText = """
                    UPDATE application_versions
                    SET is_active = 0
                    WHERE application_id = $application_id AND is_active = 1;
                    """;
                deactivate.Parameters.AddWithValue("$application_id", applicationId);
                await deactivate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var affectedRows = 0;
            await using (var activate = connection.CreateCommand())
            {
                activate.Transaction = transaction;
                activate.CommandText = """
                    UPDATE application_versions
                    SET is_active = 1
                    WHERE application_id = $application_id AND version = $version;
                    """;
                activate.Parameters.AddWithValue("$application_id", applicationId);
                activate.Parameters.AddWithValue("$version", version);
                affectedRows = await activate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (affectedRows == 0)
            {
                throw new EntityNotFoundException(nameof(ApplicationVersion), $"{applicationId}@{version}");
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Activated version {Version} of application {ApplicationId}", version, applicationId);
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"activate version '{applicationId}@{version}'");
        }
    }

    public async Task<bool> DeleteAsync(
        string applicationId,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM application_versions WHERE application_id = $application_id AND version = $version;";
            command.Parameters.AddWithValue("$application_id", applicationId);
            command.Parameters.AddWithValue("$version", version);

            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"delete version '{applicationId}@{version}'");
        }
    }

    private static ApplicationVersion Map(SqliteDataReader reader) => new()
    {
        ApplicationId = reader.GetString(0),
        Version = reader.GetString(1),
        Directory = reader.GetString(2),
        InstalledAt = DbValue.ParseDateTimeOffset(reader.GetValue(3), "installed_at"),
        IsActive = reader.GetInt64(4) == 1,
    };

    private DatabaseException Fail(SqliteException exception, string operation)
    {
        _logger.LogError(exception, "SQLite operation failed: {Operation}", operation);
        return new DatabaseException($"Could not {operation} in the WinPack database.", exception);
    }
}
