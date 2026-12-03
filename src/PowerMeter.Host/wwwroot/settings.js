'use strict';

(function () {
    const form = document.getElementById('settings-form');
    const chipsHost = document.getElementById('chips');
    const channelsBody = document.getElementById('channels-body');
    const hint = document.getElementById('settings-hint');

    let settings = null;
    let chips = [];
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
                api.get('/api/channels')
            ]);

            settings = results[0];
            chips = results[1].chips || [];
            channels = results[2] || [];

            fillForm(settings);
            renderChips();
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
        panel.querySelectorAll('.chip-direction').forEach(function (box) {
            box.disabled = isInput;
        });
        panel.querySelectorAll('.chip-all-inputs, .chip-all-outputs').forEach(function (button) {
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
