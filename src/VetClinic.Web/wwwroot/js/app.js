import { api, clearStoredSession, getStoredSession, setUnauthorizedHandler } from './api.js';
import { icon } from './icons.js';
import { startInactivityGuard, stopInactivityGuard } from './inactivity.js?v=10';
import { escapeHtml, toast, withLock } from './ui.js';
import { renderLogin } from './views/login.js?v=11';
import { renderChangePassword } from './views/change-password.js?v=11';
import { getReceptionNav, renderReceptionSection } from './views/reception.js?v=13';
import { getDoctorNav, renderDoctorSection } from './views/doctor.js?v=10';
import { getAdminNav, renderAdminSection, stopMonitorPolling } from './views/admin.js?v=14';
import { renderQueriesSection } from './views/queries.js?v=10';
import { renderDashboard } from './views/dashboard.js?v=12';

// Encabezado ilustrado de cada módulo (solo visual).
const MODULE_INFO = {
  agenda: 'Agenda, reprograma y da seguimiento a las citas del día.',
  registro: 'Da de alta dueños y mascotas en segundos.',
  pagos: 'Registra cobros y consulta el historial de pagos.',
  bandeja: 'Atiende pacientes: historial clínico, diagnóstico, recetas y servicios.',
  consultas: 'Arma consultas sin escribir SQL y exporta los resultados.',
  monitor: 'Estado en tiempo real de PostgreSQL y MongoDB, con latencia.',
  acceso: 'Administra usuarios, roles y sesiones activas.',
  catalogos: 'Medicamentos, servicios, especies, veterinarios y documentos NoSQL.',
  auditoria: 'Bitácora de todo lo que pasa en el sistema, filtrable y exportable.',
  migracion: 'Convierte citas finalizadas en expedientes clínicos de MongoDB.',
  respaldo: 'Genera y restaura respaldos completos de ambas bases.'
};

function todayLabel() {
  const t = new Date().toLocaleDateString('es-MX', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
  return t.charAt(0).toUpperCase() + t.slice(1);
}

// Si el módulo repite como título el mismo nombre del encabezado ilustrado, se oculta el repetido.
function hideDuplicateTitle(viewContent, label) {
  const norm = (t) => String(t || '').trim().toLowerCase();
  const apply = () => {
    const title = viewContent.querySelector('.page-title');
    if (title && norm(title.textContent) === norm(label)) {
      title.style.display = 'none';
    }
  };
  apply();
  // Los módulos se vuelven a dibujar solos tras algunas acciones: se reaplica.
  if (viewContent._dupObserver) viewContent._dupObserver.disconnect();
  viewContent._dupObserver = new MutationObserver(apply);
  viewContent._dupObserver.observe(viewContent, { childList: true });
}

function moduleBanner(item) {
  const info = MODULE_INFO[item.id];
  if (!info) return '';
  return `
    <section class="module-banner">
      <div class="module-banner-icon">${icon(item.icon, 'icon-lg')}</div>
      <div class="module-banner-text">
        <h2>${escapeHtml(item.label)}</h2>
        <p>${escapeHtml(info)}</p>
      </div>
      <div class="module-banner-paws" aria-hidden="true"></div>
    </section>`;
}

const appRoot = document.getElementById('app');

const state = {
  session: null,
  section: null,
  sidebarOpen: false,
  navigate: (section) => {
    state.section = section;
    state.sidebarOpen = false;
    renderShell();
  }
};

function resetModuleState() {
  state.catalogs = null;
  state.docCatalogs = null;
  state.selectedCitaId = null;
  state.editingStaff = null;
  state.adminAccessTab = 'personal';
  state.adminCatalogTab = 'medicamentos';
  state.catalogSearch = '';
  state.catalogEditing = null;
  state.catalogShowForm = false;
  state.auditFilter = null;
  state.queryMeta = null;
  state.queryDataset = null;
  state.queryFilters = null;
  state.queryResult = null;
  state.activePreset = null;
  state.selectedPagoCitaId = null;
  state.selectedPagoSugerido = 0;
}

function getNavForRole(rol) {
  const home = { id: 'inicio', label: 'Inicio', icon: 'home' };
  if (rol === 'Recepcionista') return [home, ...getReceptionNav()];
  if (rol === 'Doctor') return [home, ...getDoctorNav()];
  if (rol === 'Admin') return [home, ...getAdminNav()];
  return [];
}

function handleSessionEnded(alertMessage = '') {
  stopMonitorPolling();
  stopInactivityGuard();
  clearStoredSession();
  state.session = null;
  state.section = null;
  resetModuleState();
  showLoginScreen(alertMessage);
}

setUnauthorizedHandler((msg) => handleSessionEnded(msg));

function showLoginScreen(alertMessage = '') {
  renderLogin(appRoot, {
    alertMessage,
    onLoginSuccess: (session) => enterApp(session)
  });
}

function enterApp(session) {
  state.session = session;
  const nav = getNavForRole(session.rol);
  state.section = nav[0]?.id || null;
  startInactivityGuard((msg) => handleSessionEnded(msg));

  if (session.debeCambiarPassword) {
    renderChangePassword(appRoot, {
      email: session.email,
      onDone: () => {
        state.session = { ...session, debeCambiarPassword: false };
        renderShell();
      },
      onLogout: async () => {
        try { await api.post('/api/auth/logout'); } catch { }
        handleSessionEnded();
      }
    });
    return;
  }

  renderShell();
}

function renderShell() {
  const nav = getNavForRole(state.session.rol);
  const currentItem = nav.find(n => n.id === state.section) || nav[0];
  state.section = currentItem.id;

  appRoot.innerHTML = `
    <div class="app-layout">
      <div id="sidebar-backdrop" class="sidebar-backdrop ${state.sidebarOpen ? 'open' : ''}"></div>

      <aside id="sidebar" class="sidebar ${state.sidebarOpen ? 'open' : ''}">
        <div class="sidebar-header">
          <div class="brand-inline">
            <span class="brand-dot">${icon('stethoscope')}</span>
            <span>Clínica Vet</span>
          </div>
          <button id="btn-close-sidebar" class="menu-toggle sidebar-close" aria-label="Cerrar menú">
            ${icon('x')}
          </button>
        </div>

        <nav class="sidebar-nav">
          ${nav.map(item => `
            <button type="button" class="nav-item ${item.id === state.section ? 'active' : ''}" data-section="${item.id}">
              ${icon(item.icon)}
              <span>${escapeHtml(item.label)}</span>
            </button>
          `).join('')}
        </nav>

        <div class="sidebar-user">
          <span class="avatar-initial">${escapeHtml((state.session.nombreMostrar || state.session.email || '?').trim()[0].toUpperCase())}</span>
          <div class="sidebar-user-info">
            <strong>${escapeHtml(state.session.nombreMostrar)}</strong>
            <span>${escapeHtml(state.session.rol)}</span>
          </div>
        </div>
        <div class="sidebar-footer">
          <span>${icon('shield')} Sesión protegida</span>
          <span>70s</span>
        </div>
      </aside>

      <div class="main-area">
        <header class="topbar">
          <div class="topbar-left">
            <button id="btn-open-sidebar" class="menu-toggle" aria-label="Abrir menú">
              ${icon('menu')}
            </button>
            <div class="topbar-heading">
              <span class="topbar-crumb">Clínica Vet ${icon('chevronRight')} ${escapeHtml(currentItem.label)}</span>
              <h1 class="topbar-title">${escapeHtml(todayLabel())}</h1>
            </div>
          </div>

          <div class="topbar-right">
            <div class="user-pill">
              <span class="user-name">${escapeHtml(state.session.nombreMostrar)}</span>
              <span class="badge badge-neutral">${escapeHtml(state.session.rol)}</span>
            </div>
            <button id="btn-logout" class="btn btn-sm">
              ${icon('logOut')} Cerrar sesión
            </button>
          </div>
        </header>

        <main class="content content-shell">
          ${currentItem.id === 'inicio' ? '' : moduleBanner(currentItem)}
          <div id="view-content"></div>
        </main>
      </div>
    </div>
  `;

  const toggleSidebar = (open) => {
    state.sidebarOpen = open;
    appRoot.querySelector('#sidebar').classList.toggle('open', open);
    appRoot.querySelector('#sidebar-backdrop').classList.toggle('open', open);
  };

  appRoot.querySelector('#btn-open-sidebar').addEventListener('click', () => toggleSidebar(true));
  appRoot.querySelector('#btn-close-sidebar').addEventListener('click', () => toggleSidebar(false));
  appRoot.querySelector('#sidebar-backdrop').addEventListener('click', () => toggleSidebar(false));

  appRoot.querySelectorAll('.nav-item').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.section = btn.dataset.section;
      toggleSidebar(false);
      renderShell();
    });
  });

  appRoot.querySelector('#btn-logout').addEventListener('click', async (e) => {
    await withLock(e.currentTarget, async () => {
      try {
        await api.post('/api/auth/logout');
      } catch { }
      handleSessionEnded('');
    });
  });

  renderCurrentView();
}

async function renderCurrentView() {
  stopMonitorPolling();
  const viewContent = document.getElementById('view-content');
  if (!viewContent || !state.session) return;

  viewContent.innerHTML = `<div class="card" style="color:var(--text-muted);">Cargando...</div>`;

  try {
    if (state.section === 'inicio') {
      await renderDashboard(viewContent, state);
    } else if (state.section === 'consultas') {
      await renderQueriesSection(viewContent, state);
    } else if (state.session.rol === 'Recepcionista') {
      await renderReceptionSection(viewContent, state.section, state);
    } else if (state.session.rol === 'Doctor') {
      await renderDoctorSection(viewContent, state.section, state);
    } else if (state.session.rol === 'Admin') {
      await renderAdminSection(viewContent, state.section, state);
    }
    const navItem = getNavForRole(state.session.rol).find(n => n.id === state.section);
    if (navItem) hideDuplicateTitle(viewContent, navItem.label);
  } catch (err) {
    viewContent.innerHTML = `
      <div class="alert alert-error">
        ${icon('alertTriangle')} <span>${escapeHtml(err.message)}</span>
      </div>
    `;
    toast(err.message, 'error');
  }
}

async function bootstrap() {
  const stored = getStoredSession();
  if (!stored?.sessionId) {
    showLoginScreen();
    return;
  }

  try {
    const me = await api.get('/api/auth/me');
    enterApp(me);
  } catch {
    handleSessionEnded();
  }
}

bootstrap();
