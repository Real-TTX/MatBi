/* The editor of a dashboard. The document lives here; every change makes a new one (document.js), which is drawn (canvas.js, panel.js), remembered (history.js) and saved by itself (store.js).
   What a tile looks like comes from the server, which asks with the rights of the person who edits. */
import { draw, free } from '../charts.js';
import { Canvas } from './canvas.js';
import * as doc from './document.js';
import { History } from './history.js';
import { Panel } from './panel.js';
import { fresh, keyOf } from './start.js';
import { Store } from './store.js';

const root = document.querySelector('[data-editor]');
const wide = window.matchMedia('(min-width: 1100px)');
if (root) { if (wide.matches) { edit(); } else { wide.addEventListener('change', edit, { once: true }); } }

function edit() {
  const data = JSON.parse(root.dataset.start), address = root.dataset.editor, { texts } = data;
  const say = text => { root.querySelector('[data-say]').textContent = text; };
  const fill = (text, ...values) => text.replace(/\{(\d)\}/g, (_, i) => values[i] ?? '');
  const $ = name => root.querySelector(`[data-do="${name}"]`);
  const past = new History({ board: data.document, page: data.document.pages[0].id });
  let chosen = { tile: null, filter: null };

  const board = () => past.now.board;
  const page = () => doc.pageOf(board(), past.now.page);

  const store = new Store({
    address, token: root.dataset.token, revision: data.revision, document: data.document,
    tell: (state, text) => {
      const place = root.querySelector('[data-state]'), before = place.dataset.state;
      place.dataset.state = state;
      if (before === 'waiting' && state === 'saved') { look(); } // tiles that did not come without the network
      place.querySelector('[data-state-text]').textContent = text ?? texts[state];
    },
    conflict: mine => {
      const dialog = document.getElementById('bi-conflict');
      dialog.addEventListener('cancel', event => event.preventDefault());
      dialog.querySelector('[data-do="conflict-reload"]').addEventListener('click', () => window.location.reload());
      dialog.querySelector('[data-do="conflict-copy"]')?.addEventListener('click', async () => {
        const answer = await store.post('Copy', { document: JSON.stringify(mine) });
        if (answer.address) { window.location.assign(answer.address); } else { wrong(answer); }
      });
      window.MatUi.dialog.open(dialog);
    },
  });
  const wrong = answer => window.MatUi.toast(answer.text ?? texts.lost, { tone: 'danger' });

  // ---- names

  const measure = id => data.measures[id]?.name;
  function nameOf(tile) {
    if (tile.title) { return tile.title; }
    const shown = tile.kind !== 'Text' && looks.get(tile.id)?.title;
    if (shown) { return shown; }
    if (tile.kind === 'Text') { return tile.text?.split('\n')[0].replace(/^#+\s*|\*\*/g, '').slice(0, 60) || data.kinds.Text; }
    const [number, by] = [measure(tile.measures?.[0]), tile.rows?.[0] && data.dimensions[keyOf(tile.rows[0])]];
    return number || by ? [number, by].filter(Boolean).join(' · ') : tile.alt || data.kinds[tile.kind];
  }

  // ---- what a tile looks like

  const looks = new Map(), known = new Map(), colours = new Map();
  let slow = 0, named = 0;

  /** Asks for every tile of the page whose question is another one than before. */
  function look(typing = false) {
    window.clearTimeout(slow);
    if (typing) { slow = window.setTimeout(look, 300); return; }
    for (const tile of page().tiles) {
      const key = doc.question(board(), tile);
      if (looks.get(tile.id)?.key !== key) { ask(tile, key); }
    }
  }

  async function ask(tile, key) {
    looks.get(tile.id)?.stop.abort();
    const stop = new AbortController(), box = canvas.box(tile.id);
    looks.set(tile.id, { key, stop });
    if (known.has(key)) { paint(tile.id, known.get(key)); return; }
    box.setAttribute('aria-busy', 'true');
    if (!canvas.content(tile.id).childElementCount) { canvas.content(tile.id).innerHTML = '<div class="bi-box__body bi-ghost"><span class="mat-skeleton bi-ghost__all"></span></div>'; }
    const answer = await store.post('Preview', { document: JSON.stringify(doc.alone(board(), tile)), tile: tile.id }, stop.signal);
    if (stop.signal.aborted) { return; }
    if (answer.html === undefined || answer.status !== 200) {
      looks.delete(tile.id); // the next change asks again
      const place = Object.assign(document.createElement('div'), { className: 'bi-box__body bi-problem' });
      place.append(Object.assign(document.createElement('p'), { textContent: answer.text ?? (answer.status === 0 ? texts.lost : texts.failed) }));
      paint(tile.id, place.outerHTML);
      return;
    }
    if (known.size > 80) { known.delete(known.keys().next().value); }
    known.set(key, answer.html);
    paint(tile.id, answer.html);
  }

  function paint(id, html) {
    const box = canvas.box(id), content = canvas.content(id);
    if (!content) { return; }
    free(content);
    content.innerHTML = html;
    box.setAttribute('aria-busy', 'false');
    const place = content.querySelector('[data-chart]'), title = content.querySelector('h2')?.textContent;
    if (looks.has(id) && looks.get(id).title !== title) { // now its name is known
      looks.get(id).title = title;
      window.clearTimeout(named);
      named = window.setTimeout(() => { canvas.draw(page().tiles, chosen.tile); if (!chosen.tile && !chosen.filter) { panel.show(now()); } }, 200);
    }
    const { kind, measures, lines, cols } = doc.tileOf(board(), id) ?? {}, sign = JSON.stringify([kind, measures, lines, cols]);
    if (colours.get(id)?.sign !== sign) { colours.set(id, { sign, slots: new Map() }); } // other series begin with the first colour
    if (place) { draw(place, null, colours.get(id).slots); }
  }

  // ---- drawing

  const canvas = new Canvas(root.querySelector('[data-canvas]'), root.querySelector('.bi-ed__stage'), {
    shapes: data.shapes, name: tile => fill(texts.tile, data.kinds[tile.kind], nameOf(tile)), gone: box => { looks.get(box.dataset.tile)?.stop.abort(); looks.delete(box.dataset.tile); free(box); },
    choose: id => { if (chosen.tile !== id || chosen.filter) { choose({ tile: id }); } },
    change: tiles => change(doc.withTiles(board(), page().id, tiles)),
    add: (tile, spot, tiles) => {
      const id = doc.freshId(board(), 't');
      if (page().tiles.length >= doc.MostTiles) { return; }
      const next = tiles ? doc.withTiles(board(), page().id, tiles.map(one => one.id === tile.id ? { ...one, id } : one)) : doc.addTile(board(), page().id, tile, spot).document;
      add(next, id);
    },
    say: tile => say(fill(texts.place, tile.x + 1, tile.y + 1, tile.w, tile.h)),
  });

  const panel = new Panel(root.querySelector('[data-panel]'), data, address, {
    name: nameOf,
    tile: (patch, sign) => change(doc.changeTile(board(), chosen.tile, patch), { sign: sign && `${chosen.tile} ${sign}` }),
    kind: tile => change(doc.withTiles(board(), page().id, page().tiles.map(one => one.id === tile.id ? tile : one)), { settle: true }),
    filter: (patch, sign) => change(doc.changeFilter(board(), chosen.filter, patch), { sign: sign && `${chosen.filter} ${sign}` }),
    page: (patch, sign) => change(doc.withPage(board(), page().id, () => patch), { sign: sign && `${page().id} ${sign}` }),
    phone: (id, step) => change(doc.movePhone(board(), page().id, id, step)),
    addFilter: column => {
      const { document, id } = doc.addFilter(board(), { kind: panel.kindOf(column), column, start: [] });
      if (id) { chosen = { tile: null, filter: id }; change(document); panel.focus(); }
    },
    measure: async choice => {
      const answer = await store.post('Measure', { choice });
      if (answer.status !== 200) { wrong(answer); return null; }
      panel.learn(choice, answer);
      return answer.id;
    },
  });

  /** The document and what is chosen in it. */
  const now = () => ({ board: board(), page: page(), tile: page().tiles.find(tile => tile.id === chosen.tile) ?? null, filter: chosen.filter ? doc.filterOf(board(), chosen.filter) ?? null : null });

  function show(typing = false) {
    const all = now();
    if (!all.tile) { chosen.tile = null; }
    if (!all.filter) { chosen.filter = null; }
    canvas.draw(all.page.tiles, chosen.tile);
    root.querySelector('[data-empty]').hidden = all.page.tiles.length > 0;
    tabs(all);
    filters(all);
    panel.show(all);
    [$('undo').disabled, $('redo').disabled] = [!past.canUndo, !past.canRedo];
    look(typing);
  }

  /** @param settle The tiles may lie on each other now. */
  function change(next, { sign = null, settle = false, at = page().id } = {}) {
    const placed = settle ? { ...next, pages: next.pages.map(one => one.id === at ? { ...one, tiles: doc.pack(one.tiles) } : one) } : next;
    if (JSON.stringify(placed) === JSON.stringify(board()) && at === past.now.page) { show(); return; }
    past.push({ board: placed, page: at }, sign);
    store.later(placed);
    show(sign !== null);
  }

  function choose(next) {
    chosen = { tile: null, filter: null, ...next };
    show();
  }

  function turn(id) { past.replace({ board: board(), page: id }); chosen = { tile: null, filter: null }; show(); root.querySelector('.bi-ed__stage').scrollTop = 0; }

  function step(state) {
    if (!state) { return; }
    store.later(state.board);
    show();
  }

  function add(next, id) {
    if (!id) { return; }
    chosen = { tile: id, filter: null };
    change(next);
    canvas.box(id).focus({ preventScroll: true });
    canvas.reveal(id, true);
  }

  function remove(id) {
    const tiles = page().tiles, at = tiles.findIndex(tile => tile.id === id), next = tiles[at + 1] ?? tiles[at - 1], focused = root.querySelector('[data-canvas]').contains(document.activeElement);
    chosen = { tile: null, filter: null };
    change(doc.removeTile(board(), id));
    say(texts.removed);
    if (focused && next) { canvas.box(next.id).focus({ preventScroll: true }); }
  }

  // ---- pages and filters above the canvas

  function button(className, text, attributes = {}) {
    const made = Object.assign(document.createElement('button'), { type: 'button', className });
    made.append(Object.assign(document.createElement('span'), { textContent: text }));
    for (const [name, value] of Object.entries(attributes)) { made.setAttribute(name, value); }
    return made;
  }
  const plus = '<svg class="mat-icon" aria-hidden="true"><use href="#mat-i-plus"></use></svg>';

  /** Replaces the children and leaves the focus where it was. */
  function renew(place, children) {
    const at = [...place.children].indexOf(document.activeElement);
    place.replaceChildren(...children);
    if (at >= 0) { (place.children[at] ?? place.lastElementChild)?.focus({ preventScroll: true }); }
  }

  function tabs(now) {
    const all = now.board.pages.map((one, index) => button('mat-tab', one.name || fill(texts.page, index + 1), { role: 'tab', 'aria-selected': String(one === now.page), 'data-page': one.id, tabindex: one === now.page ? '0' : '-1' }));
    const more = button('mat-btn mat-btn--ghost mat-btn--icon mat-btn--sm bi-ed__plus', '', { 'data-do': 'page-add', 'aria-label': texts.pageAdd, title: texts.pageAdd });
    more.innerHTML = plus;
    renew(root.querySelector('[data-pages]'), [...all, more]);
  }

  function filters(now) {
    const all = now.board.filters.map(one => {
      const name = one.label || (one.kind === 'Period' ? texts.period : data.columns[one.column]?.name ?? texts.gone), first = one.start?.[0];
      const value = !one.start?.length ? texts.all : one.kind === 'Period' ? data.periods[first] ?? data.periods.Between : one.kind === 'Range' ? first.replace('..', ' – ') : one.start.map(x => x || texts.empty).join(', ');
      const made = button('bi-filter bi-ed__filter', name, { 'data-filter-id': one.id, 'aria-pressed': String(one === now.filter) });
      made.append(Object.assign(document.createElement('strong'), { textContent: value }));
      return made;
    });
    const more = button('mat-btn mat-btn--ghost mat-btn--sm', texts.filter, { 'data-do': 'filter-add' });
    more.insertAdjacentHTML('afterbegin', plus);
    renew(root.querySelector('[data-filters]'), [...all, more]);
  }

  // ---- everything that is clicked

  async function leave(way) {
    if (await store.flush()) { window.location.assign(way); }
  }

  async function publish() {
    const go = $('publish');
    go.disabled = true;
    try {
      if (!await store.flush()) { return; }
      const answer = await store.post('Publish', { revision: store.revision });
      if (answer.address) { window.location.assign(answer.address); return; }
      if (answer.status === 409) { window.location.reload(); return; }
      const at = answer.place && doc.pageWith(board(), answer.place);
      if (at) { past.replace({ board: board(), page: at.id }); choose({ tile: answer.place }); canvas.reveal(answer.place); } else if (answer.place && doc.filterOf(board(), answer.place)) { choose({ filter: answer.place }); }
      wrong(answer);
    } finally { go.disabled = false; }
  }

  const file = root.querySelector('[data-file]');
  file.addEventListener('change', async () => {
    if (!file.files.length) { return; }
    const id = chosen.tile, answer = await store.post('Image', { file: file.files[0] });
    file.value = '';
    if (answer.image) { change(doc.changeTile(board(), id, { image: answer.image })); } else { wrong(answer); }
  });

  const actions = {
    undo: () => step(past.undo()), redo: () => step(past.redo()), publish, duplicate: () => { const { document, id } = doc.duplicateTile(board(), chosen.tile); add(document, id); }, remove: () => remove(chosen.tile), image: () => file.click(),
    'page-add': () => { const { document, id } = doc.addPage(board()); if (id) { chosen = { tile: null, filter: null }; change(document, { at: id }); panel.focus(); } },
    'page-remove': () => { const { pages } = board(), at = pages.indexOf(page()); change(doc.removePage(board(), page().id), { at: (pages[at + 1] ?? pages[at - 1]).id }); },
    'page-left': () => change(doc.movePage(board(), page().id, -1)), 'page-right': () => change(doc.movePage(board(), page().id, 1)),
    'filter-add': () => { choose({}); panel.openFilters(); }, 'filter-remove': () => change(doc.removeFilter(board(), chosen.filter)),
    'filter-left': () => change(doc.moveFilter(board(), chosen.filter, -1)), 'filter-right': () => change(doc.moveFilter(board(), chosen.filter, 1)),
  };
  root.addEventListener('click', event => {
    const target = event.target.closest('button, a');
    if (!target) { return; }
    if (target.dataset.do === 'view' || target.matches('.bi-ed__bar a')) { if (!event.ctrlKey && !event.metaKey) { event.preventDefault(); leave(target.href); } return; }
    if (target.dataset.page) { turn(target.dataset.page); }
    if (target.dataset.filterId) { choose({ filter: target.dataset.filterId }); }
    if (target.dataset.add && event.detail === 0) { add(...Object.values(doc.addTile(board(), page().id, fresh(target.dataset.add, data, page())))); } // by keyboard; the mouse has its own way below
    actions[target.dataset.do]?.();
  });
  for (const link of document.getElementById('bi-ed-menu').querySelectorAll('a')) { link.addEventListener('click', event => { if (!event.ctrlKey && !event.metaKey) { event.preventDefault(); leave(link.href); } }); }

  root.querySelector('.bi-ed__palette').addEventListener('pointerdown', event => {
    const from = event.target.closest('[data-add]');
    if (!from || event.button !== 0) { return; }
    event.preventDefault();
    const ghost = Object.assign(document.createElement('div'), { className: 'bi-ed__ghost mat-card' });
    ghost.append(...[...from.childNodes].map(node => node.cloneNode(true)));
    root.append(ghost);
    canvas.bring(event, { id: 'new', x: 0, y: 0, ...fresh(from.dataset.add, data, page()) }, ghost);
  });

  // ---- keys

  const clip = `matbi.tile.${data.workspace}`;
  root.querySelector('[data-pages]').addEventListener('keydown', event => {
    const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key], { pages } = board();
    if (!step || !event.target.dataset.page) { return; }
    event.preventDefault();
    turn(pages[(pages.indexOf(page()) + step + pages.length) % pages.length].id);
    root.querySelector('[role=tab][aria-selected=true]').focus();
  });

  root.querySelector('.bi-kinds').addEventListener('keydown', event => {
    const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
    if (!step) { return; }
    event.preventDefault();
    const all = [...event.currentTarget.querySelectorAll('[data-kind]')];
    all[(all.findIndex(one => one.getAttribute('aria-checked') === 'true') + step + all.length) % all.length].click();
  });

  document.addEventListener('keydown', event => {
    const writes = event.target.closest('input, textarea, select, [contenteditable], .mat-picker__panel, dialog'), key = event.key.toLowerCase();
    if (writes || event.altKey) { return; }
    if (event.ctrlKey || event.metaKey) {
      const run = {
        z: () => step(event.shiftKey ? past.redo() : past.undo()), y: () => step(past.redo()), s: () => store.flush(),
        c: () => { if (!chosen.tile || String(window.getSelection())) { return false; } window.localStorage.setItem(clip, JSON.stringify(doc.tileOf(board(), chosen.tile))); say(texts.copied); return true; },
        x: () => { if (!chosen.tile) { return false; } window.localStorage.setItem(clip, JSON.stringify(doc.tileOf(board(), chosen.tile))); remove(chosen.tile); return true; },
        v: () => { const text = window.localStorage.getItem(clip); if (!text) { return false; } const { document, id } = doc.addTile(board(), page().id, JSON.parse(text)); add(document, id); return true; },
        d: () => { if (chosen.tile) { actions.duplicate(); } },
      }[key];
      if (run && run() !== false) { event.preventDefault(); }
      return;
    }
    if (event.key === 'Escape' && !event.defaultPrevented && (chosen.tile || chosen.filter)) { // from the settings back to the tile, from there to the page
      if (chosen.tile && event.target.closest('[data-panel]')) { canvas.box(chosen.tile).focus({ preventScroll: true }); } else { document.activeElement?.blur(); choose({}); }
      return;
    }
    if (!chosen.tile || !event.target.closest('[data-canvas]') && event.target !== document.body) { return; }
    if (event.key === 'Delete' || event.key === 'Backspace') { event.preventDefault(); remove(chosen.tile); }
    if (event.key === 'Enter') { event.preventDefault(); panel.focus(); }
  });

  window.addEventListener('beforeunload', event => { if (!store.isSaved) { store.flush(); event.preventDefault(); } });

  const first = new URLSearchParams(window.location.search).get('t'), at = first && doc.pageWith(board(), first);
  if (at) { past.replace({ board: board(), page: at.id }); window.history.replaceState(null, '', window.location.pathname); }
  chosen = { tile: at ? first : null, filter: null };
  show();
  if (at) { canvas.reveal(first); }
  root.dataset.ready = 'yes';
}
