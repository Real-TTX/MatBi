/* The page with its tiles. Every tile stands at its place in the grid; dragging and the handles at its edges ask js/editor/grid.js where everything goes. */
import { bottom, Columns, fit, inOrder, nudge, place } from './grid.js';

const Row = 56, Gap = 16, Far = 5, Edge = 56;
const Handles = ['e', 's', 'se'];

export class Canvas {
  #root; #stage; #hooks;
  #boxes = new Map();
  #tiles = [];
  #chosen = null;
  #hold = null;
  #mark = Object.assign(document.createElement('div'), { className: 'bi-canvas__mark' });

  /** @param hooks shapes, name(tile), choose(id), change(tiles, id), add(kind, spot), say(tile), keys(event, id). */
  constructor(root, stage, hooks) {
    [this.#root, this.#stage, this.#hooks] = [root, stage, hooks];
    root.addEventListener('pointerdown', event => this.#down(event));
    root.addEventListener('focusin', event => { const box = event.target.closest('[data-tile]'); if (box && !this.#hold) { hooks.choose(box.dataset.tile); } });
    root.addEventListener('keydown', event => this.#key(event));
    stage.addEventListener('pointerdown', event => { if (!event.target.closest('[data-tile], button, a, input')) { hooks.choose(null); } });
  }

  content(id) { return this.#boxes.get(id)?.querySelector('.bi-edit__content'); }
  box(id) { return this.#boxes.get(id); }

  /** @returns The tiles that were not there before. */
  draw(tiles, chosen) {
    this.#tiles = inOrder(tiles);
    this.#chosen = chosen;
    const fresh = [], focus = document.activeElement;
    for (const [id, box] of this.#boxes) { if (!tiles.some(tile => tile.id === id)) { this.#hooks.gone(box); box.remove(); this.#boxes.delete(id); } }
    for (const tile of this.#tiles) { if (!this.#boxes.has(tile.id)) { this.#boxes.set(tile.id, this.#make(tile)); fresh.push(tile.id); } }
    let before = null; // the order of the tab key is the one of reading
    for (const tile of [...this.#tiles].reverse()) {
      const box = this.#boxes.get(tile.id);
      if (box.nextElementSibling !== before || box.parentNode !== this.#root) { this.#root.insertBefore(box, before); }
      before = box;
      box.className = `mat-card bi-box bi-edit is-${tile.kind.toLowerCase()}${tile.id === chosen ? ' is-chosen' : ''}`;
      box.setAttribute('aria-label', this.#hooks.name(tile));
      box.setAttribute('aria-current', String(tile.id === chosen));
    }
    if (focus !== document.activeElement && this.#root.contains(focus)) { focus.focus({ preventScroll: true }); }
    this.#lay(this.#tiles);
    return fresh;
  }

  #make(tile) {
    const box = document.createElement('section');
    [box.dataset.tile, box.tabIndex] = [tile.id, 0];
    box.setAttribute('role', 'group');
    box.setAttribute('aria-describedby', 'bi-ed-keys');
    const content = document.createElement('div');
    [content.className, content.inert] = ['bi-edit__content', true];
    box.append(content, ...Handles.map(side => Object.assign(document.createElement('span'), { className: `bi-edit__size is-${side}` })));
    return box;
  }

  #lay(tiles) {
    for (const tile of tiles) { this.#at(tile.id === this.#hold?.tile.id && this.#hold.size === null ? this.#mark : this.#boxes.get(tile.id), tile); }
    this.#root.style.setProperty('--rows', String(Math.max(8, bottom(tiles) + 3)));
  }

  #at(element, tile) { for (const name of ['x', 'y', 'w', 'h']) { element?.style.setProperty(`--${name}`, String(tile[name])); } }

  // ---- by keyboard

  #key(event) {
    const box = event.target.closest?.('[data-tile]');
    if (!box || event.target !== box) { return; }
    const id = box.dataset.tile, tile = this.#tiles.find(one => one.id === id);
    const [dx, dy] = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[event.key] ?? [0, 0];
    if (!dx && !dy || event.ctrlKey || event.metaKey || event.altKey) { return; }
    event.preventDefault();
    const next = event.shiftKey ? place(this.#tiles, fit({ ...tile, w: Math.min(Columns - tile.x, tile.w + dx), h: tile.h + dy }, this.#hooks.shapes[tile.kind])) : nudge(this.#tiles, id, dx, dy);
    this.#hooks.change(next, id);
    this.#hooks.say(next.find(one => one.id === id));
    this.reveal(id);
  }

  /** Scrolls as far as needed to see a tile. Its box may still be on the way, so the place in the grid counts. */
  reveal(id, smooth = false) {
    const tile = this.#tiles.find(one => one.id === id), stage = this.#stage;
    if (!tile) { return; }
    const start = this.#root.getBoundingClientRect().top - stage.getBoundingClientRect().top + stage.scrollTop, top = start + tile.y * Row - Edge, end = start + (tile.y + tile.h) * Row - stage.clientHeight + Gap;
    const to = Math.min(top, Math.max(end, stage.scrollTop));
    if (to !== stage.scrollTop) { stage.scrollTo({ top: to, behavior: smooth && !window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'smooth' : 'instant' }); }
  }

  // ---- by mouse, pen or finger

  #down(event) {
    const box = event.target.closest('[data-tile]');
    if (!box || event.button !== 0) { return; }
    const tile = this.#tiles.find(one => one.id === box.dataset.tile), side = Handles.find(one => event.target.classList.contains(`is-${one}`)) ?? null;
    box.focus({ preventScroll: true });
    this.#hooks.choose(tile.id);
    event.preventDefault();
    this.#grab(event, { tile, box, size: side && event.target.classList.contains('bi-edit__size') ? side : null });
  }

  /** A tile from the palette comes along under the pointer. */
  bring(event, tile, ghost) { this.#grab(event, { tile, box: ghost, size: null, fresh: true }); }

  #grab(event, hold) {
    const rect = hold.box.getBoundingClientRect();
    Object.assign(hold, { from: [event.clientX, event.clientY], now: [event.clientX, event.clientY], grip: hold.fresh ? [24, 18] : [event.clientX - rect.left, event.clientY - rect.top], width: rect.width, height: rect.height, moved: false, next: null });
    this.#hold = hold;
    const move = next => { hold.now = [next.clientX, next.clientY]; this.#move(); };
    const end = next => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', end);
      window.removeEventListener('pointercancel', end);
      window.removeEventListener('keydown', escape, true);
      this.#drop(next.type === 'pointerup');
    };
    const escape = next => { if (next.key === 'Escape') { next.preventDefault(); next.stopPropagation(); end(next); } };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', end);
    window.addEventListener('pointercancel', end);
    window.addEventListener('keydown', escape, true);
  }

  #move() {
    const hold = this.#hold, [x, y] = hold.now;
    if (!hold.moved) {
      if (Math.hypot(x - hold.from[0], y - hold.from[1]) < Far) { return; }
      hold.moved = true;
      document.documentElement.classList.add('bi-drags');
      if (hold.size === null) { hold.box.classList.add('is-lifted'); }
      this.#root.classList.add('is-busy');
      hold.scroll = [this.#stage.scrollTop, this.#stage.scrollTop];
      this.#roll();
    }
    this.#aim();
  }

  /** Where the tile would go now. The others make way at once. */
  #aim() {
    const hold = this.#hold, [px, py] = hold.now, area = this.#root.getBoundingClientRect(), column = (area.width + Gap) / Columns, rolled = this.#stage.scrollTop - hold.scroll[0];
    if (hold.size !== null) {
      const w = hold.size.includes('e') ? hold.tile.w + Math.round((px - hold.from[0]) / column) : hold.tile.w, h = hold.size.includes('s') ? hold.tile.h + Math.round((py - hold.from[1] + rolled) / Row) : hold.tile.h;
      hold.next = place(this.#tiles, fit({ ...hold.tile, w: Math.min(Columns - hold.tile.x, w), h }, this.#hooks.shapes[hold.tile.kind]));
      this.#lay(hold.next);
      return;
    }
    if (hold.fresh) {
      hold.box.style.transform = `translate(${px - hold.grip[0]}px, ${py - hold.grip[1]}px)`;
      const inside = px > area.left - 40 && px < area.right + 40 && py > this.#stage.getBoundingClientRect().top;
      if (!inside) { hold.next = null; this.#mark.remove(); this.#lay(this.#tiles); return; }
    } else {
      hold.box.style.transform = `translate(${px - hold.from[0]}px, ${py - hold.from[1] + rolled}px)`;
    }
    const spot = { x: Math.round((px - hold.grip[0] - area.left) / column), y: Math.round((py - hold.grip[1] - area.top) / Row) };
    hold.next = place(this.#tiles, fit({ ...hold.tile, ...spot }, this.#hooks.shapes[hold.tile.kind]));
    if (!this.#mark.isConnected) { this.#root.append(this.#mark); }
    this.#lay(hold.next);
  }

  /** Near the upper or lower edge the page goes along. */
  #roll() {
    const hold = this.#hold;
    if (!hold?.moved) { return; }
    const area = this.#stage.getBoundingClientRect(), y = hold.now[1], by = y < area.top + Edge ? y - area.top - Edge : y > area.bottom - Edge ? y - area.bottom + Edge : 0;
    if (by) { this.#stage.scrollTop += by / 4; this.#aim(); }
    window.requestAnimationFrame(() => this.#roll());
  }

  #drop(good) {
    const { tile, box, moved, next, fresh, size } = this.#hold;
    this.#hold = null;
    document.documentElement.classList.remove('bi-drags');
    this.#root.classList.remove('is-busy');
    this.#mark.remove();
    if (fresh) {
      box.remove();
      this.#lay(this.#tiles);
      if (!moved) { this.#hooks.add(tile, null); } else if (good && next) { const { x, y } = next.find(one => one.id === tile.id); this.#hooks.add(tile, { x, y }, next); }
      return;
    }
    if (moved && size === null) { // it glides from the hand to its place
      box.classList.remove('is-lifted');
      box.classList.add('is-landing');
      window.setTimeout(() => box.classList.remove('is-landing'), 220);
    }
    box.style.transform = '';
    if (moved && good && next) { this.#hooks.change(next, tile.id); this.#hooks.say(next.find(one => one.id === tile.id)); } else { this.#lay(this.#tiles); }
  }
}
