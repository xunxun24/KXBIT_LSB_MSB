// KARLS Stego PWA Service Worker: caches static shell while keeping API calls live
const CACHE_NAME = 'kxbit-unified-v20261207-v5';
const ASSETS_TO_CACHE = [
  '/',
  '/index.html',
  '/lsb.html',
  '/msb/index.html',
  '/css/style.css',
  '/js/app.js',
  '/manifest.json',
  '/icons/icon-192.png',
  '/icons/icon-512.png',
  '/icons/apple-touch-icon.png'
];

// Pre-cache core app shell assets and activate immediately
self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME).then((cache) => {
      return cache.addAll(ASSETS_TO_CACHE).catch(() => { });
    })
  );
  self.skipWaiting();
});

// Remove obsolete cache buckets from earlier deployments
self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys().then((keys) => {
      return Promise.all(
        keys.map((key) => {
          if (key !== CACHE_NAME) {
            return caches.delete(key);
          }
        })
      );
    })
  );
  self.clients.claim();
});

// Network-first for HTML documents, stale-while-revalidate for static assets
self.addEventListener('fetch', (event) => {
  // Never intercept or cache dynamic /api/ uploads or downloads
  if (event.request.url.includes('/api/')) {
    return;
  }

  // Network-first (no HTTP cache) for HTML pages so user always sees latest UI changes
  if (event.request.mode === 'navigate' || event.request.url.endsWith('/') || event.request.url.includes('.html')) {
    event.respondWith(
      fetch(event.request, { cache: 'no-store' })
        .then((networkResponse) => {
          if (networkResponse && networkResponse.status === 200) {
            const clone = networkResponse.clone();
            caches.open(CACHE_NAME).then((cache) => cache.put(event.request, clone));
          }
          return networkResponse;
        })
        .catch(() => caches.match(event.request))
    );
    return;
  }

  event.respondWith(
    caches.match(event.request).then((cachedResponse) => {
      if (cachedResponse) {
        // Fetch in background to update cache
        fetch(event.request).then((networkResponse) => {
          if (networkResponse && networkResponse.status === 200) {
            caches.open(CACHE_NAME).then((cache) => cache.put(event.request, networkResponse));
          }
        }).catch(() => { });
        return cachedResponse;
      }
      return fetch(event.request);
    })
  );
});

