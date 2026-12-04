using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Storage;

/// <summary>
/// Конфигурация в SQLite. Настройки хранятся одной JSON-строкой в таблице Settings,
/// каналы и чипы — отдельными таблицами.
/// </summary>
public sealed class SqliteConfigRepository : IConfigRepository
{
    private const string SettingsKey = "MeterSettings";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _connectionString;
    private readonly MeterSettings _defaults;

    public SqliteConfigRepository(string databasePath, MeterSettings defaults)
    {
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
            DefaultTimeout = 10,
            Pooling = true
        }.ToString();

        _defaults = defaults.Clone().Normalize();
    }

    public string DatabasePath =>
        new SqliteConnectionStringBuilder(_connectionString).DataSource!;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);

        await using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
            await wal.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var ddl = connection.CreateCommand())
        {
            ddl.CommandText = SqliteSchema.Ddl;
            await ddl.ExecuteNonQueryAsync(cancellationToken);
        }

        await SqliteSchema.EnsureColumnsAsync(connection, cancellationToken);

        await SeedAsync(connection, cancellationToken);
    }

    private async Task SeedAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var settings = connection.CreateCommand())
        {
            settings.Transaction = (SqliteTransaction)transaction;
            settings.CommandText = "INSERT OR IGNORE INTO Settings (Name, Value) VALUES ($name, $value);";
            settings.Parameters.AddWithValue("$name", SettingsKey);
            settings.Parameters.AddWithValue("$value", JsonSerializer.Serialize(_defaults, JsonOptions));
            await settings.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var channels = connection.CreateCommand())
        {
            channels.Transaction = (SqliteTransaction)transaction;
            channels.CommandText = """
                INSERT INTO Channels (Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                SELECT 'Канал 1', 0, 0, 0, 40, 0, 0, 1
                WHERE (SELECT COUNT(*) FROM Channels) = 0;
                """;
            await channels.ExecuteNonQueryAsync(cancellationToken);
        }

        for (var address = _defaults.FirstBoardAddress;
             address < _defaults.FirstBoardAddress + _defaults.ChipCount;
             address++)
        {
            await using var chip = connection.CreateCommand();
            chip.Transaction = (SqliteTransaction)transaction;
            chip.CommandText =
                "INSERT OR IGNORE INTO BoardChips (Address, Enabled) VALUES ($address, 1);";
            chip.Parameters.AddWithValue("$address", address);
            await chip.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<MeterSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Settings WHERE Name = $name;";
        command.Parameters.AddWithValue("$name", SettingsKey);

        var value = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (string.IsNullOrWhiteSpace(value))
            return _defaults.Clone().Normalize();

        try
        {
            var settings = JsonSerializer.Deserialize<MeterSettings>(value, JsonOptions);
            return (settings ?? _defaults.Clone()).Normalize();
        }
        catch (JsonException)
        {
            return _defaults.Clone().Normalize();
        }
    }

    public async Task SaveSettingsAsync(MeterSettings settings, CancellationToken cancellationToken = default)
    {
        var normalized = settings.Clone().Normalize();

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Settings (Name, Value) VALUES ($name, $value)
            ON CONFLICT(Name) DO UPDATE SET Value = excluded.Value;
            """;
        command.Parameters.AddWithValue("$name", SettingsKey);
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(normalized, JsonOptions));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChannelConfig>> GetChannelsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled
            FROM Channels ORDER BY Id;
            """;

        var result = new List<ChannelConfig>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new ChannelConfig
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Board = reader.GetInt32(2),
                CurrentChannel = reader.GetInt32(3),
                VoltageChannel = reader.GetInt32(4),
                CtFactor = reader.GetDouble(5),
                Breaker = reader.GetInt32(6),
                SourceType = reader.GetInt32(7),
                Enabled = reader.GetInt32(8) != 0
            });
        }

        return result;
    }

    public async Task<ChannelConfig> SaveChannelAsync(ChannelConfig channel, CancellationToken cancellationToken = default)
    {
        var normalized = channel.Clone().Normalize();

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();

        if (normalized.Id <= 0)
        {
            command.CommandText = """
                INSERT INTO Channels (Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                VALUES ($name, $board, $current, $voltage, $ct, $breaker, $source, $enabled);
                SELECT last_insert_rowid();
                """;
        }
        else
        {
            command.CommandText = """
                INSERT INTO Channels (Id, Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                VALUES ($id, $name, $board, $current, $voltage, $ct, $breaker, $source, $enabled)
                ON CONFLICT(Id) DO UPDATE SET
                    Name = excluded.Name,
                    Board = excluded.Board,
                    CurrentChannel = excluded.CurrentChannel,
                    VoltageChannel = excluded.VoltageChannel,
                    CtFactor = excluded.CtFactor,
                    Breaker = excluded.Breaker,
                    SourceType = excluded.SourceType,
                    Enabled = excluded.Enabled;
                SELECT $id;
                """;
            command.Parameters.AddWithValue("$id", normalized.Id);
        }

        command.Parameters.AddWithValue("$name", normalized.Name);
        command.Parameters.AddWithValue("$board", normalized.Board);
        command.Parameters.AddWithValue("$current", normalized.CurrentChannel);
        command.Parameters.AddWithValue("$voltage", normalized.VoltageChannel);
        command.Parameters.AddWithValue("$ct", normalized.CtFactor);
        command.Parameters.AddWithValue("$breaker", normalized.Breaker);
        command.Parameters.AddWithValue("$source", normalized.SourceType);
        command.Parameters.AddWithValue("$enabled", normalized.Enabled ? 1 : 0);

        var id = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        normalized.Id = id;
        return normalized;
    }

    public async Task<IReadOnlyList<ChannelConfig>> SaveChannelsAsync(
        IReadOnlyList<ChannelConfig> channels,
        CancellationToken cancellationToken = default)
    {
        var saved = new List<ChannelConfig>(channels.Count);

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        foreach (var source in channels)
        {
            var channel = source.Clone().Normalize();

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;

            if (channel.Id <= 0)
            {
                command.CommandText = """
                    INSERT INTO Channels (Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                    VALUES ($name, $board, $current, $voltage, $ct, $breaker, $source, $enabled);
                    SELECT last_insert_rowid();
                    """;
            }
            else
            {
                command.CommandText = """
                    INSERT INTO Channels (Id, Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                    VALUES ($id, $name, $board, $current, $voltage, $ct, $breaker, $source, $enabled)
                    ON CONFLICT(Id) DO UPDATE SET
                        Name = excluded.Name,
                        Board = excluded.Board,
                        CurrentChannel = excluded.CurrentChannel,
                        VoltageChannel = excluded.VoltageChannel,
                        CtFactor = excluded.CtFactor,
                        Breaker = excluded.Breaker,
                        SourceType = excluded.SourceType,
                        Enabled = excluded.Enabled;
                    SELECT $id;
                    """;
                command.Parameters.AddWithValue("$id", channel.Id);
            }

            command.Parameters.AddWithValue("$name", channel.Name);
            command.Parameters.AddWithValue("$board", channel.Board);
            command.Parameters.AddWithValue("$current", channel.CurrentChannel);
            command.Parameters.AddWithValue("$voltage", channel.VoltageChannel);
            command.Parameters.AddWithValue("$ct", channel.CtFactor);
            command.Parameters.AddWithValue("$breaker", channel.Breaker);
            command.Parameters.AddWithValue("$source", channel.SourceType);
            command.Parameters.AddWithValue("$enabled", channel.Enabled ? 1 : 0);

            channel.Id = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
            saved.Add(channel);
        }

        await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    public async Task DeleteChannelAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Channels WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChipConfig>> GetChipsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Address, Enabled, DirectionMask, InvertMask, OutputState, Mode, LineLabels, OutputInvertMask
            FROM BoardChips ORDER BY Address;
            """;

        var result = new List<ChipConfig>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var chip = new ChipConfig
            {
                Address = reader.GetInt32(0),
                Enabled = reader.GetInt32(1) != 0,
                DirectionMask = (ushort)reader.GetInt32(2),
                InvertMask = (ushort)reader.GetInt32(3),
                OutputState = (ushort)reader.GetInt32(4),
                Mode = (GpioChipMode)reader.GetInt32(5),
                LineLabels = DeserializeLabels(reader.IsDBNull(6) ? null : reader.GetString(6)),
                OutputInvertMask = reader.IsDBNull(7) ? (ushort)0 : (ushort)reader.GetInt32(7)
            };

            chip.NormalizeLabels();
            result.Add(chip);
        }

        return result;
    }

    private static List<string> DeserializeLabels(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new List<string>();

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? new List<string>();
        }
        catch (JsonException)
        {
            // Повреждённое поле не должно ломать чтение всей конфигурации.
            return new List<string>();
        }
    }

    private static string SerializeLabels(ChipConfig chip)
    {
        chip.NormalizeLabels();
        return JsonSerializer.Serialize(chip.LineLabels, JsonOptions);
    }

    public async Task SaveChipAsync(ChipConfig chip, CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO BoardChips (Address, Enabled, Mode, DirectionMask, InvertMask, OutputInvertMask, OutputState, LineLabels)
            VALUES ($address, $enabled, $mode, $direction, $invert, $outinvert, $output, $labels)
            ON CONFLICT(Address) DO UPDATE SET
                Enabled          = excluded.Enabled,
                Mode             = excluded.Mode,
                DirectionMask    = excluded.DirectionMask,
                InvertMask       = excluded.InvertMask,
                OutputInvertMask = excluded.OutputInvertMask,
                OutputState      = excluded.OutputState,
                LineLabels       = excluded.LineLabels;
            """;
        command.Parameters.AddWithValue("$address", chip.Address);
        command.Parameters.AddWithValue("$enabled", chip.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$mode", (int)chip.Mode);
        command.Parameters.AddWithValue("$direction", chip.DirectionMask & 0xFFFF);
        command.Parameters.AddWithValue("$invert", chip.InvertMask & 0xFFFF);
        command.Parameters.AddWithValue("$outinvert", chip.OutputInvertMask & 0xFFFF);
        command.Parameters.AddWithValue("$output", chip.OutputState & 0xFFFF);
        command.Parameters.AddWithValue("$labels", SerializeLabels(chip));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SaveChipOutputAsync(int address, ushort outputState, CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO BoardChips (Address, OutputState) VALUES ($address, $output)
            ON CONFLICT(Address) DO UPDATE SET OutputState = excluded.OutputState;
            """;
        command.Parameters.AddWithValue("$address", address);
        command.Parameters.AddWithValue("$output", outputState & 0xFFFF);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task ReplaceAllAsync(
        MeterSettings settings,
        IReadOnlyList<ChipConfig> chips,
        IReadOnlyList<ChannelConfig> channels,
        IReadOnlyList<AdcBoardConfig>? adcBoards = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedSettings = settings.Clone().Normalize();

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO Settings (Name, Value) VALUES ($name, $value)
                ON CONFLICT(Name) DO UPDATE SET Value = excluded.Value;
                """;
            upsert.Parameters.AddWithValue("$name", SettingsKey);
            upsert.Parameters.AddWithValue("$value", JsonSerializer.Serialize(normalizedSettings, JsonOptions));
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = adcBoards is null
                ? "DELETE FROM Channels; DELETE FROM BoardChips;"
                : "DELETE FROM Channels; DELETE FROM BoardChips; DELETE FROM AdcBoards;";
            await clear.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var chip in chips)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO BoardChips (Address, Enabled, Mode, DirectionMask, InvertMask, OutputInvertMask, OutputState, LineLabels)
                VALUES ($address, $enabled, $mode, $direction, $invert, $outinvert, $output, $labels);
                """;
            command.Parameters.AddWithValue("$address", chip.Address);
            command.Parameters.AddWithValue("$enabled", chip.Enabled ? 1 : 0);
            command.Parameters.AddWithValue("$mode", (int)chip.Mode);
            command.Parameters.AddWithValue("$direction", chip.DirectionMask & 0xFFFF);
            command.Parameters.AddWithValue("$invert", chip.InvertMask & 0xFFFF);
            command.Parameters.AddWithValue("$outinvert", chip.OutputInvertMask & 0xFFFF);
            command.Parameters.AddWithValue("$output", chip.OutputState & 0xFFFF);
            command.Parameters.AddWithValue("$labels", SerializeLabels(chip));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (adcBoards is not null)
        {
            foreach (var source in adcBoards)
            {
                var board = source.Clone();
                board.Normalize();

                await using var adcCommand = connection.CreateCommand();
                adcCommand.Transaction = transaction;
                adcCommand.CommandText = AdcInsertSql;
                AddAdcParameters(adcCommand, board);
                await adcCommand.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        foreach (var source in channels)
        {
            var channel = source.Clone().Normalize();

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;

            // Id больше нуля сохраняем явно: измерения в истории ссылаются на номер канала.
            command.CommandText = channel.Id > 0
                ? """
                  INSERT INTO Channels (Id, Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                  VALUES ($id, $name, $board, $current, $voltage, $ct, $breaker, $source, $enabled);
                  """
                : """
                  INSERT INTO Channels (Name, Board, CurrentChannel, VoltageChannel, CtFactor, Breaker, SourceType, Enabled)
                  VALUES ($name, $board, $current, $voltage, $ct, $breaker, $source, $enabled);
                  """;

            if (channel.Id > 0)
                command.Parameters.AddWithValue("$id", channel.Id);

            command.Parameters.AddWithValue("$name", channel.Name);
            command.Parameters.AddWithValue("$board", channel.Board);
            command.Parameters.AddWithValue("$current", channel.CurrentChannel);
            command.Parameters.AddWithValue("$voltage", channel.VoltageChannel);
            command.Parameters.AddWithValue("$ct", channel.CtFactor);
            command.Parameters.AddWithValue("$breaker", channel.Breaker);
            command.Parameters.AddWithValue("$source", channel.SourceType);
            command.Parameters.AddWithValue("$enabled", channel.Enabled ? 1 : 0);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private const string AdcInsertSql = """
        INSERT INTO AdcBoards (Address, Enabled, Sensor, Divider, ReferenceOhm, Beta, SeriesOhm,
                               BridgeR1, BridgeR2, BridgeR3,
                               SupplyVoltage, ReferenceVoltage, Gain, Resolution, ChannelLabels)
        VALUES ($address, $enabled, $sensor, $divider, $r0, $beta, $series,
                $bridge1, $bridge2, $bridge3,
                $supply, $vref, $gain, $resolution, $labels)
        ON CONFLICT(Address) DO UPDATE SET
            Enabled          = excluded.Enabled,
            Sensor           = excluded.Sensor,
            Divider          = excluded.Divider,
            ReferenceOhm     = excluded.ReferenceOhm,
            Beta             = excluded.Beta,
            SeriesOhm        = excluded.SeriesOhm,
            BridgeR1         = excluded.BridgeR1,
            BridgeR2         = excluded.BridgeR2,
            BridgeR3         = excluded.BridgeR3,
            SupplyVoltage    = excluded.SupplyVoltage,
            ReferenceVoltage = excluded.ReferenceVoltage,
            Gain             = excluded.Gain,
            Resolution       = excluded.Resolution,
            ChannelLabels    = excluded.ChannelLabels;
        """;

    public async Task<IReadOnlyList<AdcBoardConfig>> GetAdcBoardsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Address, Enabled, Sensor, ReferenceOhm, Beta, SeriesOhm,
                   SupplyVoltage, ReferenceVoltage, Gain, Resolution, ChannelLabels,
                   Divider, BridgeR1, BridgeR2, BridgeR3
            FROM AdcBoards ORDER BY Address;
            """;

        var result = new List<AdcBoardConfig>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var board = new AdcBoardConfig
            {
                Address = reader.GetInt32(0),
                Enabled = reader.GetInt32(1) != 0,
                Sensor = (AdcSensorKind)reader.GetInt32(2),
                ReferenceOhm = reader.GetDouble(3),
                Beta = reader.GetDouble(4),
                SeriesOhm = reader.GetDouble(5),
                SupplyVoltage = reader.GetDouble(6),
                ReferenceVoltage = reader.GetDouble(7),
                Gain = reader.GetInt32(8),
                Resolution = reader.GetInt32(9),
                ChannelLabels = DeserializeLabels(reader.IsDBNull(10) ? null : reader.GetString(10)),
                Divider = reader.IsDBNull(11) ? AdcDividerKind.SeriesDivider : (AdcDividerKind)reader.GetInt32(11),
                BridgeResistor1Ohm = reader.IsDBNull(12) ? 10000 : reader.GetDouble(12),
                BridgeResistor2Ohm = reader.IsDBNull(13) ? 10000 : reader.GetDouble(13),
                BridgeResistor3Ohm = reader.IsDBNull(14) ? 10000 : reader.GetDouble(14)
            };

            board.Normalize();
            result.Add(board);
        }

        return result;
    }

    public async Task SaveAdcBoardAsync(AdcBoardConfig board, CancellationToken cancellationToken = default)
    {
        var normalized = board.Clone();
        normalized.Normalize();

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = AdcInsertSql;
        AddAdcParameters(command, normalized);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AdcBoardConfig>> SaveAdcBoardsAsync(
        IReadOnlyList<AdcBoardConfig> boards,
        CancellationToken cancellationToken = default)
    {
        if (boards.Count == 0)
            return Array.Empty<AdcBoardConfig>();

        var saved = new List<AdcBoardConfig>(boards.Count);

        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        foreach (var source in boards)
        {
            var board = source.Clone();
            board.Normalize();

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = AdcInsertSql;
            AddAdcParameters(command, board);
            await command.ExecuteNonQueryAsync(cancellationToken);
            saved.Add(board);
        }

        await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    public async Task ReplaceAdcBoardsAsync(
        IReadOnlyList<AdcBoardConfig> boards,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM AdcBoards;";
            await clear.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var source in boards)
        {
            var board = source.Clone();
            board.Normalize();

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = AdcInsertSql;
            AddAdcParameters(command, board);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static void AddAdcParameters(SqliteCommand command, AdcBoardConfig board)
    {
        board.Normalize();
        command.Parameters.AddWithValue("$address", board.Address);
        command.Parameters.AddWithValue("$enabled", board.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$sensor", (int)board.Sensor);
        command.Parameters.AddWithValue("$divider", (int)board.Divider);
        command.Parameters.AddWithValue("$r0", board.ReferenceOhm);
        command.Parameters.AddWithValue("$beta", board.Beta);
        command.Parameters.AddWithValue("$series", board.SeriesOhm);
        command.Parameters.AddWithValue("$bridge1", board.BridgeResistor1Ohm);
        command.Parameters.AddWithValue("$bridge2", board.BridgeResistor2Ohm);
        command.Parameters.AddWithValue("$bridge3", board.BridgeResistor3Ohm);
        command.Parameters.AddWithValue("$supply", board.SupplyVoltage);
        command.Parameters.AddWithValue("$vref", board.ReferenceVoltage);
        command.Parameters.AddWithValue("$gain", board.Gain);
        command.Parameters.AddWithValue("$resolution", board.Resolution);
        command.Parameters.AddWithValue("$labels", JsonSerializer.Serialize(board.ChannelLabels, JsonOptions));
    }

    public async Task SaveRelayStateAsync(
        int address,
        int pin,
        bool state,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await SqliteSchema.OpenAsync(_connectionString, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Relays (Address, Pin, State, UpdatedAt) VALUES ($address, $pin, $state, $updated)
            ON CONFLICT(Address, Pin) DO UPDATE SET
                State = excluded.State,
                UpdatedAt = excluded.UpdatedAt;
            """;
        command.Parameters.AddWithValue("$address", address);
        command.Parameters.AddWithValue("$pin", pin);
        command.Parameters.AddWithValue("$state", state ? 1 : 0);
        command.Parameters.AddWithValue("$updated", updatedAt.ToUnixTimeSeconds());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
