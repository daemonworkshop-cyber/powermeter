'use strict';

// Мост между C#-сервисом и нативными драйверами CS5490 / CS5463.
// Обмен — построчный JSON через stdin/stdout, диагностика — в stderr.
//
// Запросы:
//   {"action":"start","config":{"SampleTime":1,"VoltageScale":354}}
//   {"action":"read","channelId":1,"board":0,"currentChannel":0,"voltageChannel":0,
//    "iFactor":40,"vFactor":354,"sourceType":0}
//   {"action":"setConfig","config":{...}}
//   {"action":"stop"}
//
// Ответы:
//   {"type":"ready","driver":"CS5490","driverVersion":"...","hardwareVersion":"..."}
//   {"type":"data","channelId":1,"ok":true,"v":230.1,"i":1.2,"p":276.1,"q":10.2,"pf":0.99,"f":50.0,"ts":"..."}
//   {"type":"error","channelId":1,"message":"..."}

const fs = require('fs');
const path = require('path');
const readline = require('readline');
const { spawnSync } = require('child_process');

// Каталог драйверов: переменная окружения, затем PiPowerMeter-master рядом
// с приложением или внутри каталога Bridge.
function resolveDriverRoot() {
    const candidates = [];
    if (process.env.PWM_DRIVER_ROOT) {
        candidates.push(path.resolve(process.env.PWM_DRIVER_ROOT));
    }
    candidates.push(path.resolve(__dirname, '..', 'PiPowerMeter-master'));
    candidates.push(path.resolve(__dirname, 'PiPowerMeter-master'));

    for (const candidate of candidates) {
        if (fs.existsSync(candidate)) {
            return candidate;
        }
    }

    return candidates[0];
}

const driverRoot = resolveDriverRoot();

let driver = null;
let driverName = null;
let opened = false;
let configuration = { SampleTime: 1, VoltageScale: 354 };

// Нативные драйверы CS5490/cs5463 печатают диагностику через printf, то есть
// напрямую в fd 1 — тот же канал, по которому хост читает JSON-ответы.
// Открываем копию исходного stdout для протокола и отдаём fd 1 под stderr,
// иначе строки вида "RESET: 15" ломают разбор на стороне хоста.
let jsonOut = process.stdout;
try {
    const jsonFd = fs.openSync('/dev/stdout', 'w');
    jsonOut = fs.createWriteStream(null, { fd: jsonFd, autoClose: false });
    fs.closeSync(1);
    const stderrFd = fs.openSync('/dev/stderr', 'w');
    if (stderrFd !== 1) {
        process.stderr.write('[bridge] fd 1 не освободился под stderr (fd=' + stderrFd + ')\n');
    }
} catch (error) {
    process.stderr.write('[bridge] не удалось перенаправить stdout: ' + error.message + '\n');
}

function send(message) {
    jsonOut.write(JSON.stringify(message) + '\n');
}

function log(text) {
    process.stderr.write('[bridge] ' + text + '\n');
}

function useCs5463() {
    try {
        const probe = spawnSync('gpio', ['-1', 'read', '22'], { encoding: 'utf8' });
        return String(probe.stdout || '').trim() === '1';
    } catch (error) {
        log('gpio недоступен, выбран CS5490: ' + error.message);
        return false;
    }
}

// Явно заданный драйвер важнее автодетекта: признак по пину 22 ненадёжен,
// если пин остался в output от предыдущего запуска cs5463 (gpio read тогда
// возвращает 1 при фактическом низком уровне).
function resolveDriver(requested) {
    const wanted = String(requested || '').trim().toLowerCase();
    if (wanted === 'cs5490') {
        return 'CS5490';
    }
    if (wanted === 'cs5463') {
        return 'cs5463';
    }
    return useCs5463() ? 'cs5463' : 'CS5490';
}

// Раскладка I2C и измерителя задаётся настройками C#-сервиса (поле MeterPins),
// потому что обе пары пинов меняются местами вместе при перепайке платы:
//   I2c0 — платы реле на BCM0/1 (физ. 27/28), измеритель на BCM2/3 (физ. 3/5);
//   I2c1 — платы реле на BCM2/3 (физ. 3/5), измеритель на физ. 29/31.
// pinctrl работает в BCM-нумерации, поэтому восстанавливаем именно её.
function i2cBcmPins() {
    const pins = configuration.MeterPins && configuration.MeterPins.I2cBcm;
    if (Array.isArray(pins) && pins.length > 0) {
        return pins.map(Number).filter(Number.isFinite);
    }
    return [2, 3];
}

function restoreI2cPins() {
    for (const pin of i2cBcmPins()) {
        const result = spawnSync('pinctrl', ['set', String(pin), 'a0'], { encoding: 'utf8' });
        if (result.error) {
            log('не удалось вернуть пин I2C ' + pin + ' через pinctrl: ' + result.error.message);
            return;
        }
    }
    log('пины I2C переведены в ALT0: ' + i2cBcmPins().join(', '));
}

function loadDriver(requested) {
    if (driver !== null) {
        return;
    }

    driverName = resolveDriver(requested);
    const modulePath = path.join(driverRoot, driverName);

    if (!fs.existsSync(modulePath + '.js')) {
        throw new Error(
            'Не найден драйвер ' + modulePath + '.js. ' +
            'Скопируйте JS-файлы PiPowerMeter в каталог драйверов или задайте PWM_DRIVER_ROOT.'
        );
    }

    log('выбран драйвер ' + driverName);
    // Шину возвращаем в ALT0 при любом драйвере: предыдущий запуск cs5463
    // мог занять линии I2C как GPIO, и тогда чипы плат не ответят.
    restoreI2cPins();

    try {
        driver = require(modulePath);
    } catch (error) {
        // Первая строка ошибки Node содержит суть, остальное — стек require.
        const reason = String(error.message || error).split('\n')[0];
        throw new Error(
            'Не удалось загрузить драйвер ' + driverName + ': ' + reason + '. ' +
            'Нативные модули ставятся на устройстве: cd ' + driverRoot + ' && npm install'
        );
    }
}

function start(message) {
    if (message && message.config) {
        configuration = Object.assign({}, configuration, message.config);
    }

    loadDriver(configuration.Driver);

    // Карта пинов применяется до Open: Open настраивает PinMode для всех
    // выходов, и правка после него уже не дала бы эффекта.
    if (configuration.MeterPins && typeof driver.SetPins === 'function') {
        driver.SetPins(configuration.MeterPins);
    }

    // Драйверы ждут объект с полем Configuration и возвращают версии.
    const version = driver.Open({ Configuration: configuration }) || {};
    opened = true;

    send({
        type: 'ready',
        driver: driverName,
        driverVersion: version.DriverVersion != null ? String(version.DriverVersion) : null,
        hardwareVersion: version.HardwareVersion != null ? String(version.HardwareVersion) : null
    });
}

function read(message) {
    if (!opened || driver === null) {
        throw new Error('Драйвер не открыт');
    }

    // SetCircuit в cs5463 принимает канал напряжения только 0..3. На 4 и 5 он
    // молча выходит, не переключив ни плату, ни канал тока, — и дальше читается
    // предыдущий вход. Лучше явная ошибка, чем измерения с чужого канала.
    const voltageChannel = Number(message.voltageChannel) || 0;
    if (driverName === 'cs5463' && voltageChannel > 3) {
        send({
            type: 'data',
            channelId: message.channelId,
            ok: false,
            error: 'Драйвер CS5463 поддерживает канал напряжения 0..3, выбран ' + voltageChannel
        });
        return;
    }

    driver.SetCircuit(message.board, message.currentChannel, voltageChannel);

    let result = driver.ReadPower(message.iFactor, message.vFactor);
    if (!result) {
        send({ type: 'data', channelId: message.channelId, ok: false, error: 'Измерение не вернуло данных' });
        return;
    }

    const frequency = Number(result.freq);
    if (!(frequency >= 40 && frequency <= 70)) {
        send({
            type: 'data',
            channelId: message.channelId,
            ok: false,
            error: 'Частота вне диапазона 40..70 Гц: ' + frequency
        });
        return;
    }

    // Нагрузка не может генерировать, источник не может потреблять.
    if ((message.sourceType === 1 && result.pAve < 0) || (message.sourceType === 2 && result.pAve > 0)) {
        result.iRms = 0;
        result.pAve = 0;
        result.qAve = 0;
        result.pf = 1;
    }

    send({
        type: 'data',
        channelId: message.channelId,
        ok: true,
        v: Number(result.vRms) || 0,
        i: Number(result.iRms) || 0,
        p: Number(result.pAve) || 0,
        q: Number(result.qAve) || 0,
        pf: Number(result.pf) || 0,
        f: frequency,
        ts: new Date().toISOString()
    });
}

function stop() {
    try {
        if (driver !== null && opened) {
            driver.Close();
        }
    } catch (error) {
        log('ошибка закрытия драйвера: ' + error.message);
    } finally {
        opened = false;
        driver = null;
        driverName = null;
    }
}

function dispatch(message) {
    switch (message.action) {
        case 'start':
            stop();
            start(message);
            break;
        case 'read':
            read(message);
            break;
        case 'setConfig':
            configuration = Object.assign({}, configuration, message.config || {});
            if (driver !== null && typeof driver.SetConfig === 'function') {
                driver.SetConfig(configuration);
            }
            break;
        case 'stop':
            stop();
            send({ type: 'stopped' });
            break;
        default:
            throw new Error('Неизвестное действие: ' + message.action);
    }
}

const input = readline.createInterface({ input: process.stdin, terminal: false });

input.on('line', function (line) {
    const text = line.trim();
    if (text.length === 0) {
        return;
    }

    let message;
    try {
        message = JSON.parse(text);
    } catch (error) {
        send({ type: 'error', message: 'Некорректный JSON: ' + error.message });
        return;
    }

    try {
        dispatch(message);
    } catch (error) {
        log(error.stack || String(error));
        send({
            type: 'error',
            channelId: message.channelId != null ? message.channelId : null,
            message: error.message
        });
    }
});

input.on('close', function () {
    stop();
    process.exit(0);
});

process.on('SIGTERM', function () {
    stop();
    process.exit(0);
});

process.on('SIGINT', function () {
    stop();
    process.exit(0);
});

log('мост запущен, каталог драйверов: ' + driverRoot);
