import * as bars from './bars';
import * as homerow from './homerow';
import * as itemmenu from './itemmenu';
import { mount } from './page';
import * as sidebar from './sidebar';
import * as store from './store';

const mounted = new Map<HTMLElement, () => void>();
let scheduled = false;

function scan(): void {
  scheduled = false;
  for (const root of Array.from(document.querySelectorAll<HTMLElement>('#jdp-downloads-page'))) {
    if (!mounted.has(root)) mounted.set(root, mount(root));
  }
  for (const [root, unmount] of mounted) {
    if (!root.isConnected) {
      unmount();
      mounted.delete(root);
    }
  }
  sidebar.ensure();
  homerow.refresh();
  bars.decorate();
  store.nudge(); // a bar or the row may have just come into view
}

function schedule(): void {
  if (scheduled) return;
  scheduled = true;
  requestAnimationFrame(scan);
}

function init(): void {
  if ((window as unknown as { __jdp?: boolean }).__jdp) return;
  (window as unknown as { __jdp?: boolean }).__jdp = true;
  sidebar.start();
  bars.start();
  homerow.start();
  itemmenu.start();
  store.start();
  new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
  window.addEventListener('scroll', () => store.nudge(), { passive: true, capture: true });
  schedule();
}

if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
else init();
