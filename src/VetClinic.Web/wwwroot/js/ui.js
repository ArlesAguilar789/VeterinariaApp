import { icon } from './icons.js';

export function escapeHtml(str) {
  if (str === null || str === undefined) return '';
  return String(str)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

export function formatDateTime(iso) {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '—';
  return d.toLocaleString('es-MX', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit'
  });
}

export function formatCurrency(amount) {
  const num = Number(amount || 0);
  return new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' }).format(num);
}

export function statusBadge(status) {
  switch (status) {
    case 'Conectado':
    case 'Finalizada':
    case 'Activo':
      return `<span class="badge badge-green">${escapeHtml(status)}</span>`;
    case 'En espera':
      return `<span class="badge badge-amber">${escapeHtml(status)}</span>`;
    case 'En consulta':
      return `<span class="badge badge-blue">${escapeHtml(status)}</span>`;
    case 'Error':
    case 'Inactivo':
    case 'Cancelada':
      return `<span class="badge badge-red">${escapeHtml(status)}</span>`;
    default:
      return `<span class="badge badge-neutral">${escapeHtml(status)}</span>`;
  }
}

export function toast(message, type = 'success') {
  const container = document.getElementById('toast-container');
  if (!container) return;

  const el = document.createElement('div');
  el.className = `toast ${type}`;
  el.innerHTML = `
    <span>${escapeHtml(message)}</span>
    <button class="btn btn-sm" style="padding:2px 6px;" aria-label="Cerrar">${icon('x')}</button>
  `;
  const closeBtn = el.querySelector('button');
  closeBtn.addEventListener('click', () => el.remove());
  container.appendChild(el);
  setTimeout(() => el.remove(), 4500);
}

export async function withLock(button, asyncFn) {
  if (!button || button.disabled) return;
  const originalHtml = button.innerHTML;
  button.disabled = true;
  button.innerHTML = `${icon('loader', 'spin')} Procesando...`;
  try {
    return await asyncFn();
  } finally {
    if (document.body.contains(button)) {
      button.disabled = false;
      button.innerHTML = originalHtml;
    }
  }
}

export function confirmModal({ title, message, confirmText = 'Confirmar', danger = false }) {
  return new Promise((resolve) => {
    const root = document.getElementById('modal-root');
    root.innerHTML = `
      <div class="modal-overlay" role="dialog" aria-modal="true">
        <div class="modal-box">
          <h3 class="modal-title">${icon('alertTriangle')} ${escapeHtml(title)}</h3>
          <p class="modal-body">${escapeHtml(message)}</p>
          <div class="modal-actions">
            <button type="button" class="btn" id="modal-cancel">Cancelar</button>
            <button type="button" class="btn ${danger ? 'btn-danger' : 'btn-primary'}" id="modal-ok">${escapeHtml(confirmText)}</button>
          </div>
        </div>
      </div>
    `;

    const cleanup = (val) => {
      root.innerHTML = '';
      resolve(val);
    };

    root.querySelector('#modal-cancel').addEventListener('click', () => cleanup(false));
    root.querySelector('#modal-ok').addEventListener('click', () => cleanup(true));
  });
}
