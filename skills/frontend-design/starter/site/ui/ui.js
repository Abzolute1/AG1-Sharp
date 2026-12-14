/* Helpers for the kit: icons, theme switch, dialog, tabs, toast, busy buttons, field errors, mobile nav, and the data a
   page keeps (UI.load, UI.save, with the page's sample data for ?seed=1).
   Load once per page, first in <head>, without defer:  <script src="ui/ui.js"></script>
   so that window.UI is ready for the page's own script and any error it throws is recorded for look.html.
   A classic script (not a module), so it also works when a page is opened straight from disk.
   Everything is driven by attributes; window.UI has the same functions for your own script. */
(() => {
  'use strict';

  // Errors of the page's scripts, for look.html: it reads UI.errors.
  const errors = [];
  addEventListener('error', (e) => errors.push(e.message || String(e.error)));
  addEventListener('unhandledrejection', (e) => errors.push(`Unhandled promise rejection: ${e.reason?.message || e.reason}`));

  // 24 x 24, drawn with lines (stroke = currentColor). Use: <svg class="icon" aria-hidden="true"><use href="#i-check"/></svg>
  const DOT = 'stroke-width="3.25"';
  const ICONS = {
    check: '<path d="M5 12.5l4.5 4.5L19 7.5"/>',
    x: '<path d="M6 6l12 12M18 6L6 18"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    minus: '<path d="M5 12h14"/>',
    'chevron-down': '<path d="M6 9l6 6 6-6"/>',
    'chevron-up': '<path d="M6 15l6-6 6 6"/>',
    'chevron-left': '<path d="M15 6l-6 6 6 6"/>',
    'chevron-right': '<path d="M9 6l6 6-6 6"/>',
    'arrow-left': '<path d="M19 12H5M11 6l-6 6 6 6"/>',
    'arrow-right': '<path d="M5 12h14M13 6l6 6-6 6"/>',
    'arrow-up': '<path d="M12 19V5M6 11l6-6 6 6"/>',
    'arrow-down': '<path d="M12 5v14M6 13l6 6 6-6"/>',
    search: '<circle cx="11" cy="11" r="6.5"/><path d="M16 16l4.5 4.5"/>',
    menu: '<path d="M4 7h16M4 12h16M4 17h16"/>',
    more: `<path d="M6 12h.01M12 12h.01M18 12h.01" ${DOT}/>`,
    settings: '<path d="M4 8h8M18 8h2M4 16h2M12 16h8"/><circle cx="15" cy="8" r="2.5"/><circle cx="9" cy="16" r="2.5"/>',
    user: '<circle cx="12" cy="8" r="3.5"/><path d="M5 20a7 7 0 0 1 14 0"/>',
    home: '<path d="M4 11l8-7 8 7"/><path d="M6 9.5V20h12V9.5"/><path d="M10 20v-5h4v5"/>',
    grid: '<rect x="4" y="4" width="7" height="7" rx="1.5"/><rect x="13" y="4" width="7" height="7" rx="1.5"/><rect x="4" y="13" width="7" height="7" rx="1.5"/><rect x="13" y="13" width="7" height="7" rx="1.5"/>',
    list: `<path d="M9 6h11M9 12h11M9 18h11"/><path d="M4.5 6h.01M4.5 12h.01M4.5 18h.01" ${DOT}/>`,
    bell: '<path d="M6 10a6 6 0 0 1 12 0v4l2 3H4l2-3z"/><path d="M10 20a2 2 0 0 0 4 0"/>',
    mail: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3.5 6.5l8.5 6.5 8.5-6.5"/>',
    send: '<path d="M21 3L10 14"/><path d="M21 3l-6.5 18-4.5-7-7-4.5z"/>',
    calendar: '<rect x="3.5" y="5" width="17" height="15" rx="2"/><path d="M3.5 10h17M8 3v4M16 3v4"/>',
    clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7.5V12l3 2"/>',
    chart: '<path d="M4 20h16M7 16.5V12M12 16.5V5.5M17 16.5V9"/>',
    folder: '<path d="M3.5 7a2 2 0 0 1 2-2h4l2 2.5h7a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z"/>',
    file: '<path d="M6 3.5h8l4.5 4.5V19a1.5 1.5 0 0 1-1.5 1.5H6A1.5 1.5 0 0 1 4.5 19V5A1.5 1.5 0 0 1 6 3.5z"/><path d="M14 3.5V8h4.5"/>',
    code: '<path d="M8 7l-5 5 5 5M16 7l5 5-5 5"/>',
    info: `<circle cx="12" cy="12" r="9"/><path d="M12 11v5"/><path d="M12 7.75h.01" ${DOT}/>`,
    help: `<circle cx="12" cy="12" r="9"/><path d="M9.5 9.5a2.5 2.5 0 1 1 3.5 2.3c-.6.3-1 .8-1 1.5v.4"/><path d="M12 16.75h.01" ${DOT}/>`,
    alert: `<path d="M10.3 4.4L2.9 17.5A2 2 0 0 0 4.6 20.5h14.8a2 2 0 0 0 1.7-3L13.7 4.4a2 2 0 0 0-3.4 0z"/><path d="M12 9.5v4"/><path d="M12 16.75h.01" ${DOT}/>`,
    'check-circle': '<circle cx="12" cy="12" r="9"/><path d="M8 12.5l2.5 2.5L16 9.5"/>',
    'x-circle': '<circle cx="12" cy="12" r="9"/><path d="M9 9l6 6M15 9l-6 6"/>',
    edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="M13.5 6.5l4 4"/>',
    trash: '<path d="M4 7h16M9 7V4.5h6V7"/><path d="M6.5 7l1 13h9l1-13"/><path d="M10 11v5M14 11v5"/>',
    copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 8V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v8a2 2 0 0 0 2 2h2"/>',
    link: '<path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1"/><path d="M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/>',
    external: '<path d="M14 4h6v6M20 4l-9 9"/><path d="M18 14v4a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h4"/>',
    download: '<path d="M12 4v11M7 10l5 5 5-5M5 20h14"/>',
    upload: '<path d="M12 15V4M7 9l5-5 5 5M5 20h14"/>',
    filter: '<path d="M4 5h16l-6 7.5V19l-4 1.5v-8z"/>',
    eye: '<path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z"/><circle cx="12" cy="12" r="3"/>',
    lock: '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
    logout: '<path d="M10 20H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h4"/><path d="M15 16l4-4-4-4M19 12H9"/>',
    star: '<path d="M12 3.8l2.3 5.8 6.3.4-4.9 4 1.6 6.1-5.3-3.4-5.3 3.4 1.6-6.1-4.9-4 6.3-.4z"/>',
    sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2.5v2M12 19.5v2M2.5 12h2M19.5 12h2M5.3 5.3l1.4 1.4M17.3 17.3l1.4 1.4M5.3 18.7l1.4-1.4M17.3 6.7l1.4-1.4"/>',
    moon: '<path d="M20 14.5A8 8 0 1 1 9.5 4a8 8 0 0 0 10.5 10.5z"/>',
  };

  const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));
  const icon = (name, cls = 'icon') => `<svg class="${cls}" aria-hidden="true"><use href="#i-${name}"/></svg>`;

  function addIcons() {
    if (document.getElementById('ui-icons')) return;
    const symbols = Object.entries(ICONS).map(([n, d]) => `<symbol id="i-${n}" viewBox="0 0 24 24">${d}</symbol>`).join('');
    document.body.insertAdjacentHTML('afterbegin',
      `<svg id="ui-icons" aria-hidden="true" width="0" height="0" style="position:absolute;overflow:hidden">${symbols}</svg>`);
  }

  // ---- Theme: <button class="btn btn--ghost btn--icon" data-theme-toggle aria-label="Switch theme"></button>
  const KEY = 'ui-theme';
  function theme() {
    const set = document.documentElement.dataset.theme;
    if (set === 'dark' || set === 'light') return set;
    return matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark';
  }
  function setTheme(next) {
    if (next === 'dark' || next === 'light') document.documentElement.dataset.theme = next;
    else delete document.documentElement.dataset.theme;
    try { if (next) localStorage.setItem(KEY, next); else localStorage.removeItem(KEY); } catch { /* no storage */ }
    syncToggles();
  }
  function syncToggles() {
    const now = theme();
    for (const b of $$('[data-theme-toggle]')) {
      const other = now === 'dark' ? 'light' : 'dark';
      b.setAttribute('aria-label', `Switch to ${other} theme`);
      if (b.hasAttribute('data-tip')) b.setAttribute('data-tip', `Switch to ${other} theme`);
      b.innerHTML = icon(now === 'dark' ? 'sun' : 'moon');
    }
  }

  // ---- Dialog: <button data-open="confirm">  <dialog id="confirm" class="dialog" aria-labelledby="confirm-title">  <button data-close>
  function openDialog(id) {
    const d = document.getElementById(id);
    if (d && !d.open) d.showModal();
    return d;
  }
  function initDialogs() {
    document.addEventListener('click', (e) => {
      const opener = e.target.closest('[data-open]');
      if (opener) { openDialog(opener.getAttribute('data-open')); return; }
      const closer = e.target.closest('[data-close]');
      if (closer) { closer.closest('dialog')?.close(closer.value || ''); return; }
      if (e.target instanceof HTMLDialogElement && e.target.open) {
        const r = e.target.getBoundingClientRect();
        const inside = e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom;
        if (!inside) e.target.close('');
      }
    });
  }

  // ---- Tabs: <div class="tabs" role="tablist" aria-label="..."> <button role="tab" id="t1" aria-controls="p1" aria-selected="true">
  //            <div role="tabpanel" id="p1" aria-labelledby="t1" tabindex="0">
  function selectTab(tab, focus) {
    const list = tab.closest('[role="tablist"]');
    for (const t of $$('[role="tab"]', list)) {
      const on = t === tab;
      t.setAttribute('aria-selected', String(on));
      t.tabIndex = on ? 0 : -1;
      const panel = document.getElementById(t.getAttribute('aria-controls'));
      if (panel) panel.hidden = !on;
    }
    if (focus) tab.focus();
  }
  function initTabs() {
    for (const list of $$('[role="tablist"]')) {
      const tabs = $$('[role="tab"]', list);
      const current = tabs.find((t) => t.getAttribute('aria-selected') === 'true') || tabs[0];
      if (current) selectTab(current, false);
      list.addEventListener('click', (e) => { const t = e.target.closest('[role="tab"]'); if (t) selectTab(t, false); });
      list.addEventListener('keydown', (e) => {
        const i = tabs.indexOf(document.activeElement);
        if (i < 0) return;
        const to = { ArrowRight: i + 1, ArrowLeft: i - 1, Home: 0, End: tabs.length - 1 }[e.key];
        if (to === undefined) return;
        e.preventDefault();
        selectTab(tabs[(to + tabs.length) % tabs.length], true);
      });
    }
  }

  // ---- Toast: UI.toast('Saved', { tone: 'success' })   tones: info, success, warning, danger
  const TONE_ICON = { info: 'info', success: 'check-circle', warning: 'alert', danger: 'x-circle' };
  function toast(message, { tone = 'info', timeout = 5000 } = {}) {
    let region = document.querySelector('.toasts');
    if (!region) {
      region = document.createElement('div');
      region.className = 'toasts';
      region.setAttribute('role', 'status');
      region.setAttribute('aria-live', 'polite');
      document.body.append(region);
    }
    const el = document.createElement('div');
    el.className = `toast toast--${tone}`;
    el.innerHTML = `${icon(TONE_ICON[tone] || 'info')}<span class="grow"></span>`
      + `<button class="btn btn--ghost btn--icon btn--sm" type="button" aria-label="Dismiss">${icon('x', 'icon icon--sm')}</button>`;
    el.querySelector('span').textContent = message;
    const remove = () => el.remove();
    el.querySelector('button').addEventListener('click', remove);
    region.append(el);
    if (timeout > 0) setTimeout(remove, timeout);
    return el;
  }

  // ---- Busy button: UI.busy(button, true) while work runs, UI.busy(button, false) after.
  function busy(button, on) {
    button.setAttribute('aria-busy', String(!!on));
    if (on) button.setAttribute('aria-disabled', 'true'); else button.removeAttribute('aria-disabled');
  }

  // ---- Field errors: UI.fieldError(input, 'Enter an email address like name@example.org'); UI.fieldError(input) clears it.
  function fieldError(input, message) {
    const id = `${input.id}-error`;
    let el = document.getElementById(id);
    const described = (input.getAttribute('aria-describedby') || '').split(/\s+/).filter((x) => x && x !== id);
    if (!message) {
      el?.remove();
      input.removeAttribute('aria-invalid');
      if (described.length) input.setAttribute('aria-describedby', described.join(' ')); else input.removeAttribute('aria-describedby');
      return;
    }
    if (!el) {
      el = document.createElement('p');
      el.className = 'field__error';
      el.id = id;
      (input.closest('.field') || input.parentElement).append(el);
    }
    el.innerHTML = `${icon('alert', 'icon icon--sm')}<span></span>`;
    el.querySelector('span').textContent = message;
    input.setAttribute('aria-invalid', 'true');
    input.setAttribute('aria-describedby', [...described, id].join(' '));
  }

  // ---- Mobile navigation: <button class="btn btn--ghost btn--icon nav-toggle" data-nav-toggle aria-label="Menu" aria-expanded="false">
  function initNav() {
    const shell = document.querySelector('.shell');
    const toggles = $$('[data-nav-toggle]');
    if (!shell || !toggles.length) return;
    const set = (open) => {
      shell.toggleAttribute('data-nav-open', open);
      for (const t of toggles) t.setAttribute('aria-expanded', String(open));
    };
    for (const t of toggles) t.addEventListener('click', () => set(!shell.hasAttribute('data-nav-open')));
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') set(false); });
    shell.querySelector('.shell__main')?.addEventListener('click', () => set(false));
  }

  // ---- Data the page keeps. const items = UI.load('items', []);  ...  UI.save('items', items);
  // page.html          what was saved in this browser, or the empty value when nothing was.
  // page.html?seed=0   the empty value: the page as a first visitor sees it. Nothing is saved.
  // page.html?seed=1   the page's sample data, from <script type="application/json" id="seed">{"items": [...]}</script>
  //                    placed before the page's own script. Nothing is saved, so the sample never replaces real data.
  const seedMode = (() => { try { return new URLSearchParams(location.search).get('seed'); } catch { return null; } })();
  const keys = [];
  const copy = (v) => (v === undefined ? v : JSON.parse(JSON.stringify(v)));
  function load(key, empty) {
    if (!keys.includes(key)) keys.push(key);
    if (seedMode === '0') return copy(empty);
    if (seedMode === '1') {
      const el = document.getElementById('seed');
      if (!el) { errors.push(`?seed=1: the page has no <script type="application/json" id="seed"> before its script, so UI.load('${key}') has no sample data`); return copy(empty); }
      let all;
      try { all = JSON.parse(el.textContent); } catch (e) { errors.push(`?seed=1: the seed is not valid JSON: ${e.message}`); return copy(empty); }
      if (!all || !(key in all)) { errors.push(`?seed=1: the seed has no "${key}", which UI.load('${key}') asks for`); return copy(empty); }
      return copy(all[key]);
    }
    try { const raw = localStorage.getItem(key); return raw === null ? copy(empty) : JSON.parse(raw); } catch { return copy(empty); }
  }
  // Returns false when the browser would not store it (private mode, storage full): tell the person it was not kept.
  function save(key, value) {
    if (seedMode === '0' || seedMode === '1') return true;
    try { localStorage.setItem(key, JSON.stringify(value)); return true; } catch { return false; }
  }

  function init() {
    addIcons();
    try { const saved = localStorage.getItem(KEY); if (saved && !document.documentElement.dataset.theme) setTheme(saved); } catch { /* no storage */ }
    syncToggles();
    document.addEventListener('click', (e) => { if (e.target.closest('[data-theme-toggle]')) setTheme(theme() === 'dark' ? 'light' : 'dark'); });
    matchMedia('(prefers-color-scheme: light)').addEventListener('change', syncToggles);
    initDialogs();
    initTabs();
    initNav();
  }

  window.UI = { ICONS: Object.keys(ICONS), icon, theme, setTheme, openDialog, selectTab, toast, busy, fieldError, load, save, keys, errors,
    seed: seedMode === '1' ? 'filled' : seedMode === '0' ? 'empty' : null };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
})();
