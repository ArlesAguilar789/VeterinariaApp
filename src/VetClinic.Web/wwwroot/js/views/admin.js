import { api } from '../api.js';
import { icon } from '../icons.js';
import { confirmModal, escapeHtml, formatCurrency, formatDateTime, statusBadge, toast, withLock } from '../ui.js';

export function getAdminNav() {
  return [
    { id: 'monitor', label: 'Monitor de Conexión', icon: 'activity' },
    { id: 'acceso', label: 'Control de Acceso y Sesiones', icon: 'shield' },
    { id: 'catalogos', label: 'Catálogos y Tablas', icon: 'layers' },
    { id: 'consultas', label: 'Consultas', icon: 'search' },
    { id: 'auditoria', label: 'Auditoría', icon: 'fileText' },
    { id: 'migracion', label: 'Migración SQL -> NoSQL', icon: 'arrowRightLeft' },
    { id: 'respaldo', label: 'Respaldo (Backup)', icon: 'archive' }
  ];
}

let monitorInterval = null;
let monitorInFlight = false;

export function stopMonitorPolling() {
  if (monitorInterval) {
    clearInterval(monitorInterval);
    monitorInterval = null;
  }
  monitorInFlight = false;
}

export async function renderAdminSection(container, section, state) {
  if (section !== 'monitor') {
    stopMonitorPolling();
  }

  switch (section) {
    case 'monitor':
      await renderMonitor(container);
      break;
    case 'acceso':
      await renderAcceso(container, state);
      break;
    case 'catalogos':
      await renderCatalogos(container, state, true);
      break;
    case 'auditoria':
      await renderAuditoria(container, state);
      break;
    case 'migracion':
      await renderMigracion(container);
      break;
    case 'respaldo':
      await renderRespaldo(container);
      break;
    default:
      await renderMonitor(container);
  }
}

function updateMonitorDom(data) {
  const setHtml = (id, html) => {
    const el = document.getElementById(id);
    if (el) el.innerHTML = html;
  };
  const setText = (id, text) => {
    const el = document.getElementById(id);
    if (el) el.textContent = text;
  };

  setHtml('pg-status-badge', statusBadge(data.postgres.status));
  setText('pg-latency', `${data.postgres.latencyMs} ms`);
  setText('pg-message', data.postgres.connected ? 'Operativo' : 'Inactivo');

  setHtml('mongo-status-badge', statusBadge(data.mongo.status));
  setText('mongo-latency', `${data.mongo.latencyMs} ms`);
  setText('mongo-message', data.mongo.connected ? 'Operativo' : 'Inactivo');

  setText('m-citas', String(data.citasHoy));
  setText('m-usuarios', String(data.usuariosActivos));
  setText('m-sesiones-sub', `Sesiones activas: ${data.sesionesActivas}`);
  setText('m-sql', String(data.registrosSql));
  setText('m-nosql', String(data.documentosNoSql));
  setText('m-pendientes', `Pendientes de migrar: ${data.pendientesMigrar}`);

  const banner = document.getElementById('monitor-contingency-banner');
  const bannerText = document.getElementById('monitor-contingency-text');
  const contingencyMsg = getMonitorContingencyMessage(data);
  if (banner) {
    banner.style.display = contingencyMsg ? 'flex' : 'none';
    if (bannerText && contingencyMsg) {
      bannerText.textContent = contingencyMsg;
    }
  }
}

function getMonitorContingencyMessage(data) {
  if (!data.postgres.connected && !data.mongo.connected) {
    return 'Contingencia crítica: PostgreSQL y MongoDB Atlas no responden en este momento.';
  }
  if (!data.postgres.connected) {
    return 'Modo contingencia activo: PostgreSQL no responde. Autenticación, sesiones, auditoría, catálogos MongoDB, consultas y respaldos parciales siguen operativos en MongoDB Atlas.';
  }
  if (!data.mongo.connected) {
    return 'Modo contingencia activo: MongoDB Atlas no responde. Agenda, atención médica, catálogos SQL, consultas SQL y respaldos parciales continúan operativos en PostgreSQL.';
  }
  return '';
}

async function renderMonitor(container) {
  stopMonitorPolling();
  const data = await api.get('/api/admin/monitor');
  const contingencyMsg = getMonitorContingencyMessage(data);

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Monitor de conexión e infraestructura</h2>
      <span class="badge badge-green">${icon('activity')} Tiempo real</span>
    </div>

    <div id="monitor-contingency-banner" class="alert alert-amber" style="display:${contingencyMsg ? 'flex' : 'none'};">
      ${icon('alertTriangle')} <span id="monitor-contingency-text">${escapeHtml(contingencyMsg)}</span>
    </div>

    <div id="monitor-live-grid" class="grid-2" style="margin-bottom:16px;">
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('database')} Supabase PostgreSQL</h3>
          <span id="pg-status-badge">${statusBadge(data.postgres.status)}</span>
        </div>
        <div>
          <div id="pg-latency" class="metric-value">${data.postgres.latencyMs} ms</div>
          <div id="pg-message" class="metric-sub">${data.postgres.connected ? 'Operativo' : 'Inactivo'}</div>
        </div>
      </div>

      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('database')} MongoDB Atlas</h3>
          <span id="mongo-status-badge">${statusBadge(data.mongo.status)}</span>
        </div>
        <div>
          <div id="mongo-latency" class="metric-value">${data.mongo.latencyMs} ms</div>
          <div id="mongo-message" class="metric-sub">${data.mongo.connected ? 'Operativo' : 'Inactivo'}</div>
        </div>
      </div>
    </div>

    <div class="grid-4">
      <div class="metric-card">
        <div class="metric-label">Citas hoy ${icon('calendar')}</div>
        <div id="m-citas" class="metric-value">${data.citasHoy}</div>
      </div>
      <div class="metric-card">
        <div class="metric-label">Usuarios activos ${icon('users')}</div>
        <div id="m-usuarios" class="metric-value">${data.usuariosActivos}</div>
        <div id="m-sesiones-sub" class="metric-sub">Sesiones activas: ${data.sesionesActivas}</div>
      </div>
      <div class="metric-card">
        <div class="metric-label">Registros SQL ${icon('database')}</div>
        <div id="m-sql" class="metric-value">${data.registrosSql}</div>
      </div>
      <div class="metric-card">
        <div class="metric-label">Documentos NoSQL ${icon('fileText')}</div>
        <div id="m-nosql" class="metric-value">${data.documentosNoSql}</div>
        <div id="m-pendientes" class="metric-sub">Pendientes de migrar: ${data.pendientesMigrar}</div>
      </div>
    </div>
  `;

  monitorInterval = setInterval(async () => {
    if (!document.getElementById('monitor-live-grid')) {
      stopMonitorPolling();
      return;
    }
    if (monitorInFlight) return;
    monitorInFlight = true;
    try {
      const fresh = await api.get('/api/admin/monitor');
      if (document.getElementById('monitor-live-grid')) {
        updateMonitorDom(fresh);
      }
    } catch {
      // Si la sesión expiró, api.js invoca el handler de cierre automáticamente.
    } finally {
      monitorInFlight = false;
    }
  }, 3000);
}

async function renderAcceso(container, state) {
  const tab = state.adminAccessTab || 'personal';
  const [staff, vets, sessions] = await Promise.all([
    api.get('/api/admin/staff'),
    api.get('/api/admin/veterinarios'),
    api.get('/api/admin/sessions')
  ]);

  const editing = state.editingStaff || null;

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Control de acceso y sesiones</h2>
    </div>

    <div class="tabs">
      <button class="tab-btn ${tab === 'personal' ? 'active' : ''}" data-tab="personal">Personal (${staff.length})</button>
      <button class="tab-btn ${tab === 'sesiones' ? 'active' : ''}" data-tab="sesiones">Sesiones activas (${sessions.length})</button>
    </div>

    ${tab === 'personal' ? `
      <div class="card" style="margin-bottom:16px;">
        <div class="card-header">
          <h3 class="card-title">${icon('userPlus')} ${editing ? `Editar usuario #${editing.id}` : 'Nuevo usuario interno'}</h3>
        </div>
        <form id="form-staff" class="form-grid">
          <div class="form-group">
            <label for="st-email">Correo electrónico</label>
            <input id="st-email" class="input" type="email" required value="${escapeHtml(editing?.email || '')}" />
          </div>
          <div class="form-group">
            <label for="st-pass">${editing ? 'Nueva contraseña (opcional)' : 'Contraseña'}</label>
            <input id="st-pass" class="input" type="password" ${editing ? '' : 'required'} minlength="8" placeholder="8+ con mayúscula, minúscula, número y símbolo" />
          </div>
          <div class="form-group">
            <label for="st-rol">Rol</label>
            <select id="st-rol" required>
              <option value="Recepcionista" ${editing?.rol === 'Recepcionista' ? 'selected' : ''}>Recepcionista</option>
              <option value="Doctor" ${editing?.rol === 'Doctor' ? 'selected' : ''}>Doctor</option>
              <option value="Admin" ${editing?.rol === 'Admin' ? 'selected' : ''}>Admin</option>
            </select>
          </div>
          <div class="form-group">
            <label for="st-vet">Veterinario asignado (solo Doctor)</label>
            <select id="st-vet">
              <option value="">No aplica</option>
              ${vets.map(v => `<option value="${v.id}" ${editing?.veterinarioId === v.id ? 'selected' : ''}>${escapeHtml(v.nombreCompleto)} (${escapeHtml(v.cedula)})</option>`).join('')}
            </select>
          </div>
          ${editing ? `
            <div class="form-group">
              <label style="display:flex;align-items:center;gap:8px;cursor:pointer;">
                <input id="st-activo" type="checkbox" ${editing.activo ? 'checked' : ''} />
                <span>Usuario activo</span>
              </label>
            </div>
          ` : ''}
          <div class="form-full actions-row" style="justify-content:flex-end;">
            ${editing ? `<button type="button" id="btn-cancel-edit" class="btn">Cancelar edición</button>` : ''}
            <button type="submit" id="btn-save-staff" class="btn btn-primary">${editing ? 'Actualizar usuario' : 'Crear usuario'}</button>
          </div>
        </form>
      </div>

      <div class="card">
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Usuario</th>
                <th>Rol</th>
                <th>Veterinario</th>
                <th>Estado</th>
                <th>Acciones</th>
              </tr>
            </thead>
            <tbody>
              ${staff.map(u => `
                <tr>
                  <td><strong>${escapeHtml(u.email)}</strong></td>
                  <td>${escapeHtml(u.rol)}</td>
                  <td class="cell-sub">${escapeHtml(u.veterinarioNombre || '—')}</td>
                  <td>${statusBadge(u.activo ? 'Activo' : 'Inactivo')}</td>
                  <td>
                    <div class="actions-row">
                      <button class="btn btn-sm js-edit-staff" data-id="${u.id}">${icon('edit')} Editar</button>
                      ${u.activo && u.id !== state.session.userId ? `
                        <button class="btn btn-sm btn-danger js-deactivate-staff" data-id="${u.id}" data-email="${escapeHtml(u.email)}">
                          Desactivar
                        </button>
                      ` : ''}
                    </div>
                  </td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      </div>
    ` : `
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">Sesiones activas en plataforma</h3>
          <button id="btn-refresh-sessions" class="btn btn-sm">${icon('refresh')} Actualizar</button>
        </div>
        ${sessions.length === 0 ? `<div class="empty-state">No hay sesiones activas registradas.</div>` : `
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Usuario</th>
                  <th>Rol</th>
                  <th>Inicio de sesión</th>
                  <th>Última actividad</th>
                  <th>Acción</th>
                </tr>
              </thead>
              <tbody>
                ${sessions.map(s => `
                  <tr>
                    <td>
                      <strong>${escapeHtml(s.email)}</strong>
                      ${s.id === state.session.sessionId ? '<div class="cell-sub">Sesión actual</div>' : ''}
                    </td>
                    <td>${escapeHtml(s.rol)}</td>
                    <td class="cell-sub">${escapeHtml(formatDateTime(s.inicioSesion))}</td>
                    <td class="cell-sub">${escapeHtml(formatDateTime(s.ultimaActividad))}</td>
                    <td>
                      ${s.id === state.session.sessionId
                        ? '<span class="cell-sub">—</span>'
                        : `<button class="btn btn-sm btn-danger js-force-logout" data-id="${s.id}" data-email="${escapeHtml(s.email)}">
                             Forzar cierre de sesión
                           </button>`}
                    </td>
                  </tr>
                `).join('')}
              </tbody>
            </table>
          </div>
        `}
      </div>
    `}
  `;

  container.querySelectorAll('.tab-btn').forEach((btn) => {
    btn.addEventListener('click', async () => {
      state.adminAccessTab = btn.dataset.tab;
      await renderAcceso(container, state);
    });
  });

  if (tab === 'personal') {
    const rolSelect = container.querySelector('#st-rol');
    const vetSelect = container.querySelector('#st-vet');
    const syncVetState = () => {
      vetSelect.disabled = rolSelect.value !== 'Doctor';
      if (rolSelect.value !== 'Doctor') vetSelect.value = '';
    };
    syncVetState();
    rolSelect.addEventListener('change', syncVetState);

    container.querySelector('#btn-cancel-edit')?.addEventListener('click', async () => {
      state.editingStaff = null;
      await renderAcceso(container, state);
    });

    container.querySelector('#form-staff').addEventListener('submit', async (e) => {
      e.preventDefault();
      const btn = container.querySelector('#btn-save-staff');
      await withLock(btn, async () => {
        try {
          const payload = {
            email: container.querySelector('#st-email').value.trim(),
            password: container.querySelector('#st-pass').value || null,
            rol: rolSelect.value,
            veterinarioId: vetSelect.value ? Number(vetSelect.value) : null
          };
          if (editing) {
            payload.activo = container.querySelector('#st-activo').checked;
            await api.put(`/api/admin/staff/${editing.id}`, payload);
            state.editingStaff = null;
            toast('Usuario actualizado.');
          } else {
            await api.post('/api/admin/staff', payload);
            toast('Usuario creado.');
          }
          await renderAcceso(container, state);
        } catch (err) {
          toast(err.message, 'error');
        }
      });
    });

    container.querySelectorAll('.js-edit-staff').forEach((btn) => {
      btn.addEventListener('click', async () => {
        state.editingStaff = staff.find(u => u.id === Number(btn.dataset.id)) || null;
        await renderAcceso(container, state);
      });
    });

    container.querySelectorAll('.js-deactivate-staff').forEach((btn) => {
      btn.addEventListener('click', async () => {
        const confirmed = await confirmModal({
          title: 'Confirmar baja lógica',
          message: `Se desactivará el acceso de ${btn.dataset.email} y se cerrarán sus sesiones activas.`,
          confirmText: 'Desactivar usuario',
          danger: true
        });
        if (!confirmed) return;

        await withLock(btn, async () => {
          try {
            await api.post(`/api/admin/staff/${btn.dataset.id}/deactivate`);
            toast('Usuario desactivado.');
            await renderAcceso(container, state);
          } catch (err) {
            toast(err.message, 'error');
          }
        });
      });
    });
  } else {
    container.querySelector('#btn-refresh-sessions')?.addEventListener('click', async (e) => {
      await withLock(e.currentTarget, () => renderAcceso(container, state));
    });

    container.querySelectorAll('.js-force-logout').forEach((btn) => {
      btn.addEventListener('click', async () => {
        const confirmed = await confirmModal({
          title: 'Forzar cierre de sesión',
          message: `Se cerrará de inmediato la sesión activa de ${btn.dataset.email}.`,
          confirmText: 'Forzar cierre',
          danger: true
        });
        if (!confirmed) return;

        await withLock(btn, async () => {
          try {
            await api.post(`/api/admin/sessions/${btn.dataset.id}/force-logout`);
            toast('Sesión finalizada.');
            await renderAcceso(container, state);
          } catch (err) {
            toast(err.message, 'error');
          }
        });
      });
    });
  }
}

async function renderAuditoria(container, state) {
  const f = state.auditFilter || { fechaDesde: '', fechaHasta: '', usuarioId: '', baseDatos: '' };
  const params = new URLSearchParams();
  if (f.fechaDesde) params.set('fechaDesde', f.fechaDesde);
  if (f.fechaHasta) params.set('fechaHasta', f.fechaHasta);
  if (f.usuarioId) params.set('usuarioId', f.usuarioId);
  if (f.baseDatos) params.set('baseDatos', f.baseDatos);

  const [records, staff] = await Promise.all([
    api.get(`/api/admin/audit?${params.toString()}`),
    api.get('/api/admin/staff')
  ]);

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Auditoría del sistema</h2>
      <button id="btn-export-csv" class="btn btn-primary btn-mobile-full">
        ${icon('download')} Exportar CSV
      </button>
    </div>

    <div class="card">
      <div class="filters-bar">
        <div class="filter-field">
          <label for="aud-desde">Desde</label>
          <input id="aud-desde" class="input" type="date" value="${escapeHtml(f.fechaDesde)}" />
        </div>
        <div class="filter-field">
          <label for="aud-hasta">Hasta</label>
          <input id="aud-hasta" class="input" type="date" value="${escapeHtml(f.fechaHasta)}" />
        </div>
        <div class="filter-field">
          <label for="aud-user">Usuario</label>
          <select id="aud-user">
            <option value="">Todos</option>
            ${staff.map(u => `<option value="${u.id}" ${String(u.id) === String(f.usuarioId) ? 'selected' : ''}>${escapeHtml(u.email)}</option>`).join('')}
          </select>
        </div>
        <div class="filter-field">
          <label for="aud-db">Base de datos</label>
          <select id="aud-db">
            <option value="">Todas</option>
            <option value="PostgreSQL" ${f.baseDatos === 'PostgreSQL' ? 'selected' : ''}>PostgreSQL</option>
            <option value="MongoDB" ${f.baseDatos === 'MongoDB' ? 'selected' : ''}>MongoDB</option>
            <option value="Sistema" ${f.baseDatos === 'Sistema' ? 'selected' : ''}>Sistema</option>
          </select>
        </div>
        <button id="btn-filter-audit" class="btn">Filtrar</button>
      </div>

      ${records.length === 0 ? `<div class="empty-state">Sin eventos registrados con los filtros aplicados.</div>` : `
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Fecha</th>
                <th>Usuario</th>
                <th>Base</th>
                <th>Acción</th>
                <th>Detalle</th>
              </tr>
            </thead>
            <tbody>
              ${records.map(r => `
                <tr>
                  <td class="cell-sub">${escapeHtml(formatDateTime(r.fechaHora))}</td>
                  <td>
                    <div>${escapeHtml(r.usuarioEmail || 'Sistema')}</div>
                    <div class="cell-sub">${escapeHtml(r.rol || '—')}</div>
                  </td>
                  <td><span class="badge badge-neutral">${escapeHtml(r.baseDatos)}</span></td>
                  <td><strong>${escapeHtml(r.accion)}</strong></td>
                  <td>${escapeHtml(r.detalle)}</td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      `}
    </div>
  `;

  const applyFilters = async () => {
    state.auditFilter = {
      fechaDesde: container.querySelector('#aud-desde').value,
      fechaHasta: container.querySelector('#aud-hasta').value,
      usuarioId: container.querySelector('#aud-user').value,
      baseDatos: container.querySelector('#aud-db').value
    };
    await renderAuditoria(container, state);
  };

  container.querySelector('#btn-filter-audit').addEventListener('click', async (e) => {
    await withLock(e.currentTarget, applyFilters);
  });

  container.querySelector('#btn-export-csv').addEventListener('click', async (e) => {
    await withLock(e.currentTarget, async () => {
      try {
        await api.download(`/api/admin/audit/csv?${params.toString()}`, 'GET', 'auditoria.csv');
        toast('CSV exportado.');
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}

async function renderMigracion(container) {
  let pending = [];
  let unavailableReason = '';
  try {
    pending = await api.get('/api/admin/migrations/pending');
  } catch (err) {
    unavailableReason = err.message || 'No fue posible consultar las citas pendientes.';
  }

  if (unavailableReason) {
    container.innerHTML = `
      <div class="page-head">
        <h2 class="page-title">Citas pendientes de migrar</h2>
        <button id="btn-refresh-mig" class="btn">${icon('refresh')} Actualizar</button>
      </div>
      <div class="alert alert-amber">
        ${icon('alertTriangle')} <span>La migración SQL → NoSQL requiere ambas bases activas. ${escapeHtml(unavailableReason)}</span>
      </div>
    `;
    container.querySelector('#btn-refresh-mig').addEventListener('click', async (e) => {
      await withLock(e.currentTarget, () => renderMigracion(container));
    });
    return;
  }

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Citas pendientes de migrar</h2>
      <button id="btn-refresh-mig" class="btn">${icon('refresh')} Actualizar</button>
    </div>

    <div class="card">
      ${pending.length === 0 ? `<div class="empty-state">No existen citas finalizadas pendientes de migrar a MongoDB Atlas.</div>` : `
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Cita</th>
                <th>Mascota y Dueño</th>
                <th>Veterinario</th>
                <th>Diagnóstico</th>
                <th>Datos</th>
                <th>Acción</th>
              </tr>
            </thead>
            <tbody>
              ${pending.map(p => `
                <tr>
                  <td>
                    <strong>#${p.citaId}</strong>
                    <div class="cell-sub">${escapeHtml(formatDateTime(p.fechaHora))}</div>
                  </td>
                  <td>
                    <div><strong>${escapeHtml(p.mascotaNombre)}</strong> (${escapeHtml(p.especieRaza)})</div>
                    <div class="cell-sub">${escapeHtml(p.duenoNombre)}</div>
                  </td>
                  <td>${escapeHtml(p.veterinarioNombre)}</td>
                  <td>${escapeHtml(p.diagnostico || p.motivo)}</td>
                  <td class="cell-sub">${p.totalRecetas} receta(s) · ${p.totalServicios} servicio(s)</td>
                  <td>
                    <button class="btn btn-sm btn-primary js-migrate-cita" data-id="${p.citaId}">
                      ${icon('arrowRightLeft')} Migrar a MongoDB
                    </button>
                  </td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      `}
    </div>
  `;

  container.querySelector('#btn-refresh-mig').addEventListener('click', async (e) => {
    await withLock(e.currentTarget, () => renderMigracion(container));
  });

  container.querySelectorAll('.js-migrate-cita').forEach((btn) => {
    btn.addEventListener('click', async () => {
      const citaId = btn.dataset.id;
      const confirmed = await confirmModal({
        title: 'Confirmar migración SQL -> NoSQL',
        message: `Se ensamblará el expediente clínico de la cita #${citaId}, se insertará en MongoDB Atlas (expedientes_clinicos) y se marcará como migrada en PostgreSQL.`,
        confirmText: 'Migrar a MongoDB'
      });
      if (!confirmed) return;

      await withLock(btn, async () => {
        try {
          const res = await api.post(`/api/admin/migrations/${citaId}`);
          toast(res.mensaje);
          await renderMigracion(container);
        } catch (err) {
          toast(err.message, 'error');
        }
      });
    });
  });
}

async function renderRespaldo(container) {
  const history = await api.get('/api/admin/backups');

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Respaldo híbrido de bases de datos</h2>
      <div class="actions-row">
        <button id="btn-restore-backup" class="btn btn-mobile-full">
          ${icon('upload')} Restaurar Backup
        </button>
        <button id="btn-gen-backup" class="btn btn-primary btn-mobile-full">
          ${icon('download')} Generar Backup
        </button>
      </div>
      <input type="file" id="input-restore-backup" accept=".zip,application/zip" hidden>
    </div>

    <div class="alert alert-amber" style="margin-bottom:16px;">
      ${icon('database')} <span>Si alguna base de datos se encuentra fuera de línea, el respaldo .zip se generará automáticamente con la base que permanezca operativa.</span>
    </div>

    <div class="card">
      <div class="card-header">
        <h3 class="card-title">${icon('archive')} Historial de respaldos</h3>
      </div>

      ${history.length === 0 ? `<div class="empty-state">Aún no se han generado respaldos.</div>` : `
        <div class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Archivo</th>
                <th>Generado por</th>
                <th>Fecha</th>
                <th>Alcance</th>
              </tr>
            </thead>
            <tbody>
              ${history.map(b => `
                <tr>
                  <td><strong>${escapeHtml(b.archivoNombre)}</strong></td>
                  <td>${escapeHtml(b.usuarioEmail)}</td>
                  <td class="cell-sub">${escapeHtml(formatDateTime(b.fechaHora))}</td>
                  <td>
                    ${b.incluyeSql ? '<span class="badge badge-neutral">PostgreSQL</span>' : ''}
                    ${b.incluyeNosql ? '<span class="badge badge-neutral">MongoDB</span>' : ''}
                  </td>
                </tr>
              `).join('')}
            </tbody>
          </table>
        </div>
      `}
    </div>
  `;

  container.querySelector('#btn-gen-backup').addEventListener('click', async (e) => {
    await withLock(e.currentTarget, async () => {
      try {
        await api.download('/api/admin/backups/generate', 'POST', 'vetclinic-backup.zip');
        toast('Respaldo generado y descargado.');
        await renderRespaldo(container);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });

  const restoreBtn = container.querySelector('#btn-restore-backup');
  const restoreInput = container.querySelector('#input-restore-backup');
  restoreBtn.addEventListener('click', () => restoreInput.click());
  restoreInput.addEventListener('change', async () => {
    const file = restoreInput.files?.[0];
    restoreInput.value = '';
    if (!file) return;

    const confirmed = await confirmModal({
      title: 'Restaurar respaldo',
      message: `Se reemplazarán los catálogos, citas, recetas, pagos y expedientes MongoDB con el contenido de "${file.name}". Los usuarios, sesiones y la auditoría se conservan. Esta acción no se puede deshacer. ¿Desea continuar?`,
      confirmText: 'Sí, restaurar',
      danger: true
    });
    if (!confirmed) return;

    const confirmedAgain = await confirmModal({
      title: 'Confirmación final',
      message: 'Recomendación: genere un backup actual antes de restaurar. ¿Confirma que desea restaurar ahora?',
      confirmText: 'Restaurar ahora',
      danger: true
    });
    if (!confirmedAgain) return;

    await withLock(restoreBtn, async () => {
      try {
        const fd = new FormData();
        fd.append('archivo', file);
        const r = await api.upload('/api/admin/backups/restore', fd);
        const partes = [];
        if (r.postgresRestaurado) partes.push(`PostgreSQL: ${r.filasSql} filas`);
        if (r.mongoRestaurado) partes.push(`MongoDB: ${r.expedientesMongo} expedientes`);
        let msg = `Respaldo restaurado (${partes.join(' · ')}).`;
        if (r.usuariosRecreados > 0) {
          msg += ` ${r.usuariosRecreados} usuario(s) se recrearon desactivados: reactívelos asignando nueva contraseña.`;
        }
        toast(msg);
        await renderRespaldo(container);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}

async function renderCatalogos(container, state, forceReload = false) {
  const search = (state.catalogSearch || '').trim();
  const q = search.toLowerCase();
  if (forceReload || !state.adminCatalogSnapshot) {
    state.adminCatalogSnapshot = await api.get('/api/admin/catalogs');
  }
  const data = state.adminCatalogSnapshot;
  const pgOk = data.postgresAvailable !== false;
  const mongoOk = data.mongoAvailable !== false;

  if (!state.adminCatalogTabPicked) {
    if (!pgOk && mongoOk) {
      state.adminCatalogTab = 'expedientes';
    } else if (pgOk && !mongoOk && state.adminCatalogTab === 'expedientes') {
      state.adminCatalogTab = 'medicamentos';
    }
  }
  const tab = state.adminCatalogTab || ((!pgOk && mongoOk) ? 'expedientes' : 'medicamentos');

  const isMongo = tab === 'expedientes';
  const engineBadge = isMongo
    ? '<span class="badge badge-green">MongoDB</span>'
    : '<span class="badge badge-blue">PostgreSQL</span>';

  const canCreate = pgOk && ['medicamentos', 'servicios', 'taxonomia'].includes(tab);
  const editing = state.catalogEditing || null;
  const showForm = Boolean(state.catalogShowForm || editing);

  let contingencyBanner = '';
  if (!pgOk && !mongoOk) {
    contingencyBanner = `
      <div class="alert alert-amber" style="margin-bottom:16px;">
        ${icon('alertTriangle')} <span>PostgreSQL y MongoDB Atlas no responden en este momento.</span>
      </div>`;
  } else if (!pgOk) {
    contingencyBanner = `
      <div class="alert alert-amber" style="margin-bottom:16px;">
        ${icon('alertTriangle')} <span>Modo contingencia: PostgreSQL no está disponible. Los catálogos SQL no pueden consultarse ni modificarse, pero los expedientes en MongoDB Atlas siguen activos.</span>
      </div>`;
  } else if (!mongoOk) {
    contingencyBanner = `
      <div class="alert alert-amber" style="margin-bottom:16px;">
        ${icon('alertTriangle')} <span>Modo contingencia: MongoDB Atlas no está disponible. Los expedientes NoSQL no pueden consultarse temporalmente, pero los catálogos SQL siguen activos.</span>
      </div>`;
  }

  const filterLists = (queryStr) => {
    const lq = (queryStr || '').trim().toLowerCase();
    return {
      meds: data.medicamentos.filter(m =>
        !lq || m.nombre.toLowerCase().includes(lq) || m.presentacion.toLowerCase().includes(lq)),
      srvs: data.servicios.filter(s =>
        !lq || s.nombre.toLowerCase().includes(lq)),
      vets: data.veterinarios.filter(v =>
        !lq || v.nombreCompleto.toLowerCase().includes(lq) || v.cedula.toLowerCase().includes(lq)),
      razas: data.razas.filter(r =>
        !lq || r.nombre.toLowerCase().includes(lq) || r.especieNombre.toLowerCase().includes(lq)),
      mascotas: data.mascotas.filter(m =>
        !lq || m.nombre.toLowerCase().includes(lq) || m.duenoNombre.toLowerCase().includes(lq) || m.especieNombre.toLowerCase().includes(lq)),
      expedientes: data.expedientes.filter(e =>
        !lq ||
        (e.mascota?.nombre || '').toLowerCase().includes(lq) ||
        (e.dueno?.nombreCompleto || '').toLowerCase().includes(lq) ||
        (e.veterinario?.nombreCompleto || '').toLowerCase().includes(lq) ||
        (e.diagnostico || '').toLowerCase().includes(lq))
    };
  };

  let filtered = filterLists(search);
  const countForTab = (lists) => ({
    medicamentos: lists.meds.length,
    servicios: lists.srvs.length,
    veterinarios: lists.vets.length,
    taxonomia: lists.razas.length,
    pacientes: lists.mascotas.length,
    expedientes: lists.expedientes.length
  })[tab];

  container.innerHTML = `
    <div class="page-head">
      <div class="actions-row">
        <h2 class="page-title">Catálogos y tablas</h2>
        <span id="cat-count-badge" class="badge badge-neutral">${countForTab(filtered)}</span>
        ${engineBadge}
      </div>
      <div class="actions-row">
        <div style="position:relative;flex:1 1 200px;min-width:0;max-width:100%;">
          <input id="cat-search" class="input" type="search" placeholder="Buscar registro..." value="${escapeHtml(search)}" />
        </div>
        ${canCreate ? `
          <button id="btn-cat-new" class="btn btn-primary">
            ${icon('plus')} Nuevo
          </button>
        ` : ''}
        <button id="btn-cat-refresh" class="btn" title="Actualizar">${icon('refresh')}</button>
      </div>
    </div>

    ${contingencyBanner}

    <div class="tabs">
      <button class="tab-btn ${tab === 'medicamentos' ? 'active' : ''}" data-tab="medicamentos">Medicamentos (${data.medicamentos.length})</button>
      <button class="tab-btn ${tab === 'servicios' ? 'active' : ''}" data-tab="servicios">Servicios (${data.servicios.length})</button>
      <button class="tab-btn ${tab === 'veterinarios' ? 'active' : ''}" data-tab="veterinarios">Veterinarios (${data.veterinarios.length})</button>
      <button class="tab-btn ${tab === 'taxonomia' ? 'active' : ''}" data-tab="taxonomia">Especies y Razas (${data.razas.length})</button>
      <button class="tab-btn ${tab === 'pacientes' ? 'active' : ''}" data-tab="pacientes">Mascotas (${data.mascotas.length})</button>
      <button class="tab-btn ${tab === 'expedientes' ? 'active' : ''}" data-tab="expedientes">Expedientes MongoDB (${data.expedientes.length})</button>
    </div>

    ${showForm && canCreate ? renderCatalogFormMarkup(tab, editing, data.especies) : ''}

    <div id="cat-table-card" class="card">
      ${renderCatalogTableMarkup(tab, filtered)}
    </div>
  `;

  container.querySelectorAll('.tab-btn').forEach((btn) => {
    btn.addEventListener('click', async () => {
      state.adminCatalogTab = btn.dataset.tab;
      state.adminCatalogTabPicked = true;
      state.catalogEditing = null;
      state.catalogShowForm = false;
      await renderCatalogos(container, state);
    });
  });

  const searchInput = container.querySelector('#cat-search');
  searchInput.addEventListener('input', () => {
    state.catalogSearch = searchInput.value;
    filtered = filterLists(state.catalogSearch);
    const badge = container.querySelector('#cat-count-badge');
    if (badge) badge.textContent = String(countForTab(filtered));
    const tableCard = container.querySelector('#cat-table-card');
    if (tableCard) {
      tableCard.innerHTML = renderCatalogTableMarkup(tab, filtered);
      bindCatalogTableEvents(container, tab, filtered, state);
    }
  });

  container.querySelector('#btn-cat-refresh')?.addEventListener('click', async (e) => {
    state.adminCatalogTabPicked = false;
    await withLock(e.currentTarget, () => renderCatalogos(container, state, true));
  });

  container.querySelector('#btn-cat-new')?.addEventListener('click', async () => {
    state.catalogEditing = null;
    state.catalogShowForm = !state.catalogShowForm;
    await renderCatalogos(container, state);
  });

  container.querySelector('#btn-cat-cancel')?.addEventListener('click', async () => {
    state.catalogEditing = null;
    state.catalogShowForm = false;
    await renderCatalogos(container, state);
  });

  bindCatalogFormEvents(container, tab, editing, state);
  bindCatalogTableEvents(container, tab, filtered, state);
}

function renderCatalogFormMarkup(tab, editing, especies) {
  if (tab === 'medicamentos') {
    return `
      <div class="card" style="margin-bottom:16px;">
        <div class="card-header">
          <h3 class="card-title">${editing ? `Editar medicamento #${editing.id}` : 'Nuevo medicamento'}</h3>
        </div>
        <form id="form-cat-entity" class="form-grid">
          <div class="form-group">
            <label for="f-med-nombre">Nombre</label>
            <input id="f-med-nombre" class="input" required value="${escapeHtml(editing?.nombre || '')}" />
          </div>
          <div class="form-group">
            <label for="f-med-pres">Presentación</label>
            <input id="f-med-pres" class="input" required value="${escapeHtml(editing?.presentacion || '')}" />
          </div>
          <div class="form-group">
            <label for="f-med-stock">Stock</label>
            <input id="f-med-stock" class="input" type="number" min="0" required value="${editing ? editing.stock : 0}" />
          </div>
          <div class="form-full actions-row" style="justify-content:flex-end;">
            <button type="button" id="btn-cat-cancel" class="btn">Cancelar</button>
            <button type="submit" id="btn-cat-save" class="btn btn-primary">${editing ? 'Actualizar' : 'Guardar'}</button>
          </div>
        </form>
      </div>
    `;
  }

  if (tab === 'servicios') {
    return `
      <div class="card" style="margin-bottom:16px;">
        <div class="card-header">
          <h3 class="card-title">${editing ? `Editar servicio #${editing.id}` : 'Nuevo servicio clínico'}</h3>
        </div>
        <form id="form-cat-entity" class="form-grid">
          <div class="form-group">
            <label for="f-srv-nombre">Nombre del servicio</label>
            <input id="f-srv-nombre" class="input" required value="${escapeHtml(editing?.nombre || '')}" />
          </div>
          <div class="form-group">
            <label for="f-srv-precio">Precio base (MXN)</label>
            <input id="f-srv-precio" class="input" type="number" step="0.01" min="0" required value="${editing ? editing.precioBase : ''}" />
          </div>
          <div class="form-full actions-row" style="justify-content:flex-end;">
            <button type="button" id="btn-cat-cancel" class="btn">Cancelar</button>
            <button type="submit" id="btn-cat-save" class="btn btn-primary">${editing ? 'Actualizar' : 'Guardar'}</button>
          </div>
        </form>
      </div>
    `;
  }

  if (tab === 'veterinarios') {
    return `
      <div class="card" style="margin-bottom:16px;">
        <div class="card-header">
          <h3 class="card-title">${editing ? `Editar veterinario #${editing.id}` : 'Nuevo veterinario'}</h3>
        </div>
        <form id="form-cat-entity" class="form-grid">
          <div class="form-group">
            <label for="f-vet-nombre">Nombre</label>
            <input id="f-vet-nombre" class="input" required value="${escapeHtml(editing?.nombre || '')}" />
          </div>
          <div class="form-group">
            <label for="f-vet-apellido">Apellido</label>
            <input id="f-vet-apellido" class="input" required value="${escapeHtml(editing?.apellido || '')}" />
          </div>
          <div class="form-group">
            <label for="f-vet-cedula">Cédula profesional</label>
            <input id="f-vet-cedula" class="input" required value="${escapeHtml(editing?.cedula || '')}" />
          </div>
          <div class="form-full actions-row" style="justify-content:flex-end;">
            <button type="button" id="btn-cat-cancel" class="btn">Cancelar</button>
            <button type="submit" id="btn-cat-save" class="btn btn-primary">${editing ? 'Actualizar' : 'Guardar'}</button>
          </div>
        </form>
      </div>
    `;
  }

  return `
    <div class="grid-2" style="margin-bottom:16px;">
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">Nueva especie</h3>
        </div>
        <form id="form-cat-especie">
          <div class="form-group">
            <label for="f-esp-nombre">Nombre de especie</label>
            <input id="f-esp-nombre" class="input" required placeholder="Ej. Reptil" />
          </div>
          <button type="submit" id="btn-esp-save" class="btn btn-primary">Guardar especie</button>
        </form>
      </div>
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">Nueva raza</h3>
        </div>
        <form id="form-cat-raza">
          <div class="form-grid">
            <div class="form-group">
              <label for="f-raza-esp">Especie</label>
              <select id="f-raza-esp" required>
                <option value="">Seleccionar...</option>
                ${especies.map(e => `<option value="${e.id}">${escapeHtml(e.nombre)}</option>`).join('')}
              </select>
            </div>
            <div class="form-group">
              <label for="f-raza-nombre">Nombre de raza</label>
              <input id="f-raza-nombre" class="input" required placeholder="Ej. Beagle" />
            </div>
          </div>
          <button type="submit" id="btn-raza-save" class="btn btn-primary" style="margin-top:12px;">Guardar raza</button>
        </form>
      </div>
    </div>
  `;
}

function renderCatalogTableMarkup(tab, lists) {
  if (tab === 'medicamentos') {
    if (!lists.meds.length) return '<div class="empty-state">Sin medicamentos registrados.</div>';
    return `
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>ID</th>
              <th>Nombre</th>
              <th>Presentación</th>
              <th>Stock</th>
              <th>Acciones</th>
            </tr>
          </thead>
          <tbody>
            ${lists.meds.map(m => `
              <tr>
                <td class="cell-sub">#${m.id}</td>
                <td><strong>${escapeHtml(m.nombre)}</strong></td>
                <td>${escapeHtml(m.presentacion)}</td>
                <td>${m.stock <= 5 ? `<span class="badge badge-amber">${m.stock}</span>` : `<span class="badge badge-green">${m.stock}</span>`}</td>
                <td>
                  <div class="actions-row">
                    <button class="btn btn-sm js-cat-edit" data-id="${m.id}">${icon('edit')} Editar</button>
                    <button class="btn btn-sm btn-danger js-cat-del" data-id="${m.id}" data-label="${escapeHtml(m.nombre)}">${icon('trash')}</button>
                  </div>
                </td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    `;
  }

  if (tab === 'servicios') {
    if (!lists.srvs.length) return '<div class="empty-state">Sin servicios registrados.</div>';
    return `
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>ID</th>
              <th>Servicio</th>
              <th>Precio base</th>
              <th>Acciones</th>
            </tr>
          </thead>
          <tbody>
            ${lists.srvs.map(s => `
              <tr>
                <td class="cell-sub">#${s.id}</td>
                <td><strong>${escapeHtml(s.nombre)}</strong></td>
                <td>${formatCurrency(s.precioBase)}</td>
                <td>
                  <div class="actions-row">
                    <button class="btn btn-sm js-cat-edit" data-id="${s.id}">${icon('edit')} Editar</button>
                    <button class="btn btn-sm btn-danger js-cat-del" data-id="${s.id}" data-label="${escapeHtml(s.nombre)}">${icon('trash')}</button>
                  </div>
                </td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    `;
  }

  if (tab === 'veterinarios') {
    if (!lists.vets.length) return '<div class="empty-state">Sin veterinarios registrados.</div>';
    return `
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>ID</th>
              <th>Nombre completo</th>
              <th>Cédula</th>
              <th>Acciones</th>
            </tr>
          </thead>
          <tbody>
            ${lists.vets.map(v => `
              <tr>
                <td class="cell-sub">#${v.id}</td>
                <td><strong>${escapeHtml(v.nombreCompleto)}</strong></td>
                <td>${escapeHtml(v.cedula)}</td>
                <td>
                  <div class="actions-row">
                    <button class="btn btn-sm js-cat-edit" data-id="${v.id}">${icon('edit')} Editar</button>
                    <button class="btn btn-sm btn-danger js-cat-del" data-id="${v.id}" data-label="${escapeHtml(v.nombreCompleto)}">${icon('trash')}</button>
                  </div>
                </td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    `;
  }

  if (tab === 'taxonomia') {
    if (!lists.razas.length) return '<div class="empty-state">Sin razas registradas.</div>';
    return `
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>ID</th>
              <th>Especie</th>
              <th>Raza</th>
            </tr>
          </thead>
          <tbody>
            ${lists.razas.map(r => `
              <tr>
                <td class="cell-sub">#${r.id}</td>
                <td>${escapeHtml(r.especieNombre)}</td>
                <td><strong>${escapeHtml(r.nombre)}</strong></td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    `;
  }

  if (tab === 'pacientes') {
    if (!lists.mascotas.length) return '<div class="empty-state">Sin mascotas registradas.</div>';
    return `
      <div class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>ID</th>
              <th>Mascota</th>
              <th>Especie / Raza</th>
              <th>Sexo</th>
              <th>Dueño</th>
              <th>Teléfono</th>
            </tr>
          </thead>
          <tbody>
            ${lists.mascotas.map(m => `
              <tr>
                <td class="cell-sub">#${m.id}</td>
                <td><strong>${escapeHtml(m.nombre)}</strong></td>
                <td>${escapeHtml(m.especieNombre)} · ${escapeHtml(m.razaNombre)}</td>
                <td>${escapeHtml(m.sexo)}</td>
                <td>${escapeHtml(m.duenoNombre)}</td>
                <td class="cell-sub">${escapeHtml(m.duenoTelefono)}</td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>
    `;
  }

  if (!lists.expedientes.length) return '<div class="empty-state">Sin documentos en expedientes_clinicos.</div>';
  return `
    <div class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>Cita SQL</th>
            <th>Fecha consulta</th>
            <th>Mascota y Dueño</th>
            <th>Veterinario</th>
            <th>Diagnóstico</th>
            <th>Detalle</th>
          </tr>
        </thead>
        <tbody>
          ${lists.expedientes.map(e => `
            <tr>
              <td><strong>#${e.citaSqlId}</strong></td>
              <td class="cell-sub">${escapeHtml(formatDateTime(e.fechaConsulta))}</td>
              <td>
                <div><strong>${escapeHtml(e.mascota?.nombre)}</strong> (${escapeHtml(e.mascota?.especie)})</div>
                <div class="cell-sub">${escapeHtml(e.dueno?.nombreCompleto)}</div>
              </td>
              <td>${escapeHtml(e.veterinario?.nombreCompleto)}</td>
              <td>${escapeHtml(e.diagnostico)}</td>
              <td>
                <button class="btn btn-sm js-exp-view" data-cita="${e.citaSqlId}">
                  ${icon('eye')} Ver
                </button>
              </td>
            </tr>
          `).join('')}
        </tbody>
      </table>
    </div>
  `;
}

function bindCatalogFormEvents(container, tab, editing, state) {
  container.querySelector('#form-cat-entity')?.addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-cat-save');
    await withLock(btn, async () => {
      try {
        if (tab === 'medicamentos') {
          const payload = {
            nombre: container.querySelector('#f-med-nombre').value.trim(),
            presentacion: container.querySelector('#f-med-pres').value.trim(),
            stock: Number(container.querySelector('#f-med-stock').value)
          };
          if (editing) await api.put(`/api/admin/catalogs/medicamentos/${editing.id}`, payload);
          else await api.post('/api/admin/catalogs/medicamentos', payload);
        } else if (tab === 'servicios') {
          const payload = {
            nombre: container.querySelector('#f-srv-nombre').value.trim(),
            precioBase: Number(container.querySelector('#f-srv-precio').value)
          };
          if (editing) await api.put(`/api/admin/catalogs/servicios/${editing.id}`, payload);
          else await api.post('/api/admin/catalogs/servicios', payload);
        } else if (tab === 'veterinarios') {
          const payload = {
            nombre: container.querySelector('#f-vet-nombre').value.trim(),
            apellido: container.querySelector('#f-vet-apellido').value.trim(),
            cedula: container.querySelector('#f-vet-cedula').value.trim()
          };
          if (editing) await api.put(`/api/admin/catalogs/veterinarios/${editing.id}`, payload);
          else await api.post('/api/admin/catalogs/veterinarios', payload);
        }

        state.catalogEditing = null;
        state.catalogShowForm = false;
        toast('Registro guardado correctamente.');
        await renderCatalogos(container, state, true);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });

  container.querySelector('#form-cat-especie')?.addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-esp-save');
    await withLock(btn, async () => {
      try {
        await api.post('/api/admin/catalogs/especies', {
          nombre: container.querySelector('#f-esp-nombre').value.trim()
        });
        toast('Especie registrada.');
        await renderCatalogos(container, state, true);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });

  container.querySelector('#form-cat-raza')?.addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-raza-save');
    await withLock(btn, async () => {
      try {
        await api.post('/api/admin/catalogs/razas', {
          especieId: Number(container.querySelector('#f-raza-esp').value),
          nombre: container.querySelector('#f-raza-nombre').value.trim()
        });
        toast('Raza registrada.');
        await renderCatalogos(container, state, true);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}

function bindCatalogTableEvents(container, tab, lists, state) {
  container.querySelectorAll('.js-cat-edit').forEach((btn) => {
    btn.addEventListener('click', async () => {
      const id = Number(btn.dataset.id);
      const source = tab === 'medicamentos' ? lists.meds : tab === 'servicios' ? lists.srvs : lists.vets;
      state.catalogEditing = source.find(x => x.id === id) || null;
      state.catalogShowForm = true;
      await renderCatalogos(container, state);
    });
  });

  container.querySelectorAll('.js-cat-del').forEach((btn) => {
    btn.addEventListener('click', async () => {
      const id = btn.dataset.id;
      const confirmed = await confirmModal({
        title: 'Confirmar eliminación',
        message: `Se eliminará "${btn.dataset.label}" de PostgreSQL.`,
        confirmText: 'Eliminar',
        danger: true
      });
      if (!confirmed) return;

      await withLock(btn, async () => {
        try {
          await api.delete(`/api/admin/catalogs/${tab}/${id}`);
          toast('Registro eliminado.');
          await renderCatalogos(container, state, true);
        } catch (err) {
          toast(err.message, 'error');
        }
      });
    });
  });

  container.querySelectorAll('.js-exp-view').forEach((btn) => {
    btn.addEventListener('click', () => {
      const citaId = Number(btn.dataset.cita);
      const doc = lists.expedientes.find(x => x.citaSqlId === citaId);
      if (!doc) return;
      const root = document.getElementById('modal-root');
      root.innerHTML = `
        <div class="modal-overlay" role="dialog" aria-modal="true">
          <div class="modal-box" style="max-width:600px;max-height:85vh;overflow-y:auto;">
            <h3 class="modal-title">${icon('database')} Expediente #${doc.citaSqlId} (MongoDB)</h3>
            <div style="font-size:13px;display:flex;flex-direction:column;gap:8px;margin-bottom:16px;">
              <div><strong>Mongo ID:</strong> <code>${escapeHtml(doc.id)}</code></div>
              <div><strong>Mascota:</strong> ${escapeHtml(doc.mascota?.nombre)} (${escapeHtml(doc.mascota?.especie)} · ${escapeHtml(doc.mascota?.raza)}, ${escapeHtml(doc.mascota?.sexo)})</div>
              <div><strong>Dueño:</strong> ${escapeHtml(doc.dueno?.nombreCompleto)} (${escapeHtml(doc.dueno?.telefono)})</div>
              <div><strong>Veterinario:</strong> ${escapeHtml(doc.veterinario?.nombreCompleto)} (${escapeHtml(doc.veterinario?.cedula)})</div>
              <div><strong>Motivo:</strong> ${escapeHtml(doc.motivoConsulta)}</div>
              <div><strong>Diagnóstico:</strong> ${escapeHtml(doc.diagnostico)}</div>
              <div><strong>Notas:</strong> ${escapeHtml(doc.notasClinicas || '—')}</div>
              <div><strong>Recetas:</strong> ${doc.recetas?.length ? doc.recetas.map(r => `${escapeHtml(r.medicamento)} (${escapeHtml(r.dosis)})`).join('; ') : 'Sin recetas'}</div>
              <div><strong>Servicios:</strong> ${doc.serviciosAplicados?.length ? doc.serviciosAplicados.map(s => `${escapeHtml(s.nombre)} x${s.cantidad} (${formatCurrency(s.precioBase)})`).join(', ') : 'Sin servicios'}</div>
            </div>
            <div class="modal-actions">
              <button type="button" id="btn-close-exp" class="btn btn-primary">Cerrar</button>
            </div>
          </div>
        </div>
      `;
      root.querySelector('#btn-close-exp').addEventListener('click', () => { root.innerHTML = ''; });
    });
  });
}
