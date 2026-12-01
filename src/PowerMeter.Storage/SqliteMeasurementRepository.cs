using Microsoft.Data.Sqlite;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Storage;

/// <summary>
/// Хранение измерений. Все записи идут через один писатель (см. MeasurementWriterService),
/// поэтому конкуренции за блокировку SQLite нет.
/// </summary>
public sealed class SqliteMeasurementRepository : IMeasurementRepository
{
    private readonly string _connectionString;

    public SqliteMeasurementRepository(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 10,
            Pooling = true
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = SqliteSchema.Ddl;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task InsertAsync(IReadOnlyList<MeasurementSample> samples, CancellationToken cancellationToken = default)
    {
        if (samples.Count == 0)
            return;

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Measurements (ChannelId, V, I, P, Q, PF, F, Timestamp)
            VALUES ($channel, $v, $i, $p, $q, $pf, $f, $ts);
            """;

        var channel = command.Parameters.Add("$channel", SqliteType.Integer);
        var v = command.Parameters.Add("$v", SqliteType.Real);
        var i = command.Parameters.Add("$i", SqliteType.Real);
        var p = command.Parameters.Add("$p", SqliteType.Real);
        var q = command.Parameters.Add("$q", SqliteType.Real);
        var pf = command.Parameters.Add("$pf", SqliteType.Real);
        var f = command.Parameters.Add("$f", SqliteType.Real);
        var ts = command.Parameters.Add("$ts", SqliteType.Integer);

        foreach (var sample in samples)
        {
            channel.Value = sample.ChannelId;
            v.Value = sample.Voltage;
            i.Value = sample.Current;
            p.Value = sample.ActivePower;
            q.Value = sample.ReactivePower;
            pf.Value = sample.PowerFactor;
            f.Value = sample.Frequency;
            ts.Value = sample.Timestamp.ToUnixTimeSeconds();
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MeasurementSample>> GetLatestAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ChannelId, V, I, P, Q, PF, F, Timestamp
            FROM Measurements ORDER BY Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100_000));

        return await ReadAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<MeasurementSample>> GetRangeAsync(
        int channelId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ChannelId, V, I, P, Q, PF, F, Timestamp
            FROM Measurements
            WHERE ChannelId = $channel AND Timestamp >= $from AND Timestamp <= $to
            ORDER BY Timestamp, Id;
            """;
        command.Parameters.AddWithValue("$channel", channelId);
        command.Parameters.AddWithValue("$from", from.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$to", to.ToUnixTimeSeconds());
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<long> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Measurements;";
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(value);
    }

    private static async Task<IReadOnlyList<MeasurementSample>> ReadAsync(
        SqliteCommand command,
        CancellationToken cancellationToken)
    {
        var result = new List<MeasurementSample>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new MeasurementSample(
                reader.GetInt32(0),
                reader.GetDouble(1),
                reader.GetDouble(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.GetDouble(5),
                reader.GetDouble(6),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(7))));
        }

        return result;
    }
}
