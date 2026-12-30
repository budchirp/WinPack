namespace WinPack.Infrastructure.Persistence;

internal sealed record DatabaseMigration(int Version, string Name, string Sql);

internal static class DatabaseMigrations
{
    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new DatabaseMigration(1, "Initial schema", InitialSchemaSql),
        new DatabaseMigration(2, "Remove legacy installation records", RemoveInstallationRecordsSql),
    ];

    public static int LatestVersion => All[^1].Version;

    private const string InitialSchemaSql = """
        CREATE TABLE applications (
            id                TEXT NOT NULL PRIMARY KEY,
            name              TEXT NOT NULL,
            description       TEXT NULL,
            publisher         TEXT NULL,
            current_version   TEXT NOT NULL,
            install_directory TEXT NOT NULL,
            executable_path   TEXT NOT NULL,
            installed_at      TEXT NOT NULL,
            updated_at        TEXT NOT NULL,
            installation_type TEXT NOT NULL,
            status            TEXT NOT NULL
        );

        CREATE TABLE application_versions (
            application_id TEXT    NOT NULL,
            version        TEXT    NOT NULL,
            directory      TEXT    NOT NULL,
            installed_at   TEXT    NOT NULL,
            is_active      INTEGER NOT NULL DEFAULT 0 CHECK (is_active IN (0, 1)),
            PRIMARY KEY (application_id, version),
            FOREIGN KEY (application_id) REFERENCES applications (id) ON DELETE CASCADE
        );

        CREATE UNIQUE INDEX ux_application_versions_one_active
            ON application_versions (application_id)
            WHERE is_active = 1;

        CREATE TABLE installation_records (
            application_id           TEXT NOT NULL PRIMARY KEY,
            installed_files          TEXT NOT NULL,
            created_directories      TEXT NOT NULL,
            created_shortcuts        TEXT NOT NULL,
            tracked_registry_changes TEXT NOT NULL,
            FOREIGN KEY (application_id) REFERENCES applications (id) ON DELETE CASCADE
        );
        """;

    private const string RemoveInstallationRecordsSql = """
        DROP TABLE IF EXISTS installation_records;
        """;
}
