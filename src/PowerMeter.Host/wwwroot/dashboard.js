'use strict';

(function () {
    const measurementsBody = document.getElementById('measurements-body');
    const sourceBadge = document.getElementById('source-badge');
    const deviceName = document.getElementById('device-name');

    const probeBox = document.getElementById('probe');
    const probeDot = document.getElementById('probe-dot');
    const probeTitle = document.getElementById('probe-title');
    const probeSub = document.getElementById('probe-sub');
    const probeTime = document.getElementById('probe-time');

    let activeChannelId = null;
    let lastChannels = null;
    let lastLatest = null;

    function renderSummary(health) {
        deviceName.textContent = health.deviceName || 'Измеритель мощности';
        sourceBadge.textContent = sourceStateLabel(health.source.state);
        sourceBadge.className = 'badge ' + sourceStateClass(health.source.state);
        sourceBadge.title = health.source.name + (health.source.message ? ': ' + health.source.message : '');

        document.getElementById('m-channels').textContent = fmtInt(health.channels);
        document.getElementById('m-samples').textContent = fmtInt(health.samplesWritten);
        document.getElementById('m-errors').textContent = fmtInt(health.readErrors);
        document.getElementById('m-uptime').textContent = fmtUptime(health.uptimeSeconds);
    }

    function renderProbe(probe) {
        if (!probe) {
            probeBox.className = 'probe';
            probeDot.className = 'probe-dot';
            probeTitle.textContent = 'Ожидание опроса…';
            probeSub.textContent = 'источник не опрашивает каналы';
            probeTime.textContent = '';
            activeChannelId = null;
            return;
        }

        probeTitle.textContent = 'Измеряется: ' + probe.name + ' (#' + probe.channelId + ')';
        probeSub.textContent = 'плата ' + probe.board + ' / канал ' + probe.currentChannel;

        if (probe.elapsedMs >= 1000) {
            probeTime.textContent = (probe.elapsedMs / 1000).toFixed(1) + ' с';
        } else {
            probeTime.textContent = Math.round(probe.elapsedMs) + ' мс';
        }

        if (probe.isReading) {
            probeBox.className = 'probe reading';
            probeDot.className = 'probe-dot on';
        } else if (probe.ok === false) {
            probeBox.className = 'probe failed';
            probeDot.className = 'probe-dot error';
        } else {
            probeBox.className = 'probe done';
            probeDot.className = 'probe-dot';
        }

        activeChannelId = probe.channelId;
    }

    function renderMeasurements(channels, latest) {
        lastChannels = channels;
        lastLatest = latest;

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
            const active = channel.id === activeChannelId ? ' class="active-row"' : '';
            return '<tr' + active + '>' +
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

    async function refreshProbe() {
        try {
            const probe = await api.get('/api/probe');
            const changed = (probe ? probe.channelId : null) !== activeChannelId;
            renderProbe(probe);
            // Смена канала — перерисовываем таблицу, чтобы подсветка не отставала до секунды.
            if (changed && lastChannels && lastLatest) {
                renderMeasurements(lastChannels, lastLatest);
            }
        } catch (error) {
            /* связь проверяется в refresh(); здесь молча ждём следующего тика */
        }
    }

    async function refresh() {
        try {
            const results = await Promise.all([
                api.get('/api/health'),
                api.get('/api/measurements/latest'),
                api.get('/api/channels')
            ]);

            renderSummary(results[0]);
            renderMeasurements(results[2], results[1]);
        } catch (error) {
            sourceBadge.textContent = 'нет связи';
            sourceBadge.className = 'badge error';
            sourceBadge.title = error.message;
        }
    }

    refresh();
    refreshProbe();
    setInterval(refresh, 1000);
    setInterval(refreshProbe, 250);
})();
