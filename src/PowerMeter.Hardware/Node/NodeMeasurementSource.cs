using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.Node;

/// <summary>
/// Источник измерений через дочерний процесс Node.js. Обмен — JSON-lines,
/// каждая команда read получает ответ data с тем же channelId.
/// </summary>
public sealed class NodeMeasurementSource : IMeasurementSource
{
    private readonly ILogger<NodeMeasurementSource> _logger;
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly Dictionary<int, TaskCompletionSource<MeasurementSample?>> _pending = new();
    private readonly object _pendingGate = new();

    private MeterSettings _settings = new();
    private Process? _process;
    private StreamWriter? _input;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<NodeMessage>? _ready;
    private MeasurementSourceHealth _health = MeasurementSourceHealth.Stopped("node");
    private bool _started;
    private bool _disposed;

    public NodeMeasurementSource(ILogger<NodeMeasurementSource> logger)
    {
        _logger = logger;
    }

    public string Name => "node";

    public MeasurementSourceHealth Health => Volatile.Read(ref _health);

    public async Task StartAsync(
        IReadOnlyList<ChannelConfig> channels,
        MeterSettings settings,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _settings = settings.Clone();
        SetHealth(MeasurementSourceState.Starting, "Запуск Node-моста");
        _started = false;

        await StopProcessAsync(CancellationToken.None);

        try
        {
            EnsureProcess();
            _ready = new TaskCompletionSource<NodeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

            await SendAsync(new
            {
                action = "start",
                config = new
                {
                    SampleTime = _settings.SampleTime,
                    VoltageScale = _settings.VoltageScale,
                    Driver = _settings.Driver,
                    // Карта пинов измерителя и шины I2C: профиль раскладки
                    // выбирается в настройках, поэтому драйвер не нужно править
                    // при перепайке платы. Пины — в нумерации wiringPi,
                    // I2cBcm — в BCM (для pinctrl).
                    MeterPins = new
                    {
                        Disable = _settings.MeterPinDisable,
                        Board2 = _settings.MeterPinBoard2,
                        I2cBcm = _settings.I2cBcmPins
                    }
                }
            }, cancellationToken);

            var ready = await _ready.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            _started = true;

            var description = string.Join(' ', new[] { ready.Driver, ready.DriverVersion }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
            SetHealth(MeasurementSourceState.Ready, description);
            _logger.LogInformation("Node-мост готов: {Driver} {Version}", ready.Driver, ready.DriverVersion);
        }
        catch (OperationCanceledException)
        {
            await StopProcessAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            await StopProcessAsync(CancellationToken.None);
            SetHealth(MeasurementSourceState.Failed, exception.Message);
            _logger.LogError(exception, "Не удалось запустить Node-мост");
        }
    }

    public async Task<MeasurementSample?> ReadAsync(ChannelConfig channel, CancellationToken cancellationToken)
    {
        if (_disposed || !_started)
            return null;

        await _requestLock.WaitAsync(cancellationToken);
        try
        {
            if (!_started)
                return null;

            var completion = new TaskCompletionSource<MeasurementSample?>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_pendingGate)
                _pending[channel.Id] = completion;

            try
            {
                await SendAsync(new
                {
                    action = "read",
                    channelId = channel.Id,
                    board = channel.Board,
                    currentChannel = channel.CurrentChannel,
                    voltageChannel = channel.VoltageChannel,
                    iFactor = channel.CtFactor,
                    vFactor = _settings.VoltageScale,
                    sourceType = channel.SourceType
                }, cancellationToken);

                var timeout = TimeSpan.FromSeconds(Math.Clamp(_settings.SampleTime * 4 + 15, 20, 320));
                return await completion.Task.WaitAsync(timeout, cancellationToken);
            }
            catch (TimeoutException)
            {
                SetHealth(MeasurementSourceState.Degraded, "Таймаут измерения");
                _logger.LogWarning("Канал {ChannelId}: таймаут измерения", channel.Id);
                return null;
            }
            finally
            {
                lock (_pendingGate)
                    _pending.Remove(channel.Id);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            SetHealth(MeasurementSourceState.Failed, exception.Message);
            _logger.LogWarning(exception, "Ошибка обмена с Node-мостом");
            return null;
        }
        finally
        {
            _requestLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await StopProcessAsync(cancellationToken);
        SetHealth(MeasurementSourceState.Stopped, null);
    }

    private void EnsureProcess()
    {
        if (_process is { HasExited: false } && _input is not null)
            return;

        var script = ResolveBridgeScript();
        if (!File.Exists(script))
            throw new FileNotFoundException($"Скрипт моста не найден: {script}", script);

        var startInfo = new ProcessStartInfo
        {
            FileName = _settings.NodeExecutable,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(script) ?? AppContext.BaseDirectory
        };
        startInfo.ArgumentList.Add(script);

        if (!string.IsNullOrWhiteSpace(_settings.DriverRoot))
            startInfo.Environment["PWM_DRIVER_ROOT"] = _settings.DriverRoot;

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.Exited += OnProcessExited;

        if (!process.Start())
            throw new InvalidOperationException("Не удалось запустить процесс Node.js");

        _process = process;
        _input = process.StandardInput;
        _input.AutoFlush = true;
        _cts = new CancellationTokenSource();

        var token = _cts.Token;
        _ = Task.Run(() => ReadStdoutAsync(process, token), CancellationToken.None);
        _ = Task.Run(() => ReadStderrAsync(process, token), CancellationToken.None);

        _logger.LogInformation("Node-мост запущен: {Script}", script);
    }

    private string ResolveBridgeScript()
    {
        if (!string.IsNullOrWhiteSpace(_settings.BridgeScript))
            return Path.GetFullPath(_settings.BridgeScript);

        var local = Path.Combine(AppContext.BaseDirectory, "Bridge", "reader.js");
        if (File.Exists(local))
            return local;

        return Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "PowerMeter.Hardware", "Bridge", "reader.js"));
    }

    private async Task SendAsync(object payload, CancellationToken cancellationToken)
    {
        var input = _input ?? throw new InvalidOperationException("Node-мост не запущен");
        var json = JsonSerializer.Serialize(payload);
        await input.WriteLineAsync(json.AsMemory(), cancellationToken);
        await input.FlushAsync(cancellationToken);
    }

    private async Task ReadStdoutAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken);
                if (line is null)
                    break;

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                if (!NodeMessage.TryParse(line, out var message, out var error))
                {
                    _logger.LogWarning("Мост: {Error}. Строка: {Line}", error, line);
                    continue;
                }

                HandleMessage(message);
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка.
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Ошибка чтения stdout моста");
        }
    }

    private async Task ReadStderrAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardError.ReadLineAsync(cancellationToken);
                if (line is null)
                    break;
                if (!string.IsNullOrWhiteSpace(line))
                    _logger.LogInformation("мост: {Line}", line);
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка.
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Ошибка чтения stderr моста");
        }
    }

    private void HandleMessage(NodeMessage message)
    {
        switch (message.Type)
        {
            case NodeMessageType.Ready:
                _ready?.TrySetResult(message);
                SetHealth(MeasurementSourceState.Ready, $"Драйвер {message.Driver}");
                break;

            case NodeMessageType.Data:
                if (message.ChannelId is int channelId)
                    CompletePending(channelId, message.ToSample());
                break;

            case NodeMessageType.Error:
                if (message.ChannelId is int errorChannel)
                {
                    CompletePending(errorChannel, null);
                }
                else
                {
                    _ready?.TrySetException(
                        new InvalidOperationException(message.Message ?? "Ошибка запуска моста"));
                }

                SetHealth(MeasurementSourceState.Degraded, message.Message);
                _logger.LogWarning("Мост вернул ошибку: {Message}", message.Message);
                break;

            case NodeMessageType.Stopped:
                SetHealth(MeasurementSourceState.Stopped, null);
                break;
        }
    }

    private void CompletePending(int channelId, MeasurementSample? sample)
    {
        TaskCompletionSource<MeasurementSample?>? completion;
        lock (_pendingGate)
        {
            if (!_pending.TryGetValue(channelId, out completion))
                return;
            _pending.Remove(channelId);
        }

        completion.TrySetResult(sample);
    }

    private void FailAllPending()
    {
        TaskCompletionSource<MeasurementSample?>[] pending;
        lock (_pendingGate)
        {
            pending = _pending.Values.ToArray();
            _pending.Clear();
        }

        foreach (var completion in pending)
            completion.TrySetResult(null);
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        _ready?.TrySetException(new InvalidOperationException("Процесс моста завершился"));

        if (_started)
        {
            SetHealth(MeasurementSourceState.Failed, "Процесс моста завершился");
            _logger.LogError("Node-мост завершился неожиданно");
        }

        FailAllPending();
    }

    private void SetHealth(MeasurementSourceState state, string? message) =>
        Volatile.Write(ref _health, new MeasurementSourceHealth(Name, state, message, DateTimeOffset.UtcNow));

    private async Task StopProcessAsync(CancellationToken cancellationToken)
    {
        _started = false;

        var process = _process;
        var input = _input;
        var cts = _cts;
        _process = null;
        _input = null;
        _cts = null;
        _ready = null;

        FailAllPending();

        if (process is null)
        {
            cts?.Dispose();
            return;
        }

        try
        {
            if (input is not null)
            {
                await input.WriteLineAsync("{\"action\":\"stop\"}".AsMemory(), CancellationToken.None);
                await input.FlushAsync(CancellationToken.None);
                input.Close();
            }
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Не удалось отправить stop в мост");
        }

        try
        {
            if (!process.WaitForExit(2000))
                process.Kill(entireProcessTree: true);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Не удалось остановить процесс моста");
        }
        finally
        {
            cts?.Cancel();
            cts?.Dispose();
            process.Exited -= OnProcessExited;
            process.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        await StopProcessAsync(CancellationToken.None);
        _requestLock.Dispose();
    }
}
