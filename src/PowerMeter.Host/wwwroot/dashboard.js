'use strict';

(function () {
    const boardsHost = document.getElementById('boards');
    const measurementsBody = document.getElementById('measurements-body');
    const sourceBadge = document.getElementById('source-badge');
    const deviceName = document.getElementById('device-name');
    const boardsHint = document.getElementById('boards-hint');

    let boardsFingerprint = '';

    function chipBlock(chip) {
        const direction = Number(chip.directionMask) || 0;
        const inputs = Number(chip.inputs) || 0;
        const outputs = Number(chip.outputs) || 0;
        const chipIndex = Number(chip.boardId) * 2 + Number(chip.slot);

        let lines = '';
        for (let pin = 0; pin < 16; pin++) {
            const bit = 1 << pin;
            const isOutput = (direction & bit) !== 0;
            const coilIndex = chipIndex * 16 + pin;

            if (isOutput) {
                const on = (outputs & bit) !== 0;
                lines += '<button type="button" class="line out ' + (on ? 'out-on' : 'out-off') +
                    (chip.online ? '' : ' offline') +
                    '" data-coil="' + coilIndex + '" title="' +
                    (on ? 'Выход включён' : 'Выход выключен') +
                    '. Нажмите, чтобы переключить.">' + (pin + 1) + '</button>';
            } else {
                const high = (inputs & bit) !== 0;
                lines += '<div class="line ' + (high ? 'in-high' : '') +
                    (chip.online ? '' : ' offline') + '" title="Вход ' + (pin + 1) + '">' +
                    (pin + 1) + '</div>';
            }
        }

        const status = chip.online
            ? '<span class="badge ok">онлайн</span>'
            : '<span class="badge error">нет связи</span>';

        return '<div class="chip">' +
            '<div class="chip-head"><strong>' + chipAddress(chip.address) + '</strong>' +
            ' ' + status +
            (chip.lastError ? ' <span class="muted">' + escapeHtml(chip.lastError) + '</span>' : '') +
            '</div>' +
            '<div class="lines">' + lines + '</div>' +
            '</div>';
    }

    function renderBoards(payload) {
        boardsHint.textContent = payload.i2cEnabled
            ? 'Период опроса ' + payload.pollIntervalMs + ' мс'
            : 'I2C отключён в настройках';

        const fingerprint = JSON.stringify(payload.chips.map(function (chip) {
            return [
                chip.address,
                chip.online,
                chip.enabled,
                chip.inputs,
                chip.outputs,
                chip.directionMask,
                chip.invertMask,
                chip.lastError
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

    function renderSummary(health) {
        deviceName.textContent = health.deviceName || 'Измеритель мощности';
        sourceBadge.textContent = sourceStateLabel(health.source.state);
        sourceBadge.className = 'badge ' + sourceStateClass(health.source.state);
        sourceBadge.title = health.source.name + (health.source.message ? ': ' + health.source.message : '');

        document.getElementById('m-channels').textContent = fmtInt(health.channels);
        document.getElementById('m-chips').textContent = fmtInt(health.chipsOnline) + ' / ' + fmtInt(health.chipsTotal);
        document.getElementById('m-samples').textContent = fmtInt(health.samplesWritten);
        document.getElementById('m-errors').textContent = fmtInt(health.readErrors);
        document.getElementById('m-uptime').textContent = fmtUptime(health.uptimeSeconds);
    }

    function renderMeasurements(channels, latest) {
        if (!channels || channels.length === 0) {
            measurementsBody.innerHTML = '<tr><td colspan="9" class="muted">Каналы не настроены</td></tr>';
            return;
        }

        const byChannel = new Map();
        latest.forEach(function (sample) {
            byChannel.set(sample.channelId, sample);
        });

        measurementsBody.innerHTML = channels.map(function (channel) {
            const sample = byChannel.get(channel.id);
            const name = escapeHtml(channel.name) + (channel.enabled ? '' : ' <span class="muted">(выкл)</span>');
            return '<tr>' +
                '<td>' + name + '</td>' +
                '<td class="muted">' + channel.board + ' / ' + channel.currentChannel + '</td>' +
                '<td class="num">' + (sample ? fmt(sample.voltage, 1) : '—') + '</td>' +
                '<td class="num">' + (sample ? fmt(sample.current, 2) : '—') + '</td>' +
                '<td class="num">' + (sample ? fmt(sample.activePower, 1) : '—') + '</td>' +
                '<td class="num">' + (sample ? fmt(sample.reactivePower, 1) : '—') + '</td>' +
                '<td class="num">' + (sample ? fmt(sample.powerFactor, 3) : '—') + '</td>' +
                '<td class="num">' + (sample ? fmt(sample.frequency, 2) : '—') + '</td>' +
                '<td class="muted">' + (sample ? fmtTime(sample.timestamp) : '—') + '</td>' +
                '</tr>';
        }).join('');
    }

    async function refresh() {
        try {
            const results = await Promise.all([
                api.get('/api/health'),
                api.get('/api/boards'),
                api.get('/api/measurements/latest'),
                api.get('/api/channels')
            ]);

            renderSummary(results[0]);
            renderBoards(results[1]);
            renderMeasurements(results[3], results[2]);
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

    refresh();
    setInterval(refresh, 1000);
})();
