using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.Persistence;

namespace WinPack.Infrastructure.Repositories;

public sealed class SqliteApplicationRepository : IApplicationRepository
{
    private const string SelectColumns =
        "id, name, description, publisher, current_version, install_directory, executable_path, " +
        "installed_at, updated_at, installation_type, status";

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
            command.CommandText = $"SELECT {SelectColumns} FROM applications ORDER BY name COLLATE NOCASE, id;";

            var applications = new List<Application>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applications.Add(Map(reader));
            }

            return applications;
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, "read applications");
        }
    }

    public async Task<Application?> GetByIdAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {SelectColumns} FROM applications WHERE id = $id LIMIT 1;";
            command.Parameters.AddWithValue("$id", applicationId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"read application '{applicationId}'");
        }
    }

    public async Task AddAsync(Application application, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                INSERT INTO applications ({SelectColumns})
                VALUES ($id, $name, $description, $publisher, $current_version, $install_directory, $executable_path,
                        $installed_at, $updated_at, $installation_type, $status);
                """;
            AddParameters(command, application);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Added application {ApplicationId} to the library", application.Id);
        }
        catch (SqliteException ex) when (DbValue.IsUniqueConstraintViolation(ex))
        {
            throw new DuplicateEntityException(nameof(Application), application.Id);
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"add application '{application.Id}'");
        }
    }

    public async Task UpdateAsync(Application application, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);

        try
        {
            await using var connection = await _connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE applications
                SET name = $name,
                    description = $description,
                    publisher = $publisher,
                    current_version = $current_version,
                    install_directory = $install_directory,
                    executable_path = $executable_path,
                    installed_at = $installed_at,
                    updated_at = $updated_at,
                    installation_type = $installation_type,
                    status = $status
                WHERE id = $id;
                """;
            AddParameters(command, application);

            var affectedRows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affectedRows == 0)
            {
                throw new EntityNotFoundException(nameof(Application), application.Id);
            }

            _logger.LogInformation("Updated application {ApplicationId} in the library", application.Id);
        }
        catch (SqliteException ex)
        {
            throw Fail(ex, $"update application '{application.Id}'");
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
        catch (SqliteException ex)
        {
            throw Fail(ex, $"delete application '{applicationId}'");
        }
    }

    private static void AddParameters(SqliteCommand command, Application application)
    {
        command.Parameters.AddWithValue("$id", application.Id);
        command.Parameters.AddWithValue("$name", application.Name);
        command.Parameters.AddWithValue("$description", (object?)application.Description ?? DBNull.Value);
        command.Parameters.AddWithValue("$publisher", (object?)application.Publisher ?? DBNull.Value);
        command.Parameters.AddWithValue("$current_version", application.CurrentVersion);
        command.Parameters.AddWithValue("$install_directory", application.InstallDirectory);
        command.Parameters.AddWithValue("$executable_path", application.ExecutablePath);
        command.Parameters.AddWithValue("$installed_at", DbValue.ToDbString(application.InstalledAt));
        command.Parameters.AddWithValue("$updated_at", DbValue.ToDbString(application.UpdatedAt));
        command.Parameters.AddWithValue("$installation_type", application.InstallationType.ToString());
        command.Parameters.AddWithValue("$status", application.Status.ToString());
    }

    private static Application Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        Description = DbValue.GetNullableString(reader, 2),
        Publisher = DbValue.GetNullableString(reader, 3),
        CurrentVersion = reader.GetString(4),
        InstallDirectory = reader.GetString(5),
        ExecutablePath = reader.GetString(6),
        InstalledAt = DbValue.ParseDateTimeOffset(reader.GetValue(7), "installed_at"),
        UpdatedAt = DbValue.ParseDateTimeOffset(reader.GetValue(8), "updated_at"),
        InstallationType = DbValue.ParseEnum<InstallationType>(reader.GetValue(9), "installation_type"),
        Status = DbValue.ParseEnum<ApplicationStatus>(reader.GetValue(10), "status"),
    };

    private DatabaseException Fail(SqliteException exception, string operation)
    {
        _logger.LogError(exception, "SQLite operation failed: {Operation}", operation);
        return new DatabaseException($"Could not {operation} in the WinPack database.", exception);
    }
}
