using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Hardware.Node;

namespace PowerMeter.Host.Services;

/// <summary>Выдаёт активный источник измерений по текущей настройке.</summary>
public sealed class MeasurementSourceProvider
{
    private readonly NodeMeasurementSource _node;
    private readonly SimulatedMeasurementSource _simulated;

    public MeasurementSourceProvider(NodeMeasurementSource node, SimulatedMeasurementSource simulated)
    {
        _node = node;
        _simulated = simulated;
    }

    public IMeasurementSource Resolve(MeasurementSourceKind kind) =>
        kind == MeasurementSourceKind.Simulated ? _simulated : _node;
}
