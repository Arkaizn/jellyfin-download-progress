import type { ActionResult, CountResponse, ItemsResponse, LibraryScan, TargetsResponse } from './types';

interface JellyfinApiClient {
  getUrl(path: string, params?: Record<string, string>): string;
  accessToken(): string;
}

declare global {
  interface Window { ApiClient?: JellyfinApiClient }
}

function client(): JellyfinApiClient | null {
  const c = window.ApiClient;
  return c && typeof c.accessToken === 'function' && c.accessToken() ? c : null;
}

export function signedIn(): boolean {
  return client() !== null;
}

/** Changes when someone else signs in, so cached cards of the previous user are dropped. */
export function session(): string {
  return client()?.accessToken() ?? '';
}

function headers(extra: Record<string, string> = {}): Record<string, string> {
  return { Authorization: `MediaBrowser Token="${client()?.accessToken() ?? ''}"`, Accept: 'application/json', ...extra };
}

export function url(path: string, params?: Record<string, string>): string {
  const c = client();
  if (!c) throw new Error('not signed in');
  return c.getUrl(path, params);
}

/** Cards, or null when unchanged since `etag`. */
export async function items(watch: boolean, etag: string | null): Promise<{ data: ItemsResponse; etag: string | null } | null> {
  const res = await fetch(url('DownloadProgress/Items', { watch: String(watch) }), {
    headers: headers(etag ? { 'If-None-Match': etag } : {}),
    cache: 'no-store',
  });
  if (res.status === 304) return null;
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  return { data: (await res.json()) as ItemsResponse, etag: res.headers.get('ETag') };
}

export async function count(): Promise<CountResponse> {
  const res = await fetch(url('DownloadProgress/Count'), { headers: headers(), cache: 'no-store' });
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  return (await res.json()) as CountResponse;
}

/** Runs "SearchAgain" or "Approve" on every card of a tab it applies to (the server picks the cards). */
export async function bulk(act: 'SearchAgain' | 'Approve' | 'RemoveRequest', tab: string): Promise<ActionResult> {
  const res = await fetch(url('DownloadProgress/Admin/Items/Bulk'), {
    method: 'POST',
    headers: headers({ 'Content-Type': 'application/json' }),
    body: JSON.stringify({ Action: act, Tab: tab }),
  });
  if (res.status === 403) return { Ok: false, Message: 'Only admins can do this.' };
  if (!res.ok) return { Ok: false, Message: `Failed (HTTP ${res.status}).` };
  return (await res.json()) as ActionResult;
}

/** Runs one admin action on a card; `rootFolder` and `profileId` for Approve / AddToArr (chosen in the dialog). */
export async function action(key: string, act: string, days?: number, rootFolder?: string, profileId?: number): Promise<ActionResult> {
  const res = await fetch(url('DownloadProgress/Admin/Items/Action'), {
    method: 'POST',
    headers: headers({ 'Content-Type': 'application/json' }),
    body: JSON.stringify({ Key: key, Action: act, Days: days, RootFolder: rootFolder, ProfileId: profileId }),
  });
  if (res.status === 403) return { Ok: false, Message: 'Only admins can do this.' };
  if (!res.ok) return { Ok: false, Message: `Failed (HTTP ${res.status}).` };
  return (await res.json()) as ActionResult;
}

/** The root folders Approve / "Add to" can use for a card (Seerr's default server). */
export async function targets(key: string): Promise<TargetsResponse> {
  return getJson<TargetsResponse>('DownloadProgress/Admin/Items/Targets', { key });
}

/** Every Jellyfin library and its scan state. */
export async function libraryScans(): Promise<LibraryScan[]> {
  return getJson<LibraryScan[]>('DownloadProgress/Admin/Libraries/Scans');
}

/** Starts a scan of one library, or of all (no id). */
export async function startScan(id?: string): Promise<LibraryScan[] | null> {
  const r = await postJson<LibraryScan[]>('DownloadProgress/Admin/Libraries/Scan', { Id: id ?? null });
  return r.ok ? r.data : null;
}

/** Aborts the scan of one library (one started on the Downloads page; anything else is left alone). */
export async function cancelScan(id: string): Promise<LibraryScan[] | null> {
  const r = await postJson<LibraryScan[]>('DownloadProgress/Admin/Libraries/Scan/Cancel', { Id: id });
  return r.ok ? r.data : null;
}

/** Stops Jellyfin's own scan of all libraries, as a whole. */
export async function stopFullScan(): Promise<LibraryScan[] | null> {
  const r = await postJson<LibraryScan[]>('DownloadProgress/Admin/Libraries/Scan/StopFull', {});
  return r.ok ? r.data : null;
}

export function itemImage(id: string, height = 300): string {
  return url(`Items/${id}/Images/Primary`, { fillHeight: String(height), quality: '90' });
}

/** Posts JSON to a plugin endpoint as the signed-in user. */
export async function postJson<T>(path: string, body: unknown): Promise<{ ok: boolean; status: number; data: T | null }> {
  const res = await fetch(url(path), { method: 'POST', headers: headers({ 'Content-Type': 'application/json' }), body: JSON.stringify(body) });
  const data = res.headers.get('Content-Type')?.includes('json') ? ((await res.json()) as T) : null;
  return { ok: res.ok, status: res.status, data };
}

export async function getJson<T>(path: string, params?: Record<string, string>): Promise<T> {
  const res = await fetch(url(path, params), { headers: headers(), cache: 'no-store' });
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  return (await res.json()) as T;
}

export interface ItemLinks { App: string; Page: string; Activity: string }

/** Radarr/Sonarr links for a Jellyfin item (admins only): null when the title is not there; 'denied' for non-admins. */
export async function arrLink(itemId: string): Promise<ItemLinks | null | 'denied'> {
  const res = await fetch(url(`DownloadProgress/Admin/ArrLink/${encodeURIComponent(itemId)}`), { headers: headers(), cache: 'no-store' });
  if (res.status === 401 || res.status === 403) return 'denied';
  if (res.status !== 200) return null;
  return (await res.json()) as ItemLinks;
}
