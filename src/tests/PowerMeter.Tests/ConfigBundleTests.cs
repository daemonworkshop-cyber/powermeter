using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using PowerMeter.Core.Models;
using PowerMeter.Storage;
using Xunit;

namespace PowerMeter.Tests;

public sealed class ConfigBundleTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static MeterSettings DefaultSettings() => new()
    {
        DeviceName = "Тестовый измеритель",
        FirstBoardAddress = 0x20,
        ChipCount = 4
    };

    private static ConfigBundle ValidBundle() => new()
    {
        DeviceName = "Тестовый измеритель",
        Settings = DefaultSettings(),
        Chips =
        {
            new ChipConfig { Address = 0x20, DirectionMask = 0x00FF },
            new ChipConfig { Address = 0x21, Enabled = false }
        },
        Channels =
        {
            new ChannelConfig { Id = 1, Name = "Ввод", Board = 0, CurrentChannel = 0 },
            new ChannelConfig { Id = 2, Name = "Кухня", Board = 0, CurrentChannel = 1, CtFactor = 25 }
        }
    };

    [Fact]
    public void Validate_AcceptsCompleteBundle()
    {
        var errors = ValidBundle().Validate();

        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_RejectsFileWithoutSchema()
    {
        var bundle = ValidBundle();
        bundle.Schema = string.Empty;

        var errors = bundle.Validate();

        Assert.Single(errors);
        Assert.Contains("старого PiPowerMeter", errors[0]);
    }

    [Fact]
    public void Validate_RejectsUnknownSchema()
    {
        var bundle = ValidBundle();
        bundle.Schema = "powermeter.config/99";

        var errors = bundle.Validate();

        Assert.Single(errors);
        Assert.Contains("powermeter.config/99", errors[0]);
    }

    [Fact]
    public void Validate_RejectsDuplicateChipAddress()
    {
        var bundle = ValidBundle();
        bundle.Chips.Add(new ChipConfig { Address = 0x20 });

        var errors = bundle.Validate();

        Assert.Contains(errors, error => error.Contains("дважды"));
    }

    [Fact]
    public void Validate_RejectsChipOutsideConfiguredRange()
    {
        var bundle = ValidBundle();
        bundle.Chips.Add(new ChipConfig { Address = 0x27 });

        var errors = bundle.Validate();

        Assert.Contains(errors, error => error.Contains("вне диапазона настроек"));
    }

    [Fact]
    public void Validate_RejectsDuplicateChannelId()
    {
        var bundle = ValidBundle();
        bundle.Channels.Add(new ChannelConfig { Id = 1, Name = "Дубль" });

        var errors = bundle.Validate();

        Assert.Contains(errors, error => error.Contains("Id 1"));
    }

    [Fact]
    public void JsonRoundTrip_KeepsSettingsChipsAndChannels()
    {
        var original = ValidBundle();
        original.Chips[0].Mode = GpioChipMode.Input;

        var json = JsonSerializer.Serialize(original, JsonOptions);
        var restored = JsonSerializer.Deserialize<ConfigBundle>(json, JsonOptions);

        Assert.NotNull(restored);
        Assert.Equal(ConfigBundle.CurrentSchema, restored!.Schema);
        Assert.Equal("Тестовый измеритель", restored.DeviceName);
        Assert.NotNull(restored.Settings);
        Assert.Equal(MeasurementSourceKind.Node, restored.Settings!.Source);
        Assert.Equal(2, restored.Chips.Count);
        Assert.Equal(0x00FF, restored.Chips[0].DirectionMask);
        Assert.Equal(GpioChipMode.Input, restored.Chips[0].Mode);
        Assert.Equal(GpioChipMode.Output, restored.Chips[1].Mode);
        Assert.Equal(2, restored.Channels.Count);
        Assert.Equal(25, restored.Channels[1].CtFactor, 3);
        Assert.Contains("\"source\": \"Node\"", json);
        Assert.Contains("\"mode\": \"Input\"", json);
    }

    [Fact]
    public void ChannelNormalize_ClampsOutOfRangeValues()
    {
        var channel = new ChannelConfig
        {
            Name = "  ",
            Board = 99,
            CurrentChannel = 40,
            VoltageChannel = -1,
            CtFactor = 0,
            Breaker = -100,
            SourceType = 7
        }.Normalize();

        Assert.Equal("Канал", channel.Name);
        Assert.Equal(7, channel.Board);
        Assert.Equal(15, channel.CurrentChannel);
        Assert.Equal(0, channel.VoltageChannel);
        Assert.Equal(1, channel.CtFactor);
        Assert.Equal(0, channel.Breaker);
        Assert.Equal(2, channel.SourceType);
    }

    [Fact]
    public async Task InitializeAsync_AddsModeColumnToExistingDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"powermeter-legacy-{Guid.NewGuid():N}.db");

        try
        {
            // База, созданная до появления режима платы: колонки Mode нет.
            await using (var connection = new SqliteConnection($"Data Source={path}"))
            {
                await connection.OpenAsync();
                await using var create = connection.CreateCommand();
                create.CommandText = """
                    CREATE TABLE BoardChips (
                        Address       INTEGER PRIMARY KEY,
                        Enabled       INTEGER NOT NULL DEFAULT 1,
                        DirectionMask INTEGER NOT NULL DEFAULT 0,
                        InvertMask    INTEGER NOT NULL DEFAULT 0,
                        OutputState   INTEGER NOT NULL DEFAULT 0
                    );
                    INSERT INTO BoardChips (Address, DirectionMask) VALUES (32, 255);
                    """;
                await create.ExecuteNonQueryAsync();
            }

            SqliteConnection.ClearAllPools();

            var repository = new SqliteConfigRepository(path, DefaultSettings());
            await repository.InitializeAsync();

            var chips = await repository.GetChipsAsync();
            // Инициализация создаёт чипы по числу из настроек; интересует сохранённый 0x20.
            var chip = Assert.Single(chips, item => item.Address == 0x20);
            Assert.Equal(0x00FF, chip.DirectionMask);
            // Миграция добавляет колонку со значением по умолчанию — режим управления.
            Assert.Equal(GpioChipMode.Output, chip.Mode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ReplaceAllAsync_ReplacesConfigurationAndKeepsChannelIds()
    {
        var path = Path.Combine(Path.GetTempPath(), $"powermeter-test-{Guid.NewGuid():N}.db");

        try
        {
            var repository = new SqliteConfigRepository(path, DefaultSettings());
            await repository.InitializeAsync();

            await repository.SaveChannelAsync(new ChannelConfig { Name = "Старый канал", CurrentChannel = 3 });

            var settings = new MeterSettings
            {
                DeviceName = "Из файла",
                Source = MeasurementSourceKind.Simulated,
                FirstBoardAddress = 0x20,
                ChipCount = 3
            };

            await repository.ReplaceAllAsync(
                settings,
                new[] { new ChipConfig { Address = 0x20, Mode = GpioChipMode.Input, DirectionMask = 0x0F0F } },
                new[] { new ChannelConfig { Id = 5, Name = "Новый канал", Board = 1, CurrentChannel = 2, CtFactor = 25 } });

            var chips = await repository.GetChipsAsync();
            Assert.Single(chips);
            Assert.Equal(0x20, chips[0].Address);
            Assert.Equal(0x0F0F, chips[0].DirectionMask);
            // Режим платы переживает запись и чтение: маска сохранена, но применяется только в режиме управления.
            Assert.Equal(GpioChipMode.Input, chips[0].Mode);

            var channels = await repository.GetChannelsAsync();
            Assert.Single(channels);
            Assert.Equal(5, channels[0].Id);
            Assert.Equal("Новый канал", channels[0].Name);
            Assert.Equal(1, channels[0].Board);
            Assert.Equal(25, channels[0].CtFactor, 3);

            var stored = await repository.GetSettingsAsync();
            Assert.Equal("Из файла", stored.DeviceName);
            Assert.Equal(MeasurementSourceKind.Simulated, stored.Source);
            Assert.Equal(3, stored.ChipCount);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
