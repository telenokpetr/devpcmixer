// Service Worker для DeckPanel PWA: кэширование статики UI для планшета
const CACHE_NAME = 'deckpanel-v1'

self.addEventListener('install', event => {
  self.skipWaiting()
})

self.addEventListener('activate', event => {
  event.waitUntil(
    caches.keys().then(keys =>
      Promise.all(keys.filter(k => k !== CACHE_NAME).map(k => caches.delete(k)))
    ).then(() => self.clients.claim())
  )
})

self.addEventListener('fetch', event => {
  const url = new URL(event.request.url)

  // Никогда не перехватывать WebSocket и API-запросы
  if (url.pathname.startsWith('/ws') || url.pathname.startsWith('/api')) {
    return
  }

  // Для навигационных запросов (HTML): network-first с фоллбэком на кэш
  if (event.request.mode === 'navigate') {
    event.respondWith(
      fetch(event.request)
        .then(res => {
          if (res.ok) {
            const clone = res.clone()
            caches.open(CACHE_NAME).then(c => c.put(event.request, clone))
          }
          return res
        })
        .catch(() => caches.match(event.request).then(m => m || caches.match('/')))
    )
    return
  }

  // Для статики (шрифты, скрипты, css, иконки): stale-while-revalidate
  event.respondWith(
    caches.match(event.request).then(cached => {
      const fetchPromise = fetch(event.request).then(networkRes => {
        if (networkRes && networkRes.status === 200) {
          const clone = networkRes.clone()
          caches.open(CACHE_NAME).then(c => c.put(event.request, clone))
        }
        return networkRes
      }).catch(() => null)

      return cached || fetchPromise
    })
  )
})
