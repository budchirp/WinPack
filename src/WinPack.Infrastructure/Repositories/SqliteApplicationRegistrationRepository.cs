using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.Persistence;

namespace WinPack.Infrastructure.Repositories;

public sealed class SqliteApplicationRegistrationRepository : IApplicationRegistrationRepository
{
    private const string DeactivateVersionsSql = """
        UPDATE application_versions
        SET is_active = 0
        WHERE application_id = $application_id AND is_active = 1;
        """;

    private const string InsertVersionSql = """
        INSERT INTO application_versions (application_id, version, directory, installed_at, is_active)
        VALUES ($application_id, $version, $directory, $installed_at, $is_active);
        """;

    private const string SaveInstallationRecordSql = """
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

    private const string ActivateVersionSql = """
        UPDATE application_versions
        SET is_active = 1
        WHERE application_id = $application_id AND version = $version;
        """;

    private const string DeleteVersionSql = """
        DELETE FROM application_versions
        WHERE application_id = $application_id AND version = $version;
        """;

    private const string DeleteApplicationSql = "DELETE FROM applications WHERE id = $application_id;";

    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SqliteApplicationRegistrationRepository> _logger;

    public SqliteApplicationRegistrationRepository(
        ISqliteConnectionFactory connectionFactory,
        ILogger<SqliteApplicationRegistrationRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task RegisterAsync(
        Application application,
        ApplicationVersion version,
        InstallationRecord installationRecord,
        bool isNewApplication,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(installationRecord);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            await SaveApplicationAsync(connection, transaction, application, isNewApplication, cancellationToken).ConfigureAwait(false);
            await DeactivateVersionsAsync(connection, transaction, application.Id, cancellationToken).ConfigureAwait(false);
            await InsertVersionAsync(connection, transaction, version, cancellationToken).ConfigureAwait(false);
            await SaveInstallationRecordAsync(connection, transaction, installationRecord, cancellationToken).ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "Registered application {ApplicationId} version {Version}",
                application.Id,
                version.Version);
        }
        catch (SqliteException exception) when (DatabaseValue.IsUniqueConstraintViolation(exception))
        {
            if (isNewApplication)
            {
                throw new DuplicateEntityException(nameof(Application), application.Id);
            }

            throw new DuplicateEntityException(nameof(ApplicationVersion), $"{application.Id}@{version.Version}");
        }
        catch (SqliteException exception) when (DatabaseValue.IsForeignKeyViolation(exception))
        {
            throw new EntityNotFoundException(nameof(Application), application.Id);
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"register application '{application.Id}' version '{version.Version}'");
        }
    }

    public async Task ActivateVersionAsync(
        Application application,
        string activeVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeVersion);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            await UpdateApplicationAsync(connection, transaction, application, cancellationToken).ConfigureAwait(false);
            await DeactivateVersionsAsync(connection, transaction, application.Id, cancellationToken).ConfigureAwait(false);

            await using (var activateCommand = connection.CreateCommand())
            {
                activateCommand.Transaction = transaction;
                activateCommand.CommandText = ActivateVersionSql;
                activateCommand.Parameters.AddWithValue("$application_id", application.Id);
                activateCommand.Parameters.AddWithValue("$version", activeVersion);
                var affectedRows = await activateCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                if (affectedRows == 0)
                {
                    throw new EntityNotFoundException(nameof(ApplicationVersion), $"{application.Id}@{activeVersion}");
                }
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Activated version {Version} of application {ApplicationId}", activeVersion, application.Id);
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"activate version '{application.Id}@{activeVersion}'");
        }
    }

    public async Task RevertRegistrationAsync(
        string applicationId,
        string version,
        string? previousActiveVersion,
        Application? previousApplication,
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

            if (previousApplication is null)
            {
                await using var deleteApplicationCommand = connection.CreateCommand();
                deleteApplicationCommand.Transaction = transaction;
                deleteApplicationCommand.CommandText = DeleteApplicationSql;
                deleteApplicationCommand.Parameters.AddWithValue("$application_id", applicationId);
                await deleteApplicationCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await using (var deleteVersionCommand = connection.CreateCommand())
                {
                    deleteVersionCommand.Transaction = transaction;
                    deleteVersionCommand.CommandText = DeleteVersionSql;
                    deleteVersionCommand.Parameters.AddWithValue("$application_id", applicationId);
                    deleteVersionCommand.Parameters.AddWithValue("$version", version);
                    await deleteVersionCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                if (previousActiveVersion is not null)
                {
                    await using var restoreVersionCommand = connection.CreateCommand();
                    restoreVersionCommand.Transaction = transaction;
                    restoreVersionCommand.CommandText = ActivateVersionSql;
                    restoreVersionCommand.Parameters.AddWithValue("$application_id", applicationId);
                    restoreVersionCommand.Parameters.AddWithValue("$version", previousActiveVersion);
                    await restoreVersionCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await UpdateApplicationAsync(connection, transaction, previousApplication, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogWarning(
                "Reverted registration of application {ApplicationId} version {Version}",
                applicationId,
                version);
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"revert registration of application '{applicationId}' version '{version}'");
        }
    }

    private static async Task SaveApplicationAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Application application,
        bool isNewApplication,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = isNewApplication ? ApplicationDatabaseMapping.InsertSql : ApplicationDatabaseMapping.UpdateSql;
        ApplicationDatabaseMapping.AddParameters(command, application);
        var affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (!isNewApplication && affectedRows == 0)
        {
            throw new EntityNotFoundException(nameof(Application), application.Id);
        }
    }

    private static async Task UpdateApplicationAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Application application,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = ApplicationDatabaseMapping.UpdateSql;
        ApplicationDatabaseMapping.AddParameters(command, application);
        var affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (affectedRows == 0)
        {
            throw new EntityNotFoundException(nameof(Application), application.Id);
        }
    }

    private static async Task DeactivateVersionsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string applicationId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = DeactivateVersionsSql;
        command.Parameters.AddWithValue("$application_id", applicationId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task InsertVersionAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ApplicationVersion version,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InsertVersionSql;
        command.Parameters.AddWithValue("$application_id", version.ApplicationId);
        command.Parameters.AddWithValue("$version", version.Version);
        command.Parameters.AddWithValue("$directory", version.Directory);
        command.Parameters.AddWithValue("$installed_at", DatabaseValue.ToDbString(version.InstalledAt));
        command.Parameters.AddWithValue("$is_active", version.IsActive ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task SaveInstallationRecordAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        InstallationRecord installationRecord,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SaveInstallationRecordSql;
        command.Parameters.AddWithValue("$application_id", installationRecord.ApplicationId);
        command.Parameters.AddWithValue("$installed_files", DatabaseValue.SerializeJson(installationRecord.InstalledFiles));
        command.Parameters.AddWithValue("$created_directories", "[]");
        command.Parameters.AddWithValue("$created_shortcuts", "[]");
        command.Parameters.AddWithValue("$tracked_registry_changes", "[]");
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private DatabaseException Fail(SqliteException exception, string operation)
    {
        _logger.LogError(exception, "SQLite operation failed: {Operation}", operation);
        return new DatabaseException($"Could not {operation} in the WinPack database.", exception);
    }
}
