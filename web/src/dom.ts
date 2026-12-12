// The only way this client builds DOM: elements, attributes and text. No HTML strings, ever (see test/safety.test.ts).
type Child = Node | string | null | undefined | false;
export interface Props {
  class?: string;
  text?: string;
  attrs?: Record<string, string | undefined>;
  on?: Partial<Record<keyof HTMLElementEventMap, (e: Event) => void>>;
}

export function h<K extends keyof HTMLElementTagNameMap>(tag: K, props: Props = {}, ...children: Child[]): HTMLElementTagNameMap[K] {
  const el = document.createElement(tag);
  if (props.class) el.className = props.class;
  if (props.text !== undefined) el.textContent = props.text;
  for (const [k, v] of Object.entries(props.attrs ?? {})) {
    if (v === undefined) continue;
    if (/^on/i.test(k)) throw new Error('event attributes are not allowed');
    if ((k === 'href' || k === 'src') && !safeUrl(v)) continue;
    el.setAttribute(k, v);
  }
  for (const [ev, fn] of Object.entries(props.on ?? {})) if (fn) el.addEventListener(ev, fn as EventListener);
  for (const c of children) if (c) el.append(typeof c === 'string' ? document.createTextNode(c) : c);
  return el;
}

/** Relative app links, same-origin paths, https images and the plugin's own logos only. */
export function safeUrl(u: string): boolean {
  return u.startsWith('#/') || (u.startsWith('/') && !u.startsWith('//')) || /^https:\/\/image\.tmdb\.org\//.test(u)
    || /^https?:\/\/[^/]+\/(?:[A-Za-z0-9_-]+\/)?Items\//.test(u)
    || /^https?:\/\/[^/]+\/(?:[A-Za-z0-9_-]+\/)?DownloadProgress\/Web\/logo-[a-z]+\.svg$/.test(u);
}

export function icon(name: string, cls = ''): HTMLSpanElement {
  return h('span', { class: `material-icons ${name} ${cls}`.trim(), attrs: { 'aria-hidden': 'true' } });
}

export function clear(el: Element): void {
  el.replaceChildren();
}
