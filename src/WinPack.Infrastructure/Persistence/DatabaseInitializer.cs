using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.Persistence;

public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(ISqliteConnectionFactory connectionFactory, ILogger<DatabaseInitializer> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await EnableWriteAheadLoggingAsync(connection, cancellationToken).ConfigureAwait(false);

            var currentVersion = await GetSchemaVersionAsync(connection, cancellationToken).ConfigureAwait(false);
            var latestVersion = DatabaseMigrations.LatestVersion;

            if (currentVersion > latestVersion)
            {
                throw new DatabaseException(
                    $"The WinPack database has schema version {currentVersion}, but this version of WinPack only supports up to version {latestVersion}. " +
                    "It was probably created by a newer WinPack build.");
            }

            if (currentVersion == latestVersion)
            {
                _logger.LogDebug("WinPack database schema is up to date at version {SchemaVersion}", currentVersion);
                return;
            }

            foreach (var migration in DatabaseMigrations.All.Where(migration => migration.Version > currentVersion).OrderBy(migration => migration.Version))
            {
                await ApplyMigrationAsync(connection, migration, cancellationToken).ConfigureAwait(false);
                _logger.LogInformation(
                    "Applied database migration {SchemaVersion}: {MigrationName}",
                    migration.Version,
                    migration.Name);
            }
        }
        catch (SqliteException exception)
        {
            throw new DatabaseException("The WinPack database could not be initialized.", exception);
        }
    }

    private static async Task EnableWriteAheadLoggingAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL;";
        await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> GetSchemaVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var schemaVersionValue = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(schemaVersionValue, CultureInfo.InvariantCulture);
    }

    private static async Task ApplyMigrationAsync(SqliteConnection connection, DatabaseMigration migration, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var migrationCommand = connection.CreateCommand())
        {
            migrationCommand.Transaction = (SqliteTransaction)transaction;
            migrationCommand.CommandText = migration.Sql;
            await migrationCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.Transaction = (SqliteTransaction)transaction;
            versionCommand.CommandText = $"PRAGMA user_version = {migration.Version.ToString(CultureInfo.InvariantCulture)};";
            await versionCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
