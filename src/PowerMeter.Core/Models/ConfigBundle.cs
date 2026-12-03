namespace PowerMeter.Core.Models;

/// <summary>
/// Полный снимок конфигурации измерителя: настройки, чипы и каналы.
/// Используется для экспорта в файл и восстановления из файла.
/// </summary>
public sealed class ConfigBundle
{
    public const string CurrentSchema = "powermeter.config/1";

    /// <summary>Версия формата файла. Позволяет отличить свой файл от чужих JSON.</summary>
    public string Schema { get; set; } = CurrentSchema;

    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Имя устройства на момент экспорта — для узнаваемости файла.</summary>
    public string? DeviceName { get; set; }

    public MeterSettings? Settings { get; set; }

    public List<ChipConfig> Chips { get; set; } = new();

    public List<ChannelConfig> Channels { get; set; } = new();

    /// <summary>Платы АЦП (MCP3424). В файлах прошлой версии поля нет — тогда null.</summary>
    public List<AdcBoardConfig>? AdcBoards { get; set; }

    /// <summary>
    /// Проверяет, что файл действительно содержит конфигурацию и её можно применить.
    /// Возвращает список человекочитаемых причин отказа; пустой список — всё в порядке.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!string.Equals(Schema, CurrentSchema, StringComparison.Ordinal))
        {
            errors.Add(DescribeUnknownSchema());
            return errors;
        }

        if (Chips.Count == 0 && Channels.Count == 0 && Settings is null)
            errors.Add("В файле нет ни настроек, ни чипов, ни каналов.");

        var chipAddresses = new HashSet<int>();
        var settings = Settings?.Clone().Normalize();
        var lastBoardAddress = settings is null
            ? 0
            : settings.FirstBoardAddress + settings.ChipCount - 1;

        foreach (var chip in Chips)
        {
            if (chip.Address is < 0x08 or > 0x77)
            {
                errors.Add($"Адрес чипа 0x{chip.Address:X2} вне диапазона 0x08–0x77.");
                continue;
            }

            if (!chipAddresses.Add(chip.Address))
                errors.Add($"Адрес чипа 0x{chip.Address:X2} указан дважды.");

            if (settings is not null &&
                (chip.Address < settings.FirstBoardAddress || chip.Address > lastBoardAddress))
            {
                errors.Add(
                    $"Чип 0x{chip.Address:X2} вне диапазона настроек " +
                    $"0x{settings.FirstBoardAddress:X2}–0x{lastBoardAddress:X2}. " +
                    "Поправьте количество чипов или адреса в файле.");
            }
        }

        var channelIds = new HashSet<int>();
        foreach (var channel in Channels)
        {
            if (channel.Id > 0 && !channelIds.Add(channel.Id))
                errors.Add($"Канал с Id {channel.Id} указан дважды.");

            if (channel.Board is < 0 or > 7)
                errors.Add($"Канал «{channel.Name}»: номер платы {channel.Board} вне диапазона 0–7.");

            if (channel.CurrentChannel is < 0 or > 15)
                errors.Add($"Канал «{channel.Name}»: канал тока {channel.CurrentChannel} вне диапазона 0–15.");

            if (channel.VoltageChannel is < 0 or > 5)
                errors.Add($"Канал «{channel.Name}»: канал напряжения {channel.VoltageChannel} вне диапазона 0–5.");
        }

        if (AdcBoards is not null)
        {
            var adcAddresses = new HashSet<int>();
            foreach (var board in AdcBoards)
            {
                if (board.Address is < 0x08 or > 0x77)
                {
                    errors.Add($"Плата АЦП 0x{board.Address:X2}: адрес вне диапазона 0x08–0x77.");
                    continue;
                }

                if (!adcAddresses.Add(board.Address))
                    errors.Add($"Плата АЦП 0x{board.Address:X2} указана дважды.");
            }
        }

        return errors;
    }

    private string DescribeUnknownSchema()
    {
        // Файл старого PiPowerMeter оборачивает конфигурацию в PiPowerMeterConfig
        // и хранит каналы в Circuits — его схема не совместима с текущей.
        if (string.IsNullOrWhiteSpace(Schema))
        {
            return "Файл не содержит поле schema. " +
                   "Похоже, это конфигурация старого PiPowerMeter (Probes/Circuits) — " +
                   "перенесите каналы и чипы вручную или создайте файл через экспорт.";
        }

        return $"Формат файла «{Schema}» не поддерживается. Ожидается «{CurrentSchema}».";
    }
}
