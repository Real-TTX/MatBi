/* A dashboard to look at. Every tile asks for itself; what is chosen stands in the address, so a view can be shared and the back button works.
   The browser only names a dashboard, a version, a tile and what was chosen. The queries are the business of the server (DashboardTile, BoardState). */
import { choose, draw, free } from './charts.js';

const root = document.querySelector('[data-board]');
const Between = '␟', Nothing = '␀';

if (root) {
  const { version, page } = root.dataset;
  const source = root.dataset.board;
  const boxes = [...root.querySelectorAll('[data-tile]')];
  const running = new Map(), own = new Map(), colours = new Map(boxes.map(box => [box, new Map()]));
  let state = chosenIn(root.dataset.state);
  let barStop = null;

  // ---- the address

  function chosenIn(text) {
    const fields = new URLSearchParams(text);
    for (const name of [...new Set(fields.keys())]) { if (!/^(f\..+|all|x|d)$/.test(name)) { fields.delete(name); } }
    return fields;
  }

  function without(fields, name, test) {
    const kept = fields.getAll(name).filter(x => !test(x));
    fields.delete(name);
    for (const value of kept) { fields.append(name, value); }
  }

  function address(fields, to) {
    const all = new URLSearchParams();
    const here = new URLSearchParams(window.location.search);
    if (to ?? here.get('p')) { all.set('p', to ?? here.get('p')); }
    if (here.get('version')) { all.set('version', here.get('version')); }
    for (const [name, value] of fields) { all.append(name, value); }
    return window.location.pathname + (all.size ? `?${all}` : '');
  }

  /** Clicks and ways down belong to the tiles of one page, the filters go along to the others. */
  function tabs() {
    const filters = new URLSearchParams([...state].filter(([name]) => name.startsWith('f.') || name === 'all'));
    for (const tab of root.querySelectorAll('[data-to-page]')) { tab.href = address(filters, tab.dataset.toPage); }
  }

  /** Takes over what was chosen and asks for the tiles it matters for. */
  function go(next, concerned) {
    state = next;
    window.history.pushState(null, '', address(state));
    tabs();
    bar(false);
    words(''); // they were about other numbers
    for (const box of boxes) { if (concerned(box)) { load(box); } }
  }

  // ---- asking

  function url(handler, fields = []) {
    const all = new URLSearchParams([['handler', handler], ['version', version], ...state]);
    for (const [name, value] of fields) { all.append(name, value); }
    return `${source}?${all}`;
  }

  /** The piece of the page, null when it did not come, undefined when nobody waits for it any more. */
  async function ask(address, stop) {
    try {
      const answer = await fetch(address, { signal: stop.signal, credentials: 'same-origin', headers: { Accept: 'text/html' } });
      if (answer.redirected && new URL(answer.url).pathname.startsWith('/login')) { window.location.reload(); return undefined; }
      if (answer.status === 205) { newer(); return undefined; }
      return answer.ok ? await answer.text() : null;
    } catch {
      return stop.signal.aborted ? undefined : null;
    }
  }

  let told = false;
  function newer() {
    if (told) { return; }
    told = true;
    window.MatUi.toast(root.dataset.newer);
    window.setTimeout(() => window.location.reload(), 1200);
  }

  // ---- files

  /** Fetches a file and hands it to the person, so that a sentence can say what went wrong and the page stays. */
  async function take(address, button) {
    if (button.getAttribute('aria-busy') === 'true') { return; }
    button.setAttribute('aria-busy', 'true');
    const note = window.setTimeout(() => window.MatUi.toast(root.dataset.fileWait), 700);
    try {
      const answer = await fetch(address, { credentials: 'same-origin' });
      if (answer.status === 205) { newer(); return; }
      if (answer.redirected && new URL(answer.url).pathname.startsWith('/login')) { window.location.reload(); return; }
      if (!answer.ok) { window.MatUi.toast(answer.status === 400 ? await answer.text() : root.dataset.fileLost, { tone: 'danger' }); return; }
      const name = decodeURIComponent(/filename\*=UTF-8''([^;]+)/i.exec(answer.headers.get('Content-Disposition') ?? '')?.[1] ?? 'MatBi');
      const link = Object.assign(document.createElement('a'), { href: URL.createObjectURL(await answer.blob()), download: name });
      link.click();
      window.setTimeout(() => URL.revokeObjectURL(link.href), 60000);
    } catch {
      window.MatUi.toast(root.dataset.fileLost, { tone: 'danger' });
    } finally {
      window.clearTimeout(note);
      button.removeAttribute('aria-busy');
    }
  }

  // ---- words

  /** Shows the summary, or takes it away. */
  function words(text) {
    const box = document.querySelector('[data-summary-box]');
    if (box) { box.hidden = !text; box.querySelector('[data-summary-text]').textContent = text; }
  }

  document.querySelector('form[data-summary]')?.addEventListener('submit', async event => {
    event.preventDefault();
    const form = event.target, button = form.querySelector('button'), asked = state.toString();
    if (button.getAttribute('aria-busy') === 'true') { return; }
    button.setAttribute('aria-busy', 'true');
    try {
      const answer = await fetch(url('Summary', [['p', page]]), { method: 'POST', body: new FormData(form), credentials: 'same-origin' });
      if (answer.status === 205) { newer(); return; }
      if (answer.redirected) { window.location.reload(); return; }
      const text = await answer.text();
      if (!answer.ok) { window.MatUi.toast(answer.status === 400 && text ? text : root.dataset.summaryLost, { tone: 'danger' }); } else if (asked === state.toString()) { words(text); }
    } catch {
      window.MatUi.toast(root.dataset.summaryLost, { tone: 'danger' });
    } finally {
      button.removeAttribute('aria-busy');
    }
  });

  document.addEventListener('click', event => {
    if (event.target.closest('[data-summary-close]')) { words(''); }
    const pdf = event.target.closest('[data-pdf]'), book = event.target.closest('[data-book]'), file = event.target.closest('[data-file]'), report = event.target.closest('[data-report]');
    if (report) { report.search = '?' + [report.dataset.report, window.location.search.slice(1)].filter(x => x).join('&'); } // with what is chosen right now
    if (book) { take(url('Book', [['p', page]]), book); }
    if (pdf) { take(url('Pdf', [['p', page], ['pages', pdf.dataset.pdf]]), pdf); }
    if (file) {
      const box = file.closest('[data-tile]'), sort = (own.get(box.dataset.tile) ?? []).filter(([name]) => name === 's');
      take(url(file.dataset.file, [['tile', box.dataset.tile], ...sort]), file);
    }
  });

  const asks = box => !box.matches('.is-text, .is-image');

  async function load(box) {
    const id = box.dataset.tile;
    running.get(id)?.abort();
    const stop = new AbortController();
    running.set(id, stop);
    box.setAttribute('aria-busy', 'true');
    const html = await ask(url('Tile', [['tile', id], ...(own.get(id) ?? [])]), stop);
    if (html === undefined) { return; }
    running.delete(id);
    show(box, html);
  }

  function show(box, html) {
    const focus = box.contains(document.activeElement) ? sign(document.activeElement) : null;
    const scrolled = box.querySelector('.bi-scroll')?.scrollTop ?? 0;
    free(box);
    if (html === null) {
      const body = box.querySelector('.bi-box__body') ?? box.appendChild(Object.assign(document.createElement('div'), { className: 'bi-box__body' }));
      body.className = 'bi-box__body';
      body.removeAttribute('aria-hidden');
      body.replaceChildren(root.querySelector('template[data-lost-tile]').content.cloneNode(true));
    } else {
      box.innerHTML = html;
    }
    box.setAttribute('aria-busy', 'false');
    as(box, box.dataset.as === 'table' ? 'table' : 'chart');
    const list = box.querySelector('.bi-scroll');
    if (list && !own.get(box.dataset.tile)) { list.scrollTop = scrolled; }
    if (focus) { (box.querySelector(focus) ?? box.querySelector('button, [tabindex]'))?.focus({ preventScroll: true }); }
  }

  /** What stands in the same place after the tile came back. */
  function sign(element) {
    for (const name of ['data-sort', 'data-go', 'data-points', 'data-up', 'data-menu-toggle', 'data-retry']) {
      if (element.hasAttribute(name)) { return name === 'data-points' ? `[data-points="${CSS.escape(element.getAttribute(name))}"]` : name === 'data-sort' ? `[data-sort$="${element.getAttribute(name).replace('-', '')}"]` : `[${name}="${element.getAttribute(name)}"]`; }
    }
    return '.bi-pick, button';
  }

  function as(box, view) {
    box.dataset.as = view;
    for (const part of box.querySelectorAll('[data-view]')) { part.hidden = part.dataset.view !== view; }
    const place = view === 'chart' && box.querySelector('[data-chart]');
    if (place) { draw(place, (points, text) => pick(box, points, text, place.dataset.deeper === 'yes'), colours.get(box)); }
  }

  // ---- filters

  async function bar(whole) {
    barStop?.abort();
    barStop = new AbortController();
    const html = await ask(url('Bar', [['p', page]]), barStop);
    if (!html) { return; }
    const old = root.querySelector('[data-bar]'), fresh = new DOMParser().parseFromString(html, 'text/html').querySelector('[data-bar]');
    if (whole) {
      fresh.classList.toggle('is-open', old.classList.contains('is-open'));
      old.replaceWith(fresh);
      window.MatUi.refresh(fresh);
      return;
    }
    old.querySelector('[data-chips]').replaceWith(fresh.querySelector('[data-chips]'));
    for (const filter of fresh.querySelectorAll('[data-filter]')) { old.querySelector(`[data-filter="${filter.dataset.filter}"]`)?.classList.toggle('is-set', filter.classList.contains('is-set')); }
    const [count, now] = [old.querySelector('.bi-bar__toggle .mat-badge'), fresh.querySelector('.bi-bar__toggle .mat-badge')];
    count?.remove();
    if (now) { old.querySelector('.bi-bar__toggle').append(now); }
  }

  function part(filter, name) { return filter.querySelector(`[data-part="${name}"]`)?.value.trim() ?? ''; }

  /** The values of one filter as in the address, or null while something is still missing. */
  function values(filter) {
    switch (filter.dataset.kind) {
      case 'Period':
        if (part(filter, 'kind') !== 'Between') { return part(filter, 'kind') ? [part(filter, 'kind')] : []; }
        return part(filter, 'days') ? [part(filter, 'days')] : null;
      case 'Range':
        return part(filter, 'from') || part(filter, 'to') ? [`${part(filter, 'from')}..${part(filter, 'to')}`] : [];
      default:
        return part(filter, 'values') ? part(filter, 'values').split(Between).map(x => x === Nothing ? '' : x) : [];
    }
  }

  let wait = 0;
  function filtered() {
    window.clearTimeout(wait);
    if (root.querySelector('.mat-picker__trigger[aria-expanded=true]')) { wait = window.setTimeout(filtered, 200); return; } // several are being chosen
    const next = new URLSearchParams(state);
    for (const filter of root.querySelectorAll('[data-filter]')) {
      const name = `f.${filter.dataset.filter}`, now = values(filter);
      if (now === null) { continue; }
      next.delete(name);
      without(next, 'all', x => x === filter.dataset.filter);
      for (const value of now) { next.append(name, value); }
      if (!now.length && filter.dataset.starts === 'yes') { next.append('all', filter.dataset.filter); }
    }
    const [a, b] = [next, state].map(x => [...x].map(y => y.join('=')).sort().join('&'));
    if (a !== b) { for (const name of own.keys()) { own.set(name, own.get(name).filter(x => x[0] !== 'n')); } go(next, asks); }
  }

  root.addEventListener('change', e => {
    const filter = e.target.closest('[data-filter]');
    if (!filter || !e.target.dataset.part) { return; }
    if (e.target.dataset.part === 'kind') {
      const days = filter.querySelector('.bi-filter__days');
      days.hidden = e.target.value !== 'Between';
      if (!days.hidden && !part(filter, 'days')) { window.setTimeout(() => days.querySelector('.mat-picker__trigger')?.click(), 50); return; }
    }
    window.clearTimeout(wait);
    wait = window.setTimeout(filtered, 120);
  });
  root.addEventListener('submit', e => { e.preventDefault(); if (e.target.matches('[data-filters]')) { filtered(); } });

  // ---- choosing a value in a tile

  const same = (a, b) => a.length === b.length && a.every(x => b.includes(x));

  function pick(box, points, text, deeper) {
    const id = box.dataset.tile, before = state.getAll('x').filter(x => x.startsWith(`${id}:`)).map(x => x.slice(id.length + 1));
    if (same(before, points)) { release(box); return; }
    const next = new URLSearchParams(state);
    without(next, 'x', x => x.startsWith(`${id}:`));
    for (const point of points) { next.append('x', `${id}:${point}`); }
    go(next, other => other !== box && asks(other));
    mark(box, points);
    act(box, points, text, deeper);
  }

  /** Takes back what was chosen in a tile, or only one part of it (a colour of a stack, say). */
  function release(box, one = null) {
    const next = new URLSearchParams(state), id = `${box.dataset.tile}:`;
    without(next, 'x', x => x.startsWith(id) && (one === null || x === one));
    mark(box, next.getAll('x').filter(x => x.startsWith(id)).map(x => x.slice(id.length)));
    box.querySelector('.bi-act')?.remove();
    go(next, other => other !== box && asks(other));
  }

  function mark(box, points) {
    for (const button of box.querySelectorAll('.bi-pick')) {
      const on = points.length > 0 && same(JSON.parse(button.dataset.points), points);
      button.setAttribute('aria-pressed', String(on));
      button.closest('.bi-heat') || button.closest('tr').classList.toggle('is-chosen', on);
    }
    const place = box.querySelector('[data-chart]');
    if (place) { choose(place, points); }
  }

  /** What can be done with the chosen value, in the tile itself. */
  function act(box, points, text, deeper) {
    box.querySelector('.bi-act')?.remove();
    const row = document.createElement('div');
    row.className = 'bi-act';
    const name = document.createElement('strong');
    name.textContent = text;
    row.append(name);
    const add = (label, run, symbol) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = `mat-btn mat-btn--ghost mat-btn--sm${symbol ? ' mat-btn--icon' : ''}`;
      if (symbol) { button.innerHTML = '<svg class="mat-icon" aria-hidden="true"><use href="#mat-i-x"></use></svg>'; button.setAttribute('aria-label', label); } else { button.textContent = label; }
      button.addEventListener('click', run);
      row.append(button);
    };
    if (deeper) { add(root.dataset.deeper, () => down(box, points[0])); }
    if (root.dataset.rows) { add(root.dataset.rows, () => rows(box, points, text)); }
    add(root.dataset.release, () => release(box), true);
    box.append(row);
  }

  function down(box, point) {
    const id = box.dataset.tile, next = new URLSearchParams(state), had = state.getAll('x').some(x => x.startsWith(`${id}:`));
    without(next, 'x', x => x.startsWith(`${id}:`));
    next.append('d', `${id}:${point.slice(point.indexOf(':') + 1)}`);
    go(next, other => asks(other) && (other === box || had));
  }

  function up(box, steps) {
    const id = box.dataset.tile, next = new URLSearchParams(state), path = state.getAll('d').filter(x => x.startsWith(`${id}:`)).slice(0, steps), had = state.getAll('x').some(x => x.startsWith(`${id}:`));
    without(next, 'x', x => x.startsWith(`${id}:`));
    without(next, 'd', x => x.startsWith(`${id}:`));
    for (const step of path) { next.append('d', step); }
    go(next, other => asks(other) && (other === box || had));
  }

  // ---- the rows behind a value

  const list = document.getElementById('bi-rows');
  let listed = null, listStop = null;
  async function rows(box, points, text, at = 1) {
    listed = { box, points, text };
    listStop?.abort();
    listStop = new AbortController();
    const body = list.querySelector('[data-rows-body]'), title = box.querySelector('h2')?.textContent ?? '';
    list.querySelector('.mat-dialog__title').textContent = text ? `${title}: ${text}` : title;
    if (!list.open) { body.innerHTML = '<div class="bi-problem"><span class="mat-spinner"></span></div>'; window.MatUi.dialog.open(list); }
    const html = await ask(url('Rows', [['tile', box.dataset.tile], ...points.map(x => ['v', x]), ['n', at]]), listStop);
    if (html === undefined) { return; }
    if (html === null) { body.replaceChildren(root.querySelector('template[data-lost-tile]').content.cloneNode(true)); } else { body.innerHTML = html; }
  }
  list.addEventListener('click', e => {
    const turn = e.target.closest('[data-rows-page]');
    if (turn) { rows(listed.box, listed.points, listed.text, turn.dataset.rowsPage); }
    if (e.target.closest('[data-retry]')) { rows(listed.box, listed.points, listed.text); }
  });

  // ---- one tile on the whole screen

  const large = document.getElementById('bi-large');
  function enlarge(box) {
    const hole = document.createElement('div');
    hole.className = box.className;
    box.replaceWith(hole);
    large.append(box);
    window.MatUi.dialog.open(large);
    large.addEventListener('close', () => { hole.replaceWith(box); box.querySelector('.bi-box__menu')?.focus({ preventScroll: true }); }, { once: true });
  }

  // ---- everything that is clicked

  document.addEventListener('click', e => {
    const target = e.target.closest('button'), box = e.target.closest('[data-tile]');
    if (!target) { return; }
    if (box) {
      const id = box.dataset.tile, data = target.dataset;
      if (target.matches('.bi-pick')) { pick(box, JSON.parse(data.points), target.textContent.trim(), data.deeper === 'yes'); }
      else if ('sort' in data) { own.set(id, [['s', data.sort]]); load(box); }
      else if ('go' in data) { own.set(id, [...(own.get(id) ?? []).filter(x => x[0] !== 'n'), ['n', data.go]]); load(box); }
      else if ('up' in data) { up(box, Number(data.up)); }
      else if ('retry' in data) { load(box); }
      else if ('as' in data) { as(box, data.as); }
      else if ('allRows' in data) { rows(box, [], ''); }
      else if ('enlarge' in data) { enlarge(box); }
      else if ('fold' in data) { fold(target); }
      return;
    }
    if (!root.contains(target)) { return; }
    if ('filtersToggle' in target.dataset) { const on = target.closest('[data-bar]').classList.toggle('is-open'); target.setAttribute('aria-expanded', String(on)); }
    if ('reset' in target.dataset) { own.clear(); for (const one of boxes) { one.querySelector('.bi-act')?.remove(); } go(new URLSearchParams([...state].filter(([name]) => name === 'd')), () => true); bar(true); }
    if ('unclick' in target.dataset) {
      const one = boxes.find(x => target.dataset.unclick.startsWith(`${x.dataset.tile}:`));
      if (one) { release(one, target.dataset.unclick); }
    }
  });

  function fold(button) {
    const line = button.closest('tr'), depth = Number(line.dataset.depth), open = button.getAttribute('aria-expanded') !== 'true';
    button.setAttribute('aria-expanded', String(open));
    for (let next = line.nextElementSibling; next && Number(next.dataset.depth) > depth; next = next.nextElementSibling) {
      next.hidden = !open;
      if (open) { next.querySelector('[data-fold]')?.setAttribute('aria-expanded', 'true'); }
    }
  }

  window.addEventListener('popstate', () => {
    if (new URLSearchParams(window.location.search).get('p') !== new URLSearchParams(address(state).split('?')[1] ?? '').get('p')) { window.location.reload(); return; }
    state = chosenIn(window.location.search);
    tabs();
    bar(true);
    words('');
    for (const box of boxes) { box.querySelector('.bi-act')?.remove(); load(box); }
  });

  tabs();
  for (const box of boxes) { load(box); }
}
