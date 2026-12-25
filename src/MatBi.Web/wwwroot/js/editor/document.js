/* Changes to the document of a dashboard. Each gives back a new document and leaves the old one alone. No page in here. */
import { fit, gap, inOrder, pack, place } from './grid.js';

export const MostPages = 20, MostTiles = 40, MostFilters = 10;

export const pageOf = (document, id) => document.pages.find(page => page.id === id) ?? document.pages[0];
export const pageWith = (document, tile) => document.pages.find(page => page.tiles.some(one => one.id === tile));
export const tileOf = (document, id) => document.pages.flatMap(page => page.tiles).find(tile => tile.id === id);
export const filterOf = (document, id) => document.filters.find(filter => filter.id === id);

/** The first name of this kind that nobody has. */
export function freshId(document, letter) {
  const taken = new Set([...document.pages, ...document.filters, ...document.pages.flatMap(page => page.tiles)].map(one => one.id));
  let i = 1;
  while (taken.has(letter + i)) { i++; }
  return letter + i;
}

export const withPage = (document, id, change) => ({ ...document, pages: document.pages.map(page => page.id === id ? { ...page, ...change(page) } : page) });

export const withTiles = (document, id, tiles) => withPage(document, id, () => ({ tiles }));

/** @param spot Where it is dropped, or null for the first place that is free. */
export function addTile(document, page, tile, spot = null) {
  const tiles = pageOf(document, page).tiles, id = freshId(document, 't');
  if (tiles.length >= MostTiles) { return { document, id: null }; }
  const made = fit({ ...tile, id, ...(spot ?? gap(tiles, tile.w, tile.h)) });
  return { document: withTiles(document, page, spot ? place(tiles, made) : pack([...tiles, made])), id };
}

export function changeTile(document, id, change) {
  const page = pageWith(document, id);
  if (!page) { return document; }
  return withTiles(document, page.id, page.tiles.map(tile => tile.id === id ? { ...tile, ...change } : tile));
}

export function removeTile(document, id) {
  const page = pageWith(document, id);
  return page ? withPage(document, page.id, () => ({ tiles: pack(page.tiles.filter(tile => tile.id !== id)), phone: (page.phone ?? []).filter(one => one !== id) })) : document;
}

/** A second one right below the first. */
export function duplicateTile(document, id) {
  const tile = tileOf(document, id), page = pageWith(document, id);
  return tile ? addTile(document, page.id, tile, beside(page.tiles, tile)) : { document, id: null };
}

function beside(tiles, tile) {
  const spot = { x: tile.x + tile.w, y: tile.y };
  return spot.x + tile.w <= 12 && !tiles.some(one => one.x < spot.x + tile.w && spot.x < one.x + one.w && one.y < spot.y + tile.h && spot.y < one.y + one.h) ? spot : { x: tile.x, y: tile.y + tile.h };
}

export function addPage(document, name = '') {
  if (document.pages.length >= MostPages) { return { document, id: null }; }
  const id = freshId(document, 'p');
  return { document: { ...document, pages: [...document.pages, { id, name, tiles: [], phone: [] }] }, id };
}

/** A dashboard keeps at least one page. */
export const removePage = (document, id) => document.pages.length < 2 ? document : { ...document, pages: document.pages.filter(page => page.id !== id) };

export function movePage(document, id, step) {
  return { ...document, pages: moved(document.pages, document.pages.findIndex(page => page.id === id), step) };
}

export function addFilter(document, filter) {
  if (document.filters.length >= MostFilters) { return { document, id: null }; }
  const id = freshId(document, 'f');
  return { document: { ...document, filters: [...document.filters, { ...filter, id }] }, id };
}

export const changeFilter = (document, id, change) => ({ ...document, filters: document.filters.map(filter => filter.id === id ? { ...filter, ...change } : filter) });
export const removeFilter = (document, id) => ({ ...document, filters: document.filters.filter(filter => filter.id !== id) });
export const moveFilter = (document, id, step) => ({ ...document, filters: moved(document.filters, document.filters.findIndex(filter => filter.id === id), step) });

/** The order of the tiles below each other on a phone: the one somebody has made, new tiles at the end, else the one of reading. */
export function phoneOrder(page) {
  const reading = inOrder(page.tiles).map(tile => tile.id), own = (page.phone ?? []).filter(id => reading.includes(id));
  return own.length ? [...own, ...reading.filter(id => !own.includes(id))] : reading;
}

export const movePhone = (document, page, id, step) => withPage(document, page, one => {
  const order = phoneOrder(one);
  return { phone: moved(order, order.indexOf(id), step) };
});

export function moved(list, from, step) {
  const to = from + step;
  if (from < 0 || to < 0 || to >= list.length) { return list; }
  const next = [...list];
  next.splice(to, 0, ...next.splice(from, 1));
  return next;
}

/** What a tile is asked with. Its place, its size and a title of its own change no number. */
export function question(document, tile) {
  const { x, y, w, h, ...rest } = tile;
  return JSON.stringify([rest, document.filters]);
}

/** The least the server needs for a preview: one page with one tile, and the filters. */
export const alone = (document, tile) => ({ pages: [{ id: 'p1', name: '', tiles: [tile] }], filters: document.filters });

export { pack };
