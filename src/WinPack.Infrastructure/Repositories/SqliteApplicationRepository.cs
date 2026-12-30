using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.Persistence;

namespace WinPack.Infrastructure.Repositories;

public sealed class SqliteApplicationRepository : IApplicationRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SqliteApplicationRepository> _logger;

    public SqliteApplicationRepository(
        ISqliteConnectionFactory connectionFactory,
        ILogger<SqliteApplicationRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyList<Application>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {ApplicationDatabaseMapping.Columns} FROM applications ORDER BY name COLLATE NOCASE, id;";

            var applications = new List<Application>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applications.Add(ApplicationDatabaseMapping.Map(reader));
            }

            return applications;
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, "read applications");
        }
    }

    public async Task<Application?> GetByIdAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {ApplicationDatabaseMapping.Columns} FROM applications WHERE id = $id LIMIT 1;";
            command.Parameters.AddWithValue("$id", applicationId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? ApplicationDatabaseMapping.Map(reader)
                : null;
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"read application '{applicationId}'");
        }
    }

    public async Task<bool> DeleteAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM applications WHERE id = $id;";
            command.Parameters.AddWithValue("$id", applicationId);

            var affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affectedRows > 0)
            {
                _logger.LogInformation("Removed application {ApplicationId} from the library", applicationId);
            }

            return affectedRows > 0;
        }
        catch (SqliteException exception)
        {
            throw Fail(exception, $"delete application '{applicationId}'");
        }
    }

    private DatabaseException Fail(SqliteException exception, string operation)
    {
        _logger.LogError(exception, "SQLite operation failed: {Operation}", operation);
        return new DatabaseException($"Could not {operation} in the WinPack database.", exception);
    }
}
