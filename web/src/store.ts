// One shared poller for every view (page, poster bars, home row, sidebar count).
//  - something is watched (page open, home row or a bar on screen): cards every second while anything moves,
//    else every 5 s, marked as watching so the server reads the download clients live;
//  - nothing watched: only the small count every 30 s, and the cards once when it reports a change;
//  - hidden tab or signed out: no requests at all.
import * as api from './api';
import type { Card, ItemsResponse } from './types';

type Listener = (state: ItemsResponse) => void;

const FAST = 1000;
const CALM = 5000;
const IDLE = 30000;
const SIGNED_OUT = 2000; // no requests, just a look at the token

let state: ItemsResponse | null = null;
let etag: string | null = null;
let lastVersion = -1;
let activeCount = 0;
let timer: number | undefined;
let running = false;
let idleMode = true;
let lastNudge = 0;
let who = '';
const listeners = new Set<Listener>();
const watchers = new Set<() => boolean>();
const countListeners = new Set<(n: number) => void>();

export function current(): ItemsResponse | null {
  return state;
}

export function subscribe(fn: Listener): () => void {
  listeners.add(fn);
  if (state) fn(state);
  return () => listeners.delete(fn);
}

export function onCount(fn: (n: number) => void): void {
  countListeners.add(fn);
  fn(activeCount);
}

/** A view registers a check that says whether it is on screen right now. */
export function watch(isVisible: () => boolean): () => void {
  watchers.add(isVisible);
  kick();
  return () => watchers.delete(isVisible);
}

function watched(): boolean {
  for (const w of watchers) {
    try {
      if (w()) return true;
    } catch {
      // a view that cannot answer does not count
    }
  }
  return false;
}

const MOVING = ['Downloading', 'Verifying', 'Repairing', 'Unpacking', 'Importing', 'WaitingForJellyfin'];

/** Something changes by the second: a download, unpacking, an import or a scan (not a search, which takes days). */
export function moving(cards: Card[]): boolean {
  return cards.some(c => MOVING.includes(c.Step) && !c.Attention);
}

/** Hands cards to every view (the poller's path; also used by tests). */
export function publish(data: ItemsResponse): void {
  state = data;
  lastVersion = data.Version;
  setCount(data.Items.filter(c => c.Tab === 'Active' && c.Attention !== 'NoReleaseFound' && !c.NoAccess && (data.IsAdmin || c.Mine)).length);
  for (const l of listeners) l(data);
}

function setCount(n: number): void {
  if (n === activeCount) return;
  activeCount = n;
  for (const l of countListeners) l(n);
}

async function tick(): Promise<number> {
  if (!api.signedIn()) return SIGNED_OUT;
  if (document.hidden) return IDLE;
  if (api.session() !== who) {
    who = api.session();
    etag = null;
    lastVersion = -1;
    state = null;
  }
  idleMode = !watched();
  if (!idleMode) {
    const r = await api.items(true, etag);
    if (r) {
      etag = r.etag;
      publish(r.data);
    }
    return state && moving(state.Items) ? FAST : CALM;
  }

  const c = await api.count();
  setCount(c.Active);
  if (c.Version !== lastVersion) {
    const r = await api.items(false, etag);
    if (r) {
      etag = r.etag;
      publish(r.data);
    } else {
      lastVersion = c.Version;
    }
  }
  return IDLE;
}

async function loop(): Promise<void> {
  if (running) return;
  running = true;
  let wait = IDLE;
  try {
    wait = await tick();
  } catch {
    wait = CALM;
  } finally {
    running = false;
  }
  window.clearTimeout(timer);
  timer = window.setTimeout(() => void loop(), wait);
}

/** Cheap check after scrolling: switch to live updates as soon as a bar comes into view. */
export function nudge(): void {
  const now = Date.now();
  if (!idleMode || now - lastNudge < 1000) return;
  lastNudge = now;
  if (watched()) kick();
}

/** Look again now (a view appeared, the tab became visible, an action was done). */
export function kick(): void {
  window.clearTimeout(timer);
  timer = window.setTimeout(() => void loop(), 50);
}

export function start(): void {
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) kick();
  });
  window.addEventListener('hashchange', kick);
  kick();
}
