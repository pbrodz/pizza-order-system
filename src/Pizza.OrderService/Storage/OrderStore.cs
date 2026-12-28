using Microsoft.Data.Sqlite;

namespace Pizza.OrderService.Storage;

/// <summary>
/// Orders are rows in SQLite with a status column and a version. Every state change is one
/// SQL statement whose WHERE clause carries the rule, so the database decides who wins a race,
/// not C# code and not a lock. That stays correct with more than one service process,
/// as long as they share one database.
/// </summary>
public sealed class OrderStore
{
    public const int BusyTimeoutMilliseconds = 5_000;

    private const string Columns =
        "id, idempotency_key, request_hash, status, version, body_json, price_json, total_cents, created_at, updated_at";

    private readonly string _connectionString;

    public OrderStore(string databasePath)
    {
        DatabasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = true }.ToString();
    }

    public string DatabasePath { get; }

    public void Initialize()
    {
        if (Path.GetDirectoryName(Path.GetFullPath(DatabasePath)) is { } directory)
            Directory.CreateDirectory(directory);

        using var connection = Open();
        Execute(connection, """
            PRAGMA journal_mode = WAL;

            CREATE TABLE IF NOT EXISTS orders (
                id               TEXT    PRIMARY KEY,
                idempotency_key  TEXT    NOT NULL,
                request_hash     TEXT    NOT NULL,
                status           TEXT    NOT NULL,
                version          INTEGER NOT NULL,
                body_json        TEXT    NOT NULL,
                price_json       TEXT    NOT NULL,
                total_cents      INTEGER NOT NULL,
                created_at       TEXT    NOT NULL,
                updated_at       TEXT    NOT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_orders_idempotency_key ON orders (idempotency_key);
            """);
    }

    /// <summary>
    /// Inserts the order, or returns the row that already holds this idempotency key.
    /// The UNIQUE index decides: concurrent duplicates cannot both insert, and the loser
    /// reads the winner's row. There is no check-then-insert.
    /// </summary>
    public async Task<InsertResult> InsertOrGetAsync(NewOrder order)
    {
        await using var connection = await OpenAsync();
        string now = Now();

        await using (var insert = connection.CreateCommand())
        {
            insert.CommandText = $"""
                INSERT INTO orders ({Columns})
                VALUES (@id, @key, @hash, @status, 1, @body, @price, @total, @now, @now)
                ON CONFLICT (idempotency_key) DO NOTHING
                RETURNING {Columns};
                """;
            insert.Parameters.AddWithValue("@id", Guid.NewGuid().ToString("N"));
            insert.Parameters.AddWithValue("@key", order.IdempotencyKey);
            insert.Parameters.AddWithValue("@hash", order.RequestHash);
            insert.Parameters.AddWithValue("@status", nameof(OrderStatus.NotStarted));
            insert.Parameters.AddWithValue("@body", order.BodyJson);
            insert.Parameters.AddWithValue("@price", order.PriceJson);
            insert.Parameters.AddWithValue("@total", order.TotalCents);
            insert.Parameters.AddWithValue("@now", now);

            if (await ReadSingleAsync(insert) is { } created)
                return new InsertResult(InsertOutcome.Created, created);
        }

        // The key already exists, so the row is there to read; this read decides nothing.
        await using var select = connection.CreateCommand();
        select.CommandText = $"SELECT {Columns} FROM orders WHERE idempotency_key = @key;";
        select.Parameters.AddWithValue("@key", order.IdempotencyKey);
        var existing = await ReadSingleAsync(select)
                       ?? throw new InvalidOperationException("Insert conflicted but no row holds the key.");
        return new InsertResult(InsertOutcome.Existing, existing);
    }

    public async Task<OrderRecord?> GetAsync(string id)
    {
        await using var connection = await OpenAsync();
        await using var select = connection.CreateCommand();
        select.CommandText = $"SELECT {Columns} FROM orders WHERE id = @id;";
        select.Parameters.AddWithValue("@id", id);
        return await ReadSingleAsync(select);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        Execute(connection, $"PRAGMA busy_timeout = {BusyTimeoutMilliseconds};");
        return connection;
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        // A second writer waits for the first instead of failing with "database is locked".
        Execute(connection, $"PRAGMA busy_timeout = {BusyTimeoutMilliseconds};");
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static async Task<OrderRecord?> ReadSingleAsync(SqliteCommand command)
    {
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        return new OrderRecord(
            Id: reader.GetString(0),
            IdempotencyKey: reader.GetString(1),
            RequestHash: reader.GetString(2),
            Status: Enum.Parse<OrderStatus>(reader.GetString(3)),
            Version: reader.GetInt64(4),
            BodyJson: reader.GetString(5),
            PriceJson: reader.GetString(6),
            TotalCents: reader.GetInt64(7),
            CreatedAt: reader.GetString(8),
            UpdatedAt: reader.GetString(9));
    }

    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
}
