const STORAGE_KEY = 'vetclinic_session';

let onUnauthorizedHandler = null;

export function setUnauthorizedHandler(fn) {
  onUnauthorizedHandler = fn;
}

export function getStoredSession() {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY);
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

export function setStoredSession(session) {
  sessionStorage.setItem(STORAGE_KEY, JSON.stringify(session));
}

export function clearStoredSession() {
  sessionStorage.removeItem(STORAGE_KEY);
}

async function request(url, options = {}) {
  const session = getStoredSession();
  const headers = {
    ...(typeof options.body === 'string' ? { 'Content-Type': 'application/json' } : {}),
    ...(options.headers || {})
  };

  if (session?.sessionId) {
    headers['X-Session-Id'] = session.sessionId;
  }

  let response;
  try {
    response = await fetch(url, {
      ...options,
      headers
    });
  } catch {
    throw new Error('No fue posible comunicarse con el servidor.');
  }

  if (response.status === 401 && url !== '/api/auth/login') {
    let msg = 'Su sesión ha expirado o fue cerrada.';
    try {
      const payload = await response.json();
      if (payload?.error) msg = payload.error;
    } catch { }
    clearStoredSession();
    if (onUnauthorizedHandler) onUnauthorizedHandler(msg);
    throw new Error(msg);
  }

  if (!response.ok) {
    let msg = 'No se pudo completar la operación.';
    try {
      const payload = await response.json();
      if (payload?.error) msg = payload.error;
    } catch { }
    throw new Error(msg);
  }

  if (options.rawResponse) {
    return response;
  }

  const text = await response.text();
  return text ? JSON.parse(text) : null;
}

export const api = {
  get: (url) => request(url, { method: 'GET' }),
  post: (url, body) => request(url, { method: 'POST', body: body ? JSON.stringify(body) : undefined }),
  put: (url, body) => request(url, { method: 'PUT', body: body ? JSON.stringify(body) : undefined }),
  patch: (url, body) => request(url, { method: 'PATCH', body: body ? JSON.stringify(body) : undefined }),
  delete: (url) => request(url, { method: 'DELETE' }),
  upload: (url, formData) => request(url, { method: 'POST', body: formData }),
  download: async (url, method = 'GET', fallbackName = 'archivo', body = null) => {
    const res = await request(url, {
      method,
      body: body ? JSON.stringify(body) : undefined,
      rawResponse: true
    });
    const blob = await res.blob();
    const disp = res.headers.get('Content-Disposition') || '';
    const match = disp.match(/filename="?([^";]+)"?/i);
    const filename = match ? match[1] : fallbackName;
    const objUrl = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = objUrl;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(objUrl);
  }
};
