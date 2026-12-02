'use strict';

(function () {
    const body = document.getElementById('logs-body');
    const summary = document.getElementById('logs-summary');
    const autoBox = document.getElementById('logs-auto');

    const levelLabels = {
        Trace: 'трассировка',
        Debug: 'отладка',
        Information: 'инфо',
        Warning: 'предупреждение',
        Error: 'ошибка',
        Critical: 'критично'
    };

    const levelClasses = {
        Warning: 'warn',
        Error: 'error',
        Critical: 'error'
    };

    function render(entries) {
        if (!entries || entries.length === 0) {
            body.innerHTML = '<tr><td colspan="4" class="muted">Записей нет — ошибок и предупреждений не было</td></tr>';
            return;
        }

        // Свежие записи сверху.
        body.innerHTML = entries.slice().reverse().map(function (entry) {
            const level = entry.level || 'Warning';
            const badge = '<span class="badge ' + (levelClasses[level] || 'warn') + '">' +
                escapeHtml(levelLabels[level] || level) + '</span>';

            const message = escapeHtml(entry.message || '');
            const exception = entry.exception
                ? '<details><summary class="muted">подробности</summary><pre class="log-exception">' +
                    escapeHtml(entry.exception) + '</pre></details>'
                : '';

            return '<tr>' +
                '<td>' + escapeHtml(new Date(entry.timestamp).toLocaleString('ru-RU')) + '</td>' +
                '<td>' + badge + '</td>' +
                '<td class="muted">' + escapeHtml(entry.category || '') + '</td>' +
                '<td>' + message + exception + '</td>' +
                '</tr>';
        }).join('');
    }

    async function load() {
        try {
            const data = await api.get('/api/logs?limit=200');
            render(data.entries || []);
            summary.textContent = 'Записей: ' + data.count + ' из ' + data.capacity +
                ' · всего принято: ' + data.totalWritten +
                (data.dropped > 0 ? ' · вытеснено: ' + data.dropped : '');
        } catch (error) {
            summary.textContent = 'Ошибка загрузки: ' + error.message;
        }
    }

    document.getElementById('logs-refresh').addEventListener('click', load);

    document.getElementById('logs-clear').addEventListener('click', async function () {
        if (!window.confirm('Очистить журнал ошибок?')) {
            return;
        }

        try {
            await api.del('/api/logs');
            toast('Журнал очищен', 'ok');
            await load();
        } catch (error) {
            toast(error.message, 'error');
        }
    });

    load();
    setInterval(function () {
        if (autoBox.checked) {
            load();
        }
    }, 3000);
})();
