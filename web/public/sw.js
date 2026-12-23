// Atelier hors ligne : la page et ses fichiers restent en cache après la première visite.
// Page d'accueil et bibliothèque de symboles : réseau d'abord (dernière version en ligne), cache sinon.
// Fichiers versionnés (/assets/) : cache d'abord, leur nom change à chaque mise à jour.
const CACHE = 'lammecad-v3';
const PRECACHE = ['/symbols.json', '/manifest.webmanifest', '/icon-192.png'];
// Modules chargés à la demande (atelier, guide) : liste écrite par scripts/prerender.mjs après la construction.
const LAZY = [];

async function precache() {
  const cache = await caches.open(CACHE);
  // La page et les fichiers versionnés qu'elle charge vont ensemble : l'un sans l'autre donne une page vide.
  const page = await fetch('/', { cache: 'no-cache' });
  if (!page.ok) throw new Error('Accueil indisponible');
  const html = await page.clone().text();
  const assets = [...new Set(html.match(/\/assets\/[^"'\s)]+/g) ?? [])];
  await cache.addAll([...new Set([...PRECACHE, ...LAZY, ...assets])]);
  await cache.put('/', page);
}

self.addEventListener('install', (event) => {
  event.waitUntil(precache().then(() => self.skipWaiting()));
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) => Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k))))
      .then(() => self.clients.claim())
  );
});

/** Réponse du réseau, gardée sous `key` si elle est valide ; copie en cache si le réseau manque. */
async function networkFirst(event, key) {
  try {
    const response = await fetch(event.request);
    if (response.ok) {
      const copy = response.clone();
      event.waitUntil(caches.open(CACHE).then((cache) => cache.put(key, copy)));
    }
    return response;
  } catch (error) {
    const hit = await caches.match(key);
    if (hit) return hit;
    throw error;
  }
}

async function cacheFirst(event) {
  const hit = await caches.match(event.request, { ignoreVary: true });
  if (hit) return hit;
  const response = await fetch(event.request);
  if (response.ok) {
    const copy = response.clone();
    event.waitUntil(caches.open(CACHE).then((cache) => cache.put(event.request, copy)));
  }
  return response;
}

self.addEventListener('fetch', (event) => {
  const request = event.request;
  if (request.method !== 'GET') return;
  const url = new URL(request.url);
  // Comptes et projets en ligne : jamais en cache.
  if (url.origin !== self.location.origin || url.pathname.startsWith('/api/')) return;

  // Seule l'adresse d'accueil alimente la copie de l'accueil, jamais une page d'erreur ou une image.
  if (request.mode === 'navigate') {
    if (url.pathname === '/') event.respondWith(networkFirst(event, '/'));
  } else if (url.pathname === '/symbols.json') {
    event.respondWith(networkFirst(event, '/symbols.json'));
  } else if (url.pathname.startsWith('/assets/')) {
    event.respondWith(cacheFirst(event));
  }
});
