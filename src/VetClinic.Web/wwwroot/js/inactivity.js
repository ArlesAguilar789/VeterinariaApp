import { api } from './api.js';
import { icon } from './icons.js';

let idleTimeout = null;
let countdownInterval = null;
let warningActive = false;
let activeCallback = null;
let listenersBound = false;

const WARN_AFTER_MS = 50_000;
const COUNTDOWN_SEC = 10;

function resetTimer() {
  if (!activeCallback || warningActive) return;
  clearTimeout(idleTimeout);
  idleTimeout = setTimeout(showWarningModal, WARN_AFTER_MS);
}

function showWarningModal() {
  if (warningActive || !activeCallback) return;
  warningActive = true;
  let remaining = COUNTDOWN_SEC;

  const root = document.getElementById('inactivity-root');
  const render = () => {
    root.innerHTML = `
      <div class="modal-overlay" role="alertdialog" aria-modal="true">
        <div class="modal-box">
          <h3 class="modal-title">${icon('clock')} Sesión por expirar</h3>
          <p class="modal-body">Sin actividad detectada. La sesión se cerrará automáticamente al llegar a cero.</p>
          <div class="countdown-num" id="inactivity-counter">${remaining} s</div>
          <div class="modal-actions">
            <button type="button" class="btn" id="btn-timeout-now">Cerrar sesión</button>
            <button type="button" class="btn btn-primary" id="btn-continue-session">Continuar</button>
          </div>
        </div>
      </div>
    `;

    root.querySelector('#btn-continue-session').addEventListener('click', async () => {
      stopCountdown();
      root.innerHTML = '';
      warningActive = false;
      try {
        await api.post('/api/auth/ping');
      } catch { }
      resetTimer();
    });

    root.querySelector('#btn-timeout-now').addEventListener('click', () => {
      triggerTimeout();
    });
  };

  render();

  countdownInterval = setInterval(() => {
    remaining -= 1;
    const counter = document.getElementById('inactivity-counter');
    if (counter) counter.textContent = `${remaining} s`;
    if (remaining <= 0) {
      triggerTimeout();
    }
  }, 1000);
}

function stopCountdown() {
  if (countdownInterval) {
    clearInterval(countdownInterval);
    countdownInterval = null;
  }
}

async function triggerTimeout() {
  const cb = activeCallback;
  stopInactivityGuard();
  try {
    await api.post('/api/auth/timeout');
  } catch { }
  if (cb) cb('Sesión cerrada automáticamente por 60 segundos de inactividad.');
}

function onActivity() {
  resetTimer();
}

export function startInactivityGuard(onTimeout) {
  stopInactivityGuard();
  activeCallback = onTimeout;

  if (!listenersBound) {
    ['mousemove', 'mousedown', 'keydown', 'touchstart', 'scroll'].forEach((evt) => {
      window.addEventListener(evt, onActivity, { passive: true });
    });
    listenersBound = true;
  }

  resetTimer();
}

export function stopInactivityGuard() {
  activeCallback = null;
  warningActive = false;
  clearTimeout(idleTimeout);
  idleTimeout = null;
  stopCountdown();
  const root = document.getElementById('inactivity-root');
  if (root) root.innerHTML = '';
}
