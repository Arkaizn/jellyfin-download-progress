// Download Progress service worker: shows web push alerts and opens the item on click. It holds no data;
// the push payload carries only a title, a text and a path relative to the Jellyfin server.
'use strict';
const BASE = self.location.pathname.replace(/DownloadProgress\/Web\/sw\.js$/, '');

self.addEventListener('push', (event) => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch (e) { data = {}; }
  const title = typeof data.title === 'string' ? data.title : 'Download Progress';
  const path = typeof data.path === 'string' && /^web\/#\/[A-Za-z0-9?=&/._-]*$/.test(data.path) ? data.path : 'web/';
  event.waitUntil(self.registration.showNotification(title, {
    body: typeof data.body === 'string' ? data.body : '',
    tag: typeof data.tag === 'string' ? data.tag : undefined,
    data: { url: BASE + path },
  }));
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const url = new URL(event.notification.data && event.notification.data.url || BASE + 'web/', self.location.origin);
  if (url.origin !== self.location.origin) return;
  // Jellyfin's windows belong to Jellyfin's own service worker, so this one cannot steer them: open the item.
  event.waitUntil(self.clients.openWindow(url.href));
});

self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()));
