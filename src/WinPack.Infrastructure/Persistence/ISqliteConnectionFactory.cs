using Microsoft.Data.Sqlite;

namespace WinPack.Infrastructure.Persistence;

public interface ISqliteConnectionFactory
{
    string DatabasePath { get; }

    Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default);
}
