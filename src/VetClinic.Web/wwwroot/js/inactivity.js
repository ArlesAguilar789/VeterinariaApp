import { api } from './api.js';
import { icon } from './icons.js';

let idleTimeout = null;
let countdownInterval = null;
let trailingPingTimeout = null;
let warningActive = false;
let activeCallback = null;
let listenersBound = false;
let lastPingSentAt = 0;
let pingInFlight = false;

const WARN_AFTER_MS = 50_000;
const COUNTDOWN_SEC = 10;
const HEARTBEAT_INTERVAL_MS = 20_000;

function resetTimer() {
  if (!activeCallback || warningActive) return;
  clearTimeout(idleTimeout);
  idleTimeout = setTimeout(showWarningModal, WARN_AFTER_MS);
}

async function sendActivityHeartbeat() {
  if (!activeCallback || warningActive || pingInFlight) return;
  pingInFlight = true;
  lastPingSentAt = Date.now();
  try {
    await api.post('/api/auth/ping');
  } catch {
    // Si la sesión ya venció o se cerró, api.js dispara el handler de salida.
  } finally {
    pingInFlight = false;
  }
}

function scheduleServerHeartbeat() {
  if (!activeCallback || warningActive) return;
  const elapsed = Date.now() - lastPingSentAt;
  if (elapsed >= HEARTBEAT_INTERVAL_MS) {
    clearTimeout(trailingPingTimeout);
    trailingPingTimeout = null;
    sendActivityHeartbeat();
    return;
  }

  if (!trailingPingTimeout) {
    trailingPingTimeout = setTimeout(() => {
      trailingPingTimeout = null;
      sendActivityHeartbeat();
    }, HEARTBEAT_INTERVAL_MS - elapsed);
  }
}

function showWarningModal() {
  if (warningActive || !activeCallback) return;
  warningActive = true;
  clearTimeout(trailingPingTimeout);
  trailingPingTimeout = null;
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
      await sendActivityHeartbeat();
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
  if (!activeCallback || warningActive) return;
  resetTimer();
  scheduleServerHeartbeat();
}

export function startInactivityGuard(onTimeout) {
  stopInactivityGuard();
  activeCallback = onTimeout;
  lastPingSentAt = Date.now();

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
  clearTimeout(trailingPingTimeout);
  trailingPingTimeout = null;
  stopCountdown();
  const root = document.getElementById('inactivity-root');
  if (root) root.innerHTML = '';
}
