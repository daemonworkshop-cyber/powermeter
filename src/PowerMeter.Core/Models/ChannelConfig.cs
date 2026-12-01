namespace PowerMeter.Core.Models;

/// <summary>
/// Канал измерения: привязка трансформатора тока к мультиплексору измерительного чипа.
/// </summary>
public sealed class ChannelConfig
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Номер платы мультиплексора (0..7).</summary>
    public int Board { get; set; }

    /// <summary>Канал тока на мультиплексоре (0..15).</summary>
    public int CurrentChannel { get; set; }

    /// <summary>Канал напряжения на мультиплексоре (0..5).</summary>
    public int VoltageChannel { get; set; }

    /// <summary>Коэффициент трансформатора тока (А на единицу АЦП).</summary>
    public double CtFactor { get; set; } = 40.0;

    /// <summary>Номинал автоматического выключателя, А. 0 = контроль перегрузки выключен.</summary>
    public int Breaker { get; set; }

    /// <summary>0 = нагрузка, 1 = нагрузка без генерации, 2 = источник без потребления.</summary>
    public int SourceType { get; set; }

    public bool Enabled { get; set; } = true;

    public ChannelConfig Clone() => new()
    {
        Id = Id,
        Name = Name,
        Board = Board,
        CurrentChannel = CurrentChannel,
        VoltageChannel = VoltageChannel,
        CtFactor = CtFactor,
        Breaker = Breaker,
        SourceType = SourceType,
        Enabled = Enabled
    };

    /// <summary>Приводит поля к допустимым диапазонам. Мутирует экземпляр.</summary>
    public ChannelConfig Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Канал" : Name.Trim();
        Board = Math.Clamp(Board, 0, 7);
        CurrentChannel = Math.Clamp(CurrentChannel, 0, 15);
        VoltageChannel = Math.Clamp(VoltageChannel, 0, 5);
        if (CtFactor <= 0) CtFactor = 1;
        Breaker = Math.Clamp(Breaker, 0, 10_000);
        SourceType = Math.Clamp(SourceType, 0, 2);
        return this;
    }
}
