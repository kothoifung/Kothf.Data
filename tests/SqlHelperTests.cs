using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Xunit;
using Kothf.Data;

namespace Kothf.Data.Tests;

public sealed class SqlHelperTests : IAsyncLifetime
{
    private const string ProviderInvariantName = "Microsoft.Data.Sqlite";
    private const string ConnectionString = "Data Source=SqlHelperTests;Mode=Memory;Cache=Shared";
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
    public void CreateCommandAndParameter_InitializeProviderObjects()
    {
        using var connection = SqlHelper.CreateConnection(ConnectionString, ProviderInvariantName);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var parameter = SqlHelper.CreateParameter(
            new ConnectionStringSettings(ConnectionString, ProviderInvariantName),
            "@name",
            DbType.String,
            "Carol");

        using var command = SqlHelper.CreateCommand(
            null,
            transaction,
            CommandType.Text,
            "INSERT INTO Users(Name) VALUES (@name);",
            [parameter]);

        Assert.Same(transaction, command.Transaction);
        Assert.Equal(CommandType.Text, command.CommandType);
        Assert.Equal("INSERT INTO Users(Name) VALUES (@name);", command.CommandText);
        Assert.Same(parameter, command.Parameters[0]);
        Assert.Equal("@name", parameter.ParameterName);
        Assert.Equal(DbType.String, parameter.DbType);
        Assert.Equal("Carol", parameter.Value);
    }

    [Fact]
    public async Task ConnectionFactoryMethods_CreateAndOpenConnections()
    {
        var settings = new ConnectionStringSettings(ConnectionString, ProviderInvariantName);

        using var connection = SqlHelper.CreateConnection(settings);
        Assert.Equal(ConnectionString, connection.ConnectionString);
        Assert.Equal(ConnectionState.Closed, connection.State);

        using var openConnection = SqlHelper.CreateConnectionAndOpen(ConnectionString, ProviderInvariantName);
        Assert.Equal(ConnectionState.Open, openConnection.State);

        using var openConnectionFromSettings = SqlHelper.CreateConnectionAndOpen(settings);
        Assert.Equal(ConnectionState.Open, openConnectionFromSettings.State);

        await using var asyncOpenConnection = await SqlHelper.CreateConnectionAndOpenAsync(
            ConnectionString,
            ProviderInvariantName,
            TestContext.Current.CancellationToken);
        Assert.Equal(ConnectionState.Open, asyncOpenConnection.State);

        await using var asyncOpenConnectionFromSettings = await SqlHelper.CreateConnectionAndOpenAsync(
            settings,
            TestContext.Current.CancellationToken);
        Assert.Equal(ConnectionState.Open, asyncOpenConnectionFromSettings.State);
    }

    [Fact]
    public async Task ExecutionMethods_ExecuteCommandsAndRestoreConnectionState()
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await using var command = connection.CreateCommand();

        command.CommandText = "INSERT INTO Users(Name) VALUES ('Carol');";
        Assert.Equal(1, SqlHelper.ExecuteNonQuery(command));
        Assert.Equal(ConnectionState.Closed, connection.State);

        command.CommandText = "INSERT INTO Users(Name) VALUES ('Dave');";
        Assert.Equal(1, await SqlHelper.ExecuteNonQueryAsync(command, TestContext.Current.CancellationToken));
        Assert.Equal(ConnectionState.Closed, connection.State);

        command.CommandText = "SELECT Id, Name FROM Users ORDER BY Id;";
        var table = SqlHelper.ExecuteDataTable(command);
        Assert.Equal(4, table.Rows.Count);
        Assert.Equal(["Id", "Name"], table.Columns.Cast<DataColumn>().Select(column => column.ColumnName));

        var asyncTable = await SqlHelper.ExecuteDataTableAsync(command, TestContext.Current.CancellationToken);
        Assert.Equal(4, asyncTable.Rows.Count);

        command.CommandText = "SELECT Name FROM Users ORDER BY Id;";
        using (var reader = SqlHelper.ExecuteReader(command))
        {
            Assert.True(reader.Read());
            Assert.Equal("Alice", reader.GetString(0));
        }
        Assert.Equal(ConnectionState.Closed, connection.State);

        await using (var reader = await SqlHelper.ExecuteReaderAsync(command, cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
            Assert.Equal("Alice", reader.GetString(0));
        }
        Assert.Equal(ConnectionState.Closed, connection.State);

        command.CommandText = "SELECT COUNT(*) FROM Users;";
        Assert.Equal(4L, Assert.IsType<long>(SqlHelper.ExecuteScalar(command)));
        Assert.Equal(4L, Assert.IsType<long>(await SqlHelper.ExecuteScalarAsync(command, TestContext.Current.CancellationToken)));
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Fact]
    public void ReuseCommand_ReplacesTextTypeAndParameters()
    {
        using var connection = new SqliteConnection(ConnectionString);
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("@old", 1);
        var parameter = SqlHelper.CreateParameter(ProviderInvariantName, "@name", DbType.String, "Alice");

        var reusedCommand = SqlHelper.ReuseCommand(
            command,
            CommandType.Text,
            "SELECT Id FROM Users WHERE Name = @name;",
            [parameter]);

        Assert.Same(command, reusedCommand);
        Assert.Equal("SELECT Id FROM Users WHERE Name = @name;", command.CommandText);
        Assert.Equal(CommandType.Text, command.CommandType);
        Assert.Single(command.Parameters);
        Assert.Same(parameter, command.Parameters[0]);
    }
}
