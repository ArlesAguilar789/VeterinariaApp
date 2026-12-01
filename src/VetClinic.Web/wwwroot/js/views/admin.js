import { api } from '../api.js';
import { icon } from '../icons.js';
import { confirmModal, escapeHtml, formatDateTime, statusBadge, toast, withLock } from '../ui.js';

export function getAdminNav() {
  return [
    { id: 'monitor', label: 'Monitor de Conexión', icon: 'activity' },
    { id: 'acceso', label: 'Control de Acceso y Sesiones', icon: 'shield' },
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
  setText('pg-message', data.postgres.message);

  setHtml('mongo-status-badge', statusBadge(data.mongo.status));
  setText('mongo-latency', `${data.mongo.latencyMs} ms`);
  setText('mongo-message', data.mongo.message);

  setText('m-citas', String(data.citasHoy));
  setText('m-sesiones', String(data.usuariosActivos));
  setText('m-sql', String(data.registrosSql));
  setText('m-nosql', String(data.documentosNoSql));
  setText('m-pendientes', `Pendientes de migrar: ${data.pendientesMigrar}`);
}

async function renderMonitor(container) {
  stopMonitorPolling();
  const data = await api.get('/api/admin/monitor');

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Monitor de conexión e infraestructura</h2>
      <span class="badge badge-green">${icon('activity')} Tiempo real</span>
    </div>

    <div id="monitor-live-grid" class="grid-2" style="margin-bottom:16px;">
      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('database')} Supabase PostgreSQL</h3>
          <span id="pg-status-badge">${statusBadge(data.postgres.status)}</span>
        </div>
        <div>
          <div id="pg-latency" class="metric-value">${data.postgres.latencyMs} ms</div>
          <div id="pg-message" class="metric-sub">${escapeHtml(data.postgres.message)}</div>
        </div>
      </div>

      <div class="card">
        <div class="card-header">
          <h3 class="card-title">${icon('database')} MongoDB Atlas</h3>
          <span id="mongo-status-badge">${statusBadge(data.mongo.status)}</span>
        </div>
        <div>
          <div id="mongo-latency" class="metric-value">${data.mongo.latencyMs} ms</div>
          <div id="mongo-message" class="metric-sub">${escapeHtml(data.mongo.message)}</div>
        </div>
      </div>
    </div>

    <div class="grid-4">
      <div class="metric-card">
        <div class="metric-label">Citas hoy ${icon('calendar')}</div>
        <div id="m-citas" class="metric-value">${data.citasHoy}</div>
      </div>
      <div class="metric-card">
        <div class="metric-label">Sesiones activas ${icon('users')}</div>
        <div id="m-sesiones" class="metric-value">${data.usuariosActivos}</div>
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
            <input id="st-pass" class="input" type="password" ${editing ? '' : 'required'} minlength="6" />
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
                      <button class="btn btn-sm btn-danger js-force-logout" data-id="${s.id}" data-email="${escapeHtml(s.email)}">
                        Forzar cierre de sesión
                      </button>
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
  const pending = await api.get('/api/admin/migrations/pending');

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
      <button id="btn-gen-backup" class="btn btn-primary btn-mobile-full">
        ${icon('download')} Generar Backup Completo
      </button>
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
        toast('Respaldo completo generado y descargado.');
        await renderRespaldo(container);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}
