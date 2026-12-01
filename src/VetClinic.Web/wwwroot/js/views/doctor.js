import { api } from '../api.js';
import { icon } from '../icons.js';
import { escapeHtml, formatCurrency, formatDateTime, statusBadge, toast, withLock } from '../ui.js';

export function getDoctorNav() {
  return [
    { id: 'bandeja', label: 'Bandeja médica', icon: 'stethoscope' },
    { id: 'consultas', label: 'Consultas', icon: 'search' }
  ];
}

export async function renderDoctorSection(container, _section, state) {
  if (!state.docCatalogs) {
    state.docCatalogs = await api.get('/api/doctor/catalogs');
  }

  const incluirFin = state.docIncluirFin !== false;
  const queue = await api.get(`/api/doctor/queue?incluirFinalizadas=${incluirFin}`);

  if (!state.selectedCitaId && queue.length > 0) {
    state.selectedCitaId = queue[0].id;
  }

  let detalle = null;
  if (state.selectedCitaId && queue.some(c => c.id === state.selectedCitaId)) {
    detalle = await api.get(`/api/doctor/citas/${state.selectedCitaId}`);
  } else if (queue.length > 0) {
    state.selectedCitaId = queue[0].id;
    detalle = await api.get(`/api/doctor/citas/${state.selectedCitaId}`);
  }

  container.innerHTML = `
    <div class="page-head">
      <h2 class="page-title">Bandeja médica personal</h2>
      <div class="actions-row">
        <label style="display:flex;align-items:center;gap:6px;cursor:pointer;font-weight:400;">
          <input id="doc-show-fin" type="checkbox" ${incluirFin ? 'checked' : ''} />
          <span>Incluir finalizadas</span>
        </label>
        <button id="btn-doc-refresh" class="btn">${icon('refresh')} Actualizar</button>
      </div>
    </div>

    ${queue.length === 0 ? `<div class="empty-state">No tiene citas asignadas actualmente.</div>` : `
      <div class="doctor-layout">
        <div class="queue-list">
          ${queue.map(c => `
            <button type="button" class="queue-item ${c.id === state.selectedCitaId ? 'active' : ''}" data-id="${c.id}">
              <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:4px;">
                <strong>#${c.id} · ${escapeHtml(c.mascotaNombre)}</strong>
                ${statusBadge(c.estado)}
              </div>
              <div class="cell-sub">${escapeHtml(c.especie)} · ${escapeHtml(c.raza)} | ${escapeHtml(c.duenoNombre)}</div>
              <div class="cell-sub" style="margin-top:4px;">${escapeHtml(formatDateTime(c.fechaHora))}</div>
            </button>
          `).join('')}
        </div>

        <div>
          ${detalle ? renderDetalleMarkup(detalle, state.docCatalogs) : '<div class="empty-state">Seleccione una cita de su bandeja.</div>'}
        </div>
      </div>
    `}
  `;

  container.querySelector('#doc-show-fin')?.addEventListener('change', async (e) => {
    state.docIncluirFin = e.currentTarget.checked;
    await renderDoctorSection(container, 'bandeja', state);
  });

  container.querySelector('#btn-doc-refresh')?.addEventListener('click', async (e) => {
    await withLock(e.currentTarget, () => renderDoctorSection(container, 'bandeja', state));
  });

  container.querySelectorAll('.queue-item').forEach((item) => {
    item.addEventListener('click', async () => {
      state.selectedCitaId = Number(item.dataset.id);
      await renderDoctorSection(container, 'bandeja', state);
    });
  });

  if (detalle) {
    bindDetalleEvents(container, detalle, state);
  }
}

function renderDetalleMarkup(detalle, catalogs) {
  const { cita, recetas, servicios, historialMongo } = detalle;
  const isFinalizada = cita.estado === 'Finalizada';
  const isLocked = cita.migradoNosql;

  return `
    <div class="card">
      <div class="card-header">
        <div>
          <h3 class="card-title">${escapeHtml(cita.mascotaNombre)} (${escapeHtml(cita.especie)} · ${escapeHtml(cita.raza)})</h3>
          <div class="cell-sub">Dueño: ${escapeHtml(cita.duenoNombre)} (${escapeHtml(cita.duenoTelefono)}) · Cita #${cita.id}</div>
        </div>
        ${statusBadge(cita.estado)}
      </div>

      <div style="margin-bottom:14px;">
        <div class="cell-sub">Motivo de consulta</div>
        <div><strong>${escapeHtml(cita.motivo)}</strong></div>
      </div>

      <form id="form-consulta">
        <div class="form-group">
          <label for="doc-diagnostico">Diagnóstico clínico</label>
          <textarea id="doc-diagnostico" required ${isLocked ? 'disabled' : ''}>${escapeHtml(cita.diagnostico || '')}</textarea>
        </div>

        <div class="form-group">
          <label for="doc-notas">Notas clínicas</label>
          <textarea id="doc-notas" ${isLocked ? 'disabled' : ''}>${escapeHtml(cita.notasClinicas || '')}</textarea>
        </div>

        <div style="margin-top:14px;">
          <div class="card-header" style="margin-bottom:8px;">
            <label>Receta médica</label>
            ${!isLocked ? `<button type="button" id="btn-add-receta" class="btn btn-sm">${icon('plus')} Agregar medicamento</button>` : ''}
          </div>
          <div id="recetas-list">
            ${recetas.map(r => recetaRowMarkup(catalogs.medicamentos, r.medicamentoId, r.dosis, isLocked)).join('')}
          </div>
        </div>

        <div style="margin-top:14px;">
          <div class="card-header" style="margin-bottom:8px;">
            <label>Servicios aplicados</label>
            ${!isLocked ? `<button type="button" id="btn-add-servicio" class="btn btn-sm">${icon('plus')} Agregar servicio</button>` : ''}
          </div>
          <div id="servicios-list">
            ${servicios.map(s => servicioRowMarkup(catalogs.servicios, s.servicioId, s.cantidad, isLocked)).join('')}
          </div>
        </div>

        ${!isLocked ? `
          <div class="actions-row" style="justify-content:flex-end;margin-top:16px;">
            <button id="btn-finalizar-cita" type="submit" class="btn btn-primary btn-mobile-full">
              ${icon('check')} ${isFinalizada ? 'Actualizar consulta finalizada' : 'Finalizar consulta'}
            </button>
          </div>
        ` : `
          <div class="alert alert-amber" style="margin-top:12px;">
            ${icon('database')} <span>Esta consulta ya fue migrada a MongoDB Atlas y es de solo lectura.</span>
          </div>
        `}
      </form>
    </div>

    <div class="card">
      <div class="card-header">
        <h3 class="card-title">${icon('fileText')} Historial previo en MongoDB (${historialMongo.length})</h3>
      </div>
      ${detalle.mongoDisponible === false ? `
        <div class="alert alert-amber">
          ${icon('alertTriangle')} <span>MongoDB Atlas no responde; el historial previo no está disponible temporalmente. Puede registrar o finalizar la consulta en PostgreSQL con normalidad.</span>
        </div>
      ` : historialMongo.length === 0 ? `<div class="empty-state">Sin expedientes históricos en MongoDB para esta mascota.</div>` : `
        ${historialMongo.map(h => `
          <div class="history-card">
            <div style="display:flex;justify-content:space-between;flex-wrap:wrap;gap:6px;margin-bottom:6px;">
              <strong>${escapeHtml(formatDateTime(h.fechaConsulta))}</strong>
              <span class="cell-sub">${escapeHtml(h.veterinario?.nombreCompleto || '')} (${escapeHtml(h.veterinario?.cedula || '')})</span>
            </div>
            <div><strong>Motivo:</strong> ${escapeHtml(h.motivoConsulta)}</div>
            <div><strong>Diagnóstico:</strong> ${escapeHtml(h.diagnostico)}</div>
            ${h.notasClinicas ? `<div class="cell-sub" style="margin-top:4px;">Notas: ${escapeHtml(h.notasClinicas)}</div>` : ''}
            ${h.recetas?.length ? `
              <div class="cell-sub" style="margin-top:6px;">
                Recetas: ${h.recetas.map(r => `${escapeHtml(r.medicamento)} (${escapeHtml(r.dosis)})`).join('; ')}
              </div>
            ` : ''}
            ${h.serviciosAplicados?.length ? `
              <div class="cell-sub" style="margin-top:4px;">
                Servicios: ${h.serviciosAplicados.map(s => `${escapeHtml(s.nombre)} x${s.cantidad}`).join(', ')}
              </div>
            ` : ''}
          </div>
        `).join('')}
      `}
    </div>
  `;
}

function recetaRowMarkup(meds, selectedId = '', dosis = '', disabled = false) {
  return `
    <div class="line-row js-receta-row">
      <select class="js-receta-med" ${disabled ? 'disabled' : ''}>
        <option value="">Medicamento...</option>
        ${meds.map(m => `<option value="${m.id}" ${Number(selectedId) === m.id ? 'selected' : ''}>${escapeHtml(m.nombre)} (${escapeHtml(m.presentacion)})</option>`).join('')}
      </select>
      <input class="input js-receta-dosis" type="text" placeholder="Dosis e indicaciones" value="${escapeHtml(dosis)}" ${disabled ? 'disabled' : ''} />
      ${!disabled ? `<button type="button" class="btn btn-sm btn-danger js-remove-row">${icon('trash')}</button>` : ''}
    </div>
  `;
}

function servicioRowMarkup(srvs, selectedId = '', cantidad = 1, disabled = false) {
  return `
    <div class="line-row js-servicio-row">
      <select class="js-srv-id" ${disabled ? 'disabled' : ''}>
        <option value="">Servicio...</option>
        ${srvs.map(s => `<option value="${s.id}" ${Number(selectedId) === s.id ? 'selected' : ''}>${escapeHtml(s.nombre)} (${formatCurrency(s.precioBase)})</option>`).join('')}
      </select>
      <input class="input js-srv-cant" type="number" min="1" value="${cantidad || 1}" style="max-width:100px;" ${disabled ? 'disabled' : ''} />
      ${!disabled ? `<button type="button" class="btn btn-sm btn-danger js-remove-row">${icon('trash')}</button>` : ''}
    </div>
  `;
}

function bindDetalleEvents(container, detalle, state) {
  const catalogs = state.docCatalogs;
  const bindRemovers = () => {
    container.querySelectorAll('.js-remove-row').forEach((btn) => {
      btn.onclick = () => btn.closest('.line-row').remove();
    });
  };
  bindRemovers();

  container.querySelector('#btn-add-receta')?.addEventListener('click', () => {
    const list = container.querySelector('#recetas-list');
    list.insertAdjacentHTML('beforeend', recetaRowMarkup(catalogs.medicamentos));
    bindRemovers();
  });

  container.querySelector('#btn-add-servicio')?.addEventListener('click', () => {
    const list = container.querySelector('#servicios-list');
    list.insertAdjacentHTML('beforeend', servicioRowMarkup(catalogs.servicios));
    bindRemovers();
  });

  container.querySelector('#form-consulta')?.addEventListener('submit', async (e) => {
    e.preventDefault();
    const btn = container.querySelector('#btn-finalizar-cita');
    if (!btn) return;

    const recetas = Array.from(container.querySelectorAll('.js-receta-row'))
      .map(row => ({
        medicamentoId: Number(row.querySelector('.js-receta-med').value),
        dosis: row.querySelector('.js-receta-dosis').value.trim()
      }))
      .filter(r => r.medicamentoId > 0 && r.dosis);

    const servicios = Array.from(container.querySelectorAll('.js-servicio-row'))
      .map(row => ({
        servicioId: Number(row.querySelector('.js-srv-id').value),
        cantidad: Number(row.querySelector('.js-srv-cant').value || 1)
      }))
      .filter(s => s.servicioId > 0 && s.cantidad > 0);

    await withLock(btn, async () => {
      try {
        await api.post(`/api/doctor/citas/${detalle.cita.id}/finalizar`, {
          diagnostico: container.querySelector('#doc-diagnostico').value.trim(),
          notasClinicas: container.querySelector('#doc-notas').value.trim(),
          recetas,
          servicios
        });
        toast('Consulta guardada y marcada como Finalizada.');
        await renderDoctorSection(container, 'bandeja', state);
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}
