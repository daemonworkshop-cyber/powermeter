'use strict';

(function () {
    const badge = document.getElementById('gpio-badge');
    const hint = document.getElementById('gpio-hint');
    const errorBox = document.getElementById('gpio-error');
    const totalHint = document.getElementById('gpio-total');
    const knownHost = document.getElementById('gpio-known');
    const tableBody = document.getElementById('gpio-body');
    const intervalSelect = document.getElementById('gpio-interval');
    const toggleButton = document.getElementById('gpio-toggle');

    // Линии, которые использует измеритель и шины. Номера — BCM.
    const KNOWN_LINES = [
        { bcm: 17, label: 'channel0', phys: 11, role: 'выбор канала 0' },
        { bcm: 18, label: 'channel1', phys: 12, role: 'выбор канала 1' },
        { bcm: 27, label: 'channel2', phys: 13, role: 'выбор канала 2' },
        { bcm: 22, label: 'channel3', phys: 15, role: 'выбор канала 3' },
        { bcm: 23, label: 'board0', phys: 16, role: 'выбор платы, бит 0' },
        { bcm: 14, label: 'board1', phys: 8, role: 'выбор платы, бит 1' },
        { bcm: 4, label: 'voltage0', phys: 7, role: 'канал напряжения, бит 0' },
        { bcm: 15, label: 'voltage1', phys: 10, role: 'канал напряжения, бит 1' },
        { bcm: 25, label: 'reset', phys: 22, role: 'сброс CS5463' },
        { bcm: 2, label: 'disable', phys: 3, role: 'строб CS5463' },
        { bcm: 3, label: 'board2', phys: 5, role: 'выбор платы, бит 2' },
        { bcm: 5, label: 'GPIO5', phys: 29, role: 'не используется' },
        { bcm: 6, label: 'GPIO6', phys: 31, role: 'не используется' },
        { bcm: 0, label: 'ID_SD', phys: 27, role: 'шина I2C (i2c_vc, i2c-11)' },
        { bcm: 1, label: 'ID_SC', phys: 28, role: 'шина I2C (i2c_vc, i2c-11)' },
        { bcm: 8, label: 'CE0', phys: 24, role: 'SPI выбор чипа' },
        { bcm: 10, label: 'MOSI', phys: 19, role: 'SPI данные' },
        { bcm: 9, label: 'MISO', phys: 21, role: 'SPI данные' },
        { bcm: 11, label: 'SCLK', phys: 23, role: 'SPI такт' }
    ];

    const knownCards = new Map();
    const tableRows = new Map();
    const counters = new Map();
    const lastLevel = new Map();

    let timer = null;
    let running = true;
    let periodMs = 250;

    function counter(bcm) {
        let value = counters.get(bcm);
        if (!value) {
            value = { total: 0, window: 0, rate: 0 };
            counters.set(bcm, value);
        }
        return value;
    }

    function buildKnownCards() {
        knownHost.innerHTML = '';
        const fragment = document.createDocumentFragment();

        KNOWN_LINES.forEach(function (line) {
            const card = document.createElement('div');
            card.className = 'gpio-card';

            const head = document.createElement('div');
            head.className = 'gpio-card-head';

            const dot = document.createElement('span');
            dot.className = 'gpio-dot';
            head.appendChild(dot);

            const name = document.createElement('strong');
            name.textContent = line.label;
            head.appendChild(name);

            const phys = document.createElement('span');
            phys.className = 'muted';
            phys.textContent = 'физ. ' + line.phys;
            head.appendChild(phys);

            card.appendChild(head);

            const role = document.createElement('div');
            role.className = 'muted gpio-role';
            role.textContent = line.role;
            card.appendChild(role);

            const values = document.createElement('div');
            values.className = 'gpio-values';

            const level = document.createElement('span');
            level.className = 'gpio-level';
            level.textContent = '—';

            const mode = document.createElement('span');
            mode.className = 'muted';

            const rate = document.createElement('span');
            rate.className = 'muted';

            values.appendChild(level);
            values.appendChild(mode);
            values.appendChild(rate);
            card.appendChild(values);

            knownHost.appendChild(card);
            knownCards.set(line.bcm, { card: card, dot: dot, level: level, mode: mode, rate: rate });
        });
    }

    function ensureRow(pin) {
        let row = tableRows.get(pin.bcm);
        if (row) {
            return row;
        }

        const tr = document.createElement('tr');
        const cells = {};

        function cell(className) {
            const td = document.createElement('td');
            if (className) {
                td.className = className;
            }
            tr.appendChild(td);
            return td;
        }

        cells.bcm = cell('num');
        cells.mode = cell();
        cells.level = cell();
        cells.pull = cell('muted');
        cells.total = cell('num');
        cells.rate = cell('num');
        cells.comment = cell('muted');

        cells.bcm.textContent = String(pin.bcm);
        tableBody.appendChild(tr);

        row = { tr: tr, cells: cells };
        tableRows.set(pin.bcm, row);
        return row;
    }

    function markFlash(element) {
        element.classList.remove('flash');
        // Перезапуск анимации: без чтения offsetWidth браузер склеит классы.
        void element.offsetWidth;
        element.classList.add('flash');
    }

    function updatePin(pin) {
        const state = counter(pin.bcm);
        const previous = lastLevel.get(pin.bcm);

        if (previous !== undefined && previous !== pin.level) {
            state.total += 1;
            state.window += 1;
        }
        lastLevel.set(pin.bcm, pin.level);

        const known = knownCards.get(pin.bcm);
        if (known) {
            known.level.textContent = pin.high ? 'high' : (pin.level === 'lo' ? 'low' : '—');
            known.level.className = 'gpio-level ' + (pin.high ? 'is-high' : 'is-low');
            known.mode.textContent = pin.mode;
            known.rate.textContent = state.rate > 0 ? state.rate + ' Гц' : '';

            known.dot.className = 'gpio-dot ' + (pin.high ? 'is-high' : 'is-low');

            if (previous !== undefined && previous !== pin.level) {
                markFlash(known.card);
            }
        }

        const row = ensureRow(pin);
        row.tr.classList.toggle('is-high-row', pin.high);

        row.cells.mode.textContent = pin.mode;
        row.cells.level.textContent = pin.level;
        row.cells.pull.textContent = pin.pull;
        row.cells.total.textContent = String(state.total);
        row.cells.rate.textContent = state.rate > 0 ? String(state.rate) : '0';
        row.cells.comment.textContent = pin.comment;

        if (previous !== undefined && previous !== pin.level) {
            markFlash(row.tr);
        }
    }

    function tickRates() {
        counters.forEach(function (state) {
            state.rate = state.window;
            state.window = 0;
        });
    }

    function render(snapshot) {
        if (!snapshot.available) {
            badge.textContent = 'недоступно';
            badge.className = 'badge error';
            errorBox.hidden = false;
            errorBox.textContent = snapshot.error || 'Не удалось прочитать состояние GPIO';
            hint.textContent = 'Проверьте, что служба запущена на Raspberry Pi';
            if (tableRows.size === 0) {
                tableBody.innerHTML = '<tr><td colspan="7" class="muted">GPIO недоступно</td></tr>';
            }
            return;
        }

        errorBox.hidden = true;
        badge.textContent = 'обновлено ' + new Date(snapshot.capturedAt).toLocaleTimeString('ru-RU');
        badge.className = 'badge ok';
        hint.textContent = 'Источник: ' + snapshot.source + ', линий: ' + snapshot.pinCount;
        totalHint.textContent = snapshot.pinCount + ' линий';

        if (tableRows.size === 0) {
            tableBody.innerHTML = '';
        }

        snapshot.pins.forEach(updatePin);
    }

    async function refresh() {
        try {
            const snapshot = await api.get('/api/diagnostics/gpio');
            render(snapshot);
        } catch (error) {
            badge.textContent = 'нет связи';
            badge.className = 'badge error';
            errorBox.hidden = false;
            errorBox.textContent = error.message;
        }
    }

    function schedule() {
        if (timer) {
            clearInterval(timer);
        }
        timer = setInterval(refresh, periodMs);
    }

    intervalSelect.addEventListener('change', function () {
        periodMs = Number(intervalSelect.value) || 250;
        if (running) {
            schedule();
        }
    });

    toggleButton.addEventListener('click', function () {
        running = !running;
        toggleButton.textContent = running ? 'Пауза' : 'Продолжить';
        if (running) {
            schedule();
            refresh();
        } else if (timer) {
            clearInterval(timer);
            timer = null;
        }
    });

    buildKnownCards();
    setInterval(tickRates, 1000);
    refresh();
    schedule();
})();
