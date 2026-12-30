using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.Persistence;

namespace WinPack.Infrastructure.Repositories;

public sealed class SqliteInstallationRepository : IInstallationRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SqliteInstallationRepository> _logger;

    public SqliteInstallationRepository(
        ISqliteConnectionFactory connectionFactory,
        ILogger<SqliteInstallationRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<InstallationRecord?> GetByApplicationIdAsync(
        string applicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT application_id, installed_files, created_directories, created_shortcuts, tracked_registry_changes
                FROM installation_records
                WHERE application_id = $application_id
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$application_id", applicationId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"read the installation record of application '{applicationId}'");
        }
    }

    public async Task SaveAsync(InstallationRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO installation_records
                    (application_id, installed_files, created_directories, created_shortcuts, tracked_registry_changes)
                VALUES
                    ($application_id, $installed_files, $created_directories, $created_shortcuts, $tracked_registry_changes)
                ON CONFLICT (application_id) DO UPDATE SET
                    installed_files = excluded.installed_files,
                    created_directories = excluded.created_directories,
                    created_shortcuts = excluded.created_shortcuts,
                    tracked_registry_changes = excluded.tracked_registry_changes;
                """;
            command.Parameters.AddWithValue("$application_id", record.ApplicationId);
            command.Parameters.AddWithValue("$installed_files", DbValue.SerializeJson(record.InstalledFiles));
            command.Parameters.AddWithValue("$created_directories", DbValue.SerializeJson(record.CreatedDirectories));
            command.Parameters.AddWithValue("$created_shortcuts", DbValue.SerializeJson(record.CreatedShortcuts));
            command.Parameters.AddWithValue("$tracked_registry_changes", DbValue.SerializeJson(record.TrackedRegistryChanges));

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Saved the installation record of application {ApplicationId}", record.ApplicationId);
        }
        catch (SqliteException ex) when (DbValue.IsForeignKeyViolation(ex))
        {
            throw new EntityNotFoundException(nameof(Application), record.ApplicationId);
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"save the installation record of application '{record.ApplicationId}'");
        }
    }

    public async Task<bool> DeleteAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM installation_records WHERE application_id = $application_id;";
            command.Parameters.AddWithValue("$application_id", applicationId);

            var affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return affectedRows > 0;
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"delete the installation record of application '{applicationId}'");
        }
    }

    private static InstallationRecord Map(SqliteDataReader reader) => new()
    {
        ApplicationId = reader.GetString(0),
        InstalledFiles = DbValue.DeserializeJson<List<string>>(reader.GetValue(1), "installed_files"),
        CreatedDirectories = DbValue.DeserializeJson<List<string>>(reader.GetValue(2), "created_directories"),
        CreatedShortcuts = DbValue.DeserializeJson<List<CreatedShortcut>>(reader.GetValue(3), "created_shortcuts"),
        TrackedRegistryChanges = DbValue.DeserializeJson<List<TrackedRegistryChange>>(reader.GetValue(4), "tracked_registry_changes"),
    };

    private DatabaseException Fail(SqliteException exception, string operation)
    {
        _logger.LogError(exception, "SQLite operation failed: {Operation}", operation);
        return new DatabaseException($"Could not {operation} in the WinPack database.", exception);
    }
}
