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
            DirectionMask INTEGER NOT NULL DEFAULT 0,
            InvertMask    INTEGER NOT NULL DEFAULT 0,
            OutputState   INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS Relays (
            Address   INTEGER NOT NULL,
            Pin       INTEGER NOT NULL,
            State     INTEGER NOT NULL,
            UpdatedAt INTEGER NOT NULL,
            PRIMARY KEY (Address, Pin)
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
}
