// CACHE 名由服务端按 app.css / app.js 的指纹自动改写（Program.cs 的 MobileAssetVersion），
// 改了样式或脚本后缓存会自动失效，不需要手动升这里的版本。
const CACHE = 'shengdong-mobile-v22';
const ASSETS = [
  '/m/index.html',
  '/m/app.css',
  '/m/app.js',
  '/m/manifest.webmanifest',
  '/m/icons/icon-192.png',
  '/m/icons/icon-256.png',
  '/m/icons/icon-512.png',
  '/m/icons/icon-1024.png'
];

// index.html 里引用的是 app.css?v=<指纹>、app.js?v=<指纹>，缓存里存的却是不带参数的
// 裸地址。所以查询缓存必须用 ignoreSearch，否则带 ?v= 的请求永远匹配不上，
// 每次都要回网络——离线时页面就白了。
const MATCH_OPTIONS = { ignoreSearch: true };

function matchCached(request) {
  return caches.match(request, MATCH_OPTIONS).then((hit) => hit || caches.match(request));
}

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(CACHE).then((cache) =>
      // 逐个 add 而不是 addAll：addAll 只要有一个文件 404 就整体失败，
      // SW 会永远装不上，离线能力全部丢失。少一个图标也必须能装。
      Promise.all(ASSETS.map((url) =>
        cache.add(new Request(url, { cache: 'reload' })).catch(() => { })
      ))
    ).then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys()
      .then((keys) => Promise.all(keys.filter((key) => key !== CACHE).map((key) => caches.delete(key))))
      .then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', (event) => {
  const request = event.request;
  if (request.method !== 'GET') return;

  const url = new URL(request.url);
  if (url.origin !== location.origin) return;

  // API 始终走网络，避免成绩和作业读到旧数据。
  if (url.pathname.startsWith('/api/')) {
    event.respondWith(fetch(request));
    return;
  }

  // 页面导航优先网络，离线时回退到缓存的首页。
  if (request.mode === 'navigate') {
    event.respondWith(
      fetch(request).catch(() =>
        caches.match('/m/index.html', MATCH_OPTIONS).then((hit) => hit || caches.match('/m/index.html'))
      ).then((response) => response || Response.error())
    );
    return;
  }

  event.respondWith(
    matchCached(request).then((cached) => cached || fetch(request).then((response) => {
      if (response.ok && url.pathname.startsWith('/m/')) {
        const copy = response.clone();
        caches.open(CACHE).then((cache) => cache.put(request, copy)).catch(() => { });
      }
      return response;
    }))
  );
});
