// Lightcone Web service worker: keeps the app shell so the Home Screen app opens instantly and
// shows a friendly screen when the server can't be reached. API calls and streams always go to the
// network: nothing from the library is cached on the device.
const SHELL = 'lightcone-shell-v1';

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(SHELL).then((c) => c.addAll(['/', '/manifest.webmanifest', '/icons/icon.svg'])).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (e) => {
  e.waitUntil(
    caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== SHELL).map((k) => caches.delete(k)))).then(() => self.clients.claim()),
  );
});

self.addEventListener('fetch', (e) => {
  const url = new URL(e.request.url);
  if (e.request.method !== 'GET' || url.origin !== location.origin) return;
  if (url.pathname.startsWith('/api/') || url.pathname.startsWith('/stream/')) return;
  // Hashed build assets never change: cache first.
  if (url.pathname.startsWith('/assets/') || url.pathname.startsWith('/fonts/') || url.pathname.startsWith('/icons/')) {
    e.respondWith(
      caches.open(SHELL).then(async (c) => {
        const hit = await c.match(e.request);
        if (hit) return hit;
        const res = await fetch(e.request);
        if (res.ok) c.put(e.request, res.clone());
        return res;
      }),
    );
    return;
  }
  // Pages: network first (so updates land right away), the cached shell when offline.
  if (e.request.mode === 'navigate') {
    e.respondWith(
      fetch(e.request)
        .then((res) => {
          const copy = res.clone();
          caches.open(SHELL).then((c) => c.put('/', copy));
          return res;
        })
        .catch(() => caches.match('/')),
    );
  }
});

// Notifications (a new request, a requested title that arrived). iOS drops the subscription when a
// push shows nothing, so something is always shown.
self.addEventListener('push', (e) => {
  let m = {};
  try {
    m = e.data ? e.data.json() : {};
  } catch {
    /* shown with the defaults below */
  }
  e.waitUntil(
    self.registration.showNotification(m.title || 'Lightcone', {
      body: m.body || '',
      tag: m.tag || undefined,
      icon: '/icons/icon-192.png',
      data: { url: m.url || '/' },
    }),
  );
});

self.addEventListener('notificationclick', (e) => {
  e.notification.close();
  const url = new URL((e.notification.data && e.notification.data.url) || '/', location.origin);
  if (url.origin !== location.origin) return;
  e.waitUntil(
    self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(async (all) => {
      // Never pull someone out of a film: a window that is playing is left alone.
      const open = all.find((c) => !new URL(c.url).pathname.startsWith('/play/'));
      if (!open) return self.clients.openWindow(url.href);
      await open.focus();
      open.postMessage({ type: 'open', path: url.pathname });
    }),
  );
});
