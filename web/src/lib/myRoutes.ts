// Routes saved on this device, so people can find them again without an account. Only in this browser's storage:
// nothing here is sent anywhere. Storage can be missing or blocked, so every access is guarded.

export type MyRoute = { token: string; name: string | null; savedAt: string };

const KEY = 'roadwatch.routes';

export function loadMyRoutes(): MyRoute[] {
  try {
    const raw = JSON.parse(localStorage.getItem(KEY) ?? '[]') as unknown;
    return Array.isArray(raw) ? raw.filter((r): r is MyRoute => typeof r?.token === 'string') : [];
  } catch {
    return [];
  }
}

function save(routes: MyRoute[]) {
  try {
    localStorage.setItem(KEY, JSON.stringify(routes));
  } catch {
    // Private browsing or storage turned off: the link still works, it just isn't remembered here.
  }
}

export function rememberRoute(route: MyRoute): MyRoute[] {
  const routes = [route, ...loadMyRoutes().filter((r) => r.token !== route.token)].slice(0, 20);
  save(routes);
  return routes;
}

export function forgetRoute(token: string): MyRoute[] {
  const routes = loadMyRoutes().filter((r) => r.token !== token);
  save(routes);
  return routes;
}
