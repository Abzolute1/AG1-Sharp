// The mockup board (design spec P9.0b, plan revision 177): the harness's own script, never the model's. It lays out one frame for each
// mockup of a folder on one surface that moves as one, takes the owner's gestures at display rate, reloads a frame when its file changes,
// and tells the desktop where everything lies. Nothing a mockup says is ever run by it: names and titles are written as text, each mockup
// lives in a sandboxed frame without its origin, and the only thing it takes from a frame is one fixed word (Esc, while the frame is in use)
// and, on the session's board of the mockup tool (2026-12-10), a mockup's sendPrompt in one exact shape.
(() => {
  'use strict';

  const PROMPT_MOST = 500;
  const PROMPT_MS = 250;

  const MIN_ZOOM = 0.05;
  const MAX_ZOOM = 4;
  const SMALLEST = 120;
  const LARGEST = 8000;
  const EDGE = 6;
  const SNAP = 6;
  const LABEL = 22;
  const FIT_MARGIN = 64;
  const FRAME_MARGIN = 16;
  const REFIT_MS = 1000;
  const MEASURED_MOST = 4000;
  const MEASURES = 12;
  const SETTLE_MS = 160;
  const REPORT_MS = 150;
  const ANIMATE_MS = 220;
  // The surface's dots (2026-12-10): DOT screen pixels apart at 100%, the grid stepping by twos to stay from DOT_LEAST up to, not
  // including, DOT_MOST apart: a window of exactly two centred on DOT (about 17 to 34 px), so that 50%, 100% and 200% all draw DOT.
  const DOT = 24;
  const DOT_LEAST = DOT / Math.SQRT2;
  const DOT_MOST = DOT_LEAST * 2;

  const board = document.getElementById('board');
  const dots = document.getElementById('dots');
  const layer = document.getElementById('layer');
  const overlay = document.getElementById('overlay');
  const ring = document.getElementById('ring');
  const guideX = document.getElementById('guide-x');
  const guideY = document.getElementById('guide-y');
  const empty = document.getElementById('empty');
  const web = window.chrome && window.chrome.webview ? window.chrome.webview : null;
  const still = window.matchMedia('(prefers-reduced-motion: reduce)');

  // The session's own board of the mockup tool's mockups (2026-12-10) lives at /.ag1s/mockups/SESSION/: its list and its mockups' documents
  // lie under that address, each frame is named by the mockup's name, and its stamp is the version it shows.
  const mockups = /^\/\.ag1s\/mockups\/ses_[0-9a-f]{32}\/$/.test(location.pathname);
  const encoded = mockups ? location.pathname.slice(1, -1) : location.pathname.replace(/^\/\.ag1s\/board\//, '').replace(/\/$/, '');
  const folder = mockups ? encoded : encoded.split('/').map(decodeURIComponent).join('/');
  const listing = mockups ? '/' + encoded + '/list' : '/.ag1s/list/' + encoded + '/';
  const shownName = (file) => (mockups ? file.replace(/\.html$/, '') : file);
  let showing = null;

  const view = { x: 48, y: 48, z: 1 };
  const frames = new Map();
  let order = [];
  let top = 0;
  let selected = null;
  let using = null;
  let hovered = null;
  let gesture = null;
  let animation = null;
  let refitUntil = 0;
  // The mockup just shown, fitted again as its measured height arrives, until the owner moves the view or REFIT_MS*3 passes.
  let fitted = null;
  let fittedUntil = 0;
  let space = false;
  let viewed = false;
  let raf = 0;
  let viewDirty = true;
  let overlayDirty = true;
  let settleTimer = 0;
  let reportTimer = 0;

  const post = (message) => { if (web) web.postMessage(message); };
  const clamp = (value, low, high) => Math.min(high, Math.max(low, value));
  const round = (value, places) => { const scale = 10 ** places; return Math.round(value * scale) / scale; };
  const key = (file) => file.toLowerCase();
  const size = () => ({ w: board.clientWidth, h: board.clientHeight });
  const local = (e) => { const r = board.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; };
  const world = (p) => ({ x: (p.x - view.x) / view.z, y: (p.y - view.y) / view.z });
  // On the board of mockups a frame shows its latest version unless the owner stepped back to an earlier one (viewed).
  const latest = (f) => Number(f.stamp);
  const viewing = (f) => (f.viewed ? f.viewed : latest(f));
  const source = (f) => '/' + encoded + '/' + encodeURIComponent(f.file) + '?v=' + encodeURIComponent(mockups ? String(viewing(f)) : f.stamp);

  // ---- Drawing: everything is written in one animation frame, by transforms, so a gesture never lays out a page.

  function schedule() {
    if (!raf) raf = requestAnimationFrame(draw);
  }

  function draw(now) {
    raf = 0;
    if (gesture && gesture.pending) apply(gesture);
    if (animation) step(now);
    if (viewDirty) {
      layer.style.transform = 'translate(' + view.x + 'px,' + view.y + 'px) scale(' + view.z + ')';
      surface();
      viewDirty = false;
      overlayDirty = true;
    }

    if (overlayDirty) {
      overlayDirty = false;
      labels();
    }

    if (animation) schedule();
  }

  // The dots' pitch on the screen at zoom z: DOT*z, doubled or halved into DOT_LEAST <= p < DOT_MOST, so that each dot stays on the
  // surface's own grid as the view zooms. The window is half open and exactly two wide (a doubling or halving is exact), so every zoom
  // has one pitch, a zoom on its edge too.
  function pitch(z) {
    let p = DOT * z;
    while (p < DOT_LEAST) p *= 2;
    while (p >= DOT_MOST) p /= 2;
    return p;
  }

  // The dots move with the view: their layer is only moved, by the view's offset within one pitch, rounded to the display's pixel; its
  // pattern is drawn again only when the pitch changes, as the view zooms.
  let dotPitch = 0;
  function surface() {
    const p = pitch(view.z);
    if (p !== dotPitch) {
      dotPitch = p;
      dots.style.backgroundSize = p + 'px ' + p + 'px';
      dots.style.backgroundPosition = -p / 2 + 'px ' + -p / 2 + 'px';
    }

    const ratio = window.devicePixelRatio || 1;
    const offset = (v) => Math.round((((v % p) + p) % p - p) * ratio) / ratio;
    dots.style.transform = 'translate(' + offset(view.x) + 'px,' + offset(view.y) + 'px)';
  }

  function moved() {
    if (menuFor) closeMenu(false);
    viewDirty = true;
    layer.classList.add('moving');
    clearTimeout(settleTimer);
    settleTimer = setTimeout(settled, SETTLE_MS);
    schedule();
  }

  function settled() {
    if (gesture && gesture.type === 'pan') { settleTimer = setTimeout(settled, SETTLE_MS); return; }
    layer.classList.remove('moving');
    labels(true);
    report();
  }

  function place(f) {
    f.el.style.transform = 'translate(' + f.x + 'px,' + f.y + 'px)';
    f.el.style.zIndex = String(f.z);
  }

  function sized(f) {
    f.el.style.width = f.w + 'px';
    f.el.style.height = f.h + 'px';
  }

  /** The labels and the ring, in screen pixels: each label over its frame, as wide as the frame is drawn, never scaled. */
  function labels(widths) {
    const { w: width, h: height } = size();
    for (const f of order) {
      const sx = view.x + f.x * view.z;
      const sy = view.y + f.y * view.z;
      const sw = f.w * view.z;
      const off = sx > width || sy - LABEL > height || sx + sw < 0 || sy + f.h * view.z < -LABEL;
      if (off !== f.label.hidden) f.label.hidden = off;
      if (off) continue;
      f.label.style.transform = 'translate(' + Math.round(sx) + 'px,' + Math.round(sy - LABEL) + 'px)';
      const shown = Math.max(24, Math.round(sw));
      if (widths || f.labelWidth !== shown) {
        f.labelWidth = shown;
        f.label.style.width = shown + 'px';
        f.label.classList.toggle('narrow', shown < 160);
      }

      if (f === selected) anchor(f, sx, sy, width);
      else if (f.label.style.maxWidth) {
        f.label.style.maxWidth = '';
        f.label.classList.remove('shed', 'folded');
      }
    }

    // A selected label that would lie over another label rises one row above it, so that every label stays whole and can be clicked.
    if (selected && !selected.label.hidden) {
      const over = selected.label.getBoundingClientRect();
      const covers = order.some((f) => {
        if (f === selected || f.label.hidden) return false;
        const r = f.label.getBoundingClientRect();
        return r.left < over.right && r.right > over.left && r.top < over.bottom && r.bottom > over.top;
      });
      if (covers) selected.label.style.transform = 'translate(' + selected.labelLeft + 'px,' + (selected.labelTop - LABEL) + 'px)';
    }

    if (selected) {
      ring.hidden = false;
      ring.classList.toggle('using', using === selected);
      ring.style.transform = 'translate(' + Math.round(view.x + selected.x * view.z - 2) + 'px,' + Math.round(view.y + selected.y * view.z - 2) + 'px)';
      ring.style.width = Math.round(selected.w * view.z + 4) + 'px';
      ring.style.height = Math.round(selected.h * view.z + 4) + 'px';
    } else {
      ring.hidden = true;
    }
  }

  /**
   * The selected label starts at its own frame's left edge, so that what it offers is read as that frame's (2026-12-10). To fit between
   * that edge and the pane's right edge it sheds, in order, its title, then Try, Open and Save into one More menu; the name, the versions,
   * Approve and Ask for changes stay. When even that does not fit, the board pans once, just enough to bring it in with the frame still
   * whole at its left; only when it cannot does the label move left, no further than it must to stay in the pane.
   */
  function anchor(f, sx, sy, width) {
    // Measure the actions before capping the selected label. Its padding belongs inside the pane.
    f.label.style.maxWidth = '';
    const start = Math.max(4, Math.round(sx));
    const room = width - 4 - start;
    f.label.classList.remove('shed', 'folded');
    if (f.label.offsetWidth > room) f.label.classList.add('shed');
    if (f.label.offsetWidth > room) f.label.classList.add('folded');
    f.label.style.maxWidth = Math.max(0, width - 8) + 'px';
    const need = f.label.offsetWidth;
    f.labelLeft = need <= room ? start : Math.max(4, width - 4 - need);
    f.labelTop = Math.round(sy - LABEL);
    if (f.labelLeft !== Math.round(sx)) f.label.style.transform = 'translate(' + f.labelLeft + 'px,' + f.labelTop + 'px)';
    if (menuFor === f && !f.label.classList.contains('folded')) closeMenu(false);
    // Only the first still layout after a selection may pan: a later Fit or zoom by the owner is left as they made it.
    if (!f.panned && !gesture && !animation) {
      f.panned = true;
      const shift = sx - f.labelLeft;
      if (shift > 0.5) requestAnimationFrame(() => {
        if (selected === f && !gesture && !animation) go({ z: view.z, x: view.x - shift, y: view.y }, true);
      });
    }
  }

  // ---- The More menu of a selected label that has folded Try, Open and Save into it.

  const menu = document.createElement('div');
  menu.className = 'menu';
  menu.setAttribute('role', 'menu');
  menu.hidden = true;
  overlay.append(menu);
  let menuFor = null;

  function openMenu(f) {
    if (menuFor) closeMenu(false);
    menuFor = f;
    for (const act of f.extras) {
      if (act.hidden) continue;
      const item = button('act item', act.textContent, act.getAttribute('aria-label'));
      item.setAttribute('role', 'menuitem');
      item.addEventListener('click', (e) => { e.stopPropagation(); closeMenu(false); act.click(); });
      menu.append(item);
    }

    menu.hidden = false;
    const at = f.more.getBoundingClientRect();
    const box = overlay.getBoundingClientRect();
    menu.style.left = Math.max(4, Math.min(at.left - box.left, box.width - menu.offsetWidth - 4)) + 'px';
    menu.style.top = Math.round(at.bottom - box.top + 4) + 'px';
    f.more.setAttribute('aria-expanded', 'true');
    menu.firstElementChild?.focus();
  }

  function closeMenu(refocus) {
    const f = menuFor;
    if (!f) return;
    menuFor = null;
    menu.hidden = true;
    menu.replaceChildren();
    f.more.setAttribute('aria-expanded', 'false');
    if (refocus) f.more.focus();
  }

  menu.addEventListener('keydown', (e) => {
    const items = [...menu.children];
    const at = items.indexOf(document.activeElement);
    if (e.key === 'Tab') { closeMenu(false); return; }
    e.stopPropagation();
    if (e.key === 'Escape') { e.preventDefault(); closeMenu(true); }
    else if (e.key === 'ArrowDown') { e.preventDefault(); items[(at + 1) % items.length].focus(); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); items[(at - 1 + items.length) % items.length].focus(); }
    else if (e.key === 'Home') { e.preventDefault(); items[0].focus(); }
    else if (e.key === 'End') { e.preventDefault(); items[items.length - 1].focus(); }
  });

  menu.addEventListener('focusout', (e) => {
    if (menuFor && !menu.contains(e.relatedTarget) && e.relatedTarget !== menuFor.more) closeMenu(false);
  });

  document.addEventListener('pointerdown', (e) => {
    if (menuFor && !menu.contains(e.target) && e.target !== menuFor.more) closeMenu(false);
  }, true);

  // ---- Frames: made from the folder's list, reloaded behind the old document when their file changes, removed when it goes.

  function make(item) {
    const f = { file: item.file, title: item.title, titles: mockups && Array.isArray(item.titles) ? item.titles : null, stamp: item.stamp, versions: item.versions, x: item.x, y: item.y, w: item.width, h: item.height, sized: item.sized, measured: mockups && item.measured === true, loaded: false, z: ++top, mark: '' };
    f.el = document.createElement('div');
    f.el.className = 'frame';
    f.el.dataset.file = f.file;
    f.label = document.createElement('div');
    f.label.className = 'label';
    f.label.dataset.file = f.file;
    f.name = button('name', shownName(f.file), shownName(f.file));
    f.versionEl = text('version');
    f.titleEl = text('title');
    f.markEl = text('mark');
    f.modeEl = text('mode');
    const tryIt = button('act try', 'Try', 'Try ' + f.file + ' in place');
    const open = button('act open', 'Open', 'Open ' + f.file + ' at full size');
    tryIt.addEventListener('click', (e) => { e.stopPropagation(); pick(f); use(f); });
    open.addEventListener('click', (e) => { e.stopPropagation(); pick(f); post({ type: 'open', file: f.file }); });
    f.name.addEventListener('click', () => {
      // Clicking the same frame again after Fit is a fresh request to see its actions.
      if (selected === f) { f.panned = false; overlayDirty = true; schedule(); }
      pick(f);
    });
    f.name.addEventListener('focus', () => select(f));
    // A mockup's versions (2026-12-10): the label steps back and forth between them, and every version stays reachable.
    f.back = button('act step back', '‹', 'Version before, of ' + shownName(f.file));
    f.forward = button('act step forward', '›', 'Version after, of ' + shownName(f.file));
    f.back.addEventListener('click', (e) => { e.stopPropagation(); select(f); stepVersion(f, -1); });
    f.forward.addEventListener('click', (e) => { e.stopPropagation(); select(f); stepVersion(f, 1); });
    // What the frame is, then a thin line, then what the owner can do with it.
    const sep = document.createElement('span');
    sep.className = 'sep';
    sep.setAttribute('aria-hidden', 'true');
    f.label.append(f.name, f.back, f.versionEl, f.forward, f.titleEl, f.markEl, f.modeEl, sep);
    // Try, Open and Save fold into More when the label must be narrower to start at its frame.
    f.more = button('act more', 'More', 'More for ' + shownName(f.file));
    f.more.tabIndex = 0;
    f.more.setAttribute('aria-haspopup', 'menu');
    f.more.setAttribute('aria-expanded', 'false');
    f.more.addEventListener('click', (e) => { e.stopPropagation(); select(f); if (menuFor === f) closeMenu(true); else openMenu(f); });
    f.more.addEventListener('keydown', (e) => {
      if (e.key === 'Enter' || e.key === ' ' || e.key === 'ArrowDown') { e.preventDefault(); e.stopPropagation(); openMenu(f); }
    });
    f.more.addEventListener('keyup', (e) => { if (e.key === ' ') { e.preventDefault(); e.stopPropagation(); } });
    f.extras = [tryIt, open];
    if (!mockups) f.label.append(tryIt, open, f.more);
    if (mockups) {
      // The owner's answer to a mockup (2026-12-10), naming the version its frame shows: Approve sends it, Ask for changes names it in
      // the message box. Approve, the point of the board, comes first and stands out; Try, Open and Save are quieter.
      const approve = button('act approve', 'Approve', 'Approve ' + shownName(f.file));
      const ask = button('act ask', 'Ask', 'Ask for changes to ' + shownName(f.file));
      const rest = document.createElement('span');
      rest.className = 'askWords';
      rest.textContent = ' for changes';
      ask.append(rest);
      ask.title = 'Ask for changes';
      approve.addEventListener('click', (e) => { e.stopPropagation(); select(f); post({ type: 'approve', file: f.file, version: viewing(f) }); });
      ask.addEventListener('click', (e) => { e.stopPropagation(); select(f); post({ type: 'ask', file: f.file, version: viewing(f) }); });
      // Save keeps the version shown, as a page or a picture, where the owner chooses in the desktop's save dialog.
      const keep = button('act keep', 'Save', 'Save ' + shownName(f.file) + ' as a page or a picture');
      keep.addEventListener('click', (e) => { e.stopPropagation(); select(f); post({ type: 'keep', file: f.file, version: viewing(f) }); });
      f.extras.push(keep);
      f.label.append(approve, ask, tryIt, open, keep, f.more);
    }
    overlay.append(f.label);
    layer.append(f.el);
    titled(f);
    sized(f);
    place(f);
    load(f, true);
    frames.set(key(f.file), f);
    order.push(f);
    return f;
  }

  function button(className, words, name) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = className;
    b.textContent = words;
    b.setAttribute('aria-label', name);
    b.tabIndex = className === 'name' ? 0 : -1;
    return b;
  }

  function text(className) {
    const span = document.createElement('span');
    span.className = className;
    span.hidden = true;
    return span;
  }

  /** The title of the version a frame shows: a mockup's own for that version when the Host knows it, else the frame's. */
  function shownTitle(f) {
    const own = mockups && Array.isArray(f.titles) ? f.titles[viewing(f) - 1] : '';
    return typeof own === 'string' && own ? own : f.title;
  }

  /** The title beside the name, where it adds something; the mark of a script error or a page that did not load; the mode. */
  function titled(f) {
    const plain = f.file.replace(/\.[^.]+$/, '').toLowerCase();
    const shown = shownTitle(f);
    const title = shown && shown.toLowerCase() !== plain ? shown : '';
    f.titleEl.textContent = title;
    f.titleEl.hidden = !title;
    const many = mockups && latest(f) > 1;
    f.versionEl.textContent = !mockups ? '' : many ? 'v' + viewing(f) + ' of ' + latest(f) : 'v' + viewing(f);
    f.versionEl.hidden = !mockups;
    f.back.hidden = !many || viewing(f) <= 1;
    f.forward.hidden = !many || viewing(f) >= latest(f);
    f.markEl.textContent = f.mark;
    f.markEl.hidden = !f.mark;
    f.modeEl.textContent = using === f ? 'Trying it · Esc to stop' : '';
    f.modeEl.hidden = using !== f;
    f.label.classList.toggle('using', using === f);
  }

  /**
   * A new document for the frame: the first fades in; a later one loads behind the one shown and takes its place once loaded. A frame
   * whose document leaves its file (its own script went elsewhere, which the board's rules turn into an empty page) is shown its file
   * again: at once while it is arranged, when the owner stops trying it otherwise, and a few times at most for one version of the file.
   */
  function load(f, first) {
    const frame = document.createElement('iframe');
    frame.setAttribute('sandbox', 'allow-scripts');
    frame.setAttribute('referrerpolicy', 'no-referrer');
    frame.setAttribute('allow', '');
    frame.setAttribute('loading', 'eager');
    frame.title = f.file;
    frame.tabIndex = using === f ? 0 : -1;
    const old = f.frame;
    let loads = 0;
    frame.addEventListener('load', () => {
      if (f.frame !== frame) return;
      if (++loads > 1) { left(f); return; }
      frame.classList.add('shown');
      if (old && old.isConnected) old.remove();
      f.loaded = true;
      report();
    }, { once: false });
    if (!first && old) {
      frame.classList.add('shown');
      f.el.insertBefore(frame, old);
    } else {
      f.el.append(frame);
    }

    f.frame = frame;
    f.measures = 0;
    frame.src = source(f);
  }

  /** Shows the mockup's version before or after the one shown, loaded behind it as a revision is; its latest shows as itself. */
  function stepVersion(f, by) {
    if (!mockups) return;
    const wanted = viewing(f) + by;
    if (wanted < 1 || wanted > latest(f)) return;
    f.viewed = wanted === latest(f) ? 0 : wanted;
    f.loaded = false;
    f.returns = 0;
    titled(f);
    load(f, false);
    report();
  }

  /**
   * A mockup that gave no height is drawn as tall as its content says, within SMALLEST and MEASURED_MOST, and at most MEASURES times for
   * one document, so that content as tall as its frame cannot grow it for ever; the mockup just shown is fitted to it again.
   */
  function measured(f, height) {
    if (!f.measured || f.sized || f.frame === undefined || (f.measures = (f.measures || 0) + 1) > MEASURES) return;
    const h = clamp(Math.ceil(height), SMALLEST, MEASURED_MOST);
    f.tall = h;
    if (h === f.h) return;
    f.h = h;
    sized(f);
    overlayDirty = true;
    schedule();
    if (fitted === f && performance.now() < fittedUntil) fitFrame(f, false, 1);
    report();
  }

  function left(f) {
    if (using === f) { f.left = true; return; }
    if ((f.returns = (f.returns || 0) + 1) <= 3) load(f, false);
  }

  function remove(f) {
    if (using === f) using = null;
    if (selected === f) pick(null);
    if (hovered === f) hovered = null;
    f.el.remove();
    f.label.remove();
    frames.delete(key(f.file));
    order = order.filter((one) => one !== f);
  }

  /** Takes the folder's list: new frames where the Host placed them, changed files loaded again, gone files removed. */
  function take(list) {
    const seen = new Set();
    let changed = false;
    for (const item of list.frames) {
      if (typeof item.file !== 'string') continue;
      seen.add(key(item.file));
      const f = frames.get(key(item.file));
      if (!f) {
        make(item);
        changed = true;
        continue;
      }

      f.titles = mockups && Array.isArray(item.titles) ? item.titles : null;
      if (f.title !== item.title) { f.title = item.title; titled(f); }
      // A measured mockup keeps the height its content last gave, until its new version says another.
      f.measured = mockups && item.measured === true;
      const height = f.measured && f.tall ? f.tall : item.height;
      if (!f.sized && (f.w !== item.width || f.h !== height)) { f.w = item.width; f.h = height; sized(f); changed = true; }
      if (f.versions !== item.versions) f.versions = item.versions;
      // A new version of a mockup is shown, whichever earlier one the owner was looking at.
      if (f.stamp !== item.stamp) { f.stamp = item.stamp; f.viewed = 0; f.loaded = false; f.returns = 0; titled(f); load(f, false); changed = true; }
    }

    for (const f of [...order]) {
      if (!seen.has(key(f.file))) { remove(f); changed = true; }
    }

    if (!viewed) {
      viewed = true;
      if (list.view && isFinite(list.view.zoom)) {
        view.x = list.view.x; view.y = list.view.y; view.z = clamp(list.view.zoom, MIN_ZOOM, MAX_ZOOM);
        moved();
      } else {
        fit(order, false);
      }
    }

    empty.hidden = order.length > 0;
    empty.textContent = mockups ? 'No mockups yet. Ask for one.' : 'No mockups yet. Ask for one, or put an .html or .svg file in ' + folder + '/.';
    overlayDirty = true;
    schedule();
    show();
    if (changed) report();
  }

  /**
   * The mockup tool showed a mockup (2026-12-10): once the board has its version, the frame is selected and the view fitted to it, at
   * 100% at most. The board waits for the list when the desktop's word came first.
   */
  function show() {
    if (!showing) return;
    const f = frames.get(key(showing.file));
    if (!f || !(latest(f) >= showing.version)) return;
    // An earlier version asked for is shown in the frame, as the owner's own step back would.
    if (showing.version !== viewing(f)) stepVersion(f, showing.version - viewing(f));
    showing = null;
    select(f);
    fitFrame(f, true, 1);
    fitted = f;
    fittedUntil = performance.now() + 3 * REFIT_MS;
  }

  async function listen() {
    let after = null;
    let wait = 1000;
    for (;;) {
      try {
        const answer = await fetch(listing + (after === null ? '' : '?after=' + after), { cache: 'no-store' });
        if (answer.status === 404) {
          for (const f of [...order]) remove(f);
          empty.hidden = false;
          empty.textContent = mockups ? 'This chat\'s mockups are not open here any more.' : 'The folder ' + folder + '/ is not there any more.';
          report();
          return;
        }

        const list = await answer.json();
        take(list);
        after = list.version;
        wait = 1000;
      } catch {
        await new Promise((done) => setTimeout(done, wait));
        wait = Math.min(wait * 2, 30000);
      }
    }
  }

  // ---- Selection, use and the view.

  /**
   * The owner pointed at a frame, or at the empty board (plan revision 184): it is selected, and the desktop names its file in the message
   * box in the place of the one named before, or takes that one out. Only a click points; moving or resizing a frame says nothing.
   */
  function pick(f) {
    select(f);
    post({ type: 'pick', file: f ? f.file : null });
  }

  function select(f) {
    if (selected === f) return;
    if (menuFor) closeMenu(false);
    if (selected) selected.label.classList.remove('selected', 'shed', 'folded');
    if (f) f.panned = false;
    if (using && using !== f) stopUsing();
    selected = f;
    if (f) {
      f.label.classList.add('selected');
      f.z = ++top;
      place(f);
    }

    overlayDirty = true;
    schedule();
    report();
  }

  function use(f) {
    if (using === f) return;
    if (using) stopUsing();
    using = f;
    f.el.classList.add('using');
    f.frame.tabIndex = 0;
    titled(f);
    overlayDirty = true;
    schedule();
  }

  function stopUsing() {
    const f = using;
    if (!f) return;
    using = null;
    f.el.classList.remove('using');
    f.frame.tabIndex = -1;
    if (f.left) { f.left = false; load(f, false); }
    titled(f);
    overlayDirty = true;
    schedule();
    board.focus({ preventScroll: true });
  }

  function zoomAt(p, z) {
    const next = clamp(z, MIN_ZOOM, MAX_ZOOM);
    view.x = p.x - (p.x - view.x) * (next / view.z);
    view.y = p.y - (p.y - view.y) * (next / view.z);
    view.z = next;
    moved();
  }

  /**
   * Shows the frames whole, at 100% at most (2 for one frame), centred, with a margin of FIT_MARGIN screen pixels all round the frames and
   * the labels over the top row; animated unless the owner asked for less motion.
   */
  function fit(list, animate, most) {
    if (!list.length) return;
    const { w, h } = size();
    if (w < 8 || h < 8) { requestAnimationFrame(() => fit(list, animate, most)); return; }
    const left = Math.min(...list.map((f) => f.x));
    const topEdge = Math.min(...list.map((f) => f.y));
    const right = Math.max(...list.map((f) => f.x + f.w));
    const bottom = Math.max(...list.map((f) => f.y + f.h));
    const z = clamp(Math.min((w - 2 * FIT_MARGIN) / (right - left), (h - 2 * FIT_MARGIN - LABEL) / (bottom - topEdge), most || 1), MIN_ZOOM, MAX_ZOOM);
    go({ z, x: (w - (right - left) * z) / 2 - left * z, y: (h - (bottom - topEdge) * z + LABEL) / 2 - topEdge * z }, animate);
  }

  /**
   * Shows one frame as large as it reads well: its own box, not its label row, across the pane less FRAME_MARGIN a side, at `most` at most,
   * its label just over it; centred when it is in view whole, else its top just under the label, for the owner to move down.
   */
  function fitFrame(f, animate, most) {
    const { w, h } = size();
    if (w < 8 || h < 8) { requestAnimationFrame(() => fitFrame(f, animate, most)); return; }
    const z = clamp(Math.min((w - 2 * FRAME_MARGIN) / f.w, most || 1), MIN_ZOOM, MAX_ZOOM);
    const whole = f.h * z + LABEL + 2 * FRAME_MARGIN <= h;
    const y = whole ? (h - f.h * z + LABEL) / 2 - f.y * z : FRAME_MARGIN + LABEL - f.y * z;
    go({ z, x: (w - f.w * z) / 2 - f.x * z, y }, animate);
  }

  function actual() {
    const { w, h } = size();
    const centre = selected ? { x: selected.x + selected.w / 2, y: selected.y + selected.h / 2 } : world({ x: w / 2, y: h / 2 });
    go({ z: 1, x: w / 2 - centre.x, y: h / 2 - centre.y }, true);
  }

  function zoomBy(factor) {
    const { w, h } = size();
    const at = { x: w / 2, y: h / 2 };
    const z = clamp(view.z * factor, MIN_ZOOM, MAX_ZOOM);
    go({ z, x: at.x - (at.x - view.x) * (z / view.z), y: at.y - (at.y - view.y) * (z / view.z) }, true);
  }

  /** Moves the view to a target, in even steps of zoom with the centre gliding between the two, or at once. */
  function go(target, animate) {
    if (!animate || still.matches) {
      animation = null;
      view.x = target.x; view.y = target.y; view.z = target.z;
      moved();
      return;
    }

    const { w, h } = size();
    const from = { z: view.z, c: world({ x: w / 2, y: h / 2 }) };
    const to = { z: target.z, c: { x: (w / 2 - target.x) / target.z, y: (h / 2 - target.y) / target.z } };
    animation = { from, to, start: performance.now() };
    moved();
  }

  function step(now) {
    const { w, h } = size();
    const t = Math.min(1, (now - animation.start) / ANIMATE_MS);
    const e = 1 - (1 - t) ** 3;
    const { from, to } = animation;
    view.z = Math.exp(Math.log(from.z) + (Math.log(to.z) - Math.log(from.z)) * e);
    const cx = from.c.x + (to.c.x - from.c.x) * e;
    const cy = from.c.y + (to.c.y - from.c.y) * e;
    view.x = w / 2 - cx * view.z;
    view.y = h / 2 - cy * view.z;
    viewDirty = true;
    if (t >= 1) { animation = null; moved(); }
  }

  // ---- Gestures: the pointer is captured, its moves are taken once an animation frame, and only transforms change while it moves.

  function hit(p) {
    const w = world(p);
    const m = EDGE / view.z;
    const stacked = order.slice().sort((a, b) => a.z - b.z);
    for (let i = stacked.length - 1; i >= 0; i--) {
      const f = stacked[i];
      if (w.x < f.x - m || w.x > f.x + f.w + m || w.y < f.y - m || w.y > f.y + f.h + m) continue;
      const big = f.w * view.z > 4 * EDGE && f.h * view.z > 4 * EDGE;
      const edges = big ? { l: Math.abs(w.x - f.x) <= m, r: Math.abs(w.x - f.x - f.w) <= m, t: Math.abs(w.y - f.y) <= m, b: Math.abs(w.y - f.y - f.h) <= m } : null;
      const onEdge = edges && (edges.l || edges.r || edges.t || edges.b);
      const inside = w.x >= f.x && w.x <= f.x + f.w && w.y >= f.y && w.y <= f.y + f.h;
      if (!onEdge && !inside) continue;
      if (using === f && inside && !onEdge) return null;
      return { f, edges: onEdge ? edges : null };
    }

    return null;
  }

  function cursorOf(edges) {
    if (!edges) return '';
    if ((edges.l && edges.t) || (edges.r && edges.b)) return 'nwse-resize';
    if ((edges.r && edges.t) || (edges.l && edges.b)) return 'nesw-resize';
    return edges.l || edges.r ? 'ew-resize' : 'ns-resize';
  }

  function begin(type, e, p, f, edges) {
    animation = null;
    gesture = { type, id: e.pointerId, start: p, last: p, f, edges, alt: e.altKey, origin: f ? { x: f.x, y: f.y, w: f.w, h: f.h } : null, view: { x: view.x, y: view.y }, live: type === 'pan', pending: false };
    board.setPointerCapture(e.pointerId);
    if (type === 'pan') { board.classList.add('grabbing'); layer.classList.add('moving'); }
  }

  function apply(g) {
    g.pending = false;
    const dx = g.last.x - g.start.x;
    const dy = g.last.y - g.start.y;
    if (!g.live) {
      if (Math.abs(dx) + Math.abs(dy) < 3) return;
      g.live = true;
      if (g.type === 'move') g.f.el.classList.add('dragged');
    }

    if (g.type === 'pan') {
      view.x = g.view.x + dx;
      view.y = g.view.y + dy;
      moved();
      return;
    }

    const f = g.f;
    if (g.type === 'move') {
      let x = g.origin.x + dx / view.z;
      let y = g.origin.y + dy / view.z;
      if (g.alt) guides(null, null); else [x, y] = snap(f, x, y);
      f.x = x; f.y = y;
      place(f);
    } else {
      const o = g.origin;
      let { x, y, w, h } = o;
      if (g.edges.r) w = clamp(o.w + dx / view.z, SMALLEST, LARGEST);
      if (g.edges.l) { w = clamp(o.w - dx / view.z, SMALLEST, LARGEST); x = o.x + o.w - w; }
      if (g.edges.b) h = clamp(o.h + dy / view.z, SMALLEST, LARGEST);
      if (g.edges.t) { h = clamp(o.h - dy / view.z, SMALLEST, LARGEST); y = o.y + o.h - h; }
      f.x = x; f.y = y; f.w = w; f.h = h; f.sized = true;
      place(f);
      sized(f);
    }

    overlayDirty = true;
  }

  /** Lines up the moved frame's edges or centre with a neighbour's when within a few screen pixels; never exactly onto one. */
  function snap(f, x, y) {
    const t = SNAP / view.z;
    let bestX = null;
    let bestY = null;
    for (const o of order) {
      if (o === f) continue;
      for (const [mine, at] of [[x, 0], [x + f.w / 2, f.w / 2], [x + f.w, f.w]]) {
        for (const theirs of [o.x, o.x + o.w / 2, o.x + o.w]) {
          const d = theirs - mine;
          if (Math.abs(d) < t && (!bestX || Math.abs(d) < Math.abs(bestX.d))) bestX = { d, line: theirs, o, at };
        }
      }

      for (const [mine, at] of [[y, 0], [y + f.h / 2, f.h / 2], [y + f.h, f.h]]) {
        for (const theirs of [o.y, o.y + o.h / 2, o.y + o.h]) {
          const d = theirs - mine;
          if (Math.abs(d) < t && (!bestY || Math.abs(d) < Math.abs(bestY.d))) bestY = { d, line: theirs, o, at };
        }
      }
    }

    let nx = bestX ? x + bestX.d : x;
    let ny = bestY ? y + bestY.d : y;
    if (bestX && bestY && order.some((o) => o !== f && o.x === nx && o.y === ny && o.w === f.w && o.h === f.h)) {
      ny = y;
      bestY = null;
    }

    guides(bestX && { x: nx + bestX.at, from: Math.min(ny, bestX.o.y), to: Math.max(ny + f.h, bestX.o.y + bestX.o.h) },
      bestY && { y: ny + bestY.at, from: Math.min(nx, bestY.o.x), to: Math.max(nx + f.w, bestY.o.x + bestY.o.w) });
    return [nx, ny];
  }

  function guides(vertical, horizontal) {
    guideX.hidden = !vertical;
    guideY.hidden = !horizontal;
    if (vertical) {
      guideX.style.transform = 'translate(' + Math.round(view.x + vertical.x * view.z) + 'px,' + Math.round(view.y + vertical.from * view.z) + 'px)';
      guideX.style.width = '1px';
      guideX.style.height = Math.round((vertical.to - vertical.from) * view.z) + 'px';
    }

    if (horizontal) {
      guideY.style.transform = 'translate(' + Math.round(view.x + horizontal.from * view.z) + 'px,' + Math.round(view.y + horizontal.y * view.z) + 'px)';
      guideY.style.height = '1px';
      guideY.style.width = Math.round((horizontal.to - horizontal.from) * view.z) + 'px';
    }
  }

  function end(e) {
    const g = gesture;
    if (!g || e.pointerId !== g.id) return;
    if (g.pending) apply(g);
    gesture = null;
    if (board.hasPointerCapture(e.pointerId)) board.releasePointerCapture(e.pointerId);
    board.classList.remove('grabbing');
    guides(null, null);
    if (g.f) {
      g.f.el.classList.remove('dragged');
      g.f.x = Math.round(g.f.x); g.f.y = Math.round(g.f.y); g.f.w = Math.round(g.f.w); g.f.h = Math.round(g.f.h);
      place(g.f);
      sized(g.f);
    }

    overlayDirty = true;
    schedule();
    const clicked = Math.abs(g.last.x - g.start.x) + Math.abs(g.last.y - g.start.y) < 3;
    if (g.f && !g.live && !g.picked && e.type === 'pointerup') pick(g.f);
    else if (g.blank && clicked && e.type === 'pointerup') pick(null);
    if (g.live) {
      if (g.type === 'pan') settled(); else report();
    }
  }

  board.addEventListener('pointerdown', (e) => {
    fitted = null;
    if (e.target.closest('.act, .menu')) return;
    board.focus({ preventScroll: true });
    const p = local(e);
    if (e.button === 1 || (e.button === 0 && space)) {
      e.preventDefault();
      begin('pan', e, p);
      return;
    }

    if (e.button !== 0) return;
    const label = e.target.closest('.label');
    const found = label ? { f: frames.get(key(label.dataset.file)), edges: null } : hit(p);
    if (!found || !found.f) {
      if (using) stopUsing();
      begin('pan', e, p);
      gesture.blank = true;
      return;
    }

    if (using && using !== found.f) stopUsing();
    // Pressing another frame points at it at once, drag or not, so the message box follows the selection; a click on the selected one
    // points at it again, which names it again after the owner took it out of the message or sent it.
    const another = selected !== found.f;
    if (another) pick(found.f); else select(found.f);
    begin(found.edges ? 'resize' : 'move', e, p, found.f, found.edges);
    gesture.picked = another;
  });

  board.addEventListener('pointermove', (e) => {
    const p = local(e);
    if (gesture && e.pointerId === gesture.id) {
      gesture.last = p;
      gesture.alt = e.altKey;
      gesture.pending = true;
      schedule();
      return;
    }

    if (e.pointerType === 'touch' || space) return;
    const found = e.target.closest('.label') ? null : hit(p);
    const f = found ? found.f : null;
    if (f !== hovered) {
      if (hovered) hovered.el.classList.remove('hover');
      hovered = f;
      if (f) f.el.classList.add('hover');
    }

    const cursor = cursorOf(found && found.edges);
    if (board.style.cursor !== cursor) board.style.cursor = cursor;
  });

  board.addEventListener('pointerup', end);
  board.addEventListener('pointercancel', end);
  board.addEventListener('lostpointercapture', end);
  board.addEventListener('auxclick', (e) => { if (e.button === 1) e.preventDefault(); });
  board.addEventListener('mousedown', (e) => { if (e.button === 1) e.preventDefault(); });

  board.addEventListener('dblclick', (e) => {
    if (e.target.closest('.act')) return;
    const found = e.target.closest('.label') ? { f: frames.get(key(e.target.closest('.label').dataset.file)) } : hit(local(e));
    if (found && found.f && !found.edges) { select(found.f); use(found.f); }
  });

  board.addEventListener('wheel', (e) => {
    fitted = null;
    e.preventDefault();
    animation = null;
    const unit = e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? size().h : 1;
    if (e.ctrlKey) {
      zoomAt(local(e), view.z * Math.exp(-e.deltaY * unit * 0.002));
      return;
    }

    let dx = e.deltaX * unit;
    let dy = e.deltaY * unit;
    if (e.shiftKey && !dx) { dx = dy; dy = 0; }
    view.x -= dx;
    view.y -= dy;
    moved();
  }, { passive: false });

  board.addEventListener('keydown', (e) => {
    if (e.ctrlKey || e.metaKey) {
      if (e.key === '=' || e.key === '+' || e.key === '-' || e.key === '0') e.preventDefault();
      return;
    }

    const nudge = e.shiftKey ? 10 : 1;
    switch (e.key) {
      case ' ':
        e.preventDefault();
        if (!space) { space = true; board.classList.add('space'); }
        return;
      case '1':
        actual();
        break;
      case '0':
      case '!':
        fit(order, true);
        break;
      case 'f':
      case 'F':
        if (selected) fitFrame(selected, true, 2);
        break;
      case '+':
      case '=':
        zoomBy(1.25);
        break;
      case '-':
        zoomBy(0.8);
        break;
      case 'Enter':
        if (selected) post({ type: 'open', file: selected.file });
        break;
      case 'Escape':
        if (using) stopUsing(); else if (selected) pick(null);
        break;
      case 'ArrowLeft':
      case 'ArrowRight':
      case 'ArrowUp':
      case 'ArrowDown':
        if (!selected) return;
        selected.x += e.key === 'ArrowLeft' ? -nudge : e.key === 'ArrowRight' ? nudge : 0;
        selected.y += e.key === 'ArrowUp' ? -nudge : e.key === 'ArrowDown' ? nudge : 0;
        place(selected);
        overlayDirty = true;
        schedule();
        report();
        break;
      default:
        return;
    }

    e.preventDefault();
  });

  board.addEventListener('keyup', (e) => {
    if (e.key === ' ') { space = false; board.classList.remove('space'); }
  });

  window.addEventListener('blur', () => { space = false; board.classList.remove('space'); });
  // The pane was just given a new width and the desktop asked for a fit: the board is fitted again once the page has its new size.
  window.addEventListener('resize', () => {
    overlayDirty = true;
    schedule();
    if (performance.now() < refitUntil) fit(order, false);
    else if (fitted && performance.now() < fittedUntil) fitFrame(fitted, false, 1);
  });

  // ---- The desktop: what the board says, and what it is told. Every message from it is checked for its shape.

  function report() {
    clearTimeout(reportTimer);
    reportTimer = setTimeout(() => {
      post({
        type: 'state',
        view: { x: round(view.x, 2), y: round(view.y, 2), zoom: round(view.z, 4) },
        selected: selected ? selected.file : null,
        frames: order.map((f) => Object.assign(
          { file: f.file, x: Math.round(f.x), y: Math.round(f.y), width: Math.round(f.w), height: Math.round(f.h), sized: f.sized, title: shownTitle(f), loaded: f.loaded },
          mockups ? { version: viewing(f), versions: latest(f) } : {})),
      });
    }, REPORT_MS);
  }

  const colour = /^#[0-9a-fA-F]{6}$/;
  const names = { background: '--bg', foreground: '--fg', muted: '--muted', subtle: '--subtle', border: '--border', card: '--card', select: '--select', use: '--use', danger: '--danger' };

  function told(message) {
    if (!message || typeof message !== 'object') return;
    switch (message.type) {
      case 'theme':
        for (const [name, property] of Object.entries(names)) {
          const value = message.colors && message.colors[name];
          if (typeof value === 'string' && colour.test(value)) document.documentElement.style.setProperty(property, value);
        }

        document.documentElement.style.colorScheme = message.dark === false ? 'light' : 'dark';
        document.documentElement.classList.toggle('light', message.dark === false);
        break;
      case 'select': {
        const f = typeof message.file === 'string' ? frames.get(key(message.file)) : null;
        if (f) select(f);
        break;
      }
      case 'marks':
        if (!Array.isArray(message.frames)) break;
        for (const f of order) {
          const mark = message.frames.find((one) => one && typeof one.file === 'string' && key(one.file) === key(f.file));
          const words = mark && typeof mark.text === 'string' ? mark.text.slice(0, 80) : '';
          if (words !== f.mark) { f.mark = words; titled(f); }
        }

        break;
      case 'command':
        if (message.name === 'fit' && selected) { fitFrame(selected, true, 1); fitted = selected; fittedUntil = performance.now() + REFIT_MS; }
        // The header's Fit fits the selected frame; a new width of the pane (fitAll), and Fit with nothing selected, fit everything.
        else if (message.name === 'fit' || message.name === 'fitAll') { fit(order, true); refitUntil = performance.now() + REFIT_MS; }
        else if (message.name === 'actual') actual();
        else if (message.name === 'fitSelected' && selected) fitFrame(selected, true, 2);
        // Esc pressed inside a frame: the desktop heard it before the mockup could keep it (plan revision 179).
        else if (message.name === 'release') { stopUsing(); if (menuFor) closeMenu(true); }
        break;
      case 'show':
        if (!mockups || typeof message.file !== 'string' || !Number.isInteger(message.version) || message.version < 1) break;
        showing = { file: message.file, version: message.version };
        show();
        break;
      default:
        break;
    }
  }

  // ---- A picture of one frame for the model (plan revision 183): the desktop asks for it through the DevTools protocol in this top document,
  // never a mockup, which cannot reach it. The frame is drawn at its own size just beyond the right edge of the view, while a still picture
  // of the view lies over the view, so the owner sees nothing move; the answer says where it lies and how large the page must be made for a
  // moment (room) for the browser to draw it there, whatever the zoom and wherever it lay. done puts it back at once. Its place on the
  // board is never changed.
  let posed = null;

  async function pose(file, cover) {
    const f = typeof file === 'string' ? frames.get(key(file)) : null;
    if (!f || !f.loaded || posed) return null;
    const shade = document.createElement('img');
    shade.className = 'still';
    shade.alt = '';
    shade.style.width = window.innerWidth + 'px';
    shade.style.height = window.innerHeight + 'px';
    if (typeof cover === 'string' && cover.startsWith('data:image/png;base64,')) {
      shade.src = cover;
      try { await shade.decode(); } catch { /* without its picture the view is only left uncovered */ }
    }

    document.body.append(shade);
    const left = Math.ceil(window.innerWidth) + 8;
    posed = { f, shade };
    board.classList.add('taking');
    f.el.classList.add('taken');
    f.el.style.transformOrigin = '0 0';
    f.el.style.transform = 'translate(' + (left - view.x) / view.z + 'px,' + -view.y / view.z + 'px) scale(' + 1 / view.z + ')';
    await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
    return { x: left, y: 0, width: f.w, height: f.h, room: { width: left + Math.ceil(f.w), height: Math.max(Math.ceil(window.innerHeight), Math.ceil(f.h)) } };
  }

  function done() {
    if (!posed) return false;
    const { f, shade } = posed;
    posed = null;
    board.classList.remove('taking');
    f.el.classList.remove('taken');
    f.el.style.transformOrigin = '';
    place(f);
    shade.remove();
    return true;
  }

  Object.defineProperty(window, 'ag1sPicture', { value: Object.freeze({ pose, done }), writable: false, configurable: false, enumerable: false });

  // A mockup's frame that tries to go to another site is stopped by this page's own policy (frame-src 'self') before the browser asks the
  // desktop, so the desktop would never hear of it: the board tells it, and the console and the model are told as for a page.
  document.addEventListener('securitypolicyviolation', (e) => {
    const directive = String(e.effectiveDirective || e.violatedDirective || '');
    const address = String(e.blockedURI || '');
    if (/^(frame|child)-src/.test(directive) && /^https?:\/\//i.test(address)) post({ type: 'away', address: address.slice(0, 2048) });
  });

  // The one thing the board takes from a frame (2026-12-10): on the session's board of mockups, a mockup's sendPrompt, from the document a
  // frame shows now, in exactly the shape mockup.js sends, at most PROMPT_MOST characters and no more often than PROMPT_MS; the desktop
  // puts its words in the message box and sends nothing. Every other message from a frame, and anything from any other window, does nothing.
  // Besides it, mockup.js's word of its content's height, which sizes only a frame whose mockup gave no height, within MEASURED_MOST, a
  // few times at most for one document.
  //
  // A sendPrompt counts only as the owner's own act in that frame: the frame is the one the owner is trying (the only one that takes
  // pointer or keyboard), and the owner has just pressed or clicked there, which the browser shows this page as its transient user
  // activation (a gesture in a child frame activates its ancestors; a script's own click() or a model's preview script does not). The
  // activation is the whole page's and a gesture on the board itself gives it too, so a prompt is taken only when no trusted gesture on
  // the board's own document came within GESTURE_MS before it: a live activation then came from a gesture inside the frame being tried.
  // That is decided when the prompt arrives, so nothing a frame does to the focus can lend it the board's own gestures. WebView2 lets the
  // activation lapse 5 s after the last gesture (measured by MockupPromptFocusUiTests); GESTURE_MS adds a second to that. One act lets
  // one sendPrompt through: it is then spent until the activation lapses, so a mockup that calls sendPrompt on load or on a timer puts
  // nothing in the message box, and one that was clicked once cannot go on prompting. The cost: a click on a mockup's button within
  // GESTURE_MS of the owner's last press or click on the board itself puts nothing there.
  const GESTURE_MS = 6000;
  let prompted = -Infinity;
  let touched = -Infinity;
  let spent = false;
  let lapse = 0;
  const owners = (f) => using === f && !!navigator.userActivation && navigator.userActivation.isActive && !spent && performance.now() - touched >= GESTURE_MS;
  function spend() {
    spent = true;
    clearInterval(lapse);
    lapse = setInterval(() => {
      if (navigator.userActivation && navigator.userActivation.isActive) return;
      spent = false;
      clearInterval(lapse);
    }, PROMPT_MS);
  }

  for (const kind of ['pointerdown', 'pointerup', 'mousedown', 'touchend', 'keydown']) window.addEventListener(kind, (e) => { if (e.isTrusted) touched = performance.now(); }, true);
  window.addEventListener('message', (e) => {
    if (!mockups) return;
    const f = order.find((one) => one.frame && one.frame.contentWindow === e.source);
    const data = e.data;
    if (!f || !data || typeof data !== 'object' || Array.isArray(data) || Object.getPrototypeOf(data) !== Object.prototype) return;
    const keys = Object.keys(data);
    if (keys.length === 2 && data.ag1s === 'height' && Number.isFinite(data.height)) { measured(f, data.height); return; }
    if (keys.length !== 2 || data.ag1s !== 'prompt' || typeof data.text !== 'string' || !data.text.trim() || data.text.length > PROMPT_MOST) return;
    if (!owners(f)) return;
    const now = performance.now();
    if (now - prompted < PROMPT_MS) return;
    prompted = now;
    spend();
    post({ type: 'prompt', file: f.file, text: data.text });
  });

  if (web) web.addEventListener('message', (e) => told(e.data));
  board.focus({ preventScroll: true });
  post({ type: 'ready', folder });
  listen();
})();
