using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Xunit;
using Kothf.Data;

namespace Kothf.Data.Tests;

public sealed class DatabaseTests : IAsyncLifetime
{
    private const string ProviderInvariantName = "Microsoft.Data.Sqlite";
    private const string ConnectionString = "Data Source=DatabaseTests;Mode=Memory;Cache=Shared";
    private readonly ConnectionStringSettings _settings = new(ConnectionString, ProviderInvariantName);
    private SqliteConnection? _keeper;

    public async ValueTask InitializeAsync()
    {
        DbProviderFactories.RegisterFactory(ProviderInvariantName, SqliteFactory.Instance);

        _keeper = new SqliteConnection(ConnectionString);
        await _keeper.OpenAsync(TestContext.Current.CancellationToken);

        await using var setup = _keeper.CreateCommand();
        setup.CommandText = """
            CREATE TABLE IF NOT EXISTS Users(Id INTEGER PRIMARY KEY, Name TEXT);
            DELETE FROM Users;
            INSERT INTO Users(Name) VALUES ('Alice'), ('Bob');
            """;
        await setup.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_keeper is not null)
        {
            await _keeper.DisposeAsync();
            _keeper = null;
        }
    }

    [Fact]
    public async Task QueryMethods_ExecuteSyncAndAsyncCommands()
    {
        await using var database = new Database(_settings);
        var parameter = database.CreateParameter("@name", DbType.String, "Carol");

        Assert.Same(_settings, database.ConnectionStringSettings);
        Assert.Equal("@name", parameter.ParameterName);
        Assert.Equal(DBNull.Value, database.CreateParameter<string>("@null", DbType.String).Value);
        Assert.Equal(1, database.ExecuteNonQuery(CommandType.Text, "INSERT INTO Users(Name) VALUES (@name);", [parameter]));
        Assert.Equal(1, await database.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO Users(Name) VALUES ('Dave');",
            cancellationToken: TestContext.Current.CancellationToken));

        var table = database.ExecuteDataTable(CommandType.Text, "SELECT Name FROM Users ORDER BY Id;");
        Assert.Equal(["Alice", "Bob", "Carol", "Dave"], table.Rows.Cast<DataRow>().Select(row => row.Field<string>("Name")));

        var asyncTable = await database.ExecuteDataTableAsync(
            CommandType.Text,
            "SELECT Name FROM Users ORDER BY Id;",
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(4, asyncTable.Rows.Count);

        var names = database.ExecuteReader(
            CommandType.Text,
            "SELECT Name FROM Users ORDER BY Id;",
            static reader => reader.GetString(0));
        Assert.Equal(["Alice", "Bob", "Carol", "Dave"], names);

        var asyncNames = await database.ExecuteReaderAsync(
            CommandType.Text,
            "SELECT Name FROM Users ORDER BY Id;",
            static (reader, _) => ValueTask.FromResult(reader.GetString(0)),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(names, asyncNames);

        Assert.Equal(4L, Assert.IsType<long>(database.ExecuteScalar(CommandType.Text, "SELECT COUNT(*) FROM Users;")));
        Assert.Equal(4L, Assert.IsType<long>(await database.ExecuteScalarAsync(
            CommandType.Text,
            "SELECT COUNT(*) FROM Users;",
            cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task StreamAsync_ReturnsEveryRecord()
    {
        await using var database = new Database(_settings);
        var names = new List<string>();

        await foreach (string name in database.StreamAsync(
            CommandType.Text,
            "SELECT Name FROM Users ORDER BY Id;",
            static (reader, _) => ValueTask.FromResult(reader.GetString(0)),
            cancellationToken: TestContext.Current.CancellationToken))
        {
            names.Add(name);
        }

        Assert.Equal(["Alice", "Bob"], names);
    }

    [Fact]
    public async Task TransactionMethods_CommitAndRollbackChanges()
    {
        await using var database = new Database(_settings);

        database.BeginTransaction(IsolationLevel.Unspecified);
        Assert.True(database.InTransaction);
        database.ExecuteNonQuery(CommandType.Text, "INSERT INTO Users(Name) VALUES ('Committed');");
        database.Commit();
        Assert.False(database.InTransaction);
        Assert.Equal(3L, Assert.IsType<long>(database.ExecuteScalar(CommandType.Text, "SELECT COUNT(*) FROM Users;")));

        await database.BeginTransactionAsync(IsolationLevel.Unspecified, TestContext.Current.CancellationToken);
        Assert.True(database.InTransaction);
        await database.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO Users(Name) VALUES ('Discarded');",
            cancellationToken: TestContext.Current.CancellationToken);
        await database.RollbackAsync();
        Assert.False(database.InTransaction);
        Assert.Equal(3L, Assert.IsType<long>(database.ExecuteScalar(CommandType.Text, "SELECT COUNT(*) FROM Users;")));

        database.BeginTransaction(IsolationLevel.Unspecified);
        database.ExecuteNonQuery(CommandType.Text, "INSERT INTO Users(Name) VALUES ('DiscardedAgain');");
        database.Rollback();
        Assert.False(database.InTransaction);

        await database.BeginTransactionAsync(IsolationLevel.Unspecified, TestContext.Current.CancellationToken);
        await database.ExecuteNonQueryAsync(
            CommandType.Text,
            "INSERT INTO Users(Name) VALUES ('CommittedAsync');",
            cancellationToken: TestContext.Current.CancellationToken);
        await database.CommitAsync(TestContext.Current.CancellationToken);
        Assert.False(database.InTransaction);
        Assert.Equal(4L, Assert.IsType<long>(database.ExecuteScalar(CommandType.Text, "SELECT COUNT(*) FROM Users;")));
    }

    [Fact]
    public void Dispose_ReleasesTheDatabase()
    {
        var database = new Database(_settings);

        database.Dispose();

        Assert.Throws<ObjectDisposedException>(
            () => database.ExecuteScalar(CommandType.Text, "SELECT COUNT(*) FROM Users;"));
    }
}
