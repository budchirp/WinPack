using Microsoft.Data.Sqlite;
using WinPack.Core.Enums;
using WinPack.Core.Models;
using WinPack.Infrastructure.Persistence;

namespace WinPack.Infrastructure.Repositories;

internal static class ApplicationDatabaseMapping
{
    public const string Columns =
        "id, name, description, publisher, current_version, install_directory, executable_path, " +
        "installed_at, updated_at, installation_type, status";

    public static readonly string InsertSql = $"""
        INSERT INTO applications ({Columns})
        VALUES ($id, $name, $description, $publisher, $current_version, $install_directory, $executable_path,
                $installed_at, $updated_at, $installation_type, $status);
        """;

    public static readonly string UpdateSql = """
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

    public static void AddParameters(SqliteCommand command, Application application)
    {
        command.Parameters.AddWithValue("$id", application.Id);
        command.Parameters.AddWithValue("$name", application.Name);
        command.Parameters.AddWithValue("$description", (object?)application.Description ?? DBNull.Value);
        command.Parameters.AddWithValue("$publisher", (object?)application.Publisher ?? DBNull.Value);
        command.Parameters.AddWithValue("$current_version", application.CurrentVersion);
        command.Parameters.AddWithValue("$install_directory", application.InstallDirectory);
        command.Parameters.AddWithValue("$executable_path", application.ExecutablePath);
        command.Parameters.AddWithValue("$installed_at", DatabaseValue.ToDbString(application.InstalledAt));
        command.Parameters.AddWithValue("$updated_at", DatabaseValue.ToDbString(application.UpdatedAt));
        command.Parameters.AddWithValue("$installation_type", application.InstallationType.ToString());
        command.Parameters.AddWithValue("$status", application.Status.ToString());
    }

    public static Application Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        Description = DatabaseValue.GetNullableString(reader, 2),
        Publisher = DatabaseValue.GetNullableString(reader, 3),
        CurrentVersion = reader.GetString(4),
        InstallDirectory = reader.GetString(5),
        ExecutablePath = reader.GetString(6),
        InstalledAt = DatabaseValue.ParseDateTimeOffset(reader.GetValue(7), "installed_at"),
        UpdatedAt = DatabaseValue.ParseDateTimeOffset(reader.GetValue(8), "updated_at"),
        InstallationType = DatabaseValue.ParseEnum<InstallationType>(reader.GetValue(9), "installation_type"),
        Status = DatabaseValue.ParseEnum<ApplicationStatus>(reader.GetValue(10), "status"),
    };
}
