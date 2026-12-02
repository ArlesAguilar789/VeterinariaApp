import { api } from '../api.js';
import { icon } from '../icons.js';
import { escapeHtml, formatCurrency, formatDateTime, statusBadge } from '../ui.js';
import { catIllustration, dogIllustration, petAvatar, vetIllustration } from '../illustrations.js';

// Pantalla de Inicio: resumen visual por rol con datos reales de la API (solo lectura).

const TIPS = [
  'Confirma por teléfono las citas del día siguiente: reduce las inasistencias.',
  'Registra el peso de la mascota en cada consulta para detectar cambios a tiempo.',
  'Genera un backup antes de cambios grandes en catálogos o usuarios.',
  'Las citas finalizadas se migran a MongoDB como un expediente clínico completo.',
  'Cierra sesión al terminar tu turno: la sesión expira sola a los 70 segundos sin actividad.'
];

function greeting() {
  const h = new Date().getHours();
  if (h < 12) return 'Buenos días';
  if (h < 19) return 'Buenas tardes';
  return 'Buenas noches';
}

function isToday(iso) {
  const d = new Date(iso);
  const n = new Date();
  return d.getFullYear() === n.getFullYear() && d.getMonth() === n.getMonth() && d.getDate() === n.getDate();
}

function metric(label, value, sub, ic, tone = 'violet') {
  return `
    <div class="stat-card tone-${tone}">
      <div class="stat-icon">${icon(ic)}</div>
      <div class="stat-body">
        <div class="stat-label">${escapeHtml(label)}</div>
        <div class="stat-value">${escapeHtml(String(value))}</div>
        ${sub ? `<div class="stat-sub">${escapeHtml(sub)}</div>` : ''}
      </div>
    </div>`;
}

function hero(state, title, subtitle, art, actions = []) {
  const raw = state.session.nombreMostrar || state.session.email || '';
  const ROLE_NAMES = { Admin: 'Administrador', Recepcionista: 'Recepción' };
  const name = raw.includes('@') ? (ROLE_NAMES[state.session.rol] || raw.split('@')[0]) : raw;
  return `
    <section class="dash-hero">
      <div class="dash-hero-text">
        <span class="dash-hero-kicker">${icon('sparkles')} ${escapeHtml(greeting())}</span>
        <h2>Hola, ${escapeHtml(name)}</h2>
        <p>${escapeHtml(subtitle)}</p>
        <div class="dash-hero-actions">
          ${actions.map((a, i) => `<button type="button" class="btn ${i === 0 ? 'btn-primary' : ''}" data-go="${a.section}">${icon(a.icon)} ${escapeHtml(a.label)}</button>`).join('')}
        </div>
      </div>
      <div class="dash-hero-art">${art}</div>
      <span class="dash-hero-title-sr">${escapeHtml(title)}</span>
    </section>`;
}

function tipCard() {
  const tip = TIPS[new Date().getDate() % TIPS.length];
  return `
    <div class="card tip-card">
      <div class="card-title">${icon('heart')} Consejo del día</div>
      <p class="tip-text">${escapeHtml(tip)}</p>
      <div class="tip-art">${catIllustration}</div>
    </div>`;
}

// Dona con conic-gradient: [{label, value, color}]
function donut(parts, centerLabel) {
  const total = parts.reduce((s, p) => s + p.value, 0);
  let acc = 0;
  const stops = total === 0
    ? 'var(--accent-soft) 0 100%'
    : parts.map(p => {
        const from = (acc / total) * 100;
        acc += p.value;
        return `${p.color} ${from}% ${(acc / total) * 100}%`;
      }).join(', ');
  return `
    <div class="donut-wrap">
      <div class="donut" style="background: conic-gradient(${stops});">
        <div class="donut-hole"><strong>${total}</strong><span>${escapeHtml(centerLabel)}</span></div>
      </div>
      <ul class="donut-legend">
        ${parts.map(p => `<li><i style="background:${p.color}"></i>${escapeHtml(p.label)}<b>${p.value}</b></li>`).join('')}
      </ul>
    </div>`;
}

// Barras verticales: [{label, value, display}]
function bars(items) {
  const max = Math.max(1, ...items.map(i => i.value));
  return `
    <div class="bar-chart">
      ${items.map(i => `
        <div class="bar-col" title="${escapeHtml(i.display ?? String(i.value))}">
          <span class="bar-val">${escapeHtml(i.display ?? String(i.value))}</span>
          <div class="bar" style="height:${Math.max(4, Math.round((i.value / max) * 100))}%"></div>
          <span class="bar-label">${escapeHtml(i.label)}</span>
        </div>`).join('')}
    </div>`;
}

function citaRow(c) {
  const hora = new Date(c.fechaHora).toLocaleTimeString('es-MX', { hour: '2-digit', minute: '2-digit' });
  return `
    <li class="appt-item">
      ${petAvatar(c.especie)}
      <div class="appt-main">
        <strong>${escapeHtml(c.mascotaNombre)}</strong>
        <span>${escapeHtml(c.especie)} · ${escapeHtml(c.raza)} · ${escapeHtml(c.duenoNombre)}</span>
      </div>
      <div class="appt-side">
        <span class="appt-time">${icon('clock')} ${hora}</span>
        ${statusBadge(c.estado)}
      </div>
    </li>`;
}

const ESTADO_COLORS = {
  'En espera': '#F5B83D',
  'En consulta': '#5B8DEF',
  'Finalizada': '#3FB57A',
  'Cancelada': '#E2626B'
};

function estadoParts(citas) {
  return Object.keys(ESTADO_COLORS).map(k => ({
    label: k, value: citas.filter(c => c.estado === k).length, color: ESTADO_COLORS[k]
  }));
}

function bindNav(container, state) {
  container.querySelectorAll('[data-go]').forEach(b =>
    b.addEventListener('click', () => state.navigate(b.dataset.go)));
}

// ---------------- Recepción ----------------
async function renderReception(container, state) {
  const [agenda, pagos] = await Promise.all([
    api.get('/api/reception/agenda'),
    api.get('/api/reception/pagos').catch(() => [])
  ]);
  const hoy = agenda.filter(c => isToday(c.fechaHora));
  const citas = hoy.length ? hoy : agenda;
  const pagosHoy = pagos.filter(p => isToday(p.fechaHora));
  const ingresosHoy = pagosHoy.reduce((s, p) => s + Number(p.montoTotal || 0), 0);

  const dias = [...Array(7)].map((_, i) => {
    const d = new Date(); d.setHours(0, 0, 0, 0); d.setDate(d.getDate() - (6 - i));
    const total = pagos.filter(p => { const x = new Date(p.fechaHora); x.setHours(0, 0, 0, 0); return x.getTime() === d.getTime(); })
      .reduce((s, p) => s + Number(p.montoTotal || 0), 0);
    return { label: d.toLocaleDateString('es-MX', { weekday: 'short' }), value: total, display: formatCurrency(total) };
  });

  const proximas = citas
    .filter(c => c.estado === 'En espera' || c.estado === 'En consulta')
    .sort((a, b) => new Date(a.fechaHora) - new Date(b.fechaHora))
    .slice(0, 5);

  container.innerHTML = `
    ${hero(state, 'Recepción', 'Este es el resumen de la clínica de hoy. Agenda, registra y cobra desde un solo lugar.', dogIllustration, [
      { section: 'agenda', label: 'Agendar cita', icon: 'calendar' },
      { section: 'registro', label: 'Nueva mascota', icon: 'userPlus' },
      { section: 'pagos', label: 'Cobrar', icon: 'creditCard' }
    ])}
    <div class="stat-grid">
      ${metric('Citas de hoy', citas.length, 'en la agenda', 'calendar', 'violet')}
      ${metric('En espera', citas.filter(c => c.estado === 'En espera').length, 'pacientes por pasar', 'clock', 'amber')}
      ${metric('En consulta', citas.filter(c => c.estado === 'En consulta').length, 'con el doctor ahora', 'stethoscope', 'blue')}
      ${metric('Ingresos de hoy', formatCurrency(ingresosHoy), `${pagosHoy.length} pago(s) registrados`, 'creditCard', 'green')}
    </div>
    <div class="dash-grid">
      <div class="card">
        <div class="card-header"><div class="card-title">${icon('calendar')} Próximos pacientes</div>
          <button class="btn btn-sm" data-go="agenda">Ver agenda</button></div>
        ${proximas.length ? `<ul class="appt-list">${proximas.map(citaRow).join('')}</ul>`
          : `<div class="empty-illu">${dogIllustration}<p>No hay pacientes en espera. ¡Buen momento para un café!</p></div>`}
      </div>
      <div class="card">
        <div class="card-header"><div class="card-title">${icon('activity')} Estado de las citas</div></div>
        ${donut(estadoParts(citas), 'citas')}
      </div>
      <div class="card dash-wide">
        <div class="card-header"><div class="card-title">${icon('trendingUp')} Ingresos de los últimos 7 días</div></div>
        ${bars(dias)}
      </div>
      ${tipCard()}
    </div>`;
  bindNav(container, state);
}

// ---------------- Doctor ----------------
async function renderDoctor(container, state) {
  const queue = await api.get('/api/doctor/queue');
  const hoy = queue.filter(c => isToday(c.fechaHora));
  const citas = hoy.length ? hoy : queue;
  const siguiente = citas
    .filter(c => c.estado === 'En consulta' || c.estado === 'En espera')
    .sort((a, b) => (a.estado === 'En consulta' ? -1 : 1) - (b.estado === 'En consulta' ? -1 : 1) || new Date(a.fechaHora) - new Date(b.fechaHora))[0];

  container.innerHTML = `
    ${hero(state, 'Doctor', 'Tu bandeja médica del día: revisa historiales, diagnostica y receta.', vetIllustration, [
      { section: 'bandeja', label: 'Abrir bandeja médica', icon: 'stethoscope' },
      { section: 'consultas', label: 'Consultas', icon: 'search' }
    ])}
    <div class="stat-grid">
      ${metric('Pacientes de hoy', citas.length, 'asignados a ti', 'users', 'violet')}
      ${metric('En espera', citas.filter(c => c.estado === 'En espera').length, 'por atender', 'clock', 'amber')}
      ${metric('En consulta', citas.filter(c => c.estado === 'En consulta').length, 'ahora mismo', 'stethoscope', 'blue')}
      ${metric('Finalizadas', citas.filter(c => c.estado === 'Finalizada').length, 'consultas cerradas', 'check', 'green')}
    </div>
    <div class="dash-grid">
      <div class="card next-patient">
        <div class="card-header"><div class="card-title">${icon('heart')} Siguiente paciente</div></div>
        ${siguiente ? `
          <div class="next-patient-body">
            <div class="next-patient-art">${String(siguiente.especie).toLowerCase().includes('gat') ? catIllustration : dogIllustration}</div>
            <div>
              <h3>${escapeHtml(siguiente.mascotaNombre)}</h3>
              <p class="cell-sub">${escapeHtml(siguiente.especie)} · ${escapeHtml(siguiente.raza)} · ${escapeHtml(siguiente.mascotaSexo)}</p>
              <p><b>Dueño:</b> ${escapeHtml(siguiente.duenoNombre)}</p>
              <p><b>Motivo:</b> ${escapeHtml(siguiente.motivo)}</p>
              <p>${statusBadge(siguiente.estado)} <span class="cell-sub">${escapeHtml(formatDateTime(siguiente.fechaHora))}</span></p>
              <button class="btn btn-primary" data-go="bandeja">${icon('stethoscope')} Atender</button>
            </div>
          </div>` : `<div class="empty-illu">${catIllustration}<p>No tienes pacientes pendientes.</p></div>`}
      </div>
      <div class="card">
        <div class="card-header"><div class="card-title">${icon('activity')} Mi día</div></div>
        ${donut(estadoParts(citas), 'pacientes')}
      </div>
      <div class="card dash-wide">
        <div class="card-header"><div class="card-title">${icon('calendar')} Cola de pacientes</div></div>
        ${citas.length ? `<ul class="appt-list">${citas.slice(0, 8).map(citaRow).join('')}</ul>` : '<div class="empty-state">Sin citas asignadas.</div>'}
      </div>
      ${tipCard()}
    </div>`;
  bindNav(container, state);
}

// ---------------- Admin ----------------
async function renderAdmin(container, state) {
  const [mon, sesiones, audit, backups] = await Promise.all([
    api.get('/api/admin/monitor'),
    api.get('/api/admin/sessions').catch(() => []),
    api.get('/api/admin/audit').catch(() => []),
    api.get('/api/admin/backups').catch(() => [])
  ]);
  const ultimoBackup = backups[0];
  const db = (name, s, logo) => `
    <div class="db-card ${s.connected ? 'ok' : 'down'}">
      <div class="db-logo">${icon(logo)}</div>
      <div class="db-info"><strong>${name}</strong><span>${escapeHtml(s.status || (s.connected ? 'Conectado' : 'Inactivo'))}</span></div>
      <div class="db-latency"><b>${s.connected ? s.latencyMs + ' ms' : '—'}</b><span>latencia</span></div>
    </div>`;

  container.innerHTML = `
    ${hero(state, 'Administración', 'Vista general del sistema híbrido: bases de datos, accesos, auditoría y respaldos.', dogIllustration, [
      { section: 'monitor', label: 'Monitor en vivo', icon: 'activity' },
      { section: 'respaldo', label: 'Backup', icon: 'archive' },
      { section: 'migracion', label: 'Migrar a NoSQL', icon: 'arrowRightLeft' }
    ])}
    <div class="stat-grid">
      ${metric('Citas de hoy', mon.citasHoy, 'en toda la clínica', 'calendar', 'violet')}
      ${metric('Usuarios activos', mon.usuariosActivos, `${mon.sesionesActivas} sesión(es) abiertas`, 'users', 'blue')}
      ${metric('Pendientes de migrar', mon.pendientesMigrar, 'citas finalizadas', 'arrowRightLeft', 'amber')}
      ${metric('Último backup', ultimoBackup ? new Date(ultimoBackup.fechaHora).toLocaleDateString('es-MX') : 'Nunca', ultimoBackup ? ultimoBackup.usuarioEmail : 'genera el primero', 'archive', 'green')}
    </div>
    <div class="dash-grid">
      <div class="card">
        <div class="card-header"><div class="card-title">${icon('database')} Sistema híbrido</div>
          <button class="btn btn-sm" data-go="monitor">Ver monitor</button></div>
        <div class="db-list">
          ${db('PostgreSQL · Supabase', mon.postgres, 'database')}
          ${db('MongoDB · Atlas', mon.mongo, 'layers')}
        </div>
      </div>
      <div class="card">
        <div class="card-header"><div class="card-title">${icon('layers')} Datos por base</div></div>
        ${donut([
          { label: 'Registros SQL', value: Number(mon.registrosSql || 0), color: '#7B61D9' },
          { label: 'Documentos NoSQL', value: Number(mon.documentosNoSql || 0), color: '#3FB57A' }
        ], 'datos')}
      </div>
      <div class="card dash-wide">
        <div class="card-header"><div class="card-title">${icon('fileText')} Actividad reciente</div>
          <button class="btn btn-sm" data-go="auditoria">Ver auditoría</button></div>
        ${audit.length ? `<ul class="activity-list">${audit.slice(0, 6).map(a => `
          <li><span class="act-dot db-${a.baseDatos === 'MongoDB' ? 'mongo' : a.baseDatos === 'PostgreSQL' ? 'pg' : 'sys'}"></span>
            <div><strong>${escapeHtml(a.accion)}</strong><span>${escapeHtml(a.detalle)}</span></div>
            <time>${escapeHtml(formatDateTime(a.fechaHora))}</time></li>`).join('')}</ul>`
          : '<div class="empty-state">Sin actividad registrada.</div>'}
      </div>
      <div class="card">
        <div class="card-header"><div class="card-title">${icon('shield')} Sesiones abiertas</div>
          <button class="btn btn-sm" data-go="acceso">Gestionar</button></div>
        ${sesiones.length ? `<ul class="session-list">${sesiones.slice(0, 5).map(s => `
          <li><span class="avatar-initial">${escapeHtml((s.email || '?')[0].toUpperCase())}</span>
            <div><strong>${escapeHtml(s.email)}</strong><span>${escapeHtml(s.rol)}</span></div></li>`).join('')}</ul>`
          : '<div class="empty-state">Nadie más conectado.</div>'}
      </div>
    </div>`;
  bindNav(container, state);
}

export async function renderDashboard(container, state) {
  const rol = state.session.rol;
  if (rol === 'Recepcionista') return renderReception(container, state);
  if (rol === 'Doctor') return renderDoctor(container, state);
  if (rol === 'Admin') return renderAdmin(container, state);
  container.innerHTML = '<div class="card">Sin panel para este rol.</div>';
}
