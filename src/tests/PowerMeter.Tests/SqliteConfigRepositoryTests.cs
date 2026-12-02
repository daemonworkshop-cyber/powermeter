using Microsoft.Data.Sqlite;
using PowerMeter.Core.Models;
using PowerMeter.Storage;
using Xunit;

namespace PowerMeter.Tests;

public sealed class SqliteConfigRepositoryTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "powermeter-tests", Guid.NewGuid().ToString("N"));

    private SqliteConfigRepository CreateRepository(string fileName) =>
        new(Path.Combine(_directory, fileName), new MeterSettings());

    [Fact]
    public async Task SaveChipAsync_PersistsLineLabels()
    {
        var repository = CreateRepository("labels.db");
        await repository.InitializeAsync();

        var chip = new ChipConfig
        {
            Address = 0x20,
            LineLabels = Enumerable.Range(0, ChipConfig.LineCount)
                .Select(index => $"линия {index}")
                .ToList()
        };
        chip.LineLabels[0] = "  Насос  ";
        chip.LineLabels[5] = "Освещение";

        await repository.SaveChipAsync(chip);

        var loaded = (await repository.GetChipsAsync()).Single(item => item.Address == 0x20);
        Assert.Equal(ChipConfig.LineCount, loaded.LineLabels.Count);
        Assert.Equal("Насос", loaded.GetLabel(0));
        Assert.Equal("Освещение", loaded.GetLabel(5));
        Assert.Equal("линия 9", loaded.GetLabel(9));
    }

    [Fact]
    public async Task GetChipsAsync_ReturnsEmptyLabelsWhenDatabaseHasOldSchema()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "old.db");

        // База прежней версии: без колонок Mode и LineLabels.
        await using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Settings (Name TEXT PRIMARY KEY, Value TEXT NOT NULL);
                CREATE TABLE BoardChips (
                    Address       INTEGER PRIMARY KEY,
                    Enabled       INTEGER NOT NULL DEFAULT 1,
                    DirectionMask INTEGER NOT NULL DEFAULT 0,
                    InvertMask    INTEGER NOT NULL DEFAULT 0,
                    OutputState   INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE Channels (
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
                INSERT INTO BoardChips (Address) VALUES (32);
                """;
            await command.ExecuteNonQueryAsync();
        }

        var repository = new SqliteConfigRepository(path, new MeterSettings());
        await repository.InitializeAsync();

        var chip = (await repository.GetChipsAsync()).Single(item => item.Address == 0x20);
        Assert.Equal(ChipConfig.LineCount, chip.LineLabels.Count);
        Assert.All(chip.LineLabels, value => Assert.Equal(string.Empty, value));
        Assert.Equal(GpioChipMode.Output, chip.Mode);
    }

    [Fact]
    public async Task SaveChannelsAsync_InsertsWholeBatchAndAssignsIds()
    {
        var repository = CreateRepository("batch.db");
        await repository.InitializeAsync();

        // Инициализация сеет «Канал 1», поэтому сравниваем с исходным количеством.
        var initialCount = (await repository.GetChannelsAsync()).Count;

        var channels = Enumerable.Range(0, 5).Select(index => new ChannelConfig
        {
            Name = $"Канал {index + 1}",
            Board = index / 16,
            CurrentChannel = index % 16,
            VoltageChannel = index % 6
        }).ToList();

        var saved = await repository.SaveChannelsAsync(channels);

        Assert.Equal(5, saved.Count);
        Assert.All(saved, channel => Assert.True(channel.Id > 0));
        Assert.Equal(5, saved.Select(channel => channel.Id).Distinct().Count());

        var loaded = await repository.GetChannelsAsync();
        Assert.Equal(initialCount + 5, loaded.Count);

        var added = loaded.Single(channel => channel.Name == "Канал 3");
        Assert.Equal(2, added.CurrentChannel);
        Assert.Equal(2, added.VoltageChannel);
    }

    [Fact]
    public async Task SaveChannelsAsync_UpdatesExistingByIdWithoutDuplicates()
    {
        var repository = CreateRepository("batch-update.db");
        await repository.InitializeAsync();

        var initialCount = (await repository.GetChannelsAsync()).Count;

        var first = await repository.SaveChannelAsync(new ChannelConfig { Name = "Первый", CurrentChannel = 0 });
        var second = await repository.SaveChannelAsync(new ChannelConfig { Name = "Второй", CurrentChannel = 1 });

        var saved = await repository.SaveChannelsAsync(new[]
        {
            new ChannelConfig
            {
                Id = first.Id,
                Name = "Первый обновлён",
                Board = 1,
                CurrentChannel = 7,
                CtFactor = 80
            },
            new ChannelConfig
            {
                Id = second.Id,
                Name = "Второй",
                CurrentChannel = 1
            }
        });

        Assert.Equal(2, saved.Count);

        var loaded = await repository.GetChannelsAsync();
        Assert.Equal(initialCount + 2, loaded.Count);

        var updated = loaded.Single(channel => channel.Id == first.Id);
        Assert.Equal("Первый обновлён", updated.Name);
        Assert.Equal(1, updated.Board);
        Assert.Equal(7, updated.CurrentChannel);
        Assert.Equal(80, updated.CtFactor);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        if (Directory.Exists(_directory))
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // Временный каталог не удалился — на результат теста это не влияет.
            }
        }
    }
}
