using System.Buffers.Binary;
using System.Net;
using FluentModbus;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Modbus;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;

namespace PowerMeter.Host.Services;

/// <summary>
/// Modbus TCP slave: coils — выходы реле, discrete inputs — фактические входы,
/// holding registers — служебные поля и измерения каналов (см. <see cref="ModbusRegisterMap"/>).
/// </summary>
public sealed class ModbusTcpService : BackgroundService
{
    private const int MaxCoils = 256;
    private const int LinesPerChip = BoardService.LinesPerChip;
    private static readonly TimeSpan SyncInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan StartRetryDelay = TimeSpan.FromSeconds(30);

    private readonly MeterState _state;
    private readonly BoardService _boards;
    private readonly IConfigRepository _repository;
    private readonly MeterConfiguration _configuration;
    private readonly ILogger<ModbusTcpService> _logger;

    private ModbusTcpServer? _server;
    private byte _unitId;
    private bool[] _coilMirror = Array.Empty<bool>();
    private bool _initialized;

    public ModbusTcpService(
        MeterState state,
        BoardService boards,
        IConfigRepository repository,
        MeterConfiguration configuration,
        ILogger<ModbusTcpService> logger)
    {
        _state = state;
        _boards = boards;
        _repository = repository;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            var settings = _configuration.Settings;
            if (!settings.ModbusEnabled)
            {
                _logger.LogInformation("Modbus TCP отключён в настройках");
                return;
            }

            if (!TryStart(settings.ModbusPort, settings.ModbusUnitId, out var port, out var unitId, out var error))
            {
                _logger.LogError("Modbus TCP не запущен: {Error}. Повтор через {Delay} с", error, StartRetryDelay.TotalSeconds);
                try
                {
                    await Task.Delay(StartRetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            _logger.LogInformation("Modbus TCP слушает порт {Port}, unit id {UnitId}", port, unitId);

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    var current = _configuration.Settings;
                    if (!current.ModbusEnabled)
                    {
                        _logger.LogInformation("Modbus TCP остановлен: отключён в настройках");
                        break;
                    }

                    if (current.ModbusPort != port)
                    {
                        _logger.LogInformation("Порт Modbus изменился на {Port}, перезапуск", current.ModbusPort);
                        break;
                    }

                    try
                    {
                        await SyncAsync(stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(exception, "Ошибка синхронизации Modbus");
                    }

                    await Task.Delay(SyncInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Штатная остановка.
            }
            finally
            {
                StopServer();
            }
        }
    }

    private bool TryStart(int port, byte requestedUnit, out int actualPort, out byte actualUnit, out string? error)
    {
        actualPort = port;
        actualUnit = requestedUnit;
        error = null;

        var server = new ModbusTcpServer();

        try
        {
            actualUnit = ResolveUnitId(server, requestedUnit);
            server.Start(new IPEndPoint(IPAddress.Any, port));
            _server = server;
            _unitId = actualUnit;
            _coilMirror = new bool[MaxCoils];
            _initialized = false;
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            server.Dispose();
            _server = null;
            return false;
        }
    }

    private byte ResolveUnitId(ModbusTcpServer server, byte requested)
    {
        try
        {
            if (server.UnitIdentifiers.Contains(requested))
                return requested;

            server.AddUnit(requested);
            return requested;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Unit id {UnitId} недоступен, используется 0", requested);
            return 0;
        }
    }

    private async Task SyncAsync(CancellationToken cancellationToken)
    {
        var server = _server;
        if (server is null)
            return;

        var changedChips = new HashSet<int>();

        // Span-буферы нельзя держать за границей await — вся работа с ними в отдельном блоке.
        {
            // Битовые таблицы FluentModbus — байтовые буферы с упаковкой LSB-first:
            // индекс линии 2 живёт в байте 0 под маской 0x04, поэтому работаем через GetBit/SetBit.
            var coils = server.GetCoilBuffer(_unitId);
            var discrete = server.GetDiscreteInputBuffer(_unitId);
            var snapshots = _state.Chips;

            if (!_initialized)
            {
                // Первый цикл: публикуем фактическое состояние, ничего не переключая.
                MirrorOutputs(snapshots, coils, discrete);
                _initialized = true;
            }
            else
            {
                ApplyClientWrites(coils, changedChips);
                MirrorOutputs(snapshots, coils, discrete);
            }

            WriteRegisters(server.GetHoldingRegisters(_unitId));
        }

        foreach (var chipIndex in changedChips)
        {
            var address = _boards.GetAddress(chipIndex);
            if (address is int chipAddress)
            {
                await _repository.SaveChipOutputAsync(
                    chipAddress, _boards.GetOutputState(chipIndex), cancellationToken);
            }
        }
    }

    private void ApplyClientWrites(Span<byte> coils, HashSet<int> changedChips)
    {
        var count = Math.Min(MaxCoils, coils.Length * 8);
        for (var index = 0; index < count; index++)
        {
            var requested = ModbusBitPacking.GetBit(coils, index);
            if (requested == _coilMirror[index])
                continue;

            _coilMirror[index] = requested;

            if (!BoardService.TryMapCoil(index, out var chipIndex, out var pin))
                continue;

            if (_boards.GetAddress(chipIndex) is null)
                continue;

            if (_boards.SetCoil(chipIndex, pin, requested))
                changedChips.Add(chipIndex);
        }
    }

    private void MirrorOutputs(
        IReadOnlyList<Core.Models.ChipSnapshot> snapshots,
        Span<byte> coils,
        Span<byte> discrete)
    {
        foreach (var chip in snapshots)
        {
            if (_boards.GetChipIndex(chip.Address) is not int chipIndex)
                continue;

            for (var pin = 0; pin < LinesPerChip; pin++)
            {
                var lineIndex = BoardService.ToCoilIndex(chipIndex, pin);
                var output = (chip.Outputs & (1 << pin)) != 0;
                var input = (chip.Inputs & (1 << pin)) != 0;

                ModbusBitPacking.SetBit(coils, lineIndex, output);

                if (lineIndex < _coilMirror.Length)
                    _coilMirror[lineIndex] = output;

                ModbusBitPacking.SetBit(discrete, lineIndex, input);
            }
        }
    }

    private void WriteRegisters(Span<short> registers)
    {
        if (registers.Length < 8)
            return;

        SetRegister(registers, 0, ModbusRegisterMap.ProtocolVersion);

        var channels = _configuration.Channels;
        var channelCount = Math.Min(channels.Count, ModbusRegisterMap.MaxChannels);
        SetRegister(registers, 1, (ushort)channelCount);
        SetRegister(registers, 2, (ushort)_state.OnlineChips);
        SetRegister(registers, 3, (ushort)_state.SourceHealth.State);

        var uptime = (uint)Math.Clamp((DateTimeOffset.UtcNow - _state.StartedAt).TotalSeconds, 0, uint.MaxValue);
        SetRegister(registers, 4, (ushort)(uptime & 0xFFFF));
        SetRegister(registers, 5, (ushort)(uptime >> 16));

        var written = (ulong)Math.Max(0, _state.SamplesWritten);
        SetRegister(registers, 6, (ushort)(written & 0xFFFF));
        SetRegister(registers, 7, (ushort)((written >> 16) & 0xFFFF));

        // Слова состояния чипов: одна операция чтения даёт сразу все линии,
        // без рассинхронизации между отдельными discrete inputs.
        foreach (var chip in _state.Chips)
        {
            if (_boards.GetChipIndex(chip.Address) is not int chipIndex ||
                chipIndex is < 0 or >= ModbusRegisterMap.MaxChips)
            {
                continue;
            }

            SetRegister(registers, ModbusRegisterMap.InputWordAddress(chipIndex), chip.Inputs);
            SetRegister(registers, ModbusRegisterMap.OutputWordAddress(chipIndex), chip.Outputs);
            SetRegister(
                registers,
                ModbusRegisterMap.ChipStatusAddress(chipIndex),
                ModbusRegisterMap.EncodeChipStatus(chip.Enabled, chip.Online));
        }

        var staleAfter = TimeSpan.FromSeconds(Math.Max(10, _configuration.Settings.SampleTime * 5));

        for (var index = 0; index < channelCount; index++)
        {
            var sample = _state.GetLatest(channels[index].Id);
            var stale = sample is null || DateTimeOffset.UtcNow - sample.Timestamp > staleAfter;
            var block = ModbusRegisterMap.EncodeChannel(sample, stale);
            var address = ModbusRegisterMap.ChannelAddress(index);

            for (var offset = 0; offset < block.Length; offset++)
                SetRegister(registers, address + offset, block[offset]);
        }
    }

    /// <summary>
    /// FluentModbus отдаёт регистры в порядке байт хоста (little-endian на ARM и x86),
    /// а клиенты Modbus ожидают big-endian, поэтому значение приводится к сетевому порядку.
    /// </summary>
    private static void SetRegister(Span<short> registers, int index, ushort value)
    {
        if ((uint)index >= (uint)registers.Length)
            return;

        registers[index] = unchecked((short)BinaryPrimitives.ReverseEndianness(value));
    }

    private void StopServer()
    {
        var server = _server;
        _server = null;

        if (server is null)
            return;

        try
        {
            server.Stop();
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Ошибка остановки Modbus TCP");
        }
        finally
        {
            server.Dispose();
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        StopServer();
        return base.StopAsync(cancellationToken);
    }
}
