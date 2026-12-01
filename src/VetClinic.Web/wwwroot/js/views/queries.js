import { api } from '../api.js';
import { icon } from '../icons.js';
import { escapeHtml, formatCurrency, formatDateTime, statusBadge, toast, withLock } from '../ui.js';

function todayIso() {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function getPresetsForRole(meta) {
  const today = todayIso();
  const perro = meta.especies.find(e => e.nombre.toLowerCase() === 'perro')?.id || '';

  if (meta.rol === 'Admin') {
    return [
      { id: 'hoy', label: 'Atendidos hoy', dataset: 'citas', filters: { fechaDesde: today, fechaHasta: today } },
      { id: 'espera', label: 'En espera', dataset: 'citas', filters: { estado: 'En espera' } },
      ...(perro ? [{ id: 'perros', label: 'Perros atendidos', dataset: 'mascotas', filters: { especieId: String(perro) } }] : []),
      { id: 'sin_migrar', label: 'Finalizadas sin migrar', dataset: 'citas', filters: { estado: 'Finalizada', migradoNosql: 'false' } },
      { id: 'tarjeta', label: 'Pagos con tarjeta', dataset: 'pagos', filters: { metodoPago: 'Tarjeta' } },
      { id: 'mongo', label: 'Expedientes MongoDB', dataset: 'expedientes', filters: {} }
    ];
  }

  if (meta.rol === 'Recepcionista') {
    return [
      { id: 'hoy', label: 'Atendidos hoy', dataset: 'citas', filters: { fechaDesde: today, fechaHasta: today } },
      { id: 'espera', label: 'En espera', dataset: 'citas', filters: { estado: 'En espera' } },
      ...(perro ? [{ id: 'perros', label: 'Perros registrados', dataset: 'mascotas', filters: { especieId: String(perro) } }] : []),
      { id: 'pagos_hoy', label: 'Cobros de hoy', dataset: 'pagos', filters: { fechaDesde: today, fechaHasta: today } }
    ];
  }

  return [
    { id: 'mis_hoy', label: 'Mis pacientes hoy', dataset: 'citas', filters: { fechaDesde: today, fechaHasta: today } },
    { id: 'mis_fin', label: 'Mis finalizadas', dataset: 'citas', filters: { estado: 'Finalizada' } },
    { id: 'mis_recetas', label: 'Mis recetas', dataset: 'recetas', filters: {} },
    { id: 'mis_exp', label: 'Expedientes MongoDB', dataset: 'expedientes', filters: {} }
  ];
}

function emptyFilters() {
  return {
    fechaDesde: '',
    fechaHasta: '',
    veterinarioId: '',
    especieId: '',
    razaId: '',
    sexo: '',
    estado: '',
    migradoNosql: '',
    metodoPago: '',
    medicamentoId: '',
    servicioId: '',
    texto: ''
  };
}

function buildPayload(dataset, filters) {
  return {
    dataset,
    fechaDesde: filters.fechaDesde || null,
    fechaHasta: filters.fechaHasta || null,
    veterinarioId: filters.veterinarioId ? Number(filters.veterinarioId) : null,
    especieId: filters.especieId ? Number(filters.especieId) : null,
    razaId: filters.razaId ? Number(filters.razaId) : null,
    sexo: filters.sexo || null,
    estado: filters.estado || null,
    migradoNosql: filters.migradoNosql === '' ? null : filters.migradoNosql === 'true',
    metodoPago: filters.metodoPago || null,
    medicamentoId: filters.medicamentoId ? Number(filters.medicamentoId) : null,
    servicioId: filters.servicioId ? Number(filters.servicioId) : null,
    texto: filters.texto?.trim() || null
  };
}

export async function renderQueriesSection(container, state) {
  if (!state.queryMeta) {
    state.queryMeta = await api.get('/api/queries/meta');
  }
  const meta = state.queryMeta;

  if (!state.queryDataset || !meta.datasets.some(d => d.id === state.queryDataset)) {
    state.queryDataset = meta.datasets[0]?.id || 'citas';
  }
  if (!state.queryFilters) {
    state.queryFilters = emptyFilters();
  }
  if (!state.queryResult) {
    state.queryResult = await api.post('/api/queries/run', buildPayload(state.queryDataset, state.queryFilters));
  }

  const currentDs = meta.datasets.find(d => d.id === state.queryDataset) || meta.datasets[0];
  const presets = getPresetsForRole(meta);
  const f = state.queryFilters;
  const ds = state.queryDataset;
  const isDoctor = meta.rol === 'Doctor';

  const showVet = !isDoctor && ['citas', 'mascotas', 'pagos', 'recetas', 'servicios', 'expedientes'].includes(ds);
  const showSpecies = ['citas', 'mascotas', 'recetas', 'servicios', 'expedientes'].includes(ds);
  const showRazaSexo = ['citas', 'mascotas', 'expedientes'].includes(ds);
  const showCitaEstado = ds === 'citas';
  const showMetodoPago = ds === 'pagos';
  const showMedicamento = ds === 'recetas';
  const showServicio = ds === 'servicios';

  const filteredRazas = f.especieId
    ? meta.razas.filter(r => String(r.especieId) === String(f.especieId))
    : meta.razas;

  const engineBadge = currentDs.engine === 'MongoDB'
    ? '<span class="badge badge-green">MongoDB</span>'
    : '<span class="badge badge-blue">PostgreSQL</span>';

  container.innerHTML = `
    <div class="page-head">
      <div class="actions-row">
        <h2 class="page-title">Consultas rápidas</h2>
        ${engineBadge}
      </div>
      <div class="actions-row">
        <button id="btn-q-csv" class="btn">
          ${icon('download')} Exportar CSV
        </button>
      </div>
    </div>

    <div class="preset-bar">
      ${presets.map(p => `
        <button type="button" class="preset-chip ${state.activePreset === p.id ? 'active' : ''}" data-preset="${p.id}">
          ${icon('search')} ${escapeHtml(p.label)}
        </button>
      `).join('')}
    </div>

    <div class="tabs">
      ${meta.datasets.map(d => `
        <button type="button" class="tab-btn ${d.id === ds ? 'active' : ''}" data-ds="${d.id}">
          ${escapeHtml(d.label)}
        </button>
      `).join('')}
    </div>

    <div class="card">
      <form id="form-visual-query">
        <div class="filters-bar">
          <div class="filter-field">
            <label for="q-desde">Desde fecha</label>
            <input id="q-desde" class="input" type="date" value="${escapeHtml(f.fechaDesde)}" />
          </div>
          <div class="filter-field">
            <label for="q-hasta">Hasta fecha</label>
            <input id="q-hasta" class="input" type="date" value="${escapeHtml(f.fechaHasta)}" />
          </div>

          ${showVet ? `
            <div class="filter-field">
              <label for="q-vet">Doctor</label>
              <select id="q-vet">
                <option value="">Todos</option>
                ${meta.veterinarios.map(v => `<option value="${v.id}" ${String(f.veterinarioId) === String(v.id) ? 'selected' : ''}>${escapeHtml(v.nombreCompleto)}</option>`).join('')}
              </select>
            </div>
          ` : ''}

          ${showSpecies ? `
            <div class="filter-field">
              <label for="q-especie">Especie</label>
              <select id="q-especie">
                <option value="">Todas</option>
                ${meta.especies.map(e => `<option value="${e.id}" ${String(f.especieId) === String(e.id) ? 'selected' : ''}>${escapeHtml(e.nombre)}</option>`).join('')}
              </select>
            </div>
          ` : ''}

          ${showRazaSexo ? `
            <div class="filter-field">
              <label for="q-raza">Raza</label>
              <select id="q-raza">
                <option value="">Todas</option>
                ${filteredRazas.map(r => `<option value="${r.id}" ${String(f.razaId) === String(r.id) ? 'selected' : ''}>${escapeHtml(r.nombre)}</option>`).join('')}
              </select>
            </div>
            <div class="filter-field" style="min-width:120px;">
              <label for="q-sexo">Sexo</label>
              <select id="q-sexo">
                <option value="">Todos</option>
                <option value="Macho" ${f.sexo === 'Macho' ? 'selected' : ''}>Macho</option>
                <option value="Hembra" ${f.sexo === 'Hembra' ? 'selected' : ''}>Hembra</option>
              </select>
            </div>
          ` : ''}

          ${showCitaEstado ? `
            <div class="filter-field">
              <label for="q-estado">Estado</label>
              <select id="q-estado">
                <option value="">Todos</option>
                <option value="En espera" ${f.estado === 'En espera' ? 'selected' : ''}>En espera</option>
                <option value="En consulta" ${f.estado === 'En consulta' ? 'selected' : ''}>En consulta</option>
                <option value="Finalizada" ${f.estado === 'Finalizada' ? 'selected' : ''}>Finalizada</option>
                <option value="Cancelada" ${f.estado === 'Cancelada' ? 'selected' : ''}>Cancelada</option>
              </select>
            </div>
            <div class="filter-field" style="min-width:130px;">
              <label for="q-migrado">MongoDB</label>
              <select id="q-migrado">
                <option value="">Todos</option>
                <option value="true" ${f.migradoNosql === 'true' ? 'selected' : ''}>Migrada</option>
                <option value="false" ${f.migradoNosql === 'false' ? 'selected' : ''}>Pendiente</option>
              </select>
            </div>
          ` : ''}

          ${showMetodoPago ? `
            <div class="filter-field">
              <label for="q-metodo">Método de pago</label>
              <select id="q-metodo">
                <option value="">Todos</option>
                <option value="Efectivo" ${f.metodoPago === 'Efectivo' ? 'selected' : ''}>Efectivo</option>
                <option value="Tarjeta" ${f.metodoPago === 'Tarjeta' ? 'selected' : ''}>Tarjeta</option>
                <option value="Transferencia" ${f.metodoPago === 'Transferencia' ? 'selected' : ''}>Transferencia</option>
              </select>
            </div>
          ` : ''}

          ${showMedicamento ? `
            <div class="filter-field">
              <label for="q-med">Medicamento</label>
              <select id="q-med">
                <option value="">Todos</option>
                ${meta.medicamentos.map(m => `<option value="${m.id}" ${String(f.medicamentoId) === String(m.id) ? 'selected' : ''}>${escapeHtml(m.nombre)}</option>`).join('')}
              </select>
            </div>
          ` : ''}

          ${showServicio ? `
            <div class="filter-field">
              <label for="q-srv">Servicio</label>
              <select id="q-srv">
                <option value="">Todos</option>
                ${meta.servicios.map(s => `<option value="${s.id}" ${String(f.servicioId) === String(s.id) ? 'selected' : ''}>${escapeHtml(s.nombre)}</option>`).join('')}
              </select>
            </div>
          ` : ''}

          <div class="filter-field" style="flex:1;min-width:190px;">
            <label for="q-texto">Buscar</label>
            <input id="q-texto" class="input" type="search" placeholder="Mascota, dueño, diagnóstico..." value="${escapeHtml(f.texto)}" />
          </div>
        </div>

        <div class="actions-row" style="justify-content:flex-end;">
          <button type="button" id="btn-q-clear" class="btn">Limpiar</button>
          <button type="submit" id="btn-q-run" class="btn btn-primary">${icon('search')} Consultar</button>
        </div>
      </form>
    </div>

    <div class="card">
      <div class="card-header">
        <div class="actions-row">
          <h3 class="card-title">Resultados</h3>
          <span class="badge badge-neutral">${state.queryResult.total}</span>
        </div>
        ${state.queryResult.summaryLabel ? `
          <span class="badge badge-green">${escapeHtml(state.queryResult.summaryLabel)}: ${escapeHtml(state.queryResult.summaryValue)}</span>
        ` : ''}
      </div>

      ${renderResultsTable(state.queryResult)}
    </div>
  `;

  const syncFormToFilters = () => {
    const val = (id) => container.querySelector(`#${id}`)?.value || '';
    state.queryFilters = {
      fechaDesde: val('q-desde'),
      fechaHasta: val('q-hasta'),
      veterinarioId: val('q-vet'),
      especieId: val('q-especie'),
      razaId: val('q-raza'),
      sexo: val('q-sexo'),
      estado: val('q-estado'),
      migradoNosql: val('q-migrado'),
      metodoPago: val('q-metodo'),
      medicamentoId: val('q-med'),
      servicioId: val('q-srv'),
      texto: val('q-texto')
    };
  };

  const executeQuery = async () => {
    state.queryResult = await api.post('/api/queries/run', buildPayload(state.queryDataset, state.queryFilters));
    await renderQueriesSection(container, state);
  };

  container.querySelectorAll('.preset-chip').forEach((chip) => {
    chip.addEventListener('click', async () => {
      const p = presets.find(x => x.id === chip.dataset.preset);
      if (!p) return;
      state.activePreset = p.id;
      state.queryDataset = p.dataset;
      state.queryFilters = { ...emptyFilters(), ...p.filters };
      await executeQuery();
    });
  });

  container.querySelectorAll('.tab-btn').forEach((btn) => {
    btn.addEventListener('click', async () => {
      state.activePreset = null;
      state.queryDataset = btn.dataset.ds;
      state.queryFilters = emptyFilters();
      await executeQuery();
    });
  });

  container.querySelector('#q-especie')?.addEventListener('change', async () => {
    syncFormToFilters();
    state.queryFilters.razaId = '';
    state.activePreset = null;
    await renderQueriesSection(container, state);
  });

  container.querySelector('#form-visual-query').addEventListener('submit', async (e) => {
    e.preventDefault();
    syncFormToFilters();
    state.activePreset = null;
    const btn = container.querySelector('#btn-q-run');
    await withLock(btn, async () => {
      try {
        await executeQuery();
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });

  container.querySelector('#btn-q-clear').addEventListener('click', async () => {
    state.activePreset = null;
    state.queryFilters = emptyFilters();
    await executeQuery();
  });

  container.querySelector('#btn-q-csv').addEventListener('click', async (e) => {
    syncFormToFilters();
    await withLock(e.currentTarget, async () => {
      try {
        const payload = buildPayload(state.queryDataset, state.queryFilters);
        await api.download('/api/queries/csv', 'POST', `consulta-${state.queryDataset}.csv`, payload);
        toast('CSV exportado.');
      } catch (err) {
        toast(err.message, 'error');
      }
    });
  });
}

function renderResultsTable(result) {
  if (!result?.rows?.length) {
    return '<div class="empty-state">Sin resultados para los filtros seleccionados.</div>';
  }

  return `
    <div class="table-wrap">
      <table>
        <thead>
          <tr>
            ${result.columns.map(c => `<th>${escapeHtml(c.label)}</th>`).join('')}
          </tr>
        </thead>
        <tbody>
          ${result.rows.map(row => `
            <tr>
              ${result.columns.map(col => `<td>${formatCell(row[col.key], col.type)}</td>`).join('')}
            </tr>
          `).join('')}
        </tbody>
      </table>
    </div>
  `;
}

function formatCell(val, type) {
  if (val === null || val === undefined || val === '') return '—';
  switch (type) {
    case 'id':
      return `<strong>#${escapeHtml(val)}</strong>`;
    case 'date':
      return `<span class="cell-sub">${escapeHtml(formatDateTime(val))}</span>`;
    case 'currency':
      return `<strong>${escapeHtml(formatCurrency(val))}</strong>`;
    case 'badge':
      return statusBadge(String(val));
    case 'number':
      return `<span class="badge badge-neutral">${escapeHtml(val)}</span>`;
    default:
      return escapeHtml(val);
  }
}
