import { api } from '../api.js';
import { icon } from '../icons.js';
import { escapeHtml, toast, withLock } from '../ui.js';

// Pantalla obligatoria cuando el usuario entró con una contraseña de fábrica o débil.
// El servidor bloquea (403) cualquier otra ruta de la API hasta que se complete el cambio.
export function renderChangePassword(container, { email, onDone, onLogout }) {
  container.innerHTML = `
    <div class="login-shell">
      <div class="login-card">
        <div class="login-brand">
          <div class="login-brand-mark">${icon('shield', 'icon-lg')}</div>
          <div>
            <h1 class="login-brand-title">Cambio de contraseña</h1>
            <p class="login-brand-sub">${escapeHtml(email || '')}</p>
          </div>
        </div>

        <div class="alert alert-amber">${icon('alertTriangle')} <span>Ingresaste con una contraseña de fábrica o débil. Por seguridad debes cambiarla antes de continuar.</span></div>
        <div id="cp-error" class="alert alert-error" style="display:none;"></div>

        <form id="cp-form">
          <div class="form-group">
            <label for="cp-actual">Contraseña actual</label>
            <input id="cp-actual" class="input" type="password" autocomplete="current-password" required />
          </div>
          <div class="form-group">
            <label for="cp-nueva">Nueva contraseña</label>
            <input id="cp-nueva" class="input" type="password" autocomplete="new-password" required minlength="8" />
          </div>
          <div class="form-group">
            <label for="cp-confirmar">Confirmar nueva contraseña</label>
            <input id="cp-confirmar" class="input" type="password" autocomplete="new-password" required minlength="8" />
          </div>
          <p class="cell-sub" style="margin:0 0 12px;">Mínimo 8 caracteres con mayúscula, minúscula, número y símbolo.</p>
          <button id="cp-submit" type="submit" class="btn btn-primary btn-block">Guardar nueva contraseña</button>
          <button id="cp-logout" type="button" class="btn btn-block" style="margin-top:8px;">${icon('logOut')} Cerrar sesión</button>
        </form>
      </div>
    </div>
  `;

  const form = container.querySelector('#cp-form');
  const errEl = container.querySelector('#cp-error');
  const btn = container.querySelector('#cp-submit');

  const showError = (msg) => {
    errEl.innerHTML = `${icon('alertTriangle')} <span>${escapeHtml(msg)}</span>`;
    errEl.style.display = 'flex';
  };

  container.querySelector('#cp-logout').addEventListener('click', () => onLogout());

  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    errEl.style.display = 'none';
    const passwordActual = container.querySelector('#cp-actual').value;
    const passwordNueva = container.querySelector('#cp-nueva').value;
    const confirmar = container.querySelector('#cp-confirmar').value;

    if (passwordNueva !== confirmar) {
      showError('La confirmación no coincide con la nueva contraseña.');
      return;
    }

    await withLock(btn, async () => {
      try {
        await api.post('/api/auth/change-password', { passwordActual, passwordNueva });
        toast('Contraseña actualizada correctamente.');
        onDone();
      } catch (err) {
        showError(err.message);
      }
    });
  });
}
