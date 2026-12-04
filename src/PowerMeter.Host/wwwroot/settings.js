'use strict';

(function () {
    const form = document.getElementById('settings-form');
    const chipsHost = document.getElementById('chips');
    const adcHost = document.getElementById('adc-settings');
    const channelsBody = document.getElementById('channels-body');
    const hint = document.getElementById('settings-hint');

    let settings = null;
    let chips = [];
    let adcBoards = [];
    let channels = [];

    function field(id) {
        return document.getElementById(id);
    }

    function fillForm(value) {
        field('deviceName').value = value.deviceName || '';
        field('source').value = value.source || 'Node';
        field('driver').value = value.driver || 'CS5490';
        field('sampleTime').value = value.sampleTime;
        field('voltageScale').value = value.voltageScale;
        field('measurementIntervalMs').value = value.measurementIntervalMs;
        field('boardPollIntervalMs').value = value.boardPollIntervalMs;
        field('inputDebounceSamples').value = value.inputDebounceSamples;
        field('inputDebounceMs').value = value.inputDebounceMs;
        field('firstBoardAddress').value = value.firstBoardAddress;
        field('chipCount').value = value.chipCount;
        field('adcFirstAddress').value = value.adcFirstAddress;
        field('adcCount').value = value.adcCount;
        field('i2cBusId').value = value.i2cBusId;
        field('layout').value = value.layout;
        field('modbusPort').value = value.modbusPort;
        field('modbusUnitId').value = value.modbusUnitId;
        field('i2cEnabled').checked = Boolean(value.i2cEnabled);
        field('adcEnabled').checked = Boolean(value.adcEnabled);
        field('modbusEnabled').checked = Boolean(value.modbusEnabled);
    }

    function bitRow(mask, checkboxClass, disabled) {
        let html = '<div class="mask">';
        const bits = maskToBits(mask);
        for (let pin = 0; pin < 16; pin++) {
            html += '<label><input type="checkbox" class="' + checkboxClass +
                '" data-pin="' + pin + '"' + (bits[pin] ? ' checked' : '') +
                (disabled ? ' disabled' : '') + '>' + pin + '</label>';
        }
        html += '</div>';
        return html;
    }

    // Подписи линий: что физически подключено к каждой линии платы.
    // Сохраняются в конфигурацию и показываются на дашборде вместо номера линии.
    function labelGrid(labels) {
        const values = Array.isArray(labels) ? labels : [];
        let html = '<div class="labels">';
        for (let pin = 0; pin < 16; pin++) {
            const value = values[pin] || '';
            html += '<label><span>' + pin + '</span>' +
                '<input type="text" class="chip-label" data-pin="' + pin + '" maxlength="32"' +
                ' value="' + escapeHtml(value) + '" placeholder="—"></label>';
        }
        html += '</div>';
        return html;
    }

    function renderChips() {
        if (!chips || chips.length === 0) {
            chipsHost.innerHTML = '<div class="empty">Чипы не настроены. Укажите количество чипов и сохраните настройки.</div>';
            return;
        }
        chipsHost.innerHTML = chips.map(function (chip) {
            const status = chip.online
                ? '<span class="badge ok">онлайн</span>'
                : '<span class="badge error">нет связи</span>';
            const isInput = chip.mode === 'Input';

            return '<div class="panel" data-address="' + chip.address + '">' +
                '<div class="row-between">' +
                '<div><strong>' + chipAddress(chip.address) + '</strong> ' + status +
                (chip.lastError ? ' <span class="muted">' + escapeHtml(chip.lastError) + '</span>' : '') +
                '</div>' +
                '<label class="check"><input type="checkbox" class="chip-enabled"' +
                (chip.enabled === false ? '' : ' checked') + '> опрашивать</label>' +
                '</div>' +
                '<div class="row-between" style="margin-top:10px">' +
                '<label>Назначение платы <select class="chip-mode">' +
                '<option value="Output"' + (isInput ? '' : ' selected') + '>Управление — выходы и чтение</option>' +
                '<option value="Input"' + (isInput ? ' selected' : '') + '>Только чтение — все линии входы</option>' +
                '</select></label>' +
                '</div>' +
                '<div class="muted" style="margin-top:8px">Выходы (1 = линия на выход)' +
                (isInput ? ' — недоступны в режиме только чтения' : '') + '</div>' +
                bitRow(chip.directionMask, 'chip-direction', isInput) +
                '<div class="muted" style="margin-top:8px">Инверсия входов</div>' +
                bitRow(chip.invertMask, 'chip-invert', false) +
                '<div class="muted" style="margin-top:8px">Инверсия выходов — плата реле с активным низким уровнем ' +
                '(без неё реле замыкаются сразу после старта)' + (isInput ? ' — недоступно' : '') + '</div>' +
                bitRow(chip.outputInvertMask, 'chip-outinvert', isInput) +
                '<div class="actions" style="margin-top:8px">' +
                '<button type="button" class="secondary small chip-invert-outputs"' + (isInput ? ' disabled' : '') + '>' +
                'Инвертировать все выходы</button>' +
                '</div>' +
                '<div class="muted" style="margin-top:10px">Подписи линий — что подключено (видно на дашборде и в скаде)</div>' +
                labelGrid(chip.lineLabels) +
                '<div class="actions">' +
                '<button type="button" class="small chip-save">Сохранить чип</button>' +
                '<button type="button" class="secondary small chip-all-inputs"' + (isInput ? ' disabled' : '') + '>Все входы</button>' +
                '<button type="button" class="secondary small chip-all-outputs"' + (isInput ? ' disabled' : '') + '>Все выходы</button>' +
                '</div>' +
                '</div>';
        }).join('');
    }

    // Плата АЦП в настройках: параметры датчика и подписи каналов.
    // На странице мониторинга остаются только показания.
    function renderAdcSettings() {
        if (!adcBoards || adcBoards.length === 0) {
            adcHost.innerHTML = '<div class="empty">Платы АЦП не найдены. ' +
                'Нажмите «Сканировать I2C» или проверьте питание и шлейф.</div>';
            return;
        }

        const sensorNames = [
            ['Thermistor', 'Терморезистор (NTC)'],
            ['Resistance', 'Сопротивление'],
            ['Voltage', 'Напряжение']
        ];

        adcHost.innerHTML = adcBoards.map(function (board) {
            const config = board.config || {};
            const sensorOptions = sensorNames.map(function (item) {
                return '<option value="' + item[0] + '"' +
                    (config.sensor === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
            }).join('');

            // Схема включения: делитель с одним резистором или мост Уитстона
            // (три резистора, мануал AB Electronics для ADC Differential Pi).
            const dividerNames = [
                ['SeriesDivider', 'Делитель, 1 резистор'],
                ['WheatstoneBridge', 'Мост, 3 резистора']
            ];
            const divider = config.divider || 'SeriesDivider';
            const dividerOptions = dividerNames.map(function (item) {
                return '<option value="' + item[0] + '"' +
                    (divider === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
            }).join('');

            const resolutions = [12, 14, 16, 18].map(function (bits) {
                return '<option value="' + bits + '"' +
                    (Number(config.resolution) === bits ? ' selected' : '') + '>' + bits + ' бит</option>';
            }).join('');

            const gains = [1, 2, 4, 8].map(function (index) {
                return '<option value="' + index + '"' +
                    (Number(config.gain) === index ? ' selected' : '') + '>×' + index + '</option>';
            }).join('');

            const labels = (config.channelLabels || []).slice(0, 4).map(function (value, index) {
                return '<label><span>К' + (index + 1) + '</span>' +
                    '<input type="text" class="adc-label" data-channel="' + index + '" maxlength="32"' +
                    ' placeholder="Подпись" value="' + escapeHtml(value || '') + '"></label>';
            }).join('');

            const status = !board.online
                ? '<span class="badge error">нет связи</span>'
                : board.dataValid
                    ? '<span class="badge ok">онлайн</span>'
                    : '<span class="badge warn">данные недостоверны</span>';

            return '<div class="panel adc-panel" data-address="' + board.address + '">' +
                '<div class="row-between">' +
                '<div><strong>АЦП ' + chipAddress(board.address) + '</strong> ' + status +
                (board.lastError ? ' <span class="muted">' + escapeHtml(board.lastError) + '</span>' : '') +
                '</div>' +
                '<label class="check"><input type="checkbox" class="adc-enabled"' +
                (board.enabled ? ' checked' : '') + '> опрашивать</label>' +
                '</div>' +
                '<div class="adc-form">' +
                '<label class="adc-field"><span>Датчик</span><select class="adc-sensor">' + sensorOptions + '</select></label>' +
                '<label class="adc-field"><span>Схема включения</span><select class="adc-divider">' + dividerOptions + '</select></label>' +
                '<label class="adc-field"><span>R0, Ом</span><input type="number" class="adc-referenceOhm" min="10" step="1" value="' + config.referenceOhm + '"></label>' +
                '<label class="adc-field"><span>Коэффициент B</span><input type="number" class="adc-beta" min="100" step="1" value="' + config.beta + '"></label>' +
                '<label class="adc-field"><span>Верхний резистор, Ом</span><input type="number" class="adc-seriesOhm" min="10" step="1" value="' + config.seriesOhm + '"></label>' +
                '<label class="adc-field"><span>Мост R1, Ом</span><input type="number" class="adc-bridge1" min="10" step="1" value="' + (config.bridgeResistor1Ohm || 10000) + '"></label>' +
                '<label class="adc-field"><span>Мост R2, Ом</span><input type="number" class="adc-bridge2" min="10" step="1" value="' + (config.bridgeResistor2Ohm || 10000) + '"></label>' +
                '<label class="adc-field"><span>Мост R3, Ом</span><input type="number" class="adc-bridge3" min="10" step="1" value="' + (config.bridgeResistor3Ohm || 10000) + '"></label>' +
                '<label class="adc-field"><span>Питание делителя, В</span><input type="number" class="adc-supplyVoltage" min="0.5" step="0.1" value="' + config.supplyVoltage + '"></label>' +
                '<label class="adc-field"><span>Опора АЦП, В</span><input type="number" class="adc-referenceVoltage" min="0.5" step="0.001" value="' + config.referenceVoltage + '"></label>' +
                '<label class="adc-field"><span>Усиление</span><select class="adc-gain">' + gains + '</select></label>' +
                '<label class="adc-field"><span>Разрядность</span><select class="adc-resolution">' + resolutions + '</select></label>' +
                '</div>' +
                '<div class="muted" style="margin-top:10px">Подписи каналов — видны на мониторинге и в скаде</div>' +
                '<div class="adc-labels">' + labels + '</div>' +
                '<div class="actions">' +
                '<button type="button" class="small adc-save">Сохранить плату</button>' +
                '</div>' +
                '</div>';
        }).join('');
    }

    // Канал напряжения — те же значения, что в оригинальном PiPowerMeter.
    // CS5490 управляет напряжением тремя линиями (voltage0..voltage2) — доступны 0..5.
    // CS5463 — только двумя (voltage0/voltage1), поэтому он принимает 0..3,
    // а на 4..5 драйвер молча не переключает канал. Такие значения помечаем.
    const VOLTAGE_OPTIONS = [
        { value: 0, label: 'V1-N' },
        { value: 1, label: 'V2-N' },
        { value: 2, label: 'V3-N' },
        { value: 3, label: 'V1-V2' },
        { value: 4, label: 'V1-V3' },
        { value: 5, label: 'V2-V3' }
    ];

    function voltageLimit() {
        const driver = String((settings && settings.driver) || '').toLowerCase();
        return driver === 'cs5463' ? 3 : 5;
    }

    function voltageSelect(selected) {
        const current = Number(selected);
        const limit = voltageLimit();
        const driver = String((settings && settings.driver) || '');
        return '<select class="ch-voltage">' + VOLTAGE_OPTIONS.map(function (option) {
            const unavailable = option.value > limit;
            const label = unavailable
                ? option.label + ' — недоступно для ' + driver
                : option.label;
            return '<option value="' + option.value + '"' +
                (option.value === current ? ' selected' : '') +
                (unavailable ? ' data-unavailable="1"' : '') + '>' + label + '</option>';
        }).join('') + '</select>';
    }

    // Свободные слоты плат: 16 каналов тока на плату, до 8 плат.
    function nextFreeSlots(count) {
        const used = new Set((channels || [])
            .filter(function (channel) { return channel.currentChannel >= 0; })
            .map(function (channel) { return channel.board + ':' + channel.currentChannel; }));

        const slots = [];
        for (let board = 0; board < 8 && slots.length < count; board++) {
            for (let current = 0; current < 16 && slots.length < count; current++) {
                if (!used.has(board + ':' + current)) {
                    slots.push({ board: board, currentChannel: current });
                }
            }
        }
        return slots;
    }

    function addChannelsBulk() {
        const input = field('bulk-count');
        const count = Math.max(1, Math.min(64, Number(input && input.value) || 1));
        const slots = nextFreeSlots(count);

        if (slots.length === 0) {
            toast('Свободных каналов не осталось: 8 плат по 16 каналов заняты', 'error');
            return;
        }

        let firstNumber = (channels || []).length + 1;
        slots.forEach(function (slot, index) {
            channels.push({
                id: 0,
                name: 'Канал ' + (firstNumber + index),
                board: slot.board,
                currentChannel: slot.currentChannel,
                voltageChannel: index % 3,
                ctFactor: 40,
                breaker: 0,
                sourceType: 0,
                enabled: true
            });
        });

        renderChannels();
        toast('Добавлено каналов: ' + slots.length + '. Не забудьте «Сохранить все».', 'ok');
    }

    async function saveAllChannels() {
        if (!channels || channels.length === 0) {
            toast('Список каналов пуст', 'error');
            return;
        }

        const rows = Array.from(channelsBody.querySelectorAll('tr[data-index]'));
        const payload = rows.map(function (row) {
            const index = Number(row.dataset.index);
            const source = channels[index] || {};
            return Object.assign({}, source, {
                id: Number(row.dataset.id),
                name: row.querySelector('.ch-name').value.trim(),
                board: Number(row.querySelector('.ch-board').value),
                currentChannel: Number(row.querySelector('.ch-current').value),
                voltageChannel: Number(row.querySelector('.ch-voltage').value),
                ctFactor: Number(row.querySelector('.ch-ct').value),
                breaker: Number(row.querySelector('.ch-breaker').value),
                sourceType: Number(row.querySelector('.ch-source').value),
                enabled: row.querySelector('.ch-enabled').checked
            });
        });

        try {
            await api.put('/api/channels', payload);
            toast('Сохранено каналов: ' + payload.length, 'ok');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        }
    }

    function renderChannels() {
        if (!channels || channels.length === 0) {
            channelsBody.innerHTML = '<tr><td colspan="9" class="muted">Каналов нет</td></tr>';
            return;
        }

        channelsBody.innerHTML = channels.map(function (channel, index) {
            return '<tr data-index="' + index + '" data-id="' + (channel.id || 0) + '">' +
                '<td><input type="text" class="ch-name" value="' + escapeHtml(channel.name) + '"></td>' +
                '<td><input type="number" class="ch-board" min="0" max="7" value="' + channel.board + '"></td>' +
                '<td><input type="number" class="ch-current" min="0" max="15" value="' + channel.currentChannel + '"></td>' +
                '<td>' + voltageSelect(channel.voltageChannel) + '</td>' +
                '<td><input type="number" class="ch-ct" min="0.001" step="0.001" value="' + channel.ctFactor + '"></td>' +
                '<td><input type="number" class="ch-breaker" min="0" value="' + channel.breaker + '"></td>' +
                '<td><select class="ch-source">' +
                '<option value="0"' + (channel.sourceType === 0 ? ' selected' : '') + '>Нагрузка</option>' +
                '<option value="1"' + (channel.sourceType === 1 ? ' selected' : '') + '>Без генерации</option>' +
                '<option value="2"' + (channel.sourceType === 2 ? ' selected' : '') + '>Источник</option>' +
                '</select></td>' +
                '<td><input type="checkbox" class="ch-enabled"' + (channel.enabled ? ' checked' : '') + '></td>' +
                '<td><div class="actions" style="margin:0">' +
                '<button type="button" class="small ch-save">Сохранить</button>' +
                '<button type="button" class="danger small ch-delete">Удалить</button>' +
                '</div></td>' +
                '</tr>';
        }).join('');
    }

    async function load() {
        try {
            const results = await Promise.all([
                api.get('/api/settings'),
                api.get('/api/boards'),
                api.get('/api/channels'),
                api.get('/api/adc')
            ]);

            settings = results[0];
            chips = results[1].chips || [];
            channels = results[2] || [];
            adcBoards = (results[3] && results[3].boards) || [];

            fillForm(settings);
            renderChips();
            renderAdcSettings();
            renderChannels();
            hint.textContent = 'Настройки загружены';
        } catch (error) {
            toast(error.message, 'error');
            hint.textContent = 'Ошибка загрузки: ' + error.message;
        }
    }

    form.addEventListener('submit', async function (event) {
        event.preventDefault();

        const payload = Object.assign({}, settings, {
            deviceName: field('deviceName').value.trim(),
            source: field('source').value,
            driver: field('driver').value,
            sampleTime: Number(field('sampleTime').value),
            voltageScale: Number(field('voltageScale').value),
            measurementIntervalMs: Number(field('measurementIntervalMs').value),
            boardPollIntervalMs: Number(field('boardPollIntervalMs').value),
            inputDebounceSamples: Number(field('inputDebounceSamples').value),
            inputDebounceMs: Number(field('inputDebounceMs').value),
            firstBoardAddress: Number(field('firstBoardAddress').value),
            chipCount: Number(field('chipCount').value),
            adcFirstAddress: Number(field('adcFirstAddress').value),
            adcCount: Number(field('adcCount').value),
            i2cBusId: Number(field('i2cBusId').value),
            layout: field('layout').value,
            modbusPort: Number(field('modbusPort').value),
            modbusUnitId: Number(field('modbusUnitId').value),
            i2cEnabled: field('i2cEnabled').checked,
            adcEnabled: field('adcEnabled').checked,
            modbusEnabled: field('modbusEnabled').checked
        });

        try {
            settings = await api.put('/api/settings', payload);
            toast('Настройки сохранены', 'ok');
            hint.textContent = 'Сохранено';
            await load();
        } catch (error) {
            toast(error.message, 'error');
            hint.textContent = 'Ошибка: ' + error.message;
        }
    });

    // Сохранение параметров платы АЦП.
    adcHost.addEventListener('click', async function (event) {
        const button = event.target.closest('.adc-save');
        if (!button) {
            return;
        }

        const panel = button.closest('.adc-panel');
        const address = Number(panel.dataset.address);

        const labels = [];
        panel.querySelectorAll('.adc-label').forEach(function (input) {
            labels[Number(input.dataset.channel)] = input.value.trim();
        });

        const body = {
            enabled: panel.querySelector('.adc-enabled').checked,
            sensor: panel.querySelector('.adc-sensor').value,
            divider: panel.querySelector('.adc-divider').value,
            referenceOhm: Number(panel.querySelector('.adc-referenceOhm').value),
            beta: Number(panel.querySelector('.adc-beta').value),
            seriesOhm: Number(panel.querySelector('.adc-seriesOhm').value),
            bridgeResistor1Ohm: Number(panel.querySelector('.adc-bridge1').value),
            bridgeResistor2Ohm: Number(panel.querySelector('.adc-bridge2').value),
            bridgeResistor3Ohm: Number(panel.querySelector('.adc-bridge3').value),
            supplyVoltage: Number(panel.querySelector('.adc-supplyVoltage').value),
            referenceVoltage: Number(panel.querySelector('.adc-referenceVoltage').value),
            gain: Number(panel.querySelector('.adc-gain').value),
            resolution: Number(panel.querySelector('.adc-resolution').value),
            channelLabels: labels
        };

        button.disabled = true;
        try {
            await api.put('/api/adc/' + address, body);
            toast('Плата АЦП ' + chipAddress(address) + ' сохранена', 'ok');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            button.disabled = false;
        }
    });

    // Сканирование шины: подхватывает платы, подключённые на горячую.
    document.getElementById('adc-scan').addEventListener('click', async function (event) {
        const button = event.currentTarget;
        button.disabled = true;
        try {
            const result = await api.post('/api/adc/scan');
            const found = Array.isArray(result && result.found) ? result.found : [];
            toast(found.length > 0
                ? 'Найдено плат АЦП: ' + found.length
                : 'Платы АЦП не найдены', found.length > 0 ? 'ok' : 'error');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            button.disabled = false;
        }
    });

    chipsHost.addEventListener('click', async function (event) {
        const panel = event.target.closest('.panel[data-address]');
        if (!panel) {
            return;
        }

        const address = Number(panel.dataset.address);

        if (event.target.classList.contains('chip-all-inputs')) {
            panel.querySelectorAll('.chip-direction').forEach(function (box) {
                box.checked = false;
            });
            return;
        }

        if (event.target.classList.contains('chip-all-outputs')) {
            panel.querySelectorAll('.chip-direction').forEach(function (box) {
                box.checked = true;
            });
            return;
        }

        // Быстрое заполнение: все выходные линии активны низким уровнем.
        if (event.target.classList.contains('chip-invert-outputs')) {
            panel.querySelectorAll('.chip-direction').forEach(function (directionBox) {
                if (!directionBox.checked) {
                    return;
                }

                const pin = directionBox.dataset.pin;
                panel.querySelectorAll('.chip-outinvert').forEach(function (invertBox) {
                    if (invertBox.dataset.pin === pin) {
                        invertBox.checked = true;
                    }
                });
            });
            return;
        }

        if (!event.target.classList.contains('chip-save')) {
            return;
        }

        const directionBits = [];
        panel.querySelectorAll('.chip-direction').forEach(function (box) {
            directionBits[Number(box.dataset.pin)] = box.checked;
        });

        const invertBits = [];
        panel.querySelectorAll('.chip-invert').forEach(function (box) {
            invertBits[Number(box.dataset.pin)] = box.checked;
        });

        const outputInvertBits = [];
        panel.querySelectorAll('.chip-outinvert').forEach(function (box) {
            outputInvertBits[Number(box.dataset.pin)] = box.checked;
        });

        const labels = [];
        panel.querySelectorAll('.chip-label').forEach(function (input) {
            labels[Number(input.dataset.pin)] = input.value.trim();
        });

        try {
            await api.put('/api/boards/' + address, {
                enabled: panel.querySelector('.chip-enabled').checked,
                mode: panel.querySelector('.chip-mode').value,
                directionMask: bitsToMask(directionBits),
                invertMask: bitsToMask(invertBits),
                outputInvertMask: bitsToMask(outputInvertBits),
                lineLabels: labels
            });
            toast('Чип ' + chipAddress(address) + ' сохранён', 'ok');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        }
    });

    // Переключение режима на клиенте: до сохранения блокируем маску выходов,
    // чтобы было видно, что в режиме «только чтение» выходы недоступны.
    chipsHost.addEventListener('change', function (event) {
        if (!event.target.classList.contains('chip-mode')) {
            return;
        }

        const panel = event.target.closest('.panel[data-address]');
        if (!panel) {
            return;
        }

        const isInput = event.target.value === 'Input';
        panel.querySelectorAll('.chip-direction, .chip-outinvert').forEach(function (box) {
            box.disabled = isInput;
        });
        panel.querySelectorAll('.chip-all-inputs, .chip-all-outputs, .chip-invert-outputs').forEach(function (button) {
            button.disabled = isInput;
        });
    });

    channelsBody.addEventListener('click', async function (event) {
        const row = event.target.closest('tr[data-index]');
        if (!row) {
            return;
        }

        const index = Number(row.dataset.index);
        const id = Number(row.dataset.id);

        if (event.target.classList.contains('ch-delete')) {
            if (id <= 0) {
                channels.splice(index, 1);
                renderChannels();
                return;
            }

            try {
                await api.del('/api/channels/' + id);
                toast('Канал удалён', 'ok');
                await load();
            } catch (error) {
                toast(error.message, 'error');
            }
            return;
        }

        if (!event.target.classList.contains('ch-save')) {
            return;
        }

        const payload = Object.assign({}, channels[index], {
            id: id,
            name: row.querySelector('.ch-name').value.trim(),
            board: Number(row.querySelector('.ch-board').value),
            currentChannel: Number(row.querySelector('.ch-current').value),
            voltageChannel: Number(row.querySelector('.ch-voltage').value),
            ctFactor: Number(row.querySelector('.ch-ct').value),
            breaker: Number(row.querySelector('.ch-breaker').value),
            sourceType: Number(row.querySelector('.ch-source').value),
            enabled: row.querySelector('.ch-enabled').checked
        });

        try {
            await api.post('/api/channels', payload);
            toast('Канал сохранён', 'ok');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        }
    });

    document.getElementById('add-channel').addEventListener('click', function () {
        const slot = nextFreeSlots(1)[0] || { board: 0, currentChannel: 0 };
        channels.push({
            id: 0,
            name: 'Канал ' + ((channels || []).length + 1),
            board: slot.board,
            currentChannel: slot.currentChannel,
            voltageChannel: 0,
            ctFactor: 40,
            breaker: 0,
            sourceType: 0,
            enabled: true
        });
        renderChannels();
    });

    document.getElementById('add-channels-bulk').addEventListener('click', addChannelsBulk);

    document.getElementById('save-all-channels').addEventListener('click', saveAllChannels);

    const configHint = document.getElementById('config-hint');
    const configText = document.getElementById('config-text');

    document.getElementById('config-export').addEventListener('click', function () {
        window.location = '/api/config/export';
    });

    document.getElementById('config-file').addEventListener('change', async function (event) {
        const input = event.target;
        const file = input.files && input.files[0];
        if (!file) {
            return;
        }

        try {
            const text = await file.text();
            configText.value = text;
            await importConfig(text);
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            input.value = '';
        }
    });

    document.getElementById('config-import-text').addEventListener('click', function () {
        importConfig(configText.value);
    });

    async function importConfig(text) {
        if (!text || !text.trim()) {
            toast('Вставьте JSON конфигурации или выберите файл', 'error');
            return;
        }

        let parsed;
        try {
            // Файлы, сохранённые в Блокноте или PowerShell, начинаются с BOM.
            parsed = JSON.parse(text.replace(/^\uFEFF/, ''));
        } catch (error) {
            toast('Некорректный JSON: ' + error.message, 'error');
            return;
        }

        if (!window.confirm('Заменить текущую конфигурацию измерителя данными из файла?')) {
            return;
        }

        try {
            const result = await api.post('/api/config/import', parsed);
            configHint.textContent = 'Применено: чипов ' + result.chips + ', каналов ' + result.channels;
            toast('Конфигурация применена', 'ok');
            await load();
        } catch (error) {
            configHint.textContent = 'Ошибка: ' + error.message;
            toast(error.message, 'error');
        }
    }

    load();
})();
