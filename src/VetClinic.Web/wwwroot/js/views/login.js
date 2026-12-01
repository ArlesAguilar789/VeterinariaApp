import { api, setStoredSession } from '../api.js';
import { icon } from '../icons.js';
import { escapeHtml, withLock } from '../ui.js';

export function renderLogin(container, { alertMessage, onLoginSuccess }) {
  container.innerHTML = `
    <div class="login-shell">
      <div class="login-card">
        <div class="login-brand">
          <div class="login-brand-mark">${icon('stethoscope', 'icon-lg')}</div>
          <div>
            <h1 class="login-brand-title">Clínica Veterinaria</h1>
            <p class="login-brand-sub">Sistema Interno de Gestión</p>
          </div>
        </div>

        ${alertMessage ? `<div class="alert alert-amber">${icon('alertTriangle')} <span>${escapeHtml(alertMessage)}</span></div>` : ''}
        <div id="login-error" class="alert alert-error" style="display:none;"></div>

        <form id="login-form">
          <div class="form-group">
            <label for="login-email">Correo electrónico</label>
            <input id="login-email" class="input" type="email" autocomplete="username" required placeholder="usuario@vetclinic.local" />
          </div>
          <div class="form-group">
            <label for="login-password">Contraseña</label>
            <input id="login-password" class="input" type="password" autocomplete="current-password" required placeholder="••••••••" />
          </div>
          <button id="btn-login" type="submit" class="btn btn-primary btn-block" style="margin-top:6px;">
            Iniciar sesión
          </button>
        </form>
      </div>
    </div>
  `;

  const form = container.querySelector('#login-form');
  const errEl = container.querySelector('#login-error');
  const btn = container.querySelector('#btn-login');

  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    errEl.style.display = 'none';
    const email = container.querySelector('#login-email').value.trim();
    const password = container.querySelector('#login-password').value;

    await withLock(btn, async () => {
      try {
        const res = await api.post('/api/auth/login', { email, password });
        setStoredSession(res);
        onLoginSuccess(res);
      } catch (err) {
        errEl.innerHTML = `${icon('alertTriangle')} <span>${escapeHtml(err.message)}</span>`;
        errEl.style.display = 'flex';
      }
    });
  });
}
