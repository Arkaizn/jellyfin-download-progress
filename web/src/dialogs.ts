// Menus, dialogs and the toast of the Downloads page. Native <dialog>, Jellyfin's classes, text only.
import { h, icon } from './dom';
import type { TargetFolder, TargetProfile } from './types';

export interface MenuEntry { text: string; danger?: boolean; disabled?: boolean; run: () => void }

/**
 * A button with a small menu of text buttons. Without `text` the button is the "…" icon; with `text` it is a
 * labelled drop-down in the card button style ("Search again in ▾"). Esc (also with the focus on the toggle) and
 * a click outside close it.
 */
export function moreMenu(label: string, entries: MenuEntry[] | (() => MenuEntry[]), text?: string): HTMLElement {
  const wrap = h('div', { class: 'jdp-more' });
  // 'dialog' borrows the theme's surface colour for the popup
  const menu = h('div', { class: 'jdp-more-menu dialog', attrs: { role: 'menu', hidden: '' } });
  const attrs = { type: 'button', 'aria-label': label, 'aria-haspopup': 'menu', 'aria-expanded': 'false' };
  const toggle = text
    ? h('button', { class: 'emby-button raised jdp-action jdp-drop-toggle', attrs }, h('span', { text }), icon('arrow_drop_down', 'jdp-drop-icon'))
    : h('button', { class: 'emby-button button-flat jdp-more-toggle', attrs }, icon('more_horiz'));
  const close = (): void => {
    menu.hidden = true;
    toggle.setAttribute('aria-expanded', 'false');
    document.removeEventListener('click', outside, true);
  };
  const outside = (e: Event): void => { if (!wrap.contains(e.target as Node)) close(); };
  // a function is asked again each time the menu opens (entries that change, like the library list)
  const fill = (): void => {
    menu.replaceChildren(...(typeof entries === 'function' ? entries() : entries).map(it => h('button', {
      class: `emby-button button-flat jdp-more-item${it.danger ? ' jdp-danger' : ''}`,
      text: it.text,
      attrs: { type: 'button', role: 'menuitem', ...(it.disabled ? { disabled: 'disabled' } : {}) },
      on: { click: () => { close(); it.run(); } },
    })));
  };
  fill();
  toggle.addEventListener('click', () => {
    if (!menu.hidden) { close(); return; }
    if (typeof entries === 'function') fill();
    menu.hidden = false;
    toggle.setAttribute('aria-expanded', 'true');
    document.addEventListener('click', outside, true);
  });
  wrap.addEventListener('keydown', e => {
    if (e.key === 'Escape' && !menu.hidden) { close(); toggle.focus(); }
  });
  wrap.append(toggle, menu);
  return wrap;
}

function openDialog(dlg: HTMLDialogElement, focus: HTMLElement): void {
  document.body.append(dlg);
  if (typeof dlg.showModal === 'function') dlg.showModal();
  else dlg.setAttribute('open', '');
  focus.focus();
}

function closeDialog(dlg: HTMLDialogElement): void {
  if (typeof dlg.close === 'function') dlg.close();
  dlg.remove();
}

/**
 * A small themed confirm dialog. For a risky action (`risk`) the confirm button names it (`label`) and is filled
 * orange (warn) or red (danger); that is also the warning on touch screens. Cancel has the focus.
 */
export function confirmDialog(question: string, risky?: { risk: 'warn' | 'danger'; label: string }): Promise<boolean> {
  return new Promise(resolve => {
    const yes = h('button', {
      class: `emby-button raised button-submit${risky ? ` jdp-yes-${risky.risk}` : ''}`,
      text: risky ? risky.label : 'Yes',
      attrs: { type: 'button' },
    });
    const no = h('button', { class: 'emby-button raised button-cancel', text: 'Cancel', attrs: { type: 'button' } });
    const dlg = h('dialog', { class: 'jdp-dialog dialog', attrs: { 'aria-label': 'Confirm' } },
      h('p', { class: 'jdp-dialog-text', text: question }), h('div', { class: 'jdp-dialog-buttons' }, no, yes));
    const done = (v: boolean): void => {
      closeDialog(dlg);
      resolve(v);
    };
    yes.addEventListener('click', () => done(true));
    no.addEventListener('click', () => done(false));
    dlg.addEventListener('cancel', e => { e.preventDefault(); done(false); });
    openDialog(dlg, no);
  });
}

/** What the Approve / "Add to" dialog returns. */
export interface FolderChoice { folder: TargetFolder; profileId: number | undefined }

/**
 * Approve / "Add to" with a root folder and quality profile choice: one radio per folder (name and path), the
 * suggested one preselected; below them the server's profiles, preset to the chosen folder's default. Picking
 * another folder sets the profile to that folder's default again, also after a profile was picked by hand (as
 * Seerr's own dialog does with its anime folder); so the profile is the last thing to pick. Without profiles only
 * the folder's default is named. Resolves to the choice, or null.
 */
export function folderDialog(question: string, confirm: string, folders: TargetFolder[], profiles: TargetProfile[]): Promise<FolderChoice | null> {
  return new Promise(resolve => {
    const def = folders.find(fo => fo.Suggested) ?? folders[0];
    if (!def) { resolve(null); return; }
    let chosen: TargetFolder = def;
    const select = h('select', { class: 'emby-select-withcolor emby-select jdp-approve-select', attrs: { id: 'jdp-approve-profile-select' } });
    const pick = profiles.length > 0
      ? h('div', { class: 'jdp-approve-profile' },
        h('label', { class: 'jdp-approve-label', text: 'Quality profile', attrs: { for: 'jdp-approve-profile-select' } }), select)
      : h('p', { class: 'jdp-approve-profile fieldDescription' });
    const showProfile = (fo: TargetFolder): void => {
      if (profiles.length === 0) {
        pick.textContent = fo.Profile ? `Quality profile: ${fo.Profile} (default for this folder)` : '';
        return;
      }
      select.replaceChildren(...profiles.map(p => h('option', {
        text: p.Id === fo.ProfileId ? `${p.Name} (default for this folder)` : p.Name,
        attrs: { value: String(p.Id), ...(p.Id === fo.ProfileId ? { selected: '' } : {}) },
      })));
      select.value = String(fo.ProfileId);
    };
    const list = h('div', { class: 'jdp-approve-list', attrs: { role: 'radiogroup', 'aria-label': 'Root folder' } });
    let first: HTMLInputElement | null = null;
    for (const fo of folders) {
      const input = h('input', {
        attrs: { type: 'radio', name: 'jdp-root', value: fo.Path, ...(fo === def ? { checked: '' } : {}) },
        on: { change: () => { chosen = fo; showProfile(fo); } },
      });
      if (fo === def) first = input;
      list.append(h('label', { class: 'jdp-approve-option' }, input,
        h('span', { class: 'jdp-approve-name', text: fo.Name + (fo.Suggested ? ' (suggested)' : '') }),
        h('span', { class: 'jdp-approve-path', text: fo.Path })));
    }
    showProfile(def);
    const yes = h('button', { class: 'emby-button raised button-submit', text: confirm, attrs: { type: 'button' } });
    const no = h('button', { class: 'emby-button raised button-cancel', text: 'Cancel', attrs: { type: 'button' } });
    const dlg = h('dialog', { class: 'jdp-dialog dialog jdp-approve', attrs: { 'aria-label': confirm } },
      h('p', { class: 'jdp-dialog-text', text: question }), list, pick, h('div', { class: 'jdp-dialog-buttons' }, no, yes));
    const done = (v: FolderChoice | null): void => {
      closeDialog(dlg);
      resolve(v);
    };
    yes.addEventListener('click', () => done({ folder: chosen, profileId: profiles.length > 0 ? Number(select.value) : undefined }));
    no.addEventListener('click', () => done(null));
    dlg.addEventListener('cancel', e => { e.preventDefault(); done(null); });
    openDialog(dlg, first ?? no);
  });
}

let toastTimer = 0;

/** A short note at the bottom of the screen ("X moved to Waiting."). */
export function toast(text: string): void {
  let el = document.querySelector<HTMLElement>('.jdp-toast');
  if (!el) {
    el = h('div', { class: 'jdp-toast', attrs: { role: 'status', 'aria-live': 'polite' } });
    document.body.append(el);
  }
  el.textContent = text;
  el.hidden = false;
  window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => { if (el) el.hidden = true; }, 3500);
}
