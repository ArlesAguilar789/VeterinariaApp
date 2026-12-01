import { api, clearStoredSession, getStoredSession, setUnauthorizedHandler } from './api.js';
import { icon } from './icons.js';
import { startInactivityGuard, stopInactivityGuard } from './inactivity.js?v=10';
import { escapeHtml, toast, withLock } from './ui.js';
import { renderLogin } from './views/login.js?v=10';
import { getReceptionNav, renderReceptionSection } from './views/reception.js?v=10';
import { getDoctorNav, renderDoctorSection } from './views/doctor.js?v=10';
import { getAdminNav, renderAdminSection, stopMonitorPolling } from './views/admin.js?v=10';
import { renderQueriesSection } from './views/queries.js?v=10';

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
  if (rol === 'Recepcionista') return getReceptionNav();
  if (rol === 'Doctor') return getDoctorNav();
  if (rol === 'Admin') return getAdminNav();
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
    onLoginSuccess: (session) => {
      state.session = session;
      const nav = getNavForRole(session.rol);
      state.section = nav[0]?.id || null;
      startInactivityGuard((msg) => handleSessionEnded(msg));
      renderShell();
    }
  });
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

        <div class="sidebar-footer">
          <span>Sesión protegida</span>
          <span>60s</span>
        </div>
      </aside>

      <div class="main-area">
        <header class="topbar">
          <div class="topbar-left">
            <button id="btn-open-sidebar" class="menu-toggle" aria-label="Abrir menú">
              ${icon('menu')}
            </button>
            <h1 class="topbar-title">${escapeHtml(currentItem.label)}</h1>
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

        <main id="view-content" class="content"></main>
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
    if (state.section === 'consultas') {
      await renderQueriesSection(viewContent, state);
    } else if (state.session.rol === 'Recepcionista') {
      await renderReceptionSection(viewContent, state.section, state);
    } else if (state.session.rol === 'Doctor') {
      await renderDoctorSection(viewContent, state.section, state);
    } else if (state.session.rol === 'Admin') {
      await renderAdminSection(viewContent, state.section, state);
    }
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
    state.session = me;
    const nav = getNavForRole(me.rol);
    state.section = nav[0]?.id || null;
    startInactivityGuard((msg) => handleSessionEnded(msg));
    renderShell();
  } catch {
    handleSessionEnded();
  }
}

bootstrap();
