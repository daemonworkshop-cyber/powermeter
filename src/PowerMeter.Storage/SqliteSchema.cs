using Microsoft.Data.Sqlite;

namespace PowerMeter.Storage;

internal static class SqliteSchema
{
    public const string Ddl = """
        CREATE TABLE IF NOT EXISTS Settings (
            Name  TEXT PRIMARY KEY,
            Value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS BoardChips (
            Address       INTEGER PRIMARY KEY,
            Enabled       INTEGER NOT NULL DEFAULT 1,
            Mode          INTEGER NOT NULL DEFAULT 1,
            DirectionMask INTEGER NOT NULL DEFAULT 0,
            InvertMask    INTEGER NOT NULL DEFAULT 0,
            OutputInvertMask INTEGER NOT NULL DEFAULT 0,
            OutputState   INTEGER NOT NULL DEFAULT 0,
            LineLabels    TEXT    NOT NULL DEFAULT '[]'
        );

        CREATE TABLE IF NOT EXISTS Relays (
            Address   INTEGER NOT NULL,
            Pin       INTEGER NOT NULL,
            State     INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL,
            PRIMARY KEY (Address, Pin)
        );

        CREATE TABLE IF NOT EXISTS AdcBoards (
            Address         INTEGER PRIMARY KEY,
            Enabled         INTEGER NOT NULL DEFAULT 1,
            Sensor          INTEGER NOT NULL DEFAULT 0,
            Divider         INTEGER NOT NULL DEFAULT 0,
            ReferenceOhm    REAL    NOT NULL DEFAULT 10000,
            Beta            REAL    NOT NULL DEFAULT 3950,
            SeriesOhm       REAL    NOT NULL DEFAULT 10000,
            BridgeR1        REAL    NOT NULL DEFAULT 10000,
            BridgeR2        REAL    NOT NULL DEFAULT 10000,
            BridgeR3        REAL    NOT NULL DEFAULT 10000,
            SupplyVoltage   REAL    NOT NULL DEFAULT 3.3,
            ReferenceVoltage REAL   NOT NULL DEFAULT 2.048,
            Gain            INTEGER NOT NULL DEFAULT 1,
            Resolution      INTEGER NOT NULL DEFAULT 16,
            ChannelLabels   TEXT    NOT NULL DEFAULT '[]'
        );

        CREATE TABLE IF NOT EXISTS Channels (
            Id             INTEGER PRIMARY KEY AUTOINCREMENT,
            Name           TEXT    NOT NULL,
            Board          INTEGER NOT NULL DEFAULT 0,
            CurrentChannel INTEGER NOT NULL DEFAULT 0,
            VoltageChannel INTEGER NOT NULL DEFAULT 0,
            CtFactor       REAL    NOT NULL DEFAULT 40,
            Breaker        INTEGER NOT NULL DEFAULT 0,
            SourceType     INTEGER NOT NULL DEFAULT 0,
            Enabled        INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE IF NOT EXISTS Measurements (
            Id        INTEGER PRIMARY KEY AUTOINCREMENT,
            ChannelId INTEGER NOT NULL,
            V         REAL    NOT NULL,
            I         REAL    NOT NULL,
            P         REAL    NOT NULL,
            Q         REAL    NOT NULL,
            PF        REAL    NOT NULL,
            F         REAL    NOT NULL,
            Timestamp INTEGER NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_Measurements_Channel_Timestamp
            ON Measurements (ChannelId, Timestamp);
        CREATE INDEX IF NOT EXISTS IX_Measurements_Timestamp
            ON Measurements (Timestamp);
        """;

    public static async Task<SqliteConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>
    /// Догоняет схему существующей базы: CREATE TABLE IF NOT EXISTS не добавляет
    /// новые колонки в уже созданную таблицу, поэтому их нужно добавлять явно.
    /// </summary>
    public static async Task EnsureColumnsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await EnsureColumnAsync(
            connection, "BoardChips", "Mode", "INTEGER NOT NULL DEFAULT 1", cancellationToken).ConfigureAwait(false);

        await EnsureColumnAsync(
            connection, "BoardChips", "LineLabels", "TEXT NOT NULL DEFAULT '[]'", cancellationToken).ConfigureAwait(false);

        await EnsureColumnAsync(
            connection, "BoardChips", "OutputInvertMask", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);

        // Схема включения датчика и номиналы моста Уитстона: в базе, созданной
        // до их появления, колонок нет, а CREATE TABLE IF NOT EXISTS их не добавит.
        await EnsureColumnAsync(
            connection, "AdcBoards", "Divider", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);

        await EnsureColumnAsync(
            connection, "AdcBoards", "BridgeR1", "REAL NOT NULL DEFAULT 10000", cancellationToken).ConfigureAwait(false);

        await EnsureColumnAsync(
            connection, "AdcBoards", "BridgeR2", "REAL NOT NULL DEFAULT 10000", cancellationToken).ConfigureAwait(false);

        await EnsureColumnAsync(
            connection, "AdcBoards", "BridgeR3", "REAL NOT NULL DEFAULT 10000", cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureColumnAsync(
        SqliteConnection connection,
        string table,
        string column,
        string definition,
        CancellationToken cancellationToken)
    {
        if (await HasColumnAsync(connection, table, column, cancellationToken).ConfigureAwait(false))
            return;

        // Имена таблиц и колонок заданы константами в этом файле, значения извне сюда не попадают.
        await using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> HasColumnAsync(
        SqliteConnection connection,
        string table,
        string column,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // Колонка 1 в table_info — имя.
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
