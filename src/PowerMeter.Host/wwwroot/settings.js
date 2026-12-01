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
        field('firstBoardAddress').value = value.firstBoardAddress;
        field('chipCount').value = value.chipCount;
        field('modbusPort').value = value.modbusPort;
        field('modbusUnitId').value = value.modbusUnitId;
        field('i2cEnabled').checked = Boolean(value.i2cEnabled);
        field('modbusEnabled').checked = Boolean(value.modbusEnabled);
    }

    function bitRow(mask, checkboxClass) {
        let html = '<div class="mask">';
        const bits = maskToBits(mask);
        for (let pin = 0; pin < 16; pin++) {
            html += '<label><input type="checkbox" class="' + checkboxClass +
                '" data-pin="' + pin + '"' + (bits[pin] ? ' checked' : '') + '>' + pin + '</label>';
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

            return '<div class="panel" data-address="' + chip.address + '">' +
                '<div class="row-between">' +
                '<div><strong>' + chipAddress(chip.address) + '</strong> ' + status +
                (chip.lastError ? ' <span class="muted">' + escapeHtml(chip.lastError) + '</span>' : '') +
                '</div>' +
                '<label class="check"><input type="checkbox" class="chip-enabled"' +
                (chip.enabled === false ? '' : ' checked') + '> опрашивать</label>' +
                '</div>' +
                '<div class="muted" style="margin-top:10px">Выходы (1 = линия на выход)</div>' +
                bitRow(chip.directionMask, 'chip-direction') +
                '<div class="muted" style="margin-top:8px">Инверсия входов</div>' +
                bitRow(chip.invertMask, 'chip-invert') +
                '<div class="actions">' +
                '<button type="button" class="small chip-save">Сохранить чип</button>' +
                '<button type="button" class="secondary small chip-all-inputs">Все входы</button>' +
                '<button type="button" class="secondary small chip-all-outputs">Все выходы</button>' +
                '</div>' +
                '</div>';
        }).join('');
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
                '<td><input type="number" class="ch-voltage" min="0" max="5" value="' + channel.voltageChannel + '"></td>' +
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
            firstBoardAddress: Number(field('firstBoardAddress').value),
            chipCount: Number(field('chipCount').value),
            modbusPort: Number(field('modbusPort').value),
            modbusUnitId: Number(field('modbusUnitId').value),
            i2cEnabled: field('i2cEnabled').checked,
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

        try {
            await api.put('/api/boards/' + address, {
                enabled: panel.querySelector('.chip-enabled').checked,
                directionMask: bitsToMask(directionBits),
                invertMask: bitsToMask(invertBits)
            });
            toast('Чип ' + chipAddress(address) + ' сохранён', 'ok');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        }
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
        channels.push({
            id: 0,
            name: 'Новый канал',
            board: 0,
            currentChannel: 0,
            voltageChannel: 0,
            ctFactor: 40,
            breaker: 0,
            sourceType: 0,
            enabled: true
        });
        renderChannels();
    });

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
