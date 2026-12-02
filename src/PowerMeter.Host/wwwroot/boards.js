'use strict';

(function () {
    const boardsHost = document.getElementById('boards');
    const boardsHint = document.getElementById('boards-hint');
    const sourceBadge = document.getElementById('source-badge');
    const deviceName = document.getElementById('device-name');

    let boardsFingerprint = '';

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
                api.get('/api/boards')
            ]);

            renderSummary(results[0]);
            renderBoards(results[1]);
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
