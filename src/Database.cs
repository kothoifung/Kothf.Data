// Licensed to Kothf under one or more agreements.
// Kothf licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Configuration;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Kothf.Data;

/// <summary>
/// A Database object
/// Database instance should be short-lived/scoped.
/// Database instance is unsafe for concurrent use.
/// </summary>
/// <param name="connectionStringSettings">The settings required to establish a database connection</param>
public sealed class Database(ConnectionStringSettings connectionStringSettings) : IDatabase, IAsyncDisposable, IDisposable
{
    private DbConnection? _connection;
    private DbTransaction? _transaction;
    private bool _disposed = false;

    /// <summary>
    /// The settings required to establish a database connection
    /// </summary>
    public ConnectionStringSettings ConnectionStringSettings { get; } = connectionStringSettings ?? throw new ArgumentNullException(nameof(connectionStringSettings));

    /// <summary>
    /// Indicates whether a transaction is currently active
    /// </summary>
    public bool InTransaction => _transaction != null;

    /// <summary>
    /// Creates a DbParameter instance
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public DbParameter CreateParameter<T>(string parameterName, DbType type, T? value = default) => SqlHelper.CreateParameter(ConnectionStringSettings.ProviderInvariantName, parameterName, type, value);

    /// <summary>
    /// Executes the command and returns the result set as a DataTable
    /// </summary>
    public DataTable ExecuteDataTable(CommandType commandType, string commandText, DbParameter[]? commandParameters = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        return SqlHelper.ExecuteDataTable(command);
    }

    /// <summary>
    /// Asynchronously executes the command and returns the result set as a DataTable
    /// </summary>
    public async Task<DataTable> ExecuteDataTableAsync(CommandType commandType, string commandText, DbParameter[]? commandParameters = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        return await SqlHelper.ExecuteDataTableAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes the command and returns the number of rows affected
    /// </summary>
    public int ExecuteNonQuery(CommandType commandType, string commandText, DbParameter[]? commandParameters = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        return SqlHelper.ExecuteNonQuery(command);
    }

    /// <summary>
    /// Asynchronously executes the command and returns the number of rows affected
    /// </summary>
    public async Task<int> ExecuteNonQueryAsync(CommandType commandType, string commandText, DbParameter[]? commandParameters = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        return await SqlHelper.ExecuteNonQueryAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes the command and returns the numbers of rows in the result set
    /// </summary>
    /// <remarks>
    /// A forward-only data reader over the result set will be used internally.
    /// Please ensure to supply a record handler to consume the reader.
    /// </remarks>
    public List<T> ExecuteReader<T>(CommandType commandType, string commandText, Func<DbDataReader, T> recordHandler, DbParameter[]? commandParameters = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(recordHandler);

        using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        using var reader = SqlHelper.ExecuteReader(command);

        var result = new List<T>();

        while (reader.Read())
        {
            var record = recordHandler(reader);
            result.Add(record);
        }

        return result;
    }

    /// <summary>
    /// Executes the command and returns a forward-only data reader over the result set.
    /// </summary>
    /// <remarks>
    /// A forward-only data reader over the result set will be used internally.
    /// Please ensure to supply a record handler to consume the reader.
    /// </remarks>
    /// <typeparam name="T">The type of the records to be returned.</typeparam>
    /// <param name="commandType">The type of the command.</param>
    /// <param name="commandText">The text of the command.</param>
    /// <param name="recordHandler">A function to handle each record.</param>
    /// <param name="commandParameters">The parameters for the command.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <example>
    /// <code>
    /// await database.ExecuteReaderAsync<User>(
    ///     CommandType.Text,
    ///     "SELECT Id, Name FROM Users ORDER BY Id;",
    ///     static (reader, _) => ValueTask.FromResult(new User(
    ///         reader.GetInt32(0),
    ///         reader.GetString(1))),
    ///     cancellationToken: cancellationToken)).ConfigureAwait(false);
    /// </code>
    /// </example>
    /// <returns>A list of records of type <typeparamref name="T"/>.</returns>
    public async Task<List<T>> ExecuteReaderAsync<T>(CommandType commandType, string commandText, Func<DbDataReader, CancellationToken, ValueTask<T>> recordHandler, DbParameter[]? commandParameters = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(recordHandler);

        await using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        await using var reader = await SqlHelper.ExecuteReaderAsync(command, CommandBehavior.Default, cancellationToken).ConfigureAwait(false);

        var result = new List<T>();

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var record = await recordHandler(reader, cancellationToken).ConfigureAwait(false);
            result.Add(record);
        }

        return result;
    }

    /// <summary>
    /// Executes the command and returns the first column of the first row in the result set
    /// </summary>
    public object? ExecuteScalar(CommandType commandType, string commandText, DbParameter[]? commandParameters = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        return SqlHelper.ExecuteScalar(command);
    }

    /// <summary>
    /// Asynchronously executes the command and returns the first column of the first row in the result set.
    /// </summary>
    public async Task<object?> ExecuteScalarAsync(CommandType commandType, string commandText, DbParameter[]? commandParameters = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);
        return await SqlHelper.ExecuteScalarAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes the command and returns a forward-only data reader over the result set.
    /// </summary>
    /// <remarks>
    /// A forward-only data reader over the result set will be used internally.
    /// Please ensure to supply a record handler to consume the reader.
    /// </remarks>
    /// <typeparam name="T">The type of the records to be returned.</typeparam>
    /// <param name="commandType">The type of the command.</param>
    /// <param name="commandText">The text of the command.</param>
    /// <param name="recordHandler">A function to handle each record.</param>
    /// <param name="commandParameters">The parameters for the command.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <example>
    /// <code>
    /// await foreach (User user in database.StreamAsync(
    ///     CommandType.Text,
    ///     "SELECT Id, Name FROM Users ORDER BY Id;",
    ///     static (reader, _) => ValueTask.FromResult(new User(
    ///         reader.GetInt32(0),
    ///         reader.GetString(1))),
    ///     cancellationToken: cancellationToken))
    /// {
    ///     await ProcessUserAsync(user, cancellationToken);
    /// }
    /// </code>
    /// </example>
    /// <returns>An asynchronous stream of records of type <typeparamref name="T"/>.</returns>
    public async IAsyncEnumerable<T> StreamAsync<T>(CommandType commandType, string commandText, Func<DbDataReader, CancellationToken, ValueTask<T>> recordHandler, DbParameter[]? commandParameters = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(recordHandler);

        await using var command = SqlHelper.CreateCommand(GetOrCreateConnection(), _transaction, commandType, commandText, commandParameters);

        await using var reader = await SqlHelper.ExecuteReaderAsync(command, CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return await recordHandler(reader, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Begins a database transaction
    /// </summary>
    public void BeginTransaction(IsolationLevel isolationLevel)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfTransactionOrConnectionInProgress();

        GetOrCreateConnection();
        _connection!.Open();

        bool transactionBegan = false;

        try
        {
            _transaction = _connection.BeginTransaction(isolationLevel);
            transactionBegan = true;
        }
        finally
        {
            // Close the connection when beginning transaction failed.
            if (!transactionBegan)
            {
                _connection.Close();
            }
        }
    }

    /// <summary>
    /// Asynchronously begins a database transaction
    /// </summary>
    public async Task BeginTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfTransactionOrConnectionInProgress();

        GetOrCreateConnection();
        await _connection!.OpenAsync(cancellationToken).ConfigureAwait(false);

        bool transactionBegan = false;

        try
        {
            _transaction = await _connection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
            transactionBegan = true;
        }
        finally
        {
            // Close the connection when beginning transaction failed.
            if (!transactionBegan)
            {
                await _connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Commits the current transaction
    /// </summary>
    public void Commit()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(_transaction);

        try
        {
            _transaction.Commit();
        }
        finally
        {
            CleanupTransaction();
        }
    }

    /// <summary>
    /// Asynchronously commits the current transaction
    /// </summary>
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(_transaction);

        try
        {
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await CleanupTransactionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Rolls back the current transaction
    /// </summary>
    public void Rollback()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(_transaction);

        try
        {
            _transaction.Rollback();
        }
        finally
        {
            CleanupTransaction();
        }
    }

    /// <summary>
    /// Asynchronously rolls back the current transaction
    /// </summary>
    public async Task RollbackAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(_transaction);

        try
        {
            await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await CleanupTransactionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the saved DbConnection, creating it if necessary.
    /// </summary>
    /// <remarks>
    /// This method implements lazy initialization for the underlying connection.
    /// The created connection is saved in _connection and reused on subsequent calls.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private DbConnection GetOrCreateConnection()
        => _connection ??= SqlHelper.CreateConnection(ConnectionStringSettings.ConnectionString, ConnectionStringSettings.ProviderInvariantName);

    /// <summary>
    /// Cleans up transaction-related resources by disposing the current transaction
    /// </summary>
    private void CleanupTransaction()
    {
        _transaction?.Dispose();
        _transaction = null;

        // Close the connection for it's always been opened in BeginTransaction.
        _connection?.Close();
    }

    /// <summary>
    /// Asynchronously cleans up transaction-related resources by disposing the current transaction
    /// </summary>
    private async Task CleanupTransactionAsync()
    {
        if (_transaction != null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
            _transaction = null;
        }

        // Close the connection for it's always been opened in BeginTransaction.
        if (_connection != null)
        {
            await _connection.CloseAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Throws an exception if a transaction is currently active or if the saved connection is already in progress
    /// </summary>
    private void ThrowIfTransactionOrConnectionInProgress()
    {
        if (_transaction != null)
            throw new InvalidOperationException("Transaction is already active.");
        if (_connection != null && _connection.State != ConnectionState.Closed)
            throw new InvalidOperationException("Connection is in progress.");
    }

    #region IDisposable & AsyncDisposable Implementation
    /// <summary>
    /// Releases the resources used by this instance.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        { return; }

        _transaction?.Dispose();
        _transaction = null;

        _connection?.Dispose();
        _connection = null;

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Asynchronously releases the resources used by this instance.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        { return; }

        if (_transaction != null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
            _transaction = null;
        }

        if (_connection != null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }

        _disposed = true;
        GC.SuppressFinalize(this);
    }
    #endregion
}
