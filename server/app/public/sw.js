// Lightcone Web service worker: keeps the app shell so the Home Screen app opens instantly and
// shows a friendly screen when the server can't be reached. Cover art stays on the device too, so it is
// there at once next time; a changed cover has another address. Everything else from the library and
// all streams always come from the network.
const SHELL = 'lightcone-shell-v1';
const COVERS = 'lightcone-covers-v1';
const MOST = 2500;
let added = 0;

async function cover(e) {
  const c = await caches.open(COVERS);
  const hit = await c.match(e.request.url);
  if (hit) return hit;
  const res = await fetch(e.request);
  if (res.status === 200) {
    const copy = res.clone();
    e.waitUntil(
      c.put(e.request.url, copy)
        .then(async () => {
          if (added++ % 100) return;
          // Oldest first out, a few hundred at a time.
          const keys = await c.keys();
          if (keys.length > MOST) await Promise.all(keys.slice(0, keys.length - MOST + 300).map((k) => c.delete(k)));
        })
        .catch(() => {}), // full or not allowed: the picture still shows
    );
  }
  return res;
}

// The app's page, for when the server can't be reached. A new version's page lets go of the last one's files.
async function keepPage(res) {
  const c = await caches.open(SHELL);
  const [text, had] = await Promise.all([res.clone().text(), c.match('/').then((r) => r && r.text())]);
  if (had && had !== text) {
    const old = (await c.keys()).filter((k) => new URL(k.url).pathname.startsWith('/assets/') && !text.includes(new URL(k.url).pathname));
    await Promise.all(old.map((k) => c.delete(k)));
  }
  await c.put('/', res);
}

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(SHELL).then((c) => c.addAll(['/', '/manifest.webmanifest', '/icons/lens.svg'])).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (e) => {
  e.waitUntil(
    caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== SHELL && k !== COVERS).map((k) => caches.delete(k)))).then(() => self.clients.claim()),
  );
});

self.addEventListener('fetch', (e) => {
  const url = new URL(e.request.url);
  if (e.request.method !== 'GET' || url.origin !== location.origin) return;
  if (url.pathname.startsWith('/api/img/')) {
    e.respondWith(cover(e));
    return;
  }
  if (url.pathname.startsWith('/api/') || url.pathname.startsWith('/stream/')) return;
  // Hashed build assets never change: cache first. So icons and fonts get a new file name when they change.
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
          // Not an error page from a server that is just restarting.
          if (res.ok) e.waitUntil(keepPage(res.clone()).catch(() => {}));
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
      icon: '/icons/lens-192.png',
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
