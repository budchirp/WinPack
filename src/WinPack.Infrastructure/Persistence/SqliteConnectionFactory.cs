using Microsoft.Data.Sqlite;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.Persistence;

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(IWinPackStoragePaths storagePaths)
    {
        DatabasePath = storagePaths.DatabasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = storagePaths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();
    }

    public string DatabasePath { get; }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);

        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch (SqliteException exception)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw new DatabaseException($"Could not open the WinPack database at '{DatabasePath}'.", exception);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
