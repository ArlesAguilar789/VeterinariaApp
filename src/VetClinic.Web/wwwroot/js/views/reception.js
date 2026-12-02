import { api } from '../api.js';
import { icon } from '../icons.js';
import { escapeHtml, formatCurrency, formatDateTime, statusBadge, toast, withLock } from '../ui.js';

export function getReceptionNav() {
  return [
    { id: 'agenda', label: 'Agenda de hoy', icon: 'calendar' },
    { id: 'registro', label: 'Dueños y Mascotas', icon: 'userPlus' },
    { id: 'pagos', label: 'Registro de pagos', icon: 'creditCard' },
    { id: 'consultas', label: 'Consultas', icon: 'search' }
  ];
}

export async function renderReceptionSection(container, section, state) {
  if (!state.catalogs) {
    state.catalogs = await api.get('/api/reception/catalogs');
  }

  if (section === 'agenda') {
    await renderAgenda(container, state);
  } else if (section === 'registro') {
    await renderRegistro(container, state);
  } else {
    await renderPagos(container, state);
  }
}

function todayLocalIso() {
  const d = new Date();
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}

function nowLocalDateTimeInput() {
  const d = new Date();
  d.setMinutes(d.getMinutes() - d.getTimezoneOffset());
  return d.toISOString().slice(0, 16);
}

async function renderAgenda(container, state) {
  const cats = state.catalogs;
  const selectedDate = state.agendaDate || todayLocalIso();
  const selectedVet = state.agendaVet || '';
  const showAll = Boolean(state.agendaAll);

  const query = new URLSearchParams();
  if (showAll) {
    query.set('todas', 'true');
  } else {
    query.set('fecha', selectedDate);
  }
  if (selectedVet) query.set('veterinarioId', selectedVet);

  const citas = await api.get(`/api/reception/agenda?${query.toString()}`);

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Agenda de citas</h2>
      <div class="actions-row">
        <button id="btn-toggle-new-cita" class="btn btn-primary btn-mobile-full">
          ${icon('plus')} Nueva cita
        </button>
      </div>
    </div>

    <div id="new-cita-panel" class="card" style="display:none; margin-bottom:16px;">
      <div class="card-header">
        <h3 class="card-title">${icon('calendar')} Programar cita</h3>
      </div>
      <form id="form-new-cita" class="form-grid">
        <div class="form-group">
          <label for="cita-mascota">Mascota</label>
          <select id="cita-mascota" required>
            <option value="">Seleccionar mascota...</option>
            ${cats.mascotas.map(m => `<option value="${m.id}">${escapeHtml(m.nombre)} (${escapeHtml(m.especieNombre)}) — ${escapeHtml(m.duenoNombre)}</option>`).join('')}
          </select>
        </div>
        <div class="form-group">
          <label for="cita-vet">Veterinario</label>
          <select id="cita-vet" required>
            <option value="">Seleccionar veterinario...</option>
            ${cats.veterinarios.map(v => `<option value="${v.id}">${escapeHtml(v.nombreCompleto)} (${escapeHtml(v.cedula)})</option>`).join('')}
          </select>
        </div>
        <div class="form-group">
          <label for="cita-fecha">Fecha y hora</label>
          <input id="cita-fecha" class="input" type="datetime-local" required min="2020-01-01T00:00" max="2100-12-31T23:59" title="Elija una fecha entre 2020 y 2100" value="${nowLocalDateTimeInput()}" />
        </div>
        <div class="form-group">
          <label for="cita-motivo">Motivo de consulta</label>
          <input id="cita-motivo" class="input" type="text" required placeholder="Ej. Revisión general, vacunación" />
        </div>
        <div class="form-full actions-row" style="justify-content:flex-end;">
          <button type="button" id="btn-cancel-new-cita" class="btn">Cancelar</button>
          <button type="submit" id="btn-save-cita" class="btn btn-primary">Guardar cita</button>
        </div>
      </form>
    </div>

    <div class="card">
      <div class="filters-bar">
        <div class="filter-field">
          <label for="filter-fecha">Fecha</label>
          <input id="filter-fecha" class="input" type="date" value="${selectedDate}" ${showAll ? 'disabled' : ''} />
        </div>
        <div class="filter-field">
          <label for="filter-vet">Veterinario</label>
          <select id="filter-vet">
            <option value="">Todos los veterinarios</option>
            ${cats.veterinarios.map(v => `<option value="${v.id}" ${String(v.id) === String(selectedVet) ? 'selected' : ''}>${escapeHtml(v.nombreCompleto)}</option>`).join('')}
          </select>
        </div>
        <div class="filter-field" style="min-width:auto;">
          <label style="display:flex;align-items:center;gap:6px;cursor:pointer;padding:8px 0;">
            <input id="filter-todas" type="checkbox" ${showAll ? 'checked' : ''} />
            <span>Mostrar todas las fechas</span>
          </label>
        </div>
        <button id="btn-refresh-agenda" class="btn">${icon('refresh')} Actualizar</button>
      </div>

      ${citas.length === 0 ? `<div class="empty-state">Sin citas programadas para el filtro actual.</div>` : `
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Hora</th>
                <th>Mascota y Dueño</th>
                <th>Veterinario</th>
                <th>Motivo</th>
                <th>Estado</th>
                <th>Acciones</th>
              </tr>
            </thead>
            <tbody>
              ${citas.map(c => `
                <tr>
                  <td><strong>${escapeHtml(formatDateTime(c.fechaHora))}</strong></td>
                  <td>
                    <div><strong>${escapeHtml(c.mascotaNombre)}</strong> · ${escapeHtml(c.especie)}</div>
                    <div class="cell-sub">${escapeHtml(c.duenoNombre)} (${escapeHtml(c.duenoTelefono)})</div>
                  </td>
                  <td>
                    <div>${escapeHtml(c.veterinarioNombre)}</div>
                    <div class="cell-sub">${escapeHtml(c.veterinarioCedula)}</div>
                  </td>
                  <td>${escapeHtml(c.motivo)}</td>
                  <td>${statusBadge(c.estado)}</td>
                  <td>
                    <div class="actions-row">
                      ${c.estado !== 'Finalizada' ? `
                        <select class="input js-status-select" data-id="${c.id}" style="width:140px;padding:5px 8px;font-size:12px;">
                          <option value="En espera" ${c.estado === 'En espera' ? 'selected' : ''}>En espera</option>
                          <option value="En consulta" ${c.estado === 'En consulta' ? 'selected' : ''}>En consulta</option>
                          <option value="Cancelada" ${c.estado === 'Cancelada' ? 'selected' : ''}>Cancelada</option>
                        </select>
                      ` : `<span class="cell-sub">Atendida</span>`}
                      ${c.estado !== 'Cancelada' ? `
                        <button class="btn btn-sm js-pay-cita" data-id="${c.id}" data-total="${c.totalServicios}">
                          ${icon('creditCard')} Cobrar
                        </button>
                      ` : ''}
                    </div>
                  </td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      `}
    </div>
  `;

  const panel = container.querySelector('#new-cita-panel');
  container.querySelector('#btn-toggle-new-cita').addEventListener('click', () => {
    panel.style.display = panel.style.display === 'none' ? 'block' : 'none';
  });
  container.querySelector('#btn-cancel-new-cita').addEventListener('click', () => {
    panel.style.display = 'none';
  });

  container.querySelector('#form-new-cita').addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-save-cita');
    await withLock(btn, async () => {
      try {
        await api.post('/api/reception/citas', {
          mascotaId: Number(container.querySelector('#cita-mascota').value),
          veterinarioId: Number(container.querySelector('#cita-vet').value),
          fechaHora: container.querySelector('#cita-fecha').value,
          motivo: container.querySelector('#cita-motivo').value.trim()
        });
        toast('Cita programada correctamente.');
        await renderAgenda(container, state);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });

  const reload = async () => {
    state.agendaDate = container.querySelector('#filter-fecha').value;
    state.agendaVet = container.querySelector('#filter-vet').value;
    state.agendaAll = container.querySelector('#filter-todas').checked;
    await renderAgenda(container, state);
  };

  container.querySelector('#filter-fecha').addEventListener('change', reload);
  container.querySelector('#filter-vet').addEventListener('change', reload);
  container.querySelector('#filter-todas').addEventListener('change', reload);
  container.querySelector('#btn-refresh-agenda').addEventListener('click', async (e) => {
    await withLock(e.currentTarget, reload);
  });

  container.querySelectorAll('.js-status-select').forEach((sel) => {
    sel.addEventListener('change', async () => {
      const citaId = sel.dataset.id;
      const estado = sel.value;
      sel.disabled = true;
      try {
        await api.patch(`/api/reception/citas/${citaId}/estado`, { estado });
        toast('Estado actualizado.');
        await renderAgenda(container, state);
      } catch (err) {
        toast(err.message, 'error');
        await renderAgenda(container, state);
      }
    });
  });

  container.querySelectorAll('.js-pay-cita').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.selectedPagoCitaId = Number(btn.dataset.id);
      state.selectedPagoSugerido = Number(btn.dataset.total || 0);
      state.navigate('pagos');
    });
  });
}

async function renderRegistro(container, state) {
  const cats = state.catalogs;

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Alta rápida de dueños y mascotas</h2>
    </div>

    <div class="grid-2">
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('users')} Nuevo dueño</h3>
        </div>
        <form id="form-new-dueno">
          <div class="form-grid">
            <div class="form-group">
              <label for="d-nombre">Nombre</label>
              <input id="d-nombre" class="input" required />
            </div>
            <div class="form-group">
              <label for="d-apellido">Apellido</label>
              <input id="d-apellido" class="input" required />
            </div>
            <div class="form-group">
              <label for="d-telefono">Teléfono</label>
              <input id="d-telefono" class="input" required />
            </div>
            <div class="form-group">
              <label for="d-email">Correo (opcional)</label>
              <input id="d-email" class="input" type="email" />
            </div>
          </div>
          <button id="btn-save-dueno" type="submit" class="btn btn-primary" style="margin-top:12px;">
            Registrar dueño
          </button>
        </form>
      </div>

      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('plus')} Nueva mascota</h3>
        </div>
        <form id="form-new-mascota">
          <div class="form-grid">
            <div class="form-group form-full">
              <label for="m-dueno">Dueño</label>
              <select id="m-dueno" required>
                <option value="">Seleccionar dueño...</option>
                ${cats.duenos.map(d => `<option value="${d.id}">${escapeHtml(d.nombreCompleto)} (${escapeHtml(d.telefono)})</option>`).join('')}
              </select>
            </div>
            <div class="form-group">
              <label for="m-nombre">Nombre de la mascota</label>
              <input id="m-nombre" class="input" required />
            </div>
            <div class="form-group">
              <label for="m-raza">Especie y raza</label>
              <select id="m-raza" required>
                <option value="">Seleccionar raza...</option>
                ${cats.razas.map(r => `<option value="${r.id}">${escapeHtml(r.especieNombre)} — ${escapeHtml(r.nombre)}</option>`).join('')}
              </select>
            </div>
            <div class="form-group">
              <label for="m-sexo">Sexo</label>
              <select id="m-sexo" required>
                <option value="Macho">Macho</option>
                <option value="Hembra">Hembra</option>
              </select>
            </div>
            <div class="form-group">
              <label for="m-fecha">Fecha nacimiento (opcional)</label>
              <input id="m-fecha" class="input" type="date" />
            </div>
          </div>
          <button id="btn-save-mascota" type="submit" class="btn btn-primary" style="margin-top:12px;">
            Registrar mascota
          </button>
        </form>
      </div>
    </div>

    <div class="card" style="margin-top:16px;">
      <div class="card-header">
        <h3 class="card-title">Mascotas registradas (${cats.mascotas.length})</h3>
      </div>
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Mascota</th>
              <th>Especie / Raza</th>
              <th>Sexo</th>
              <th>Dueño</th>
              <th>Teléfono</th>
            </tr>
          </thead>
          <tbody>
            ${cats.mascotas.map(m => `
              <tr>
                <td><strong>${escapeHtml(m.nombre)}</strong></td>
                <td>${escapeHtml(m.especieNombre)} · ${escapeHtml(m.razaNombre)}</td>
                <td>${escapeHtml(m.sexo)}</td>
                <td>${escapeHtml(m.duenoNombre)}</td>
                <td>${escapeHtml(m.duenoTelefono)}</td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    </div>
  `;

  container.querySelector('#form-new-dueno').addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-save-dueno');
    await withLock(btn, async () => {
      try {
        await api.post('/api/reception/duenos', {
          nombre: container.querySelector('#d-nombre').value.trim(),
          apellido: container.querySelector('#d-apellido').value.trim(),
          telefono: container.querySelector('#d-telefono').value.trim(),
          email: container.querySelector('#d-email').value.trim() || null
        });
        toast('Dueño registrado correctamente.');
        state.catalogs = await api.get('/api/reception/catalogs');
        await renderRegistro(container, state);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });

  container.querySelector('#form-new-mascota').addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-save-mascota');
    await withLock(btn, async () => {
      try {
        const fechaVal = container.querySelector('#m-fecha').value;
        await api.post('/api/reception/mascotas', {
          duenoId: Number(container.querySelector('#m-dueno').value),
          razaId: Number(container.querySelector('#m-raza').value),
          nombre: container.querySelector('#m-nombre').value.trim(),
          sexo: container.querySelector('#m-sexo').value,
          fechaNacimiento: fechaVal || null
        });
        toast('Mascota registrada correctamente.');
        state.catalogs = await api.get('/api/reception/catalogs');
        await renderRegistro(container, state);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}

async function renderPagos(container, state) {
  const [citas, pagos] = await Promise.all([
    api.get('/api/reception/agenda?todas=true'),
    api.get('/api/reception/pagos')
  ]);

  const cobrables = citas.filter(c => c.estado !== 'Cancelada');
  const defaultCita = state.selectedPagoCitaId || '';
  const defaultMonto = state.selectedPagoSugerido > 0 ? state.selectedPagoSugerido : '';

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Registro de pagos</h2>
    </div>

    <div class="grid-2">
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('creditCard')} Registrar cobro</h3>
        </div>
        <form id="form-pago">
          <div class="form-group">
            <label for="pago-cita">Cita</label>
            <select id="pago-cita" required>
              <option value="">Seleccionar cita...</option>
              ${cobrables.map(c => `
                <option value="${c.id}" data-total="${c.totalServicios}" ${Number(defaultCita) === c.id ? 'selected' : ''}>
                  #${c.id} · ${escapeHtml(c.mascotaNombre)} (${escapeHtml(c.duenoNombre)}) — ${escapeHtml(c.estado)}
                </option>
              `).join('')}
            </select>
          </div>
          <div class="form-grid">
            <div class="form-group">
              <label for="pago-monto">Monto total (MXN)</label>
              <input id="pago-monto" class="input" type="number" step="0.01" min="1" required value="${defaultMonto}" />
            </div>
            <div class="form-group">
              <label for="pago-metodo">Método de pago</label>
              <select id="pago-metodo" required>
                <option value="Efectivo">Efectivo</option>
                <option value="Tarjeta">Tarjeta</option>
                <option value="Transferencia">Transferencia</option>
              </select>
            </div>
          </div>
          <button id="btn-save-pago" type="submit" class="btn btn-primary" style="margin-top:12px;">
            Registrar pago
          </button>
        </form>
      </div>

      <div class="card">
        <div class="card-header">
          <h3 class="card-title">Pagos recientes</h3>
        </div>
        ${pagos.length === 0 ? `<div class="empty-state">Sin pagos registrados.</div>` : `
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Cita</th>
                  <th>Monto</th>
                  <th>Método</th>
                  <th>Fecha</th>
                </tr>
              </thead>
              <tbody>
                ${pagos.map(p => `
                  <tr>
                    <td>#${p.citaId}</td>
                    <td><strong>${formatCurrency(p.montoTotal)}</strong></td>
                    <td>${escapeHtml(p.metodoPago)}</td>
                    <td class="cell-sub">${escapeHtml(formatDateTime(p.fechaHora))}</td>
                  </tr>
                `).join('')}
              </tbody>
            </table>
          </div>
        `}
      </div>
    </div>
  `;

  const citaSelect = container.querySelector('#pago-cita');
  const montoInput = container.querySelector('#pago-monto');
  citaSelect.addEventListener('change', () => {
    const opt = citaSelect.options[citaSelect.selectedIndex];
    const total = Number(opt?.dataset?.total || 0);
    if (total > 0) montoInput.value = total;
  });

  container.querySelector('#form-pago').addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-save-pago');
    await withLock(btn, async () => {
      try {
        await api.post('/api/reception/pagos', {
          citaId: Number(citaSelect.value),
          montoTotal: Number(montoInput.value),
          metodoPago: container.querySelector('#pago-metodo').value
        });
        state.selectedPagoCitaId = null;
        state.selectedPagoSugerido = 0;
        toast('Pago registrado correctamente.');
        await renderPagos(container, state);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}
