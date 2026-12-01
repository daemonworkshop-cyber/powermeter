using System.Threading.Channels;
using PowerMeter.Core.Models;

namespace PowerMeter.Host.Services;

/// <summary>Очередь измерений между планировщиком и единственным писателем в SQLite.</summary>
public sealed class MeasurementQueue
{
    private readonly Channel<MeasurementSample> _channel = Channel.CreateBounded<MeasurementSample>(
        new BoundedChannelOptions(10_000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

    public bool Enqueue(MeasurementSample sample) => _channel.Writer.TryWrite(sample);

    public IAsyncEnumerable<MeasurementSample> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    public bool TryRead(out MeasurementSample? sample) => _channel.Reader.TryRead(out sample);

    public ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken) =>
        _channel.Reader.WaitToReadAsync(cancellationToken);
}
