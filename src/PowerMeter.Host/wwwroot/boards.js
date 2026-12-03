'use strict';

(function () {
    const boardsHost = document.getElementById('boards');
    const boardsHint = document.getElementById('boards-hint');
    const adcHost = document.getElementById('adc-boards');
    const adcHint = document.getElementById('adc-hint');
    const sourceBadge = document.getElementById('source-badge');
    const deviceName = document.getElementById('device-name');

    let boardsFingerprint = '';
    let adcFingerprint = '';

    function chipBlock(chip) {
        const direction = Number(chip.directionMask) || 0;
        const inputs = Number(chip.inputs) || 0;
        const outputs = Number(chip.outputs) || 0;
        const chipIndex = Number(chip.boardId) * 2 + Number(chip.slot);
        // В режиме «только чтение» все линии показываются как входы,
        // даже если маска направления сохранена.
        const isInputChip = chip.mode === 'Input';
        const labels = Array.isArray(chip.lineLabels) ? chip.lineLabels : [];

        let lines = '';
        for (let pin = 0; pin < 16; pin++) {
            const bit = 1 << pin;
            const isOutput = !isInputChip && (direction & bit) !== 0;
            const coilIndex = chipIndex * 16 + pin;
            const label = String(labels[pin] || '').trim();
            const caption = label ? escapeHtml(label) : String(pin + 1);
            const title = label ? label + ' (линия ' + (pin + 1) + ')' : 'Линия ' + (pin + 1);

            if (isOutput) {
                const on = (outputs & bit) !== 0;
                lines += '<button type="button" class="line out ' + (on ? 'out-on' : 'out-off') +
                    (chip.online ? '' : ' offline') +
                    '" data-coil="' + coilIndex + '" title="' + escapeHtml(title) + ': ' +
                    (on ? 'выход включён' : 'выход выключен') + '. Нажмите, чтобы переключить.">' +
                    caption + '</button>';
            } else {
                const high = (inputs & bit) !== 0;
                lines += '<div class="line ' + (high ? 'in-high' : '') +
                    (chip.online ? '' : ' offline') + '" title="' + escapeHtml(title) + ': вход">' +
                    caption + '</div>';
            }
        }

        const status = chip.online
            ? '<span class="badge ok">онлайн</span>'
            : '<span class="badge error">нет связи</span>';

        const mode = isInputChip ? ' <span class="badge warn">только чтение</span>' : '';

        return '<div class="chip">' +
            '<div class="chip-head"><strong>' + chipAddress(chip.address) + '</strong>' +
            ' ' + status + mode +
            (chip.lastError ? ' <span class="muted">' + escapeHtml(chip.lastError) + '</span>' : '') +
            '</div>' +
            '<div class="lines">' + lines + '</div>' +
            '</div>';
    }

    function renderBoards(payload) {
        boardsHint.textContent = payload.i2cEnabled
            ? 'Период опроса ' + payload.pollIntervalMs + ' мс'
            : 'I2C отключён в настройках';
        document.getElementById('m-poll').textContent = payload.i2cEnabled
            ? payload.pollIntervalMs + ' мс'
            : 'выключен';

        const fingerprint = JSON.stringify(payload.chips.map(function (chip) {
            return [
                chip.address,
                chip.online,
                chip.enabled,
                chip.inputs,
                chip.outputs,
                chip.directionMask,
                chip.invertMask,
                chip.mode,
                chip.lastError,
                (chip.lineLabels || []).join('\u0001')
            ];
        }));
        if (fingerprint === boardsFingerprint) {
            return;
        }
        boardsFingerprint = fingerprint;

        if (!payload.boards || payload.boards.length === 0) {
            boardsHost.innerHTML = '<div class="empty">Чипы не настроены</div>';
            return;
        }

        boardsHost.innerHTML = payload.boards.map(function (board) {
            return '<div class="board">' +
                '<div class="board-head"><strong>Плата ' + board.boardId + '</strong>' +
                '<span class="badge ' + (board.online ? 'ok' : 'error') + '">' +
                board.onlineChips + ' / ' + board.chips.length + ' чипов</span>' +
                '</div>' +
                board.chips.map(chipBlock).join('') +
                '</div>';
        }).join('');
    }

    function adcChannelCell(channel, sensor) {
        if (channel.error) {
            return '<div class="adc-channel adc-error" title="' + escapeHtml(channel.error) + '">' +
                '<div class="adc-label">К' + (Number(channel.channel) + 1) + '</div>' +
                '<div class="adc-value">ошибка</div>' +
                '<div class="adc-sub">' + escapeHtml(channel.error) + '</div>' +
                '</div>';
        }

        const label = String(channel.label || '').trim();
        const caption = label ? escapeHtml(label) : ('К' + (Number(channel.channel) + 1));
        let value;
        if (sensor === 'Voltage') {
            value = fmt(channel.voltage, 3) + ' В';
        } else if (sensor === 'Thermistor') {
            value = fmt(channel.temperatureC, 1) + ' °C';
        } else {
            value = fmt(channel.resistanceOhm, 0) + ' Ом';
        }

        return '<div class="adc-channel">' +
            '<div class="adc-label" title="' + caption + '">' + caption + '</div>' +
            '<div class="adc-value">' + value + '</div>' +
            '<div class="adc-sub">' + fmt(channel.voltage, 3) + ' В · ' + fmt(channel.resistanceOhm, 0) + ' Ом</div>' +
            '</div>';
    }

    function adcConfigForm(board) {
        const config = board.config || {};
        const sensorNames = [['Thermistor', 'Терморезистор'], ['Resistance', 'Сопротивление'], ['Voltage', 'Напряжение']];
        const sensorOptions = sensorNames.map(function (item) {
            return '<option value="' + item[0] + '"' + (config.sensor === item[0] ? ' selected' : '') + '>' + item[1] + '</option>';
        }).join('');

        const resolutions = [12, 14, 16, 18].map(function (bits) {
            return '<option value="' + bits + '"' + (Number(config.resolution) === bits ? ' selected' : '') + '>' + bits + ' бит</option>';
        }).join('');

        const gains = [1, 2, 4, 8].map(function (index) {
            return '<option value="' + index + '"' + (Number(config.gain) === index ? ' selected' : '') + '>×' + index + '</option>';
        }).join('');

        const labels = (config.channelLabels || []).slice(0, 4).map(function (value, index) {
            return '<label class="adc-field"><span>К' + (index + 1) + '</span>' +
                '<input type="text" maxlength="32" placeholder="Подпись" data-adc-label="' + index +
                '" value="' + escapeHtml(value || '') + '"></label>';
        }).join('');

        return '<details class="adc-settings">' +
            '<summary>Настройки датчика</summary>' +
            '<div class="adc-form">' +
            '<label class="adc-field"><span>Датчик</span><select data-adc="sensor">' + sensorOptions + '</select></label>' +
            '<label class="adc-field"><span>R0, Ом</span><input type="number" min="10" step="1" data-adc="referenceOhm" value="' + config.referenceOhm + '"></label>' +
            '<label class="adc-field"><span>Коэффициент B</span><input type="number" min="100" step="1" data-adc="beta" value="' + config.beta + '"></label>' +
            '<label class="adc-field"><span>Верхний резистор, Ом</span><input type="number" min="10" step="1" data-adc="seriesOhm" value="' + config.seriesOhm + '"></label>' +
            '<label class="adc-field"><span>Питание делителя, В</span><input type="number" min="0.5" step="0.1" data-adc="supplyVoltage" value="' + config.supplyVoltage + '"></label>' +
            '<label class="adc-field"><span>Опора АЦП, В</span><input type="number" min="0.5" step="0.001" data-adc="referenceVoltage" value="' + config.referenceVoltage + '"></label>' +
            '<label class="adc-field"><span>Усиление</span><select data-adc="gain">' + gains + '</select></label>' +
            '<label class="adc-field"><span>Разрядность</span><select data-adc="resolution">' + resolutions + '</select></label>' +
            '</div>' +
            '<div class="adc-labels">' + labels + '</div>' +
            '<div class="adc-actions">' +
            '<button type="button" class="secondary small" data-adc-save="' + board.address + '">Сохранить</button>' +
            '<label class="adc-toggle"><input type="checkbox" data-adc="enabled"' + (board.enabled ? ' checked' : '') + '> опрашивать плату</label>' +
            '</div>' +
            '</details>';
    }

    function renderAdc(payload) {
        if (!payload) {
            return;
        }

        const boards = payload.boards || [];
        const online = boards.filter(function (board) { return board.online; }).length;
        const valid = boards.filter(function (board) { return board.online && board.dataValid; }).length;
        const scanText = 'на связи ' + online + ' из ' + boards.length +
            (online > valid ? ' · достоверных ' + valid : '');

        adcHint.textContent = payload.enabled
            ? scanText + ' · опрос каждые ' + payload.pollIntervalMs + ' мс' +
              (payload.minimumPollIntervalMs > payload.pollIntervalMs
                  ? ' (по разрядности не чаще ' + payload.minimumPollIntervalMs + ' мс)'
                  : '')
            : scanText + ' · АЦП отключён в настройках';

        const fingerprint = JSON.stringify(boards.map(function (board) {
            return [
                board.address,
                board.online,
                board.dataValid,
                board.enabled,
                board.sensor,
                board.lastError,
                (board.channels || []).map(function (channel) {
                    return [channel.channel, channel.label, channel.voltage, channel.resistanceOhm,
                        channel.temperatureC, channel.error].join('\u0001');
                }).join('\u0002'),
                [board.config.referenceOhm, board.config.beta, board.config.seriesOhm,
                    board.config.supplyVoltage, board.config.referenceVoltage, board.config.gain,
                    board.config.resolution, (board.config.channelLabels || []).join('\u0001')].join('\u0001')
            ];
        }));

        // Пока пользователь правит поля, карточки не перерисовываем: иначе ввод собьётся.
        if (adcHost.contains(document.activeElement)) {
            return;
        }

        if (fingerprint === adcFingerprint) {
            return;
        }
        adcFingerprint = fingerprint;

        if (boards.length === 0) {
            adcHost.innerHTML = '<div class="empty">Платы АЦП не найдены</div>';
            return;
        }

        adcHost.innerHTML = boards.map(function (board) {
            const channels = (board.channels || []).map(function (channel) {
                return adcChannelCell(channel, board.sensor);
            }).join('');

            // Плата на связи и данные осмысленны — зелёный.
            // На связи, но входы в насыщении/датчик не подключён — жёлтый,
            // это неотличимо от «нет связи», если свести оба случая к одному бейджу.
            const status = !board.online
                ? '<span class="badge error">нет связи</span>'
                : board.dataValid
                    ? '<span class="badge ok">онлайн</span>'
                    : '<span class="badge warn">данные недостоверны</span>';
            const disabled = board.enabled ? '' : ' <span class="badge warn">отключена</span>';

            return '<div class="adc-card" data-address="' + board.address + '">' +
                '<div class="chip-head"><strong>АЦП ' + chipAddress(board.address) + '</strong>' +
                ' ' + status + disabled +
                (board.lastError ? ' <span class="muted">' + escapeHtml(board.lastError) + '</span>' : '') +
                '</div>' +
                '<div class="adc-channels">' + (channels || '<div class="empty">нет данных</div>') + '</div>' +
                adcConfigForm(board) +
                '</div>';
        }).join('');
    }

    function renderSummary(health) {
        deviceName.textContent = health.deviceName || 'Платы расширения';
        sourceBadge.textContent = sourceStateLabel(health.source.state);
        sourceBadge.className = 'badge ' + sourceStateClass(health.source.state);
        sourceBadge.title = health.source.name + (health.source.message ? ': ' + health.source.message : '');

        document.getElementById('m-chips').textContent =
            fmtInt(health.chipsOnline) + ' / ' + fmtInt(health.chipsTotal);
        document.getElementById('m-source').textContent = sourceStateLabel(health.source.state);
    }

    async function refresh() {
        try {
            const results = await Promise.all([
                api.get('/api/health'),
                api.get('/api/boards'),
                api.get('/api/adc')
            ]);

            renderSummary(results[0]);
            renderBoards(results[1]);
            renderAdc(results[2]);
        } catch (error) {
            sourceBadge.textContent = 'нет связи';
            sourceBadge.className = 'badge error';
            sourceBadge.title = error.message;
        }
    }

    boardsHost.addEventListener('click', async function (event) {
        const button = event.target.closest('button[data-coil]');
        if (!button) {
            return;
        }

        button.disabled = true;
        try {
            await api.post('/api/relays/' + button.dataset.coil + '/toggle');
            boardsFingerprint = '';
            await refresh();
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            button.disabled = false;
        }
    });

    document.getElementById('rescan').addEventListener('click', async function (event) {
        const button = event.currentTarget;
        button.disabled = true;
        try {
            await api.post('/api/boards/rescan');
            boardsFingerprint = '';
            await refresh();
            toast('Шина опрошена', 'ok');
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            button.disabled = false;
        }
    });

    document.getElementById('adc-rescan').addEventListener('click', async function (event) {
        const button = event.currentTarget;
        button.disabled = true;
        try {
            await api.post('/api/adc/rescan');
            adcFingerprint = '';
            await refresh();
            toast('Платы АЦП опрошены', 'ok');
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            button.disabled = false;
        }
    });

    // Сохранение параметров датчика в карточке платы АЦП.
    adcHost.addEventListener('click', async function (event) {
        const button = event.target.closest('button[data-adc-save]');
        if (!button) {
            return;
        }

        const card = button.closest('.adc-card');
        const details = button.closest('details');
        const address = Number(button.dataset.adcSave);
        const body = {};

        details.querySelectorAll('[data-adc]').forEach(function (input) {
            const key = input.dataset.adc;
            if (key === 'enabled') {
                body.enabled = input.checked;
            } else if (key === 'sensor') {
                body.sensor = input.value;
            } else {
                const value = Number(input.value);
                if (Number.isFinite(value)) {
                    body[key] = value;
                }
            }
        });

        const labels = [];
        details.querySelectorAll('[data-adc-label]').forEach(function (input) {
            labels[Number(input.dataset.adcLabel)] = input.value;
        });
        body.channelLabels = labels;

        button.disabled = true;
        try {
            await api.put('/api/adc/' + address, body);
            adcFingerprint = '';
            await refresh();
            toast('Плата АЦП ' + chipAddress(address) + ' сохранена', 'ok');
        } catch (error) {
            toast(error.message, 'error');
        } finally {
            button.disabled = false;
            if (card) {
                const reopened = card.querySelector('details');
                if (reopened) {
                    reopened.open = true;
                }
            }
        }
    });

    refresh();
    setInterval(refresh, 1000);
})();
