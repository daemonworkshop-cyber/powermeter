'use strict';

const api = {
    async request(method, path, body) {
        const options = { method, headers: {} };
        if (body !== undefined) {
            options.headers['Content-Type'] = 'application/json';
            options.body = JSON.stringify(body);
        }

        const response = await fetch(path, options);
        if (!response.ok) {
            let message = response.status + ' ' + response.statusText;
            try {
                const data = await response.json();
                message = data.error || data.title || message;
            } catch (ignored) {
                // Тело ответа не JSON — остаётся статус.
            }
            throw new Error(message);
        }

        if (response.status === 204) {
            return null;
        }

        return response.json();
    },

    get(path) {
        return api.request('GET', path);
    },

    post(path, body) {
        return api.request('POST', path, body);
    },

    put(path, body) {
        return api.request('PUT', path, body);
    },

    del(path) {
        return api.request('DELETE', path);
    }
};

const numberFormat = new Intl.NumberFormat('ru-RU');

function fmt(value, digits) {
    // null/undefined — это «значения нет» (обрыв, насыщение входа, не тот датчик),
    // показываем прочерк, а не ноль: Number(null) === 0 и ввёл бы в заблуждение.
    if (value === null || value === undefined) {
        return '—';
    }
    const number = Number(value);
    if (!Number.isFinite(number)) {
        return '—';
    }
    return digits === undefined ? numberFormat.format(number) : number.toFixed(digits);
}

function fmtInt(value) {
    if (value === null || value === undefined) {
        return '—';
    }
    const number = Number(value);
    return Number.isFinite(number) ? numberFormat.format(Math.round(number)) : '—';
}

function fmtTime(value) {
    if (!value) {
        return '—';
    }
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? '—' : date.toLocaleTimeString('ru-RU');
}

function fmtUptime(seconds) {
    const total = Number(seconds);
    if (!Number.isFinite(total) || total < 0) {
        return '—';
    }
    const days = Math.floor(total / 86400);
    const hours = Math.floor((total % 86400) / 3600);
    const minutes = Math.floor((total % 3600) / 60);
    if (days > 0) {
        return days + ' д ' + hours + ' ч';
    }
    if (hours > 0) {
        return hours + ' ч ' + minutes + ' мин';
    }
    if (minutes > 0) {
        return minutes + ' мин';
    }
    return Math.floor(total) + ' с';
}

function escapeHtml(value) {
    return String(value === null || value === undefined ? '' : value)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

const sourceStateLabels = {
    Stopped: 'остановлен',
    Starting: 'запуск',
    Ready: 'работает',
    Degraded: 'ошибки',
    Failed: 'сбой'
};

function sourceStateLabel(state) {
    return sourceStateLabels[state] || state || 'неизвестно';
}

function sourceStateClass(state) {
    if (state === 'Ready') {
        return 'ok';
    }
    if (state === 'Failed') {
        return 'error';
    }
    return 'warn';
}

function chipAddress(address) {
    return '0x' + Number(address).toString(16).toUpperCase().padStart(2, '0');
}

function maskToBits(mask) {
    const bits = [];
    const value = Number(mask) || 0;
    for (let pin = 0; pin < 16; pin++) {
        bits.push((value & (1 << pin)) !== 0);
    }
    return bits;
}

function bitsToMask(bits) {
    let mask = 0;
    bits.forEach((bit, pin) => {
        if (bit) {
            mask |= 1 << pin;
        }
    });
    return mask;
}

function toast(message, kind) {
    let host = document.querySelector('.toast-host');
    if (!host) {
        host = document.createElement('div');
        host.className = 'toast-host';
        document.body.appendChild(host);
    }

    const element = document.createElement('div');
    element.className = 'toast ' + (kind || '');
    element.textContent = message;
    host.appendChild(element);

    setTimeout(() => {
        element.remove();
    }, 4000);
}

window.api = api;
window.fmt = fmt;
window.fmtInt = fmtInt;
window.fmtTime = fmtTime;
window.fmtUptime = fmtUptime;
window.escapeHtml = escapeHtml;
window.sourceStateLabel = sourceStateLabel;
window.sourceStateClass = sourceStateClass;
window.chipAddress = chipAddress;
window.maskToBits = maskToBits;
window.bitsToMask = bitsToMask;
window.toast = toast;
