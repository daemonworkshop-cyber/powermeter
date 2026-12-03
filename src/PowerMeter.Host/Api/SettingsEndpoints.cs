using Microsoft.AspNetCore.Mvc;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/settings", (MeterConfiguration configuration) =>
            Results.Ok(configuration.Settings));

        app.MapPut("/api/settings", async (
            [FromBody] MeterSettings settings,
            IConfigRepository repository,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            var saved = await configuration.SaveSettingsAsync(settings, cancellationToken);

            // При увеличении количества чипов добавляем недостающие адреса в конфигурацию.
            var existing = (await repository.GetChipsAsync(cancellationToken))
                .Select(chip => chip.Address)
                .ToHashSet();

            var added = false;
            for (var address = saved.FirstBoardAddress;
                 address < saved.FirstBoardAddress + saved.ChipCount;
                 address++)
            {
                if (existing.Contains(address))
                    continue;

                await repository.SaveChipAsync(
                    new ChipConfig { Address = address, Enabled = saved.I2cEnabled },
                    cancellationToken);
                added = true;
            }

            if (added)
                await configuration.ReloadAsync(cancellationToken);

            return Results.Ok(configuration.Settings);
        });

        app.MapGet("/api/modbus/map", () => Results.Ok(new
        {
            documentation = "MODBUS.md — полная таблица, адреса в десятичной системе",
            holdingRegisters = new
            {
                service = "0x0000-0x000F",
                chipInputs = "0x0020 + chipIndex — слово входов, бит = линия",
                chipOutputs = "0x0030 + chipIndex — слово выходов (реле)",
                chipStatus = "0x0040 + chipIndex — bit0 включён, bit1 онлайн",
                channels = "0x0100 + channelIndex * 8",
                channelBlock = new[]
                {
                    "+0 V x10 (0.1 В)",
                    "+1 I x10 (0.1 А)",
                    "+2 P x10 (0.1 Вт, int16)",
                    "+3 Q x10 (0.1 вар, int16)",
                    "+4 PF x1000 (int16)",
                    "+5 F x100 (0.01 Гц)",
                    "+6 статус: bit0 данные, bit1 устарело, bit2 нет данных",
                    "+7 резерв"
                }
            },
            coils = "0..127 выходы (chipIndex * 16 + pin)",
            discreteInputs = "0..127 входы",
            maxChannels = Core.Modbus.ModbusRegisterMap.MaxChannels
        }));

        return app;
    }
}
