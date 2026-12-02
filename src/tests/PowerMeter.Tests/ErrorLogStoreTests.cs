using PowerMeter.Core.Diagnostics;
using Xunit;

namespace PowerMeter.Tests;

public sealed class ErrorLogStoreTests
{
    [Fact]
    public void Add_KeepsNewestEntriesAndCountsDropped()
    {
        var store = new ErrorLogStore(capacity: 10);

        for (var index = 1; index <= 25; index++)
            store.Add(ErrorLogLevel.Error, "test", $"запись {index}");

        Assert.Equal(10, store.Count);
        Assert.Equal(25, store.TotalWritten);
        Assert.Equal(15, store.Dropped);

        var entries = store.Snapshot(10);
        Assert.Equal("запись 16", entries[0].Message);
        Assert.Equal("запись 25", entries[^1].Message);
    }

    [Fact]
    public void Snapshot_ReturnsLastEntriesWhenLimitIsSmaller()
    {
        var store = new ErrorLogStore(capacity: 100);
        for (var index = 1; index <= 20; index++)
            store.Add(ErrorLogLevel.Warning, "test", $"запись {index}");

        var entries = store.Snapshot(5);

        Assert.Equal(5, entries.Count);
        Assert.Equal("запись 16", entries[0].Message);
        Assert.Equal("запись 20", entries[^1].Message);
    }

    [Fact]
    public void Snapshot_ReturnsAllEntriesWhenLimitIsGreater()
    {
        var store = new ErrorLogStore(capacity: 100);
        store.Add(ErrorLogLevel.Warning, "test", "первая");
        store.Add(ErrorLogLevel.Critical, "test", "вторая");

        var entries = store.Snapshot(50);

        Assert.Equal(2, entries.Count);
        Assert.Equal("первая", entries[0].Message);
        Assert.Equal(ErrorLogLevel.Critical, entries[1].Level);
    }

    [Fact]
    public void Clear_EmptiesBufferButKeepsCounters()
    {
        var store = new ErrorLogStore(capacity: 10);
        for (var index = 1; index <= 3; index++)
            store.Add(ErrorLogLevel.Error, "test", $"запись {index}");

        store.Clear();

        Assert.Equal(0, store.Count);
        Assert.Equal(3, store.TotalWritten);
        Assert.Empty(store.Snapshot());
    }

    [Fact]
    public void Constructor_ClampsCapacityToSaneRange()
    {
        Assert.Equal(10, new ErrorLogStore(capacity: 1).Capacity);
        Assert.Equal(10_000, new ErrorLogStore(capacity: 1_000_000).Capacity);
        Assert.Equal(ErrorLogStore.DefaultCapacity, new ErrorLogStore().Capacity);
    }
}
